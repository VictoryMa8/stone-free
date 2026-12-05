using System.Data;
using System.Globalization;
using NPoco;
using Npgsql;

namespace StoneFree;

internal sealed class LedgerStore(string connectionString, IBankProvider provider)
{
    private Database Open() => new(connectionString, DatabaseType.PostgreSQL, NpgsqlFactory.Instance);

    public async Task<LedgerView> Read(Guid workspace, LedgerFilter filter)
    {
        using var db = Open();
        using var transaction = db.GetTransaction(IsolationLevel.RepeatableRead);
        var accounts = await db.FetchAsync<LedgerAccount>("""
            select a.provider_id as "Id", a.name as "Name", a.mask as "Mask", a.account_type as "Type"
            from stone_free.accounts a
            join stone_free.connections c on (c.workspace_id, c.id) = (a.workspace_id, a.connection_id)
            where a.workspace_id = @0 and c.provider = @1
            order by a.name, a.provider_id
            """, workspace, provider.Mode);
        var categories = await db.FetchAsync<LedgerCategory>("""
            select id as "Id", label as "Label"
            from stone_free.categories where workspace_id = @0 order by label
            """, workspace);
        var rows = await db.FetchAsync<LedgerRow>("""
            select t.provider_id as "Id", t.posted_on::text as "Date", t.description as "Description",
                (t.amount * 100)::bigint as "AmountCents", a.name as "Account", a.mask as "Mask",
                edits.category_id as "CategoryId", coalesce(edits.reviewed, false) as "Reviewed"
            from stone_free.posted_transactions t
            join stone_free.connections c on (c.workspace_id, c.id) = (t.workspace_id, t.connection_id)
            join stone_free.accounts a
                on (a.workspace_id, a.connection_id, a.provider_id) = (t.workspace_id, t.connection_id, t.account_id)
            left join stone_free.transaction_annotations edits
                on (edits.workspace_id, edits.connection_id, edits.provider_id)
                    = (t.workspace_id, t.connection_id, t.provider_id)
            where t.workspace_id = @0 and c.provider = @1 and not t.removed and not t.pending
                and strpos(lower(t.description), lower(@2)) > 0
                and (@3 = '' or t.account_id = @3)
                and (@4 = '' or t.posted_on >= cast(nullif(@4, '') as date))
                and (@5 = '' or t.posted_on <= cast(nullif(@5, '') as date))
                and (@6 = '' or coalesce(edits.category_id, 'uncategorized') = @6)
                and (@7 = '' or coalesce(edits.reviewed, false) = (@7 = 'reviewed'))
            order by t.posted_on desc, t.provider_id
            """, workspace, provider.Mode, filter.Search?.Trim() ?? "", filter.Account ?? "",
            FormatDate(filter.From), FormatDate(filter.Through), filter.Category ?? "", filter.Review ?? "");
        transaction.Complete();
        return new(accounts, categories, rows);
    }

    public async Task<bool> HasCategory(Guid workspace, string category)
    {
        using var db = Open();
        return await db.SingleAsync<bool>("""
            select exists (select 1 from stone_free.categories where workspace_id = @0 and id = @1)
            """, workspace, category);
    }

    public async Task<bool> Annotate(Guid workspace, string id, string? categoryId, bool reviewed, bool reviewOnly = false)
    {
        using var db = Open();
        var count = await db.ExecuteAsync("""
            insert into stone_free.transaction_annotations (workspace_id, connection_id, provider_id, category_id, reviewed)
            select t.workspace_id, t.connection_id, t.provider_id, nullif(@3, ''), @4
            from stone_free.posted_transactions t
            join stone_free.connections c on (c.workspace_id, c.id) = (t.workspace_id, t.connection_id)
            where t.workspace_id = @0 and c.provider = @1 and t.provider_id = @2 and not t.removed and not t.pending
            for update of t
            on conflict (workspace_id, connection_id, provider_id) do update
                set category_id = case when @5 then transaction_annotations.category_id else excluded.category_id end,
                    reviewed = excluded.reviewed
            """, workspace, provider.Mode, id, categoryId ?? "", reviewed, reviewOnly);
        return count == 1;
    }

    private static string FormatDate(DateOnly? date) =>
        date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
}

internal sealed record LedgerFilter(string? Search, string? Account, DateOnly? From, DateOnly? Through,
    string? Category, string? Review);
internal sealed record LedgerEdit(string? Id, string? CategoryId, bool? Reviewed);
internal sealed record LedgerReview(string? Id, bool? Reviewed);
internal sealed record LedgerView(List<LedgerAccount> Accounts, List<LedgerCategory> Categories, List<LedgerRow> Rows);

internal sealed class LedgerAccount
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Mask { get; init; }
    public string Type { get; init; } = "";
}

internal sealed class LedgerCategory
{
    public string Id { get; init; } = "";
    public string Label { get; init; } = "";
}

internal sealed class LedgerRow
{
    public string Id { get; init; } = "";
    public string Date { get; init; } = "";
    public string Description { get; init; } = "";
    public long AmountCents { get; init; }
    public string Account { get; init; } = "";
    public string? Mask { get; init; }
    public string? CategoryId { get; init; }
    public bool Reviewed { get; init; }
}
