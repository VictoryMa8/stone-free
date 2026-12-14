using System.Security.Claims;

namespace StoneFree;

internal static class TransactionsEndpoints
{
    private const int Limit = 1000;

    public static void MapTransactions(this RouteGroupBuilder api)
    {
        api.MapGet("/transactions", async ([AsParameters] TransactionFilter filter, ClaimsPrincipal user, Db db) =>
        {
            if (filter.Search is { Length: > 200 } || filter.Review is not (null or "" or "reviewed" or "needs-review") ||
                (filter.Account is { Length: > 0 } && !Guid.TryParse(filter.Account, out _)) ||
                (filter.Category is { Length: > 0 } and not "uncategorized" && !Guid.TryParse(filter.Category, out _)) ||
                (filter.From is { } from && filter.Through is { } through && from > through))
                return Results.Problem("Choose valid transaction filters.", statusCode: 400);

            var workspace = user.Workspace();
            using var database = db.Open();
            using var transaction = database.GetTransaction(System.Data.IsolationLevel.RepeatableRead);
            var accounts = await database.FetchAsync<LedgerAccount>("""
                select a.id as "Id", a.name as "Name", a.mask as "Mask", coalesce(a.subtype, a.type) as "Type",
                    i.institution_name as "Institution"
                from stone_free.accounts a join stone_free.items i on i.id = a.item_id
                where a.workspace_id = @0 order by i.institution_name, a.name
                """, workspace);
            var categories = await database.FetchAsync<LedgerCategory>("""
                select id as "Id", name as "Name", color as "Color", icon as "Icon", kind as "Kind"
                from stone_free.categories where workspace_id = @0 order by sort_order, name
                """, workspace);
            var rows = await database.FetchAsync<LedgerRow>("""
                select t.id as "Id", t.date::text as "Date", coalesce(t.merchant_name, t.name) as "Description",
                    (t.amount * 100)::bigint as "AmountCents", t.pending as "Pending", t.account_id as "AccountId",
                    t.effective_category_id as "CategoryId", t.category_id is not null as "CategoryChosen",
                    t.excluded as "Excluded", t.reviewed as "Reviewed"
                from stone_free.ledger t
                where t.workspace_id = @0
                    and (@1 = '' or strpos(lower(t.name), lower(@1)) > 0 or strpos(lower(coalesce(t.merchant_name, '')), lower(@1)) > 0)
                    and (@2 = '' or t.account_id = cast(nullif(@2, '') as uuid))
                    and (@3 = '' or (@3 = 'uncategorized' and t.effective_category_id is null)
                        or t.effective_category_id::text = @3)
                    and (@4 = '' or t.reviewed = (@4 = 'reviewed'))
                    and (@5 = '' or t.date >= cast(nullif(@5, '') as date))
                    and (@6 = '' or t.date <= cast(nullif(@6, '') as date))
                order by t.date desc, t.pending desc, t.id
                limit @7
                """, workspace, filter.Search?.Trim() ?? "", filter.Account ?? "", filter.Category ?? "",
                filter.Review ?? "", filter.From?.ToString("yyyy-MM-dd") ?? "", filter.Through?.ToString("yyyy-MM-dd") ?? "",
                Limit + 1);
            transaction.Complete();

            var truncated = rows.Count > Limit;
            return Results.Ok(new { accounts, categories, rows = truncated ? rows.GetRange(0, Limit) : rows, truncated });
        });

        api.MapPut("/transactions/{id:guid}", async (Guid id, TransactionEdit edit, ClaimsPrincipal user, Db db) =>
        {
            var workspace = user.Workspace();
            using var database = db.Open();
            if (edit.CategoryId is { } category && !await database.SingleAsync<bool>(
                "select exists (select 1 from stone_free.categories where workspace_id = @0 and id = @1)", workspace, category))
                return Results.Problem("Choose a category from this workspace.", statusCode: 400);

            var updated = await database.ExecuteAsync("""
                update stone_free.transactions set category_id = @2, excluded = @3, reviewed = @4
                where workspace_id = @0 and id = @1
                """, workspace, id, edit.CategoryId, edit.Excluded, edit.Reviewed);
            return updated == 1 ? Results.NoContent()
                : Results.Problem("This transaction is no longer in the ledger.", statusCode: 404);
        });
    }

    internal sealed record TransactionFilter(string? Search, string? Account, string? Category, string? Review,
        DateOnly? From, DateOnly? Through);

    /// <summary>A null category returns the transaction to its automatic, Plaid-mapped category.</summary>
    internal sealed record TransactionEdit(Guid? CategoryId, bool Excluded, bool Reviewed);
}

internal sealed class LedgerAccount
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string? Mask { get; init; }
    public string Type { get; init; } = "";
    public string Institution { get; init; } = "";
}

internal sealed class LedgerCategory
{
    public Guid Id { get; init; }
    public string Name { get; init; } = "";
    public string Color { get; init; } = "";
    public string Icon { get; init; } = "";
    public string Kind { get; init; } = "";
}

internal sealed class LedgerRow
{
    public Guid Id { get; init; }
    public string Date { get; init; } = "";
    public string Description { get; init; } = "";
    public long AmountCents { get; init; }
    public bool Pending { get; init; }
    public Guid AccountId { get; init; }
    public Guid? CategoryId { get; init; }
    public bool CategoryChosen { get; init; }
    public bool Excluded { get; init; }
    public bool Reviewed { get; init; }
}
