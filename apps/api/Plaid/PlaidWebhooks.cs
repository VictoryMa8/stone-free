using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace StoneFree.Plaid;

internal enum WebhookAction { Sync, Reconnect, Repaired }

internal sealed record PlaidWebhook(string ItemId, WebhookAction Action, string? ErrorCode);

/// <summary>Verifies Plaid's signed webhook against the unmodified body. https://plaid.com/docs/api/webhooks/webhook-verification/</summary>
internal sealed class PlaidWebhookVerifier(PlaidClient plaid, IMemoryCache cache)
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

            var key = await cache.GetOrCreateAsync(("plaid-key", token.Kid), async entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(5);
                return await plaid.GetVerificationKey(token.Kid, cancellationToken);
            });
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (key is not { Alg: "ES256", Kty: "EC", Crv: "P-256" } || key.Kid != token.Kid ||
                (key.ExpiredAt is { } expired && expired <= now))
                return false;

            var validation = await Tokens.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                IssuerSigningKey = new JsonWebKey { Kid = key.Kid, Alg = key.Alg, Kty = key.Kty, Crv = key.Crv, X = key.X, Y = key.Y },
                ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                ValidateIssuer = false,
                ValidateAudience = false,
                ValidateLifetime = false,
                RequireExpirationTime = false,
            });
            if (!validation.IsValid || !token.TryGetPayloadValue<long>("iat", out var issuedAt) ||
                issuedAt < now - 300 || issuedAt > now + 30 ||
                !token.TryGetPayloadValue<string>("request_body_sha256", out var claimedHash) || claimedHash is not { Length: 64 })
                return false;

            return CryptographicOperations.FixedTimeEquals(SHA256.HashData(body), Convert.FromHexString(claimedHash));
        }
        catch (Exception error) when (error is ArgumentException or FormatException or SecurityTokenException ||
            error is PlaidException { Type: "INVALID_INPUT" or "INVALID_REQUEST" })
        {
            return false;
        }
    }

    /// <summary>Returns the event when Stone Free acts on it, or null to acknowledge and ignore it.</summary>
    public static PlaidWebhook? Read(byte[] body)
    {
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        if (Field(root, "item_id") is not { Length: > 0 and <= 200 } itemId)
            return null;

        var errorCode = root.TryGetProperty("error", out var error) ? Field(error, "error_code") : null;
        WebhookAction? action = (Field(root, "webhook_type"), Field(root, "webhook_code")) switch
        {
            ("TRANSACTIONS", "SYNC_UPDATES_AVAILABLE") => WebhookAction.Sync,
            ("ITEM", "ERROR") when errorCode is not null => WebhookAction.Reconnect,
            ("ITEM", "PENDING_EXPIRATION" or "PENDING_DISCONNECT") => WebhookAction.Reconnect,
            ("ITEM", "LOGIN_REPAIRED") => WebhookAction.Repaired,
            _ => null,
        };
        return action is null ? null : new(itemId, action.Value, errorCode ?? Field(root, "webhook_code"));
    }

    private static string? Field(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) &&
        field.ValueKind == JsonValueKind.String ? field.GetString() : null;
}
