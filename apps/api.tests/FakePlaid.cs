using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using StoneFree.Plaid;

namespace StoneFree.Tests;

/// <summary>A scripted Plaid (and Google certs) server. Each bank is keyed by the public token Link would return.</summary>
internal sealed class FakePlaid : HttpMessageHandler
{
    private const string WebhookKeyId = "fake-webhook-key";
    private const string GoogleKeyId = "fake-google-key";
    private readonly ECDsa _webhookKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly RSA _googleKey = RSA.Create(2048);
    private int _items;

    public ConcurrentDictionary<string, FakeBank> Banks { get; } = new();
    public ConcurrentQueue<string> Calls { get; } = new();

    public FakeBank AddBank(string publicToken, string institutionId, string institutionName)
    {
        var bank = new FakeBank(institutionId, institutionName);
        Banks[publicToken] = bank;
        return bank;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri!.Host == "www.googleapis.com")
        {
            var rsa = _googleKey.ExportParameters(false);
            return Reply(new
            {
                keys = new[]
                {
                    new { kty = "RSA", kid = GoogleKeyId, alg = "RS256", use = "sig",
                        n = Base64UrlEncoder.Encode(rsa.Modulus), e = Base64UrlEncoder.Encode(rsa.Exponent) },
                },
            });
        }

        var path = request.RequestUri.AbsolutePath.TrimStart('/');
        Calls.Enqueue(path);
        using var document = await request.Content!.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        var body = document!.RootElement;
        FakeBank Bank() => Banks.Values.Single(bank => bank.AccessToken == body.GetProperty("access_token").GetString());
        // Items left in the shared database by other tests are unknown to this fake.
        if (body.TryGetProperty("access_token", out var accessToken) &&
            Banks.Values.All(bank => bank.AccessToken != accessToken.GetString()))
            return Error("ITEM_NOT_FOUND");

        switch (path)
        {
            case "link/token/create":
                return Reply(new { link_token = "link-sandbox-fake" });
            case "item/public_token/exchange":
                var bank = Banks[body.GetProperty("public_token").GetString()!];
                var number = Interlocked.Increment(ref _items);
                bank.ItemId = $"item-{number}-{Guid.NewGuid():N}";
                bank.AccessToken = $"access-sandbox-{number}-{Guid.NewGuid():N}";
                return Reply(new { item_id = bank.ItemId, access_token = bank.AccessToken });
            case "item/get":
                return Reply(new { item = new { item_id = Bank().ItemId, institution_id = Bank().InstitutionId } });
            case "institutions/get_by_id":
                var id = body.GetProperty("institution_id").GetString();
                return Reply(new { institution = new { name = Banks.Values.First(b => b.InstitutionId == id).InstitutionName } });
            case "item/remove":
                Bank().Removed = true;
                return Reply(new { request_id = "fake" });
            case "item/webhook/update":
                return Reply(new { item = new { } });
            case "webhook_verification_key/get":
                var point = _webhookKey.ExportParameters(false).Q;
                return Reply(new
                {
                    key = new VerificationKey(WebhookKeyId, "ES256", "EC", "sig", "P-256",
                        Base64UrlEncoder.Encode(point.X), Base64UrlEncoder.Encode(point.Y), null),
                });
            case "transactions/sync":
                var target = Bank();
                var cursor = body.TryGetProperty("cursor", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()! : "";
                target.Cursors.Enqueue(cursor);
                if (target.BeforeSync is { } wait)
                    await wait(cursor);
                if (target.ErrorCode is { } code)
                    return Error(code);
                if (!target.Pages.TryGetValue(cursor, out var page))
                    return Error("INVALID_CURSOR");
                return page() is { } result ? Reply(result) : Error("TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION");
            default:
                throw new InvalidOperationException($"Unexpected Plaid request {path}");
        }
    }

    public string SignWebhook(string body, int ageSeconds = 0, bool forged = false)
    {
        var key = forged ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : _webhookKey;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            IssuedAt = DateTime.UtcNow.AddSeconds(-ageSeconds),
            Claims = new Dictionary<string, object>
            {
                ["request_body_sha256"] = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body))),
            },
            SigningCredentials = new SigningCredentials(new ECDsaSecurityKey(key) { KeyId = WebhookKeyId },
                SecurityAlgorithms.EcdsaSha256),
        });
    }

    public string SignGoogle(string audience, string email) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = "https://accounts.google.com",
        Audience = audience,
        Expires = DateTime.UtcNow.AddMinutes(5),
        Claims = new Dictionary<string, object> { ["email"] = email, ["email_verified"] = true },
        SigningCredentials = new SigningCredentials(GoogleSigningKey(), SecurityAlgorithms.RsaSha256),
    });

    private RsaSecurityKey GoogleSigningKey() => new(_googleKey) { KeyId = GoogleKeyId };

    private static HttpResponseMessage Reply(object value) => new(HttpStatusCode.OK)
    {
        Content = JsonContent.Create(value, options: PlaidClient.Json),
    };

    private static HttpResponseMessage Error(string code) => new(HttpStatusCode.BadRequest)
    {
        Content = JsonContent.Create(new { error_type = code.StartsWith("ITEM") ? "ITEM_ERROR" : "TRANSACTIONS_ERROR", error_code = code },
            options: PlaidClient.Json),
    };

    public static object Account(string id, string name, decimal current, string type = "depository",
        string subtype = "checking") => new
    {
        account_id = id, name, official_name = (string?)null, mask = id[^4..].PadLeft(4, '0'), type, subtype,
        balances = new { current, available = current, limit = (decimal?)null, iso_currency_code = "USD" },
    };

    public static object Transaction(string id, string account, string date, decimal amount, string name,
        string? detailed = null, bool pending = false, string? pendingId = null, string currency = "USD") => new
    {
        transaction_id = id, account_id = account, date, authorized_date = (string?)null, name,
        merchant_name = (string?)null, amount, pending, iso_currency_code = currency, pending_transaction_id = pendingId,
        personal_finance_category = detailed is null ? null : new { primary = Primary(detailed), detailed },
    };

    /// <summary>Plaid's detailed category starts with its primary category.</summary>
    private static string Primary(string detailed) => new[]
    {
        "FOOD_AND_DRINK", "GENERAL_MERCHANDISE", "LOAN_PAYMENTS", "TRANSFER_IN", "TRANSFER_OUT", "INCOME", "ENTERTAINMENT",
    }.First(detailed.StartsWith);
}

internal sealed class FakeBank(string institutionId, string institutionName)
{
    public string InstitutionId { get; } = institutionId;
    public string InstitutionName { get; } = institutionName;
    public string ItemId { get; set; } = "";
    public string AccessToken { get; set; } = "";
    public bool Removed { get; set; }
    public string? ErrorCode { get; set; }
    public object[] Accounts { get; set; } = [];
    public Func<string, Task>? BeforeSync { get; set; }
    public ConcurrentQueue<string> Cursors { get; } = new();

    /// <summary>Page builders by request cursor ("" for the first sync). Returning null signals a pagination mutation.</summary>
    public Dictionary<string, Func<object?>> Pages { get; } = new();

    public void Page(string cursor, string next, object[]? added = null, object[]? modified = null, string[]? removed = null,
        bool hasMore = false, string status = "HISTORICAL_UPDATE_COMPLETE") =>
        Pages[cursor] = () => SyncPage(next, added, modified, removed, hasMore, status);

    public object SyncPage(string next, object[]? added = null, object[]? modified = null, string[]? removed = null,
        bool hasMore = false, string status = "HISTORICAL_UPDATE_COMPLETE") => new
    {
        added = added ?? [], modified = modified ?? [],
        removed = (removed ?? []).Select(id => new { transaction_id = id }).ToArray(),
        accounts = Accounts, next_cursor = next, has_more = hasMore, transactions_update_status = status,
    };
}
