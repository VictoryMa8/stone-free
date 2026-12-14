using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StoneFree.Plaid;

/// <summary>The few Plaid endpoints Stone Free uses. Amounts follow Plaid: positive leaves the account.</summary>
internal sealed class PlaidClient(HttpClient http, Settings settings)
{
    public static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    public static void Configure(HttpClient http, Settings settings)
    {
        http.BaseAddress = new Uri($"https://{settings.PlaidEnvironment}.plaid.com/");
        http.DefaultRequestHeaders.Add("PLAID-CLIENT-ID", settings.PlaidClientId);
        http.DefaultRequestHeaders.Add("PLAID-SECRET", settings.PlaidSecret);
        http.DefaultRequestHeaders.Add("Plaid-Version", "2020-09-14");
        http.Timeout = TimeSpan.FromSeconds(30);
    }

    /// <summary>Creates a Link token for a new Item, or for update mode when an access token is given.</summary>
    public async Task<string> CreateLinkToken(Guid workspace, string? accessToken, CancellationToken cancellationToken)
    {
        var request = new Dictionary<string, object>
        {
            ["user"] = new { client_user_id = workspace.ToString() },
            ["client_name"] = "Stone Free",
            ["country_codes"] = new[] { "US" },
            ["language"] = "en",
        };
        if (accessToken is null)
        {
            request["products"] = new[] { "transactions" };
            request["transactions"] = new { days_requested = 730 };
        }
        else
        {
            request["access_token"] = accessToken;
        }
        if (settings.WebhookUrl is { } webhook)
            request["webhook"] = webhook;

        return (await Post<LinkTokenResponse>("link/token/create", request, cancellationToken)).LinkToken;
    }

    public Task<ExchangeResponse> Exchange(string publicToken, CancellationToken cancellationToken) =>
        Post<ExchangeResponse>("item/public_token/exchange", new { public_token = publicToken }, cancellationToken);

    public async Task<PlaidItem> GetItem(string accessToken, CancellationToken cancellationToken) =>
        (await Post<ItemResponse>("item/get", new { access_token = accessToken }, cancellationToken)).Item;

    public async Task<string?> InstitutionName(string institutionId, CancellationToken cancellationToken)
    {
        var response = await Post<InstitutionResponse>("institutions/get_by_id",
            new { institution_id = institutionId, country_codes = new[] { "US" } }, cancellationToken);
        return response.Institution.Name;
    }

    public Task RemoveItem(string accessToken, CancellationToken cancellationToken) =>
        Post<JsonElement>("item/remove", new { access_token = accessToken }, cancellationToken);

    public Task UpdateWebhook(string accessToken, string webhook, CancellationToken cancellationToken) =>
        Post<JsonElement>("item/webhook/update", new { access_token = accessToken, webhook }, cancellationToken);

    public Task<SyncPage> Sync(string accessToken, string? cursor, CancellationToken cancellationToken) =>
        Post<SyncPage>("transactions/sync", new { access_token = accessToken, cursor, count = 500 }, cancellationToken);

    public async Task<VerificationKey> GetVerificationKey(string keyId, CancellationToken cancellationToken) =>
        (await Post<VerificationKeyResponse>("webhook_verification_key/get", new { key_id = keyId }, cancellationToken)).Key;

    private async Task<T> Post<T>(string path, object payload, CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync(path, payload, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            PlaidError? error = null;
            try
            {
                error = await response.Content.ReadFromJsonAsync<PlaidError>(Json, cancellationToken);
            }
            catch (JsonException)
            {
            }
            throw new PlaidException(error?.ErrorType ?? "API_ERROR", error?.ErrorCode ?? "UNKNOWN");
        }

        return await response.Content.ReadFromJsonAsync<T>(Json, cancellationToken)
            ?? throw new PlaidException("API_ERROR", "EMPTY_RESPONSE");
    }

    private sealed record PlaidError(string? ErrorType, string? ErrorCode);
    private sealed record LinkTokenResponse(string LinkToken);
    private sealed record ItemResponse(PlaidItem Item);
    private sealed record InstitutionResponse(Institution Institution);
    private sealed record Institution(string? Name);
    private sealed record VerificationKeyResponse(VerificationKey Key);
}

/// <summary>Plaid's error code is safe to store and log. Messages are not kept because they can echo request data.</summary>
internal sealed class PlaidException(string type, string code) : Exception($"Plaid {type} {code}")
{
    public string Type { get; } = type;
    public string Code { get; } = code;

    /// <summary>The owner must complete Link update mode before this Item can sync again.</summary>
    public bool NeedsReconnect => Code is "ITEM_LOGIN_REQUIRED" or "INVALID_CREDENTIALS" or "INSUFFICIENT_CREDENTIALS"
        or "ITEM_LOCKED" or "USER_SETUP_REQUIRED" or "INVALID_MFA" or "PENDING_EXPIRATION";
}

internal sealed record ExchangeResponse(string ItemId, string AccessToken);
internal sealed record PlaidItem(string ItemId, string? InstitutionId);

internal sealed record PlaidBalances(decimal? Current, decimal? Available, decimal? Limit, string? IsoCurrencyCode);
internal sealed record PlaidAccount(
    string AccountId, string Name, string? OfficialName, string? Mask, string Type, string? Subtype, PlaidBalances Balances);

internal sealed record PersonalFinanceCategory(string Primary, string Detailed);
internal sealed record PlaidTransaction(
    string TransactionId, string AccountId, DateOnly Date, DateOnly? AuthorizedDate, string Name, string? MerchantName,
    decimal Amount, bool Pending, string? IsoCurrencyCode, string? PendingTransactionId,
    PersonalFinanceCategory? PersonalFinanceCategory);
internal sealed record RemovedTransaction(string TransactionId);

internal sealed record SyncPage(
    PlaidTransaction[] Added, PlaidTransaction[] Modified, RemovedTransaction[] Removed, PlaidAccount[] Accounts,
    string NextCursor, bool HasMore, string? TransactionsUpdateStatus);

internal sealed record VerificationKey(string Kid, string Alg, string Kty, string Use, string Crv, string X, string Y, long? ExpiredAt);

/// <summary>AES-256-GCM for Plaid access tokens. The key lives outside the database.</summary>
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
