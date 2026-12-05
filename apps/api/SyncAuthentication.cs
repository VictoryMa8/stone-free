using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace StoneFree;

internal sealed record PlaidVerificationKey(
    string Kid, string Alg, string Kty, string Use, string Crv, string X, string Y, long? ExpiredAt);

internal sealed record VerifiedWebhook(string ItemId, string Action, byte[] Fingerprint, DateTimeOffset ExpiresAt);

internal sealed class PlaidWebhookVerifier(IBankProvider provider, IMemoryCache cache)
{
    private static readonly JsonWebTokenHandler Tokens = new() { MaximumTokenSizeInBytes = 4096 };

    public async Task<bool> Verify(string jwt, byte[] body, CancellationToken cancellationToken)
    {
        if (!Tokens.CanReadToken(jwt))
            return false;

        try
        {
            var token = Tokens.ReadJsonWebToken(jwt);
            if (token.Alg != SecurityAlgorithms.EcdsaSha256 || token.Kid is not { Length: > 0 and <= 128 })
                return false;

            var cacheKey = (provider.Mode, token.Kid);
            var key = await cache.GetOrCreateAsync(cacheKey, async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
                return await provider.VerificationKey(token.Kid, cancellationToken);
            });
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (key is not { Alg: "ES256", Kty: "EC", Use: "sig", Crv: "P-256" } || key.Kid != token.Kid ||
                key.ExpiredAt <= now)
                return false;

            var validation = await Tokens.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                IssuerSigningKey = new JsonWebKey
                {
                    Kid = key.Kid, Alg = key.Alg, Kty = key.Kty, Use = key.Use, Crv = key.Crv, X = key.X, Y = key.Y
                },
                ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                ValidateIssuer = false,
                ValidateAudience = false,
                RequireExpirationTime = false,
                ValidateIssuerSigningKey = true,
                TryAllIssuerSigningKeys = false
            });
            if (!validation.IsValid || !token.TryGetPayloadValue<long>("iat", out var issuedAt) ||
                issuedAt < now - 300 || issuedAt > now + 30 ||
                !token.TryGetPayloadValue<string>("request_body_sha256", out var claimedHash) ||
                claimedHash is not { Length: 64 })
                return false;

            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(body), Convert.FromHexString(claimedHash));
        }
        catch (Exception error) when (error is ArgumentException or FormatException or SecurityTokenException ||
            error is BankProviderException { Code: "INVALID_FIELD" or "INVALID_WEBHOOK_VERIFICATION_KEY_ID" })
        {
            return false;
        }
    }

    public static VerifiedWebhook? ReadEvent(string jwt, byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        var itemId = Field(root, "item_id");
        if (itemId is not { Length: > 0 and <= 1000 })
            return null;

        var action = (Field(root, "webhook_type"), Field(root, "webhook_code")) switch
        {
            ("TRANSACTIONS", "SYNC_UPDATES_AVAILABLE") => "sync",
            ("ITEM", "ERROR") when root.TryGetProperty("error", out var error) &&
                Field(error, "error_code") == "ITEM_LOGIN_REQUIRED" => "reconnect",
            ("ITEM", "PENDING_DISCONNECT" or "PENDING_EXPIRATION") => "reconnect",
            ("ITEM", "LOGIN_REPAIRED") => "repaired",
            _ => null
        };
        if (action is null)
            return null;

        // Identify the signed delivery from its signing input. A later delivery can have
        // an identical body and still be a legitimate notification of another update.
        var signingInput = jwt[..jwt.LastIndexOf('.')];
        var issuedAt = Tokens.ReadJsonWebToken(jwt).IssuedAt;
        return new(itemId, action, SHA256.HashData(Encoding.ASCII.GetBytes(signingInput)),
            new DateTimeOffset(issuedAt).AddMinutes(6));
    }

    private static string? Field(JsonElement root, string name) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}

internal sealed class SchedulerAuthentication(IConfiguration configuration, GoogleSigningKeys keys)
{
    private static readonly JsonWebTokenHandler Tokens = new() { MaximumTokenSizeInBytes = 8192 };

    public async Task<bool> IsAuthorized(HttpRequest request)
    {
        if (configuration["Scheduler:Audience"] is not { Length: > 0 } audience ||
            configuration["Scheduler:ServiceAccount"] is not { Length: > 0 } account ||
            !account.EndsWith(".gserviceaccount.com", StringComparison.Ordinal) ||
            request.Headers.Authorization.Count != 1 ||
            request.Headers.Authorization.ToString() is not { Length: > 7 } authorization ||
            !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;

        var jwt = authorization[7..];
        if (!Tokens.CanReadToken(jwt))
            return false;

        try
        {
            var token = Tokens.ReadJsonWebToken(jwt);
            if (token.Alg != SecurityAlgorithms.RsaSha256 || string.IsNullOrEmpty(token.Kid))
                return false;

            var validation = await Tokens.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                IssuerSigningKeys = await keys.Get(request.HttpContext.RequestAborted),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
                AudienceValidator = (audiences, _, _) => audiences.SequenceEqual([audience], StringComparer.Ordinal),
                ValidateIssuerSigningKey = true,
                TryAllIssuerSigningKeys = false,
                ClockSkew = TimeSpan.FromSeconds(30)
            });
            return validation.IsValid && token.TryGetPayloadValue<string>("email", out var email) && email == account &&
                token.TryGetPayloadValue<bool>("email_verified", out var verified) && verified;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or SecurityTokenException)
        {
            return false;
        }
    }
}

internal sealed class GoogleSigningKeys(IHttpClientFactory clients, IMemoryCache cache)
{
    public async Task<IEnumerable<SecurityKey>> Get(CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync(nameof(GoogleSigningKeys), async entry =>
        {
            using var client = clients.CreateClient("google-oidc");
            using var response = await client.GetAsync("https://www.googleapis.com/oauth2/v3/certs", cancellationToken);
            response.EnsureSuccessStatusCode();
            var maxAge = response.Headers.CacheControl?.MaxAge ?? TimeSpan.FromMinutes(5);
            var remaining = maxAge - (response.Headers.Age ?? TimeSpan.Zero);
            entry.AbsoluteExpiration = DateTimeOffset.UtcNow.AddSeconds(Math.Clamp(remaining.TotalSeconds, 0, 3600));
            return new JsonWebKeySet(await response.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys();
        }))!;
}
