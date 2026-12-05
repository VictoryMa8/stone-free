using System.Net.Http.Json;
using System.Text.Json;

namespace StoneFree;

internal interface IBankProvider
{
    string Mode { get; }
    string? WebhookUrl => null;
    Task<string> CreateLink(string owner, string? accessToken = null);
    Task<ExchangeResult> Exchange(string publicToken);
    Task<Account[]> Accounts(string token, CancellationToken cancellationToken = default);
    Task<SyncPage> Sync(string token, string cursor, CancellationToken cancellationToken);
    Task CheckAuthorization(string token) => Task.CompletedTask;
    Task ConfigureWebhook(string token, string url, CancellationToken cancellationToken) => Task.CompletedTask;
    Task<PlaidVerificationKey?> VerificationKey(string keyId, CancellationToken cancellationToken) =>
        Task.FromResult<PlaidVerificationKey?>(null);
}

internal sealed record ExchangeResult(string ItemId, string AccessToken);
internal sealed record Account(string AccountId, string Name, string? Mask, string Type, string? Subtype);
internal sealed record ProviderTransaction(
    string TransactionId, string AccountId, DateOnly Date, string Name, string? MerchantName,
    decimal Amount, bool Pending, string? IsoCurrencyCode, string? UnofficialCurrencyCode, string? PendingTransactionId = null);
internal sealed record RemovedTransaction(string TransactionId);
internal sealed record SyncPage(
    ProviderTransaction[] Added, ProviderTransaction[] Modified, RemovedTransaction[] Removed,
    Account[] Accounts, string NextCursor, bool HasMore, string? TransactionsUpdateStatus);
internal sealed class BankProviderException(string code) : Exception
{
    public string Code { get; } = code;
}

internal sealed class PlaidSandbox(HttpClient client, IConfiguration configuration) : IBankProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private sealed record LinkResponse(string LinkToken);
    private sealed record AccountsResponse(Account[] Accounts);

    private sealed record ItemError(string ErrorCode);
    private sealed record ItemStatus(ItemError? Error);
    private sealed record ItemResponse(ItemStatus Item);
    private sealed record VerificationKeyResponse(PlaidVerificationKey Key);

    public string Mode => "sandbox";
    public string? WebhookUrl { get; } = configuration["Plaid:WebhookUrl"] is { Length: > 0 } url ? url : null;

    public async Task<string> CreateLink(string owner, string? accessToken = null)
    {
        var request = new Dictionary<string, object>
        {
            ["user"] = new { client_user_id = owner },
            ["client_name"] = "Stone Free",
            ["country_codes"] = new[] { "US" },
            ["language"] = "en"
        };
        if (accessToken is null)
        {
            request["products"] = new[] { "transactions" };
            request["transactions"] = new { days_requested = 183 };
            if (WebhookUrl is not null)
                request["webhook"] = WebhookUrl;
        }
        else
        {
            request["access_token"] = accessToken;
        }
        return (await Post<LinkResponse>("/link/token/create", request)).LinkToken;
    }

    public Task<ExchangeResult> Exchange(string publicToken) =>
        Post<ExchangeResult>("/item/public_token/exchange", new { public_token = publicToken });

    public async Task<Account[]> Accounts(string token, CancellationToken cancellationToken = default) =>
        (await Post<AccountsResponse>("/accounts/get", new { access_token = token }, cancellationToken)).Accounts;

    public Task<SyncPage> Sync(string token, string cursor, CancellationToken cancellationToken) =>
        Post<SyncPage>("/transactions/sync", new { access_token = token, cursor, count = 500 }, cancellationToken);

    public async Task CheckAuthorization(string token)
    {
        var result = await Post<ItemResponse>("/item/get", new { access_token = token });
        if (result.Item.Error is { } error)
            throw new BankProviderException(error.ErrorCode);
    }

    public async Task ConfigureWebhook(string token, string url, CancellationToken cancellationToken) =>
        await Post<JsonElement>("/item/webhook/update", new { access_token = token, webhook = url }, cancellationToken);

    public async Task<PlaidVerificationKey?> VerificationKey(string keyId, CancellationToken cancellationToken) =>
        (await Post<VerificationKeyResponse>("/webhook_verification_key/get", new { key_id = keyId }, cancellationToken)).Key;

    private async Task<T> Post<T>(string path, object payload, CancellationToken cancellationToken = default)
    {
        using var response = await client.PostAsJsonAsync(path, payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            using var error = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken);
            var code = error?.RootElement.TryGetProperty("error_code", out var value) == true
                ? value.GetString() : null;
            throw new BankProviderException(code ?? "PROVIDER_ERROR");
        }

        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            ?? throw new BankProviderException("EMPTY_RESPONSE");
    }
}

internal sealed class SyntheticBank : IBankProvider
{
    private static readonly Account Checking = new("fixture-checking", "Everyday checking", "1234", "depository", "checking");
    private static readonly Account Savings = new("fixture-savings", "Rainy day savings", "5678", "depository", "savings");
    private static readonly Account[] LinkedAccounts = [Checking, Savings];

    public string Mode => "synthetic";

    public Task<string> CreateLink(string owner, string? accessToken = null) =>
        Task.FromResult($"{(accessToken is null ? "public" : "update")}-synthetic-{Guid.NewGuid():N}");

    public Task<ExchangeResult> Exchange(string publicToken) =>
        Task.FromResult(new ExchangeResult("fixture-bank", "fixture-access-token"));

    public Task<Account[]> Accounts(string token, CancellationToken cancellationToken = default) => Task.FromResult(LinkedAccounts);

    public Task<SyncPage> Sync(string token, string cursor, CancellationToken cancellationToken) => Task.FromResult(cursor switch
    {
        "" => new SyncPage(
            [Transaction("grocery", "Corner Market", 48.25m), Transaction("withdrawn", "Withdrawn purchase", 17m),
                Transaction("pending", "Pending Coffee", 5m, pending: true)],
            [], [], [Checking], "fixture-page-2", true, "INITIAL_UPDATE_COMPLETE"),
        "fixture-page-2" => new SyncPage(
            [Transaction("payroll", "Payroll", -1750m, day: 3), Transaction("foreign", "Non-USD purchase", 15m, currency: "CAD")],
            [Transaction("grocery", "Corner Market", 49.25m)],
            [new RemovedTransaction("withdrawn")], [Checking], "fixture-complete", false, "HISTORICAL_UPDATE_COMPLETE"),
        "fixture-complete" => new SyncPage([], [Transaction("grocery", "Corner Market", 51.25m)],
            [], [Checking], "fixture-updated", false, "HISTORICAL_UPDATE_COMPLETE"),
        "fixture-updated" => new SyncPage(
            [Transaction("grocery", "Corner Market", 51.25m), Transaction("payroll", "Payroll", -1750m, day: 3)],
            [], [], [Checking], cursor, false, "HISTORICAL_UPDATE_COMPLETE"),
        _ => throw new BankProviderException("INVALID_CURSOR")
    });

    private static ProviderTransaction Transaction(
        string id, string name, decimal amount, bool pending = false, string currency = "USD", int day = 1) =>
        new(id, Checking.AccountId, new DateOnly(2026, 12, day), name, null, amount, pending, currency, null);
}
