using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace StoneFree;

/// <summary>
/// Accepts Cloud Scheduler's Google-signed OIDC token for the scheduled sync endpoint.
/// https://docs.cloud.google.com/scheduler/docs/http-target-auth
/// </summary>
internal sealed class SchedulerAuthentication(Settings settings, IHttpClientFactory clients, IMemoryCache cache)
{
    private static readonly JsonWebTokenHandler Tokens = new() { MaximumTokenSizeInBytes = 8192 };

    public async Task<bool> IsAuthorized(HttpRequest request)
    {
        if (settings.SchedulerAudience is not { } audience || settings.SchedulerServiceAccount is not { } account ||
            request.Headers.Authorization.ToString() is not { Length: > 7 } authorization ||
            !authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;

        var jwt = authorization[7..];
        if (!Tokens.CanReadToken(jwt))
            return false;

        try
        {
            var validation = await Tokens.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                IssuerSigningKeys = await GoogleKeys(request.HttpContext.RequestAborted),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                ValidIssuers = ["https://accounts.google.com", "accounts.google.com"],
                ValidAudience = audience,
                ClockSkew = TimeSpan.FromSeconds(30),
            });
            return validation is { IsValid: true, SecurityToken: JsonWebToken token } &&
                token.TryGetPayloadValue<string>("email", out var email) && email == account &&
                token.TryGetPayloadValue<bool>("email_verified", out var verified) && verified;
        }
        catch (Exception error) when (error is ArgumentException or FormatException or SecurityTokenException)
        {
            return false;
        }
    }

    private async Task<IEnumerable<SecurityKey>> GoogleKeys(CancellationToken cancellationToken) =>
        (await cache.GetOrCreateAsync("google-signing-keys", async entry =>
        {
            using var client = clients.CreateClient("google");
            using var response = await client.GetAsync("https://www.googleapis.com/oauth2/v3/certs", cancellationToken);
            response.EnsureSuccessStatusCode();
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromHours(1);
            return new JsonWebKeySet(await response.Content.ReadAsStringAsync(cancellationToken)).GetSigningKeys();
        }))!;
}
