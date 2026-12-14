using System.Net;
using System.Net.Http.Headers;
using System.Text;
using static StoneFree.Tests.FakePlaid;

namespace StoneFree.Tests;

public sealed class WebhookTests(Postgres postgres)
{
    private const string Origin = "https://stone-free.test";

    [Fact]
    public async Task Verified_sync_webhook_imports_new_transactions()
    {
        await using var app = new TestApp(postgres, Origin);
        var (bank, owner) = await Connected(app);
        bank.Page("c1", "c2", added: [Transaction("late", "acct", "2026-12-02", 7m, "Late arrival")]);
        var body = Event("TRANSACTIONS", "SYNC_UPDATES_AVAILABLE", bank.ItemId);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(app, body, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(app, body, app.Plaid.SignWebhook(body, forged: true))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(app, body, app.Plaid.SignWebhook(body, ageSeconds: 301))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Send(app, body + " ", app.Plaid.SignWebhook(body))).StatusCode);
        Assert.Single(await owner.Rows());

        Assert.Equal(HttpStatusCode.NoContent, (await Send(app, body, app.Plaid.SignWebhook(body))).StatusCode);
        Assert.Equal(2, (await owner.Rows()).Count);
    }

    [Fact]
    public async Task Item_error_webhook_asks_for_reconnect()
    {
        await using var app = new TestApp(postgres, Origin);
        var (bank, owner) = await Connected(app);
        var body = $$$"""
            {"webhook_type":"ITEM","webhook_code":"ERROR","item_id":"{{{bank.ItemId}}}","error":{"error_code":"ITEM_LOGIN_REQUIRED"}}
            """;

        Assert.Equal(HttpStatusCode.NoContent, (await Send(app, body, app.Plaid.SignWebhook(body))).StatusCode);

        var accounts = await (await owner.GetAsync("/api/accounts")).Json();
        Assert.Equal("login_required", accounts.GetProperty("items")[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Scheduled_sync_requires_the_Scheduler_service_account()
    {
        await using var app = new TestApp(postgres, Origin);
        var (bank, owner) = await Connected(app);
        await app.Service<Db>().Open().ExecuteAsync(
            "update stone_free.items set last_synced_at = now() - interval '13 hours' where plaid_item_id = @0", bank.ItemId);
        bank.Page("c1", "c2", added: [Transaction("scheduled", "acct", "2026-12-03", 2m, "Scheduled")]);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Schedule(app, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Schedule(app, app.Plaid.SignGoogle(TestApp.SchedulerAudience + "/other", TestApp.SchedulerAccount))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await Schedule(app, app.Plaid.SignGoogle(TestApp.SchedulerAudience, "someone@else.iam.gserviceaccount.com"))).StatusCode);
        Assert.Single(await owner.Rows());

        var result = await (await Schedule(app, app.Plaid.SignGoogle(TestApp.SchedulerAudience, TestApp.SchedulerAccount))).Json();
        Assert.True(result.GetProperty("synced").GetInt32() >= 1);
        Assert.Equal(2, (await owner.Rows()).Count);
    }

    private static async Task<(FakeBank, HttpClient)> Connected(TestApp app)
    {
        var token = "public-" + Guid.NewGuid();
        var bank = app.Plaid.AddBank(token, "ins_" + Guid.NewGuid(), "Altra");
        bank.Accounts = [Account("acct", "Checking", 1m)];
        bank.Page("", "c1", added: [Transaction("first", "acct", "2026-12-01", 3m, "First")]);
        var owner = await app.SignIn();
        await owner.Connect(token);
        return (bank, owner);
    }

    private static string Event(string type, string code, string item) =>
        $$"""{"webhook_type":"{{type}}","webhook_code":"{{code}}","item_id":"{{item}}"}""";

    private static Task<HttpResponseMessage> Send(TestApp app, string body, string? signature)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/webhooks/plaid")
            { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null)
            request.Headers.Add("Plaid-Verification", signature);
        return app.Anonymous(csrfHeader: false).SendAsync(request);
    }

    private static Task<HttpResponseMessage> Schedule(TestApp app, string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/sync/scheduled");
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return app.Anonymous(csrfHeader: false).SendAsync(request);
    }
}

internal static class LedgerRows
{
    public static async Task<List<System.Text.Json.JsonElement>> Rows(this HttpClient client) =>
        (await client.Transactions()).GetProperty("rows").EnumerateArray().ToList();
}
