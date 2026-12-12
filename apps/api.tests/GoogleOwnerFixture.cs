using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;

internal sealed class GoogleOwnerFixture(PlaidFixture signing) : HttpMessageHandler
{
    internal const string ClientId = "fixture-owner-client.apps.googleusercontent.com";
    internal const string ClientSecret = "fixture-owner-client-secret";
    internal const string OwnerSubject = "fixture-google-owner";
    internal const string BrowserOrigin = "http://localhost:5173";
    internal const string Callback = "/api/sign-in/google/callback";
    private const string Authority = "https://accounts.google.com";
    private const string Authorization = Authority + "/o/oauth2/v2/auth";
    private const string Tokens = "https://oauth2.googleapis.com/token";
    private const string Keys = "https://www.googleapis.com/oauth2/v3/certs";
    private readonly HttpMessageInvoker _keys = new(signing.GoogleHandler());
    private string _challenge = "";
    private string _nonce = "";

    internal string Begin(Uri location)
    {
        var query = QueryHelpers.ParseQuery(location.Query);
        Check(location.GetLeftPart(UriPartial.Path) == Authorization &&
            query["client_id"] == ClientId && query["redirect_uri"] == BrowserOrigin + Callback &&
            query["response_type"] == "code" && (!query.TryGetValue("response_mode", out var mode) || mode == "query") &&
            query["scope"] == "openid" && query["code_challenge_method"] == "S256", "Google authorization request");
        _challenge = query["code_challenge"].ToString();
        _nonce = query["nonce"].ToString();
        var state = query["state"].ToString();
        Check(_challenge.Length > 0 && _nonce.Length > 0 && state.Length > 0, "PKCE, nonce, and state are present");
        return state;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        switch (request.RequestUri?.AbsoluteUri)
        {
            case Authority + "/.well-known/openid-configuration":
                return Reply(new
                {
                    issuer = Authority, authorization_endpoint = Authorization, token_endpoint = Tokens, jwks_uri = Keys,
                    response_types_supported = new[] { "code" }, id_token_signing_alg_values_supported = new[] { "RS256" }
                });
            case Keys:
                return await _keys.SendAsync(request, cancellationToken);
            case Tokens:
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                var digest = SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()));
                Check(form["client_id"] == ClientId && form["client_secret"] == ClientSecret &&
                    form["redirect_uri"] == BrowserOrigin + Callback && form["grant_type"] == "authorization_code" &&
                    Base64UrlEncoder.Encode(digest) == _challenge, "server token exchange and PKCE verifier");
                var code = form["code"].ToString();
                var token = signing.GoogleToken(code == "wrong-audience" ? "another-client" : ClientId,
                    "fixture-owner@example.invalid", subject: code == "wrong-account" ? "another-subject" : OwnerSubject,
                    nonce: code == "wrong-nonce" ? "another-nonce" : _nonce, forged: code == "forged");
                return Reply(new { access_token = "unused-fixture-token", token_type = "Bearer", id_token = token });
            default:
                throw new InvalidOperationException("Unexpected OpenID Connect backchannel request.");
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _keys.Dispose();
        base.Dispose(disposing);
    }

    private static HttpResponseMessage Reply(object body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException("Google fixture failed: " + description);
    }
}
