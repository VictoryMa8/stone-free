using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace StoneFree;

internal static class OwnerAuthentication
{
    internal const string Owner = "local-owner";
    internal const string GoogleScheme = "GoogleOwner";
    internal const string GoogleStartPath = "/api/sign-in/google";
    private const string GoogleCallbackPath = "/api/sign-in/google/callback";
    private const string GoogleAuthority = "https://accounts.google.com";

    internal static ClaimsPrincipal CreateSession() => new(new ClaimsIdentity(
        [new(ClaimTypes.NameIdentifier, Owner), new("session", Guid.NewGuid().ToString("N"))],
        CookieAuthenticationDefaults.AuthenticationScheme));

    internal static string? AddGoogle(AuthenticationBuilder authentication, IConfiguration config, string browserOrigin)
    {
        var clientId = config["GoogleSignIn:ClientId"];
        var clientSecret = config["GoogleSignIn:ClientSecret"];
        var ownerSubject = config["GoogleSignIn:OwnerSubject"];
        if (clientId is null && clientSecret is null && ownerSubject is null)
            return null;
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret) ||
            string.IsNullOrWhiteSpace(ownerSubject))
            throw new InvalidOperationException(
                "Configure GoogleSignIn__ClientId, GoogleSignIn__ClientSecret, and GoogleSignIn__OwnerSubject together.");

        authentication.AddOpenIdConnect(GoogleScheme, options =>
        {
            options.Authority = GoogleAuthority;
            options.ClientId = clientId;
            options.ClientSecret = clientSecret;
            options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.CallbackPath = GoogleCallbackPath;
            options.RemoteSignOutPath = PathString.Empty;
            options.SignedOutCallbackPath = PathString.Empty;
            options.ResponseType = OpenIdConnectResponseType.Code;
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.UsePkce = true;
            options.MapInboundClaims = false;
            options.Scope.Clear();
            options.Scope.Add("openid");
            options.TokenValidationParameters.ValidIssuers = [GoogleAuthority, "accounts.google.com"];

            // The callback is a top-level GET. Lax temporary cookies also work on the HTTP loopback origin.
            var secure = new Uri(browserOrigin).Scheme == Uri.UriSchemeHttps
                ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
            options.CorrelationCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = secure;
            options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.NonceCookie.SecurePolicy = secure;
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                // Vite rewrites Host for the API's host check. Build the public callback from server configuration.
                context.ProtocolMessage.RedirectUri = browserOrigin + GoogleCallbackPath;
                return Task.CompletedTask;
            };
            options.Events.OnTokenValidated = context =>
            {
                if (!string.Equals(context.Principal?.FindFirstValue("sub"), ownerSubject, StringComparison.Ordinal))
                    context.Fail("Google account is not authorized for the owner workspace.");
                return Task.CompletedTask;
            };
            options.Events.OnTicketReceived = context =>
            {
                context.Principal = CreateSession();
                return Task.CompletedTask;
            };
            options.Events.OnRemoteFailure = context =>
            {
                context.HandleResponse();
                var destination = ReturnPath(context.Properties?.RedirectUri);
                context.Response.Redirect(QueryHelpers.AddQueryString(destination, "googleSignIn", "failed"));
                return Task.CompletedTask;
            };
        });
        return browserOrigin + GoogleStartPath;
    }

    internal static string ReturnPath(string? destination)
    {
        if (destination is null || destination.Any(char.IsControl))
            return "/settings";
        var path = destination.Split(['?', '#'], 2)[0];
        if (path == "/")
            return "/budget" + destination[1..];
        return path is "/budget" or "/transactions" or "/ledger" or "/settings" or "/bank"
            ? destination : "/settings";
    }
}
