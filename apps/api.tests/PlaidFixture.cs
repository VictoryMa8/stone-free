using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using StoneFree;

internal sealed class PlaidFixture : HttpMessageHandler
{
    private const string KeyId = "fixture-signing-key";
    private static readonly JsonSerializerOptions SnakeCase = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly Account Checking = new("checking", "Fixture Checking", "1234", "depository", "checking");
    private readonly ECDsa _ec = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly RSA _rsa = RSA.Create(2048);
    private readonly RSA _wrongRsa = RSA.Create(2048);

    public ConcurrentQueue<string> Cursors { get; } = new();
    public TaskCompletionSource SettlementStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource ReleaseSettlement { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool PauseSettlement { get; set; }
    public bool FailInitialPage { get; set; }
    public bool MutateSettlementPage { get; set; }
    public bool LoginRequired { get; set; }
    public bool UpdateLinkUsed { get; private set; }
    public bool NewChanges { get; set; }
    public int Exchanges { get; private set; }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var document = await request.Content!.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        var body = document!.RootElement;
        switch (request.RequestUri?.AbsolutePath)
        {
            case "/link/token/create":
                if (body.TryGetProperty("access_token", out var token))
                {
                    UpdateLinkUsed = token.GetString() == "fixture-original-access-token" &&
                        !body.TryGetProperty("products", out _) && !body.TryGetProperty("transactions", out _);
                }
                return Reply(new { link_token = "fixture-link-token" });
            case "/item/public_token/exchange":
                Exchanges++;
                return Reply(new ExchangeResult("fixture-item", "fixture-original-access-token"));
            case "/item/webhook/update":
                return Reply(new { item_id = "fixture-item" });
            case "/webhook_verification_key/get":
                var point = _ec.ExportParameters(false).Q;
                var key = new PlaidVerificationKey(KeyId, "ES256", "EC", "sig", "P-256",
                    Base64UrlEncoder.Encode(point.X), Base64UrlEncoder.Encode(point.Y), null);
                return Reply(new { key });
            case "/accounts/get":
                return LoginRequired ? Failure("ITEM_LOGIN_REQUIRED") : Reply(new { accounts = new[] { Checking } });
            case "/item/get":
                return Reply(new { item = new { error = LoginRequired ? new { error_code = "ITEM_LOGIN_REQUIRED" } : null } });
            case "/transactions/sync":
                return await Sync(body.GetProperty("cursor").GetString()!, cancellationToken);
            default:
                throw new InvalidOperationException($"Unexpected Plaid fixture request {request.RequestUri}");
        }
    }

    private async Task<HttpResponseMessage> Sync(string cursor, CancellationToken cancellationToken)
    {
        Cursors.Enqueue(cursor);
        switch (cursor)
        {
            case "":
                return Page("initial-next", true, [Transaction("market", 48.25m), Transaction("removed", 17m)]);
            case "initial-next":
                if (FailInitialPage)
                {
                    FailInitialPage = false;
                    return Failure("INTERNAL_SERVER_ERROR");
                }
                return Page("initial", false, [Transaction("pending", 5m, pending: true)]);
            case "initial":
                if (PauseSettlement)
                {
                    PauseSettlement = false;
                    SettlementStarted.TrySetResult();
                    await ReleaseSettlement.Task.WaitAsync(cancellationToken);
                }
                return Page("settlement-next", true,
                    [Transaction("posted", 5m, pendingId: "pending"), Transaction("unmatched", 6m)]);
            case "settlement-next":
                if (MutateSettlementPage)
                {
                    MutateSettlementPage = false;
                    return Failure("TRANSACTIONS_SYNC_MUTATION_DURING_PAGINATION");
                }
                return Page("settled", false, [], removed: [new("pending"), new("removed")]);
            case "settled":
                return Page("updated", false, [Transaction("posted", 5m, pendingId: "pending")],
                    modified: [Transaction("market", 51.25m)]);
            case "updated" when NewChanges:
                NewChanges = false;
                return Page("reconnected", false, [Transaction("market", 51.25m)]);
            case "reconnected" when NewChanges:
                NewChanges = false;
                return Page("recovered", false, [Transaction("unmatched", 6m)]);
            default:
                return Page(cursor, false, []);
        }
    }

    public string WebhookToken(string body, int ageSeconds = 0, bool forged = false)
    {
        var input = SigningInput("ES256", new
        {
            iat = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - ageSeconds,
            request_body_sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)))
        });
        using var wrong = forged ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : null;
        var signature = (wrong ?? _ec).SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return input + "." + Base64UrlEncoder.Encode(signature);
    }

    public string GoogleToken(string audience, string account, bool verified = true, string issuer = "https://accounts.google.com",
        bool expired = false, bool forged = false, string subject = "1234567890", string? nonce = null)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var input = SigningInput("RS256", new
        {
            iss = issuer, aud = audience, sub = subject, email = account, email_verified = verified, nonce,
            iat = now - 300, exp = expired ? now - 120 : now + 300
        });
        var signature = (forged ? _wrongRsa : _rsa).SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return input + "." + Base64UrlEncoder.Encode(signature);
    }

    public HttpMessageHandler GoogleHandler()
    {
        var point = _rsa.ExportParameters(false);
        return new GoogleFixture(new
        {
            keys = new[]
            {
                new { kid = KeyId, alg = "RS256", kty = "RSA", use = "sig",
                    n = Base64UrlEncoder.Encode(point.Modulus), e = Base64UrlEncoder.Encode(point.Exponent) }
            }
        });
    }

    private static string SigningInput(string algorithm, object payload) =>
        Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(new { alg = algorithm, kid = KeyId })) + "." +
        Base64UrlEncoder.Encode(JsonSerializer.SerializeToUtf8Bytes(payload));

    private static HttpResponseMessage Page(string cursor, bool more, ProviderTransaction[] added,
        ProviderTransaction[]? modified = null, RemovedTransaction[]? removed = null) =>
        Reply(new SyncPage(added, modified ?? [], removed ?? [], [Checking], cursor, more,
            more ? "INITIAL_UPDATE_COMPLETE" : "HISTORICAL_UPDATE_COMPLETE"));

    private static ProviderTransaction Transaction(string id, decimal amount, bool pending = false, string? pendingId = null) =>
        new(id, Checking.AccountId, new DateOnly(2026, 12, 1), id, null, amount, pending, "USD", null, pendingId);

    private static HttpResponseMessage Reply(object body) =>
        new(HttpStatusCode.OK) { Content = JsonContent.Create(body, options: SnakeCase) };

    private static HttpResponseMessage Failure(string code) =>
        new(HttpStatusCode.BadRequest) { Content = JsonContent.Create(new { error_code = code }) };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _ec.Dispose();
            _rsa.Dispose();
            _wrongRsa.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class GoogleFixture(object jwks) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri?.AbsoluteUri != "https://www.googleapis.com/oauth2/v3/certs")
                throw new InvalidOperationException("Unexpected Google key source");
            var response = Reply(jwks);
            response.Headers.CacheControl = new() { MaxAge = TimeSpan.FromMinutes(5) };
            return Task.FromResult(response);
        }
    }
}
