using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NPoco;
using Npgsql;

namespace StoneFree;

internal sealed class BankStore(string connectionString, IBankProvider provider, TokenCipher cipher)
{
    private Database Open() => new(connectionString, DatabaseType.PostgreSQL, NpgsqlFactory.Instance);

    public async Task<Guid> Workspace(string subject)
    {
        using var db = Open();
        return await db.SingleAsync<Guid>("select id from stone_free.workspaces where owner_subject = @0", subject);
    }

    public async Task<bool> IsConnected(Guid workspace)
    {
        using var db = Open();
        return await FindConnection(db, workspace) is not null;
    }

    public async Task<bool> Connect(Guid workspace, string publicToken)
    {
        using var db = Open();
        using var transaction = db.GetTransaction();
        await db.ExecuteAsync("select pg_advisory_xact_lock(hashtext(@0))", $"{workspace}:{provider.Mode}");

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(publicToken)));
        var existing = await FindConnection(db, workspace);
        if (existing is not null)
            return existing.ExchangeHash == hash;

        var result = await provider.Exchange(publicToken);
        var id = Guid.NewGuid();
        await db.ExecuteAsync("""
            insert into stone_free.connections
                (workspace_id, id, provider, item_id, exchange_hash, access_token_ciphertext)
            values (@0, @1, @2, @3, @4, @5)
            """, workspace, id, provider.Mode, result.ItemId, hash, cipher.Encrypt(result.AccessToken));
        await db.ExecuteAsync("""
            insert into stone_free.sync_jobs (workspace_id, connection_id, requested)
            values (@0, @1, 1)
            """, workspace, id);
        transaction.Complete();
        return true;
    }

    public async Task<ReconnectLink?> CreateReconnect(Guid workspace)
    {
        using var db = Open();
        var connection = await FindConnection(db, workspace);
        if (connection is null)
            return null;
        var token = await provider.CreateLink(workspace.ToString(), cipher.Decrypt(connection.AccessTokenCiphertext));
        return new(token, connection.Id, connection.AuthorizationVersion);
    }

    public async Task<bool> FinishReconnect(Guid workspace, Guid id, long version)
    {
        using var db = Open();
        var connection = await FindConnection(db, workspace);
        if (connection is null || connection.Id != id)
            return false;
        if (connection.AuthorizationVersion != version)
            return connection.AuthorizationVersion > version && connection.State != "reconnect";

        await provider.CheckAuthorization(cipher.Decrypt(connection.AccessTokenCiphertext));
        var updated = await db.ExecuteAsync("""
            update stone_free.sync_jobs
            set reconnect_required = false, authorization_version = authorization_version + 1,
                requested = requested + 1, available_at = now(), failures = 0
            where workspace_id = @0 and connection_id = @1 and authorization_version = @2
            """, workspace, id, version);
        if (updated == 1)
            return true;

        // Plaid can report LOGIN_REPAIRED while the owner completes Link.
        var latest = await FindConnection(db, workspace);
        return latest is not null && latest.Id == id && latest.AuthorizationVersion > version && latest.State != "reconnect";
    }

    public async Task Import(Database db, Guid workspace, Guid id, CancellationToken cancellationToken)
    {
        var connection = await FindConnection(db, workspace, forUpdate: true);
        if (connection is null || connection.Id != id)
            throw new InvalidOperationException("The claimed connection could not be found.");

        var token = cipher.Decrypt(connection.AccessTokenCiphertext);
        if (provider.WebhookUrl is { } webhook && webhook != connection.WebhookUrl)
            await provider.ConfigureWebhook(token, webhook, cancellationToken);
        var accounts = (await provider.Accounts(token, cancellationToken)).ToDictionary(account => account.AccountId);
        var pages = await ReadPages(token, connection.Cursor, cancellationToken);
        foreach (var account in pages.SelectMany(page => page.Accounts))
            accounts[account.AccountId] = account;

        foreach (var account in accounts.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await db.ExecuteAsync("""
                insert into stone_free.accounts (workspace_id, connection_id, provider_id, name, mask, account_type)
                values (@0, @1, @2, @3, @4, @5)
                on conflict (workspace_id, connection_id, provider_id) do update
                    set name = excluded.name, mask = excluded.mask, account_type = excluded.account_type
                """, workspace, connection.Id, account.AccountId, account.Name, account.Mask, account.Subtype ?? account.Type);
        }

        // A removal wins over an addition or modification anywhere in the same sync batch.
        var entries = pages.SelectMany(page => page.Added.Concat(page.Modified)).ToList();
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.IsoCurrencyCode != "USD" || entry.UnofficialCurrencyCode is not null)
            {
                await Remove(db, workspace, connection.Id, entry.TransactionId);
                continue;
            }

            await db.ExecuteAsync("""
                insert into stone_free.posted_transactions
                    (workspace_id, connection_id, provider_id, account_id, posted_on, description, amount, pending)
                values (@0, @1, @2, @3, cast(@4 as date), @5, @6, @7)
                on conflict (workspace_id, connection_id, provider_id) do update
                    set account_id = excluded.account_id, posted_on = excluded.posted_on,
                        description = excluded.description, amount = excluded.amount,
                        pending = excluded.pending, removed = false
                """, workspace, connection.Id, entry.TransactionId, entry.AccountId,
                entry.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), entry.MerchantName ?? entry.Name,
                entry.Amount, entry.Pending);
        }
        foreach (var removed in pages.SelectMany(page => page.Removed))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Remove(db, workspace, connection.Id, removed.TransactionId);
        }
        // Apply explicit provider matches after all pages. Existing posted edits take precedence.
        foreach (var entry in entries.Where(entry => !entry.Pending && entry.PendingTransactionId is not null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await db.ExecuteAsync("""
                insert into stone_free.transaction_annotations
                    (workspace_id, connection_id, provider_id, category_id, reviewed)
                select edits.workspace_id, edits.connection_id, posted.provider_id, edits.category_id, edits.reviewed
                from stone_free.transaction_annotations edits
                join stone_free.posted_transactions posted
                    on (posted.workspace_id, posted.connection_id) = (edits.workspace_id, edits.connection_id)
                where edits.workspace_id = @0 and edits.connection_id = @1 and edits.provider_id = @2
                    and posted.provider_id = @3 and not posted.pending and not posted.removed
                on conflict do nothing
                """, workspace, id, entry.PendingTransactionId, entry.TransactionId);
        }

        await db.ExecuteAsync("""
            update stone_free.connections
            set cursor = coalesce(nullif(@2, ''), cursor), history_complete = history_complete or @3,
                synced_at = clock_timestamp(), webhook_url = coalesce(nullif(@4, ''), webhook_url)
            where workspace_id = @0 and id = @1
            """, workspace, connection.Id, pages[^1].NextCursor,
            pages.Any(page => page.TransactionsUpdateStatus == "HISTORICAL_UPDATE_COMPLETE"), provider.WebhookUrl ?? "");
    }

    public async Task<ConnectionView?> ReadConnection(Guid workspace)
    {
        using var db = Open();
        return (await FindConnection(db, workspace))?.ToView();
    }

    public async Task<WorkspaceView> Read(Guid workspace)
    {
        using var db = Open();
        using var transaction = db.GetTransaction(IsolationLevel.RepeatableRead);
        var connection = await FindConnection(db, workspace);
        if (connection is null)
            return new(provider.Mode, null, [], []);

        var accounts = await db.FetchAsync<AccountView>("""
            select a.provider_id as "Id", a.name as "Name", a.mask as "Mask", a.account_type as "Type",
                count(t.provider_id)::int as "PostedCount", min(t.posted_on)::text as "FirstPostedOn",
                max(t.posted_on)::text as "LastPostedOn"
            from stone_free.accounts a
            left join stone_free.posted_transactions t
                on (a.workspace_id, a.connection_id, a.provider_id) = (t.workspace_id, t.connection_id, t.account_id)
                and not t.removed and not t.pending
            where a.workspace_id = @0 and a.connection_id = @1
            group by a.workspace_id, a.connection_id, a.provider_id
            order by a.name, a.provider_id
            """, workspace, connection.Id);
        var rows = await db.FetchAsync<PostedView>("""
            select t.provider_id as "Id", t.posted_on::text as "Date", t.description as "Description",
                (t.amount * 100)::bigint as "AmountCents", a.name as "Account"
            from stone_free.posted_transactions t
            join stone_free.accounts a
                on (a.workspace_id, a.connection_id, a.provider_id) = (t.workspace_id, t.connection_id, t.account_id)
            where t.workspace_id = @0 and t.connection_id = @1 and not t.removed and not t.pending
            order by t.posted_on desc, t.provider_id
            """, workspace, connection.Id);
        transaction.Complete();
        return new(provider.Mode, connection.ToView(), accounts, rows);
    }

    private async Task<ConnectionRow?> FindConnection(Database db, Guid workspace, bool forUpdate = false)
    {
        var sql = $"""
            select c.id as "Id", c.exchange_hash as "ExchangeHash", c.access_token_ciphertext as "AccessTokenCiphertext",
                c.cursor as "Cursor", c.history_complete as "HistoryComplete", c.synced_at as "SyncedAt",
                c.webhook_url as "WebhookUrl", j.authorization_version as "AuthorizationVersion",
                {SyncQueue.StaleCondition} as "Stale",
                case when j.reconnect_required then 'reconnect'
                     when j.claim_id is not null and j.available_at > now() then 'syncing'
                     when j.failures > 0 then 'retrying'
                     when j.requested > j.completed then 'queued'
                     when {SyncQueue.StaleCondition} then 'stale'
                     else 'synced' end as "State",
                case when j.failures > 0 and j.claim_id is null and not j.reconnect_required
                     then j.available_at end as "RetryAt"
            from stone_free.connections c
            join stone_free.sync_jobs j on (j.workspace_id, j.connection_id) = (c.workspace_id, c.id)
            where c.workspace_id = @0 and c.provider = @1
            """;
        return await db.SingleOrDefaultAsync<ConnectionRow>(sql + (forUpdate ? " for update of c" : ""), workspace, provider.Mode);
    }

    private static Task<int> Remove(Database db, Guid workspace, Guid connection, string providerId) =>
        db.ExecuteAsync("""
            update stone_free.posted_transactions set removed = true
            where workspace_id = @0 and connection_id = @1 and provider_id = @2 and not removed
            """, workspace, connection, providerId);

    private async Task<List<SyncPage>> ReadPages(string token, string originalCursor, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var pages = new List<SyncPage>();
                var cursor = originalCursor;
                for (var index = 0; index < 100; index++)
                {
                    var page = await provider.Sync(token, cursor, cancellationToken);
                    pages.Add(page);
                    if (!page.HasMore)
                        return pages;
                    if (string.IsNullOrEmpty(page.NextCursor) || page.NextCursor == cursor)
                        break;
                    cursor = page.NextCursor;
                }
                throw new BankProviderException("INCOMPLETE_PAGINATION");
            }
            catch (BankProviderException error) when (
                attempt == 0 && error.Code == "TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION")
            {
                // Discard the whole batch and retry from the committed cursor.
            }
        }
    }
}

internal sealed class TokenCipher(byte[] key)
{
    private const int NonceLength = 12;
    private const int TagLength = 16;

    public byte[] Encrypt(string token)
    {
        var plaintext = Encoding.UTF8.GetBytes(token);
        var payload = new byte[NonceLength + TagLength + plaintext.Length];
        RandomNumberGenerator.Fill(payload.AsSpan(0, NonceLength));
        using var aes = new AesGcm(key, TagLength);
        aes.Encrypt(payload.AsSpan(0, NonceLength), plaintext, payload.AsSpan(NonceLength + TagLength),
            payload.AsSpan(NonceLength, TagLength));
        return payload;
    }

    public string Decrypt(byte[] payload)
    {
        var plaintext = new byte[payload.Length - NonceLength - TagLength];
        using var aes = new AesGcm(key, TagLength);
        aes.Decrypt(payload.AsSpan(0, NonceLength), payload.AsSpan(NonceLength + TagLength),
            payload.AsSpan(NonceLength, TagLength), plaintext);
        return Encoding.UTF8.GetString(plaintext);
    }
}

internal sealed class ConnectionRow
{
    public Guid Id { get; init; }
    public string ExchangeHash { get; init; } = "";
    public byte[] AccessTokenCiphertext { get; init; } = [];
    public string Cursor { get; init; } = "";
    public bool HistoryComplete { get; init; }
    public DateTime? SyncedAt { get; init; }
    public string? WebhookUrl { get; init; }
    public long AuthorizationVersion { get; init; }
    public string State { get; init; } = "";
    public DateTime? RetryAt { get; init; }
    public bool Stale { get; init; }

    public ConnectionView ToView() => new(HistoryComplete, SyncedAt, State, RetryAt, Stale);
}

internal sealed class AccountView
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Mask { get; init; }
    public string Type { get; init; } = "";
    public int PostedCount { get; init; }
    public string? FirstPostedOn { get; init; }
    public string? LastPostedOn { get; init; }
}

internal sealed class PostedView
{
    public string Id { get; init; } = "";
    public string Date { get; init; } = "";
    public string Description { get; init; } = "";
    public long AmountCents { get; init; }
    public string Account { get; init; } = "";
}

internal sealed record ReconnectLink(string LinkToken, Guid Id, long Version);
internal sealed record ConnectionView(bool HistoryComplete, DateTime? SyncedAt, string State, DateTime? RetryAt, bool Stale);
internal sealed record WorkspaceView(string Mode, ConnectionView? Connection, List<AccountView> Accounts, List<PostedView> Transactions);
