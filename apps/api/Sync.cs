using StoneFree.Plaid;

namespace StoneFree;

/// <summary>
/// Pulls /transactions/sync for an Item. Pages are fetched with no database transaction open, then
/// applied in one short transaction that only commits if the Item's cursor is still the one the fetch
/// started from. A concurrent sync of the same Item therefore loses cleanly instead of double-applying.
/// https://plaid.com/docs/transactions/sync-migration/
/// </summary>
internal sealed class SyncService(Db db, PlaidClient plaid, TokenCipher cipher, Settings settings, ILogger<SyncService> logger)
{
    /// <summary>
    /// Syncs Items that a webhook or reconnect requested, Items still waiting for their initial history
    /// (checked each minute, since webhooks cannot reach a local server), and Items that have not synced
    /// within <paramref name="staleAfter"/> when it is given. <paramref name="force"/> syncs every Item.
    /// </summary>
    public async Task<int> SyncDue(Guid? workspace, TimeSpan? staleAfter, bool force, CancellationToken cancellationToken)
    {
        List<Guid> due;
        using (var database = db.Open())
        {
            due = await database.FetchAsync<Guid>("""
                select id from stone_free.items
                where (@0::uuid is null or workspace_id = @0) and status <> 'login_required'
                    and (@1 or sync_requested_at is not null
                        or (not history_ready and last_synced_at < now() - interval '1 minute')
                        or (@2::float8 is not null
                        and (last_synced_at is null or last_synced_at < now() - make_interval(secs => @2::float8))))
                order by last_synced_at nulls first
                limit 25
                """, workspace, force, staleAfter?.TotalSeconds);
        }

        foreach (var id in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await SyncItem(id, cancellationToken);
        }
        return due.Count;
    }

    public async Task SyncItem(Guid id, CancellationToken cancellationToken)
    {
        ItemRow? item;
        using (var database = db.Open())
        {
            item = await database.SingleOrDefaultAsync<ItemRow>("""
                select id as "Id", workspace_id as "WorkspaceId", access_token as "AccessToken", cursor as "Cursor",
                    webhook_url as "WebhookUrl", sync_requested_at as "SyncRequestedAt"
                from stone_free.items where id = @0
                """, id);
        }
        if (item is null)
            return;

        try
        {
            var token = cipher.Decrypt(item.AccessToken);
            var webhook = settings.WebhookUrl;
            if (webhook is not null && webhook != item.WebhookUrl)
                await plaid.UpdateWebhook(token, webhook, cancellationToken);

            var pages = await FetchPages(token, item.Cursor, cancellationToken);
            await Write(item, pages, webhook);
        }
        catch (Exception error) when (error is PlaidException or HttpRequestException or TaskCanceledException
            && !cancellationToken.IsCancellationRequested)
        {
            var plaidError = error as PlaidException;
            var status = plaidError?.NeedsReconnect == true ? "login_required" : "error";
            using var database = db.Open();
            await database.ExecuteAsync("update stone_free.items set status = @1, error_code = @2 where id = @0",
                id, status, plaidError?.Code ?? "NETWORK_ERROR");
            // Exception messages are not logged: provider responses can contain financial data.
            logger.LogWarning("Sync of item {Item} failed with {Code}.", id, plaidError?.Code ?? error.GetType().Name);
        }
    }

    public async Task Apply(PlaidWebhook webhook)
    {
        using var database = db.Open();
        await database.ExecuteAsync(webhook.Action switch
        {
            WebhookAction.Sync =>
                "update stone_free.items set sync_requested_at = coalesce(sync_requested_at, now()) where plaid_item_id = @0",
            WebhookAction.Reconnect =>
                "update stone_free.items set status = 'login_required', error_code = @1 where plaid_item_id = @0",
            _ =>
                "update stone_free.items set status = 'ok', error_code = null, sync_requested_at = now() where plaid_item_id = @0",
        }, webhook.ItemId, webhook.ErrorCode);
    }

    private async Task<List<SyncPage>> FetchPages(string token, string? cursor, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var pages = new List<SyncPage>();
                var next = cursor;
                do
                {
                    if (pages.Count == 200)
                        throw new PlaidException("API_ERROR", "TOO_MANY_PAGES");
                    var page = await plaid.Sync(token, next, cancellationToken);
                    pages.Add(page);
                    next = page.NextCursor;
                } while (pages[^1].HasMore);
                return pages;
            }
            catch (PlaidException error) when (error.Code == "TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION" && attempt < 3)
            {
                // Plaid requires restarting the whole batch from the original cursor.
            }
        }
    }

    private async Task Write(ItemRow item, List<SyncPage> pages, string? webhook)
    {
        using var database = db.Open();
        using var transaction = database.GetTransaction();

        var current = await database.SingleOrDefaultAsync<CursorRow>(
            """select cursor as "Cursor" from stone_free.items where id = @0 for update""", item.Id);
        if (current is null || current.Cursor != item.Cursor)
            return;

        foreach (var account in pages[^1].Accounts)
        {
            await database.ExecuteAsync("""
                insert into stone_free.accounts (workspace_id, item_id, plaid_account_id, name, official_name, mask, type,
                    subtype, current_balance, available_balance, credit_limit, balance_currency, balances_at)
                values (@0, @1, @2, @3, @4, @5, @6, @7, @8, @9, @10, @11, now())
                on conflict (item_id, plaid_account_id) do update set
                    name = excluded.name, official_name = excluded.official_name, mask = excluded.mask,
                    type = excluded.type, subtype = excluded.subtype, current_balance = excluded.current_balance,
                    available_balance = excluded.available_balance, credit_limit = excluded.credit_limit,
                    balance_currency = excluded.balance_currency, balances_at = excluded.balances_at
                """, new object?[] { item.WorkspaceId, item.Id, account.AccountId, account.Name, account.OfficialName,
                    account.Mask, account.Type, account.Subtype, account.Balances.Current, account.Balances.Available,
                    account.Balances.Limit, account.Balances.IsoCurrencyCode });
        }

        var accountIds = (await database.FetchAsync<AccountKey>("""
            select id as "Id", plaid_account_id as "PlaidAccountId" from stone_free.accounts where item_id = @0
            """, item.Id)).ToDictionary(account => account.PlaidAccountId, account => account.Id);

        // Later pages win. A removal only applies if no later page brings the transaction back.
        var upserts = new Dictionary<string, PlaidTransaction>();
        var removed = new HashSet<string>();
        foreach (var page in pages)
        {
            foreach (var entry in page.Added.Concat(page.Modified))
            {
                upserts[entry.TransactionId] = entry;
                removed.Remove(entry.TransactionId);
            }
            foreach (var entry in page.Removed)
            {
                upserts.Remove(entry.TransactionId);
                removed.Add(entry.TransactionId);
            }
        }

        foreach (var entry in upserts.Values)
        {
            // Stone Free budgets in USD only. Other currencies are skipped, and dropped if they were stored before.
            if (entry.IsoCurrencyCode != "USD" || !accountIds.TryGetValue(entry.AccountId, out var accountId))
            {
                removed.Add(entry.TransactionId);
                continue;
            }

            await database.ExecuteAsync("""
                insert into stone_free.transactions (workspace_id, account_id, plaid_transaction_id, pending_transaction_id,
                    date, authorized_date, name, merchant_name, amount, pending, plaid_category, plaid_category_detailed)
                values (@0, @1, @2, @3, cast(@4 as date), cast(@5 as date), @6, @7, @8, @9, @10, @11)
                on conflict (workspace_id, plaid_transaction_id) do update set
                    account_id = excluded.account_id, pending_transaction_id = excluded.pending_transaction_id,
                    date = excluded.date, authorized_date = excluded.authorized_date, name = excluded.name,
                    merchant_name = excluded.merchant_name, amount = excluded.amount, pending = excluded.pending,
                    plaid_category = excluded.plaid_category, plaid_category_detailed = excluded.plaid_category_detailed
                """, new object?[] { item.WorkspaceId, accountId, entry.TransactionId, entry.PendingTransactionId,
                    entry.Date.ToString("yyyy-MM-dd"), entry.AuthorizedDate?.ToString("yyyy-MM-dd"), entry.Name,
                    entry.MerchantName, entry.Amount, entry.Pending, entry.PersonalFinanceCategory?.Primary,
                    entry.PersonalFinanceCategory?.Detailed });
        }

        // When a pending transaction posts, Plaid removes the pending row and links the posted one to it.
        // Carry the owner's choices across so they are not lost.
        foreach (var entry in upserts.Values.Where(entry => !entry.Pending && entry.PendingTransactionId is not null))
        {
            await database.ExecuteAsync("""
                update stone_free.transactions posted
                set category_id = coalesce(posted.category_id, pending.category_id),
                    excluded = posted.excluded or pending.excluded,
                    reviewed = posted.reviewed or pending.reviewed
                from stone_free.transactions pending
                where posted.workspace_id = @0 and posted.plaid_transaction_id = @1
                    and pending.workspace_id = @0 and pending.plaid_transaction_id = @2
                """, item.WorkspaceId, entry.TransactionId, entry.PendingTransactionId);
        }

        foreach (var transactionId in removed)
        {
            await database.ExecuteAsync(
                "delete from stone_free.transactions where workspace_id = @0 and plaid_transaction_id = @1",
                item.WorkspaceId, transactionId);
        }

        await database.ExecuteAsync("""
            update stone_free.items
            set cursor = @1, last_synced_at = now(), status = 'ok', error_code = null,
                history_ready = history_ready or @2, webhook_url = coalesce(@3, webhook_url),
                sync_requested_at = case when sync_requested_at is not distinct from @4::timestamptz
                    then null else sync_requested_at end
            where id = @0
            """, item.Id, pages[^1].NextCursor,
            pages.Any(page => page.TransactionsUpdateStatus == "HISTORICAL_UPDATE_COMPLETE"), webhook, item.SyncRequestedAt);

        transaction.Complete();
    }

    private sealed class ItemRow
    {
        public Guid Id { get; init; }
        public Guid WorkspaceId { get; init; }
        public byte[] AccessToken { get; init; } = [];
        public string? Cursor { get; init; }
        public string? WebhookUrl { get; init; }
        public DateTime? SyncRequestedAt { get; init; }
    }

    private sealed class CursorRow
    {
        public string? Cursor { get; init; }
    }

    private sealed class AccountKey
    {
        public Guid Id { get; init; }
        public string PlaidAccountId { get; init; } = "";
    }
}
