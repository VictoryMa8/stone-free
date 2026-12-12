using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using StoneFree;

[assembly: WebApplicationFactoryContentRoot("StoneFree.Api", "../../../../api", "StoneFree.Api.csproj", "0")]

internal static class SyncAcceptance
{
    private const string Password = "disposable-sync-acceptance-passphrase";
    private const string Audience = "https://stone-free.example/api/sync/reconcile";
    private const string ServiceAccount = "stone-free-scheduler@fixture.iam.gserviceaccount.com";
    private const string Webhook = "/api/webhooks/plaid";
    private static readonly TimeSpan TestDeadline = TimeSpan.FromSeconds(10);

    public static async Task Main()
    {
        var runtime = Environment.GetEnvironmentVariable("ConnectionStrings__SyncTest")
            ?? throw new InvalidOperationException("Set ConnectionStrings__SyncTest to a fresh disposable database.");
        Environment.SetEnvironmentVariable("ConnectionStrings__StoneFree", runtime);
        Environment.SetEnvironmentVariable("Owner__Password", Password);
        Environment.SetEnvironmentVariable("Bank__TokenKey", Convert.ToBase64String(new byte[32]));
        Environment.SetEnvironmentVariable("Bank__Mode", "synthetic");
        Environment.SetEnvironmentVariable("Logging__LogLevel__Default", "Warning");
        Environment.SetEnvironmentVariable("LocalPort", "5080");
        Environment.SetEnvironmentVariable("Server__DevelopmentOrigin", GoogleOwnerFixture.BrowserOrigin);
        Environment.SetEnvironmentVariable("GoogleSignIn__ClientId", GoogleOwnerFixture.ClientId);
        Environment.SetEnvironmentVariable("GoogleSignIn__ClientSecret", GoogleOwnerFixture.ClientSecret);
        Environment.SetEnvironmentVariable("GoogleSignIn__OwnerSubject", GoogleOwnerFixture.OwnerSubject);
        Environment.SetEnvironmentVariable("Sync__RunWorker", "false");
        Environment.SetEnvironmentVariable("Scheduler__Audience", Audience);
        Environment.SetEnvironmentVariable("Scheduler__ServiceAccount", ServiceAccount);
        Environment.SetEnvironmentVariable("Plaid__WebhookUrl", "https://stone-free.example" + Webhook);
        Environment.SetEnvironmentVariable("WebDist", Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
            "../../../../web/dist")));

        var admin = Environment.GetEnvironmentVariable("ConnectionStrings__SyncTestAdmin") ?? runtime;
        await using var db = new NpgsqlConnection(admin);
        await db.OpenAsync();
        Check(await Scalar<long>(db, "select count(*) from stone_free.connections") == 0, "fresh sync database");

        using var plaid = new PlaidFixture();
        using var googleOwner = new GoogleOwnerFixture(plaid);
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IBankProvider>();
                services.AddSingleton<IBankProvider>(sp => new PlaidSandbox(new HttpClient(plaid, disposeHandler: false)
                    { BaseAddress = new Uri("https://sandbox.plaid.com") }, sp.GetRequiredService<IConfiguration>()));
                services.AddHttpClient("google-oidc").ConfigurePrimaryHttpMessageHandler(plaid.GoogleHandler);
                services.Configure<OpenIdConnectOptions>(OwnerAuthentication.GoogleScheme, options =>
                    options.BackchannelHttpHandler = googleOwner);
            }));
        using var browser = factory.CreateClient(new() { BaseAddress = new Uri("http://127.0.0.1:5080") });
        await Expect(await Owner(browser, "/api/sign-in", new { password = Password }), HttpStatusCode.NoContent);
        var initial = await Json(await Owner(browser, "/api/bank/link"), HttpStatusCode.OK);
        await Expect(await Owner(browser, "/api/bank/exchange", new
        {
            publicToken = "public-sandbox-fixture", attempt = initial.GetProperty("attempt").GetString()
        }), HttpStatusCode.NoContent);
        Check(await State(browser) == "queued" && plaid.Cursors.IsEmpty, "initial Link durably queues work");
        var connection = await Scalar<Guid>(db, "select id from stone_free.connections");

        await Expect(await Reconcile(browser, null), HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience + "/", ServiceAccount)), HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience, "wrong@fixture.iam.gserviceaccount.com")),
            HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience, ServiceAccount, verified: false)),
            HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience, ServiceAccount, issuer: "https://other.example")),
            HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience, ServiceAccount, expired: true)),
            HttpStatusCode.Unauthorized);
        await Expect(await Reconcile(browser, plaid.GoogleToken(Audience, ServiceAccount, forged: true)),
            HttpStatusCode.Unauthorized);
        Check(plaid.Cursors.IsEmpty, "unauthorized Scheduler calls leave work untouched");

        var google = plaid.GoogleToken(Audience, ServiceAccount);
        plaid.FailInitialPage = true;
        await Run(browser, google);
        Check(await Cursor(db) == "" && await CountRows(db) == 0, "mid-pagination failure rolls back");
        Check(await State(browser) == "retrying" &&
            await Scalar<bool>(db, "select available_at > now() from stone_free.sync_jobs"), "retry is backed off");
        await Run(browser, google);
        Check(plaid.Cursors.ToArray().SequenceEqual(["", "initial-next"]), "backoff prevents an immediate retry");
        await Due(db);
        await Run(browser, google);
        Check(plaid.Cursors.ToArray().SequenceEqual(["", "initial-next", "", "initial-next"]),
            "retry restarts at the original committed cursor");
        Check(await Cursor(db) == "initial" && await CountRows(db) == 3, "initial transactions and cursor committed");
        Check(await Scalar<string>(db, "select webhook_url from stone_free.connections") ==
            "https://stone-free.example" + Webhook, "webhooks registered on the Item");

        await Expect(await Owner(browser, "/api/ledger/annotations", new { id = "market", categoryId = "groceries", reviewed = true }),
            HttpStatusCode.NoContent);
        // Seed the existing pending annotation to exercise carryover in the posted-only ledger.
        await Execute(db, """
            insert into stone_free.transaction_annotations
            select workspace_id, connection_id, provider_id, 'dining', true
            from stone_free.posted_transactions where provider_id = 'pending'
            """);
        const string update = """
            {
              "webhook_type": "TRANSACTIONS",
              "webhook_code": "SYNC_UPDATES_AVAILABLE",
              "item_id": "fixture-item"
            }
            """;
        var signed = plaid.WebhookToken(update);
        await Expect(await WebhookRequest(browser, update + "\n", signed), HttpStatusCode.Unauthorized);
        await Expect(await WebhookRequest(browser, update, plaid.WebhookToken(update, forged: true)), HttpStatusCode.Unauthorized);
        await Expect(await WebhookRequest(browser, update, plaid.WebhookToken(update, ageSeconds: 301)), HttpStatusCode.Unauthorized);
        await Expect(await WebhookRequest(browser, update, plaid.WebhookToken(update, ageSeconds: -60)), HttpStatusCode.Unauthorized);
        var unknown = update.Replace("fixture-item", "unknown-item", StringComparison.Ordinal);
        await Expect(await WebhookRequest(browser, unknown, plaid.WebhookToken(unknown)), HttpStatusCode.NoContent);
        Check(await Scalar<long>(db, "select count(*) from stone_free.webhook_receipts") == 0,
            "invalid and unknown Item webhooks never enqueue");

        var triggers = await Task.WhenAll(WebhookRequest(browser, update, signed), WebhookRequest(browser, update, signed),
            Owner(browser, "/api/bank/import"));
        await Expect(triggers[0], HttpStatusCode.NoContent);
        await Expect(triggers[1], HttpStatusCode.NoContent);
        await Expect(triggers[2], HttpStatusCode.Accepted);
        Check(await Scalar<long>(db, "select count(*) from stone_free.webhook_receipts") == 1 &&
            await Remaining(db) == 1, "simultaneous manual and duplicate webhooks coalesce durably");

        plaid.PauseSettlement = true;
        plaid.MutateSettlementPage = true;
        var active = Run(browser, google);
        await plaid.SettlementStarted.Task.WaitAsync(TestDeadline);
        try
        {
            Check(await State(browser) == "syncing", "claim visible during provider call");
            await Due(db);
            Check((await Run(browser, google)).GetProperty("processed").GetInt32() == 0,
                "parallel Scheduler request cannot reclaim an expired lease while the transaction still holds the lock");
            await Expect(await WebhookRequest(browser, update, signed), HttpStatusCode.NoContent);
            Check(await Remaining(db) == 1, "duplicate delivery during processing schedules no follow-up");
            await Expect(await Owner(browser, "/api/bank/import").WaitAsync(TestDeadline), HttpStatusCode.Accepted);
            var later = update.Replace("\n", "\r\n", StringComparison.Ordinal);
            await Expect(await WebhookRequest(browser, later, plaid.WebhookToken(later)).WaitAsync(TestDeadline),
                HttpStatusCode.NoContent);
        }
        finally
        {
            plaid.ReleaseSettlement.TrySetResult();
        }

        await active;
        Check(await Cursor(db) == "settled" && await State(browser) == "queued" && await Remaining(db) > 0,
            "triggers during a run leave durable follow-up work");
        Check(plaid.Cursors.ToArray().TakeLast(4).SequenceEqual(["initial", "settlement-next", "initial", "settlement-next"]),
            "mutation restarts the whole batch at the original cursor");
        await VerifyLedger(browser, 4825);

        await Execute(db, """
            create function stone_free.fail_sync_commit() returns trigger language plpgsql as $$
            begin
                if old.completed <> new.completed then
                    raise exception 'synthetic commit failure';
                end if;
                return null;
            end $$;
            create constraint trigger fail_sync_commit after update on stone_free.sync_jobs
                deferrable initially deferred for each row execute function stone_free.fail_sync_commit();
            """);
        await Run(browser, google);
        Check(await State(browser) == "retrying" && await Cursor(db) == "settled", "commit failure retains cursor and queued work");
        await VerifyLedger(browser, 4825);
        await Execute(db, "drop trigger fail_sync_commit on stone_free.sync_jobs; drop function stone_free.fail_sync_commit();");
        await Due(db);
        await Run(browser, google);
        Check(plaid.Cursors.ToArray().TakeLast(2).SequenceEqual(["settled", "settled"]), "failed commit retries from committed cursor");
        Check(await Cursor(db) == "updated" && await Remaining(db) == 0, "follow-up clears after successful retry");
        await VerifyLedger(browser, 5125);

        // Simulate the committed queue claim left behind by a terminated API instance.
        await Expect(await Owner(browser, "/api/bank/import"), HttpStatusCode.Accepted);
        await Execute(db, "update stone_free.sync_jobs set claim_id = gen_random_uuid(), available_at = now() - interval '1 second'");
        await Run(browser, google);
        Check(await Cursor(db) == "updated" && await Remaining(db) == 0, "expired claim is recovered");
        await VerifyLedger(browser, 5125);

        const string loginRequired = """
            {"webhook_type":"ITEM","webhook_code":"ERROR","item_id":"fixture-item","error":{"error_code":"ITEM_LOGIN_REQUIRED"}}
            """;
        plaid.LoginRequired = true;
        await Expect(await WebhookRequest(browser, loginRequired, plaid.WebhookToken(loginRequired)), HttpStatusCode.NoContent);
        Check(await State(browser) == "reconnect" && (await Run(browser, google)).GetProperty("processed").GetInt32() == 0,
            "authorization webhook pauses sync and surfaces reconnect");
        var reconnect = await Json(await Owner(browser, "/api/bank/reconnect"), HttpStatusCode.OK);
        Check(plaid.UpdateLinkUsed, "Link update mode uses the existing token and omits products");
        var completion = new { attempt = reconnect.GetProperty("attempt").GetString() };
        await Expect(await Owner(browser, "/api/bank/reconnect/complete", completion), HttpStatusCode.Conflict);
        plaid.LoginRequired = false;
        plaid.NewChanges = true;
        await Expect(await Owner(browser, "/api/bank/reconnect/complete", completion), HttpStatusCode.Accepted);
        Check(await Cursor(db) == "updated" && await State(browser) == "queued", "reconnect preserves the cursor before processing");
        Check(await Scalar<Guid>(db, "select id from stone_free.connections") == connection && plaid.Exchanges == 1,
            "reconnect keeps the original connection and access token");
        await Run(browser, google);
        Check(plaid.Cursors.Last() == "updated" && await Cursor(db) == "reconnected", "reconnect resumes from the committed cursor");
        await VerifyLedger(browser, 5125);
        Check(await CountRows(db) == 5, "provider repeats preserve distinct transaction identities");

        plaid.NewChanges = true;
        await Execute(db, "update stone_free.connections set synced_at = now() - interval '13 hours'");
        Check(await State(browser) == "stale", "aged last-success time surfaces stale status");
        var recovery = await Run(browser, google);
        Check(recovery.GetProperty("enqueued").GetInt32() == 1 && recovery.GetProperty("processed").GetInt32() == 1 &&
            await Cursor(db) == "recovered" && await State(browser) == "synced", "Scheduler recovers a missed webhook with no worker");
        await VerifyLedger(browser, 5125);

        // A missed Item error webhook is recovered from the provider response itself.
        plaid.LoginRequired = true;
        await Expect(await Owner(browser, "/api/bank/import"), HttpStatusCode.Accepted);
        await Run(browser, google);
        Check(await State(browser) == "reconnect" && await Cursor(db) == "recovered",
            "a provider login failure pauses retries and preserves the cursor");
        plaid.LoginRequired = false;
        const string loginRepaired = """
            {"webhook_type":"ITEM","webhook_code":"LOGIN_REPAIRED","item_id":"fixture-item"}
            """;
        await Expect(await WebhookRequest(browser, loginRepaired, plaid.WebhookToken(loginRepaired)), HttpStatusCode.NoContent);
        await Run(browser, google);
        Check(await State(browser) == "synced" && await Cursor(db) == "recovered",
            "a provider repair webhook resumes the same Item");
        await VerifyLedger(browser, 5125);

        await VerifyGoogleOwner(factory, googleOwner, browser);
        Console.WriteLine("Passed Google owner sign-in against signed OIDC fixtures and the existing PostgreSQL workspace.");
        Console.WriteLine("Passed sync acceptance against PostgreSQL: authentication, durable queue, concurrency, atomic pagination, edits, reconnect, and reconciliation.");
    }

    private static async Task VerifyGoogleOwner(WebApplicationFactory<Program> factory, GoogleOwnerFixture google, HttpClient passphraseBrowser)
    {
        using var browser = factory.CreateClient(new()
        {
            // Match the API's upstream Host and the browser's cookie origin as they appear behind Vite.
            BaseAddress = new Uri(GoogleOwnerFixture.BrowserOrigin), AllowAutoRedirect = false
        });
        await Expect(await browser.GetAsync("/api/sign-in/options"), HttpStatusCode.BadRequest);
        browser.DefaultRequestHeaders.Host = "127.0.0.1:5080";
        var options = await Json(await browser.GetAsync("/api/sign-in/options"), HttpStatusCode.OK);
        Check(options.GetProperty("googleSignInUrl").GetString() ==
            GoogleOwnerFixture.BrowserOrigin + "/api/sign-in/google", "Google sign-in uses the browser origin");
        await Expect(await browser.GetAsync("/api/ledger"), HttpStatusCode.Unauthorized);

        foreach (var code in new[] { "wrong-account", "wrong-audience", "wrong-nonce", "forged", "invalid-state", "owner" })
        {
            const string transactions = "/transactions?source=bookmark#main-content";
            var returnTo = code == "owner" ? transactions : "/ledger";
            using var challenge = await browser.GetAsync(QueryHelpers.AddQueryString("/api/sign-in/google", "returnTo", returnTo));
            Check(challenge.StatusCode == HttpStatusCode.Redirect, "Google challenge redirects");
            var state = google.Begin(challenge.Headers.Location!);
            var callback = QueryHelpers.AddQueryString(GoogleOwnerFixture.Callback, new Dictionary<string, string?>
            {
                ["code"] = code, ["state"] = code == "invalid-state" ? "invalid" : state
            });
            using var result = await browser.GetAsync(callback);
            var expectsOwner = code == "owner";
            Check(result.StatusCode == HttpStatusCode.Redirect && result.Headers.CacheControl?.NoStore == true,
                "Google callback redirects without caching");
            var destination = result.Headers.Location?.OriginalString;
            Check(expectsOwner ? destination == transactions :
                destination is "/settings?googleSignIn=failed" or "/ledger?googleSignIn=failed",
                $"Google callback destination for {code}");
            var hasOwnerCookie = result.Headers.TryGetValues("Set-Cookie", out var cookies) &&
                cookies.Any(cookie => cookie.StartsWith("stone-free-owner=", StringComparison.Ordinal));
            Check(hasOwnerCookie == expectsOwner, $"Google callback owner cookie for {code}");
            if (!expectsOwner)
                await Expect(await browser.GetAsync("/api/ledger"), HttpStatusCode.Unauthorized);
        }

        var googleBank = await Json(await browser.GetAsync("/api/bank"), HttpStatusCode.OK);
        var passphraseBank = await Json(await passphraseBrowser.GetAsync("/api/bank"), HttpStatusCode.OK);
        Check(JsonElement.DeepEquals(googleBank, passphraseBank), "Google sees the passphrase owner's existing connection");
        await VerifyLedger(browser, 5125);
        using var invalidSignOut = new HttpRequestMessage(HttpMethod.Post, "/api/sign-out");
        invalidSignOut.Headers.Add("X-Stone-Free", "1");
        invalidSignOut.Headers.Add("Origin", "https://untrusted.example");
        await Expect(await browser.SendAsync(invalidSignOut), HttpStatusCode.Forbidden);
        browser.DefaultRequestHeaders.Add("Origin", GoogleOwnerFixture.BrowserOrigin);
        await Expect(await Owner(browser, "/api/sign-out"), HttpStatusCode.NoContent);
        await Expect(await browser.GetAsync("/api/bank"), HttpStatusCode.Unauthorized);
        await VerifyLedger(passphraseBrowser, 5125);
    }

    private static async Task VerifyLedger(HttpClient browser, int amount)
    {
        var ledger = await Json(await browser.GetAsync("/api/ledger"), HttpStatusCode.OK);
        var rows = ledger.GetProperty("rows").EnumerateArray().ToDictionary(row => row.GetProperty("id").GetString()!);
        Check(rows.Keys.Order().SequenceEqual(["market", "posted", "unmatched"]), "posted ledger membership excludes removals and pending rows");
        Check(rows.Values.Sum(row => row.GetProperty("amountCents").GetInt32()) == amount + 1100, "removed row leaves posted spending");
        Check(rows["market"].GetProperty("categoryId").GetString() == "groceries" && rows["market"].GetProperty("reviewed").GetBoolean()
            && rows["market"].GetProperty("amountCents").GetInt32() == amount, "independent user edit survives");
        Check(rows["posted"].GetProperty("categoryId").GetString() == "dining" &&
            rows["posted"].GetProperty("reviewed").GetBoolean(), "matched replacement inherits pending edits across pages");
        Check(!rows["unmatched"].GetProperty("reviewed").GetBoolean() &&
            rows["unmatched"].GetProperty("categoryId").ValueKind == JsonValueKind.Null, "unmatched posted row remains reviewable");
    }

    private static async Task<HttpResponseMessage> Owner(HttpClient client, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body ?? new {}) };
        request.Headers.Add("X-Stone-Free", "1");
        return await Send(client, request);
    }

    private static async Task<HttpResponseMessage> WebhookRequest(HttpClient client, string body, string signed)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Webhook) { Content = new StringContent(body) };
        request.Headers.Add("Plaid-Verification", signed);
        return await Send(client, request);
    }

    private static async Task<HttpResponseMessage> Reconcile(HttpClient client, string? jwt)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/sync/reconcile");
        request.Headers.Add("X-CloudScheduler", "true");
        if (jwt is not null)
            request.Headers.Authorization = new("Bearer", jwt);
        return await Send(client, request);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpRequestMessage request) =>
        await client.SendAsync(request).WaitAsync(TestDeadline);

    private static async Task<JsonElement> Run(HttpClient client, string jwt) =>
        await Json(await Reconcile(client, jwt), HttpStatusCode.OK);

    private static async Task<JsonElement> Json(HttpResponseMessage response, HttpStatusCode status)
    {
        using (response)
        {
            Check(response.StatusCode == status, $"expected {status}, got {response.StatusCode} for {response.RequestMessage?.RequestUri}");
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
    }

    private static async Task Expect(HttpResponseMessage response, HttpStatusCode status)
    {
        using (response)
        {
            if (response.StatusCode != status)
                throw new InvalidOperationException($"Expected {status}, got {response.StatusCode} for {response.RequestMessage?.RequestUri}. {await response.Content.ReadAsStringAsync()}");
        }
    }

    private static async Task<string?> State(HttpClient client) =>
        (await Json(await client.GetAsync("/api/bank"), HttpStatusCode.OK)).GetProperty("connection").GetProperty("state").GetString();

    private static Task<string> Cursor(NpgsqlConnection db) => Scalar<string>(db, "select cursor from stone_free.connections");
    private static Task<long> CountRows(NpgsqlConnection db) => Scalar<long>(db, "select count(*) from stone_free.posted_transactions");
    private static Task<long> Remaining(NpgsqlConnection db) => Scalar<long>(db, "select requested - completed from stone_free.sync_jobs");
    private static Task Due(NpgsqlConnection db) => Execute(db, "update stone_free.sync_jobs set available_at = now()");

    private static async Task<T> Scalar<T>(NpgsqlConnection db, string sql)
    {
        await using var command = new NpgsqlCommand(sql, db);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    private static async Task Execute(NpgsqlConnection db, string sql)
    {
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }

    private static void Check(bool condition, string description)
    {
        if (!condition)
            throw new InvalidOperationException("Acceptance failed: " + description);
    }
}
