using System.Security.Claims;
using StoneFree.Plaid;

namespace StoneFree;

internal static class AccountsEndpoints
{
    /// <summary>Opening the app syncs Items older than this. Webhooks and the scheduled job cover the rest.</summary>
    private static readonly TimeSpan OnOpenStaleAfter = TimeSpan.FromHours(1);

    public static void MapAccounts(this RouteGroupBuilder api)
    {
        api.MapGet("/accounts", async (ClaimsPrincipal user, AccountsStore store) =>
            await store.Read(user.Workspace()));

        api.MapPost("/sync", async (SyncRequest? request, ClaimsPrincipal user, SyncService sync, AccountsStore store,
            CancellationToken cancellationToken) =>
        {
            await sync.SyncDue(user.Workspace(), OnOpenStaleAfter, request?.Force == true, cancellationToken);
            return await store.Read(user.Workspace());
        });

        api.MapPost("/plaid/link-token", (LinkTokenRequest request, ClaimsPrincipal user, AccountsStore store,
            PlaidClient plaid, TokenCipher cipher, CancellationToken cancellationToken) => Plaid(async () =>
        {
            string? accessToken = null;
            if (request.ItemId is { } itemId)
            {
                var token = await store.AccessToken(user.Workspace(), itemId);
                if (token is null)
                    return Results.NotFound();
                accessToken = cipher.Decrypt(token);
            }
            return Results.Ok(new { linkToken = await plaid.CreateLinkToken(user.Workspace(), accessToken, cancellationToken) });
        }));

        api.MapPost("/items", (ExchangeRequest request, ClaimsPrincipal user, AccountsStore store, PlaidClient plaid,
            TokenCipher cipher, SyncService sync, CancellationToken cancellationToken) => Plaid(async () =>
        {
            if (request.PublicToken is not { Length: > 0 and <= 500 })
                return Results.BadRequest();

            var workspace = user.Workspace();
            var exchange = await plaid.Exchange(request.PublicToken, cancellationToken);
            var item = await plaid.GetItem(exchange.AccessToken, cancellationToken);
            if (item.InstitutionId is not null && await store.HasInstitution(workspace, item.InstitutionId))
            {
                // Each Item counts toward Plaid's Production limit. Keep the existing one and revoke the duplicate.
                await plaid.RemoveItem(exchange.AccessToken, cancellationToken);
                return Results.Problem("This bank is already connected. Use Reconnect on it instead.", statusCode: 409);
            }

            string? institutionName = null;
            if (item.InstitutionId is not null)
            {
                try
                {
                    institutionName = await plaid.InstitutionName(item.InstitutionId, cancellationToken);
                }
                catch (PlaidException)
                {
                }
            }

            var id = await store.AddItem(workspace, exchange.ItemId, item.InstitutionId, institutionName ?? "Bank",
                cipher.Encrypt(exchange.AccessToken));
            await sync.SyncItem(id, cancellationToken);
            return Results.Ok(await store.Read(workspace));
        }));

        api.MapPost("/items/{id:guid}/reconnected", async (Guid id, ClaimsPrincipal user, AccountsStore store,
            SyncService sync, CancellationToken cancellationToken) =>
        {
            if (!await store.MarkReconnected(user.Workspace(), id))
                return Results.NotFound();
            await sync.SyncItem(id, cancellationToken);
            return Results.Ok(await store.Read(user.Workspace()));
        });

        api.MapDelete("/items/{id:guid}", (Guid id, ClaimsPrincipal user, AccountsStore store, PlaidClient plaid,
            TokenCipher cipher, CancellationToken cancellationToken) => Plaid(async () =>
        {
            var token = await store.AccessToken(user.Workspace(), id);
            if (token is null)
                return Results.NotFound();
            try
            {
                await plaid.RemoveItem(cipher.Decrypt(token), cancellationToken);
            }
            catch (PlaidException error) when (error.Code is "ITEM_NOT_FOUND" or "INVALID_ACCESS_TOKEN")
            {
                // Already gone at Plaid. Delete the local copy.
            }
            await store.DeleteItem(user.Workspace(), id);
            return Results.Ok(await store.Read(user.Workspace()));
        }));
    }

    private static async Task<IResult> Plaid(Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (PlaidException error)
        {
            return Results.Problem($"Plaid could not complete the request ({error.Code}). Try again shortly.", statusCode: 502);
        }
        catch (HttpRequestException)
        {
            return Results.Problem("Plaid could not be reached. Try again shortly.", statusCode: 502);
        }
    }

    internal sealed record SyncRequest(bool Force);
    internal sealed record LinkTokenRequest(Guid? ItemId);
    internal sealed record ExchangeRequest(string? PublicToken);
}

internal sealed class AccountsStore(Db db)
{
    public async Task<AccountsView> Read(Guid workspace)
    {
        using var database = db.Open();
        var items = await database.FetchAsync<ItemView>("""
            select id as "Id", institution_name as "InstitutionName", status as "Status", error_code as "ErrorCode",
                history_ready as "HistoryReady", last_synced_at as "LastSyncedAt"
            from stone_free.items where workspace_id = @0 order by institution_name, created_at
            """, workspace);
        var accounts = await database.FetchAsync<AccountView>("""
            select a.id as "Id", a.item_id as "ItemId", a.name as "Name", a.mask as "Mask", a.type as "Type",
                a.subtype as "Subtype", (a.current_balance * 100)::bigint as "CurrentBalanceCents",
                (a.available_balance * 100)::bigint as "AvailableBalanceCents", a.balances_at as "BalancesAt",
                (select count(*) from stone_free.transactions t where t.account_id = a.id)::int as "TransactionCount"
            from stone_free.accounts a where a.workspace_id = @0 order by a.type, a.name
            """, workspace);
        foreach (var item in items)
            item.Accounts = accounts.Where(account => account.ItemId == item.Id).ToList();
        return new(items);
    }

    public async Task<byte[]?> AccessToken(Guid workspace, Guid item)
    {
        using var database = db.Open();
        var row = await database.SingleOrDefaultAsync<TokenRow>(
            """select access_token as "AccessToken" from stone_free.items where workspace_id = @0 and id = @1""",
            workspace, item);
        return row?.AccessToken;
    }

    public async Task<bool> HasInstitution(Guid workspace, string institutionId)
    {
        using var database = db.Open();
        return await database.SingleAsync<bool>(
            "select exists (select 1 from stone_free.items where workspace_id = @0 and institution_id = @1)",
            workspace, institutionId);
    }

    public async Task<Guid> AddItem(Guid workspace, string plaidItemId, string? institutionId, string institutionName, byte[] token)
    {
        using var database = db.Open();
        return await database.SingleAsync<Guid>("""
            insert into stone_free.items (workspace_id, plaid_item_id, institution_id, institution_name, access_token)
            values (@0, @1, @2, @3, @4) returning id
            """, workspace, plaidItemId, institutionId, institutionName, token);
    }

    public async Task<bool> MarkReconnected(Guid workspace, Guid item)
    {
        using var database = db.Open();
        return await database.ExecuteAsync("""
            update stone_free.items set status = 'ok', error_code = null, sync_requested_at = now()
            where workspace_id = @0 and id = @1
            """, workspace, item) == 1;
    }

    public async Task DeleteItem(Guid workspace, Guid item)
    {
        using var database = db.Open();
        await database.ExecuteAsync("delete from stone_free.items where workspace_id = @0 and id = @1", workspace, item);
    }
}

internal sealed class TokenRow
{
    public byte[] AccessToken { get; init; } = [];
}

internal sealed record AccountsView(List<ItemView> Items);

internal sealed class ItemView
{
    public Guid Id { get; init; }
    public string InstitutionName { get; init; } = "";
    public string Status { get; init; } = "";
    public string? ErrorCode { get; init; }
    public bool HistoryReady { get; init; }
    public DateTime? LastSyncedAt { get; init; }
    public List<AccountView> Accounts { get; set; } = [];
}

internal sealed class AccountView
{
    public Guid Id { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid ItemId { get; init; }
    public string Name { get; init; } = "";
    public string? Mask { get; init; }
    public string Type { get; init; } = "";
    public string? Subtype { get; init; }
    public long? CurrentBalanceCents { get; init; }
    public long? AvailableBalanceCents { get; init; }
    public DateTime? BalancesAt { get; init; }
    public int TransactionCount { get; init; }
}
