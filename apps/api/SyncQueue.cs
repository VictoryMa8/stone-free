using NPoco;
using Npgsql;

namespace StoneFree;

internal sealed class SyncQueue(string connectionString, IBankProvider provider, BankStore bank, ILogger<SyncQueue> logger)
{
    // Use the same cutoff for the bank view and the reconciliation scan.
    internal const string StaleCondition = """
        (c.synced_at is null or c.synced_at <= now() -
            case when c.history_complete then interval '12 hours' else interval '5 minutes' end)
        """;

    private Database Open() => new(connectionString, DatabaseType.PostgreSQL, NpgsqlFactory.Instance)
        { CommandTimeout = 5, EnableAutoSelect = false };

    public async Task<bool> Enqueue(Guid workspace)
    {
        using var db = Open();
        return await db.ExecuteAsync("""
            update stone_free.sync_jobs j
            set requested = case when j.requested = j.completed or j.claim_id is not null
                                 then j.requested + 1 else j.requested end,
                available_at = case when j.requested = j.completed then now() else j.available_at end
            from stone_free.connections c
            where (j.workspace_id, j.connection_id) = (c.workspace_id, c.id)
                and c.workspace_id = @0 and c.provider = @1
            """, workspace, provider.Mode) == 1;
    }

    public async Task RecordWebhook(VerifiedWebhook webhook)
    {
        using var db = Open();
        using var transaction = db.GetTransaction();
        var connection = await db.SingleOrDefaultAsync<SyncTarget>("""
            select workspace_id as "WorkspaceId", id as "ConnectionId"
            from stone_free.connections where provider = @0 and item_id = @1 limit 2
            """, provider.Mode, webhook.ItemId);
        if (connection is null)
            return;

        var inserted = await db.ExecuteAsync("""
            insert into stone_free.webhook_receipts (provider, fingerprint, expires_at)
            values (@0, @1, @2)
            on conflict do nothing
            """, provider.Mode, webhook.Fingerprint, webhook.ExpiresAt.UtcDateTime);
        if (inserted == 1)
        {
            await db.ExecuteAsync("""
                update stone_free.sync_jobs
                set requested = case when requested = completed or claim_id is not null
                                     then requested + 1 else requested end,
                    available_at = case when requested = completed or @2 = 'repaired' then now() else available_at end,
                    reconnect_required = case @2 when 'reconnect' then true when 'repaired' then false
                                                 else reconnect_required end,
                    authorization_version = authorization_version + case when @2 = 'sync' then 0 else 1 end,
                    failures = case when @2 = 'repaired' then 0 else failures end
                where workspace_id = @0 and connection_id = @1
                """, connection.WorkspaceId, connection.ConnectionId, webhook.Action);
        }
        transaction.Complete();
    }

    public async Task<int> EnqueueStale()
    {
        using var db = Open();
        await db.ExecuteAsync("""
            delete from stone_free.webhook_receipts
            where (provider, fingerprint) in (
                select provider, fingerprint from stone_free.webhook_receipts
                where provider = @0 and expires_at <= now() order by expires_at
                limit 1000
            )
            """, provider.Mode);
        return await db.ExecuteAsync($"""
            with stale as (
                select j.workspace_id, j.connection_id
                from stone_free.sync_jobs j
                join stone_free.connections c on (j.workspace_id, j.connection_id) = (c.workspace_id, c.id)
                where c.provider = @0 and not j.reconnect_required and j.requested = j.completed
                    and {StaleCondition}
                order by c.synced_at nulls first, j.connection_id
                limit 16 for update of j skip locked
            )
            update stone_free.sync_jobs j set requested = j.requested + 1, available_at = now()
            from stale where (j.workspace_id, j.connection_id) = (stale.workspace_id, stale.connection_id)
            """, provider.Mode);
    }

    public async Task<int> ProcessDue(int limit, CancellationToken cancellationToken)
    {
        using var db = Open();
        var candidates = await db.FetchAsync<SyncTarget>("""
            select j.workspace_id as "WorkspaceId", j.connection_id as "ConnectionId"
            from stone_free.sync_jobs j
            join stone_free.connections c on (j.workspace_id, j.connection_id) = (c.workspace_id, c.id)
            where c.provider = @0 and j.requested > j.completed and not j.reconnect_required
                and j.available_at <= now()
            order by j.available_at, j.connection_id limit @1
            """, provider.Mode, limit);

        var processed = 0;
        foreach (var target in candidates)
        {
            if (cancellationToken.IsCancellationRequested)
                break;
            if (await Process(target, cancellationToken))
                processed++;
        }
        return processed;
    }

    private async Task<bool> Process(SyncTarget target, CancellationToken cancellationToken)
    {
        var claimId = Guid.NewGuid();
        SyncClaim? claim = null;
        using var queue = Open();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            await using var transaction = await connection.BeginTransactionAsync(deadline.Token);
            using var processing = new Database(connection, DatabaseType.PostgreSQL) { CommandTimeout = 5 };
            processing.SetTransaction(transaction);

            // The lock and import use the same transaction so a dropped session releases
            // the lock and rolls back the import together. Writers only lock the queue row.
            if (!await processing.SingleAsync<bool>("select pg_try_advisory_xact_lock(hashtextextended(@0, 31203))",
                target.ConnectionId.ToString()))
                return false;

            claim = await queue.SingleOrDefaultAsync<SyncClaim>("""
                update stone_free.sync_jobs
                set claim_id = @2, available_at = now() + interval '2 minutes'
                where workspace_id = @0 and connection_id = @1
                    and requested > completed and not reconnect_required and available_at <= now()
                returning requested as "Requested", authorization_version as "AuthorizationVersion"
                """, target.WorkspaceId, target.ConnectionId, claimId);
            if (claim is null)
                return false;

            await bank.Import(processing, target.WorkspaceId, target.ConnectionId, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            await processing.ExecuteAsync("""
                update stone_free.sync_jobs
                set completed = @3, claim_id = null, failures = 0, available_at = clock_timestamp()
                where workspace_id = @0 and connection_id = @1 and claim_id = @2
                """, target.WorkspaceId, target.ConnectionId, claimId, claim.Requested);
            await transaction.CommitAsync(deadline.Token);
        }
        catch (Exception error) when (claim is not null)
        {
            var reconnect = error is BankProviderException { Code: "ITEM_LOGIN_REQUIRED" };
            await queue.ExecuteAsync("""
                update stone_free.sync_jobs
                set claim_id = null,
                    reconnect_required = reconnect_required or (@3 and authorization_version = @4),
                    authorization_version = authorization_version + case
                        when @3 and authorization_version = @4 then 1 else 0 end,
                    failures = case when authorization_version = @4 then least(failures + 1, 10) else 0 end,
                    available_at = case when authorization_version = @4 then
                        now() + least(interval '30 minutes', interval '5 seconds' * power(2, failures))
                        else now() end
                where workspace_id = @0 and connection_id = @1 and claim_id = @2
                """, target.WorkspaceId, target.ConnectionId, claimId, reconnect, claim.AuthorizationVersion);
            // Provider and database exception messages can contain financial data.
            logger.LogWarning("Bank sync attempt failed ({ErrorType}).", error.GetType().Name);
        }

        return true;
    }
}

internal sealed class SyncTarget
{
    public Guid WorkspaceId { get; init; }
    public Guid ConnectionId { get; init; }
}

internal sealed class SyncClaim
{
    public long Requested { get; init; }
    public long AuthorizationVersion { get; init; }
}

internal sealed class SyncWorker(IServiceScopeFactory scopes, ILogger<SyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<SyncQueue>().ProcessDue(4, stoppingToken);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                if (error is PostgresException postgres)
                {
                    var hint = postgres.SqlState switch
                    {
                        PostgresErrorCodes.UndefinedTable or PostgresErrorCodes.UndefinedColumn =>
                            "Apply the latest migrations to the API database.",
                        PostgresErrorCodes.InsufficientPrivilege =>
                            "Apply the runtime grants to the API database.",
                        _ => "Check the database server logs."
                    };
                    logger.LogWarning("Bank sync worker could not process its batch (PostgreSQL {SqlState}). {Hint}",
                        postgres.SqlState, hint);
                }
                else
                {
                    logger.LogWarning("Bank sync worker could not process its batch ({ErrorType}).", error.GetType().Name);
                }
            }
        }
    }
}
