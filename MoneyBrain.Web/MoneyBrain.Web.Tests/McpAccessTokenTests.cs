using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MoneyBrain.Web.Application.Mcp;
using MoneyBrain.Web.Data;
using MoneyBrain.Web.Tests.Infrastructure;

namespace MoneyBrain.Web.Tests;

/// <summary>Personal access tokens: issuance and validation rules, and their use over the MCP endpoint.</summary>
[TestClass]
public sealed class McpAccessTokenTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 9, 0, 0, TimeSpan.Zero);

    [TestMethod]
    public async Task Issued_token_is_prefixed_and_only_its_hash_is_stored()
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));

        var issued = await service.IssueAsync(FinanceDatabase.Owner, "Codex", allowWrites: false, lifetimeDays: 30);

        Assert.IsTrue(Regex.IsMatch(issued.RawToken, "^mb_mcp_[0-9a-f]{64}$"), issued.RawToken);
        await using var context = database.CreateDbContext();
        var stored = await context.McpAccessTokens.SingleAsync();
        Assert.AreNotEqual(issued.RawToken, stored.TokenHash);
        Assert.AreEqual(64, stored.TokenHash.Length);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task Resolve_returns_owner_and_access_level(bool allowWrites)
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));
        var issued = await service.IssueAsync(FinanceDatabase.Owner, "Codex", allowWrites, lifetimeDays: null);

        var identity = await service.ResolveAsync(issued.RawToken);

        Assert.AreEqual(new McpTokenIdentity(FinanceDatabase.Owner, allowWrites), identity);
    }

    [TestMethod]
    public async Task Revoked_token_no_longer_resolves()
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));
        var issued = await service.IssueAsync(FinanceDatabase.Owner, "Codex", false, null);

        await service.RevokeAsync(FinanceDatabase.Owner, issued.Id);

        Assert.IsNull(await service.ResolveAsync(issued.RawToken));
    }

    [TestMethod]
    public async Task Another_user_cannot_revoke_a_token()
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));
        var issued = await service.IssueAsync(FinanceDatabase.Owner, "Codex", false, null);

        var revoked = await service.RevokeAsync(FinanceDatabase.Other, issued.Id);

        Assert.IsFalse(revoked);
        Assert.IsNotNull(await service.ResolveAsync(issued.RawToken));
    }

    [TestMethod]
    public async Task Expired_token_no_longer_resolves()
    {
        await using var database = await CreateDatabaseAsync();
        var time = new MutableTimeProvider(Start);
        var service = CreateService(database, time);
        var issued = await service.IssueAsync(FinanceDatabase.Owner, "Codex", false, lifetimeDays: 30);

        time.Now = Start.AddDays(30);

        Assert.IsNull(await service.ResolveAsync(issued.RawToken));
    }

    [TestMethod]
    public async Task Write_tokens_require_instance_writes()
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start), enableWrites: false);

        await Assert.ThrowsExactlyAsync<ArgumentException>(() =>
            service.IssueAsync(FinanceDatabase.Owner, "Codex", allowWrites: true, lifetimeDays: null));
    }

    [TestMethod]
    public async Task Active_token_limit_is_enforced()
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));
        for (var i = 0; i < McpAccessTokenService.MaxActiveTokensPerUser; i++)
            await service.IssueAsync(FinanceDatabase.Owner, $"Client {i}", false, null);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            service.IssueAsync(FinanceDatabase.Owner, "One too many", false, null));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("mb_mcp_")]
    [DataRow("mb_mcp_0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF")]
    [DataRow("other_0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef")]
    public async Task Malformed_tokens_do_not_resolve(string rawToken)
    {
        await using var database = await CreateDatabaseAsync();
        var service = CreateService(database, new MutableTimeProvider(Start));

        Assert.IsNull(await service.ResolveAsync(rawToken));
    }

    [TestMethod]
    public async Task Token_only_mode_serves_tools_with_a_personal_token()
    {
        await using var factory = new MoneyBrainFactory(oauth: false);
        using var client = await CreateClientWithTokenAsync(factory, allowWrites: false);

        using var response = await McpHttpTests.SendAsync(client, "tools/list");
        using var rpc = await McpHttpTests.ReadRpcAsync(response);

        Assert.IsTrue(rpc.RootElement.GetProperty("result").GetProperty("tools").GetArrayLength() > 0);
    }

    [TestMethod]
    [DataRow("/.well-known/oauth-protected-resource/mcp")]
    [DataRow("/.well-known/oauth-authorization-server")]
    [DataRow("/connect/authorize")]
    [DataRow("/Account/Manage/ConnectedClients")]
    public async Task Token_only_mode_hides_OAuth_routes(string path)
    {
        await using var factory = new MoneyBrainFactory(oauth: false);
        using var client = factory.CreateHttpsClient();

        using var response = await client.GetAsync(path);

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    [TestMethod]
    public async Task Token_only_mode_challenges_anonymous_requests_with_bearer()
    {
        await using var factory = new MoneyBrainFactory(oauth: false);
        using var client = factory.CreateHttpsClient();

        using var response = await McpHttpTests.SendAsync(client, "tools/list");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual("Bearer", string.Join(" ", response.Headers.WwwAuthenticate));
    }

    [TestMethod]
    public async Task Production_token_only_mode_starts_without_OAuth_certificates()
    {
        await using var factory = new MoneyBrainFactory(oauth: false, environment: "Production");
        using var client = await CreateClientWithTokenAsync(factory, allowWrites: false);

        using var response = await McpHttpTests.SendAsync(client, "tools/list");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task Personal_token_works_alongside_OAuth()
    {
        await using var factory = new MoneyBrainFactory();
        using var client = await CreateClientWithTokenAsync(factory, allowWrites: false);

        using var response = await McpHttpTests.SendAsync(client, "tools/list");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    [TestMethod]
    public async Task Revoked_token_is_rejected_by_the_endpoint()
    {
        await using var factory = new MoneyBrainFactory(oauth: false);
        using var client = await CreateClientWithTokenAsync(factory, allowWrites: false);
        using (var scope = factory.Services.CreateScope())
        {
            var tokens = scope.ServiceProvider.GetRequiredService<McpAccessTokenService>();
            var token = (await tokens.ListAsync(FinanceDatabase.Owner)).Single();
            await tokens.RevokeAsync(FinanceDatabase.Owner, token.Id);
        }

        using var response = await McpHttpTests.SendAsync(client, "tools/list");

        Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, false)]
    public async Task Only_write_tokens_can_change_data(bool allowWrites, bool expectedStillActive)
    {
        await using var factory = new MoneyBrainFactory(enableWrites: true, oauth: false);
        using var client = await CreateClientWithTokenAsync(factory, allowWrites);
        int accountId;
        using (var scope = factory.Services.CreateScope())
        {
            await using var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var account = new Domain.Entities.Account
            {
                UserId = FinanceDatabase.Owner, Name = "Checking", Type = Domain.Enums.AccountType.Asset,
                SubType = Domain.Enums.AccountSubType.Checking
            };
            db.Accounts.Add(account);
            await db.SaveChangesAsync();
            accountId = account.Id;
        }

        using var response = await McpHttpTests.SendAsync(client, "tools/call",
            new { name = "accounts_deactivate", arguments = new { accountId, confirmed = true } });
        using var rpc = await McpHttpTests.ReadRpcAsync(response);

        using var verify = factory.Services.CreateScope();
        await using var verifyDb = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.AreEqual(expectedStillActive, (await verifyDb.Accounts.SingleAsync(a => a.Id == accountId)).IsActive);
    }

    [TestMethod]
    public async Task Token_created_on_the_account_page_authenticates_the_endpoint()
    {
        await using var factory = new MoneyBrainFactory(oauth: false);
        await OAuthFlow.SeedUserAsync(factory);
        using var browser = factory.CreateHttpsClient();
        await OAuthFlow.LoginAsync(browser);
        using var page = await browser.GetAsync(McpTokensPath);
        Assert.AreEqual(HttpStatusCode.OK, page.StatusCode);
        var form = OAuthFlow.HiddenFields(await page.Content.ReadAsStringAsync());
        form["Input.Name"] = "Codex";
        form["Input.LifetimeDays"] = "90";

        using var created = await browser.PostAsync(McpTokensPath, new FormUrlEncodedContent(form));
        var html = await created.Content.ReadAsStringAsync();
        var rawToken = Regex.Match(html, "mb_mcp_[0-9a-f]{64}").Value;
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", rawToken);
        using var response = await McpHttpTests.SendAsync(client, "tools/list");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, html);
    }

    [TestMethod]
    public async Task Account_page_is_not_available_when_MCP_is_disabled()
    {
        await using var factory = new MoneyBrainFactory(enabled: false);
        await OAuthFlow.SeedUserAsync(factory);
        using var browser = factory.CreateHttpsClient();
        await OAuthFlow.LoginAsync(browser);

        using var page = await browser.GetAsync(McpTokensPath);

        Assert.AreEqual(HttpStatusCode.NotFound, page.StatusCode);
    }

    private const string McpTokensPath = "/Account/Manage/McpTokens";

    private static async Task<HttpClient> CreateClientWithTokenAsync(MoneyBrainFactory factory, bool allowWrites)
    {
        await OAuthFlow.SeedUserAsync(factory);
        using var scope = factory.Services.CreateScope();
        var tokens = scope.ServiceProvider.GetRequiredService<McpAccessTokenService>();
        var issued = await tokens.IssueAsync(FinanceDatabase.Owner, "Test client", allowWrites, lifetimeDays: null);
        var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", issued.RawToken);
        return client;
    }

    private static async Task<FinanceDatabase> CreateDatabaseAsync()
    {
        var database = new FinanceDatabase();
        await database.InitializeAsync();
        return database;
    }

    private static McpAccessTokenService CreateService(FinanceDatabase database, TimeProvider time, bool enableWrites = true) =>
        new(database, Options.Create(new McpSettings { Enabled = true, EnableWrites = enableWrites }), time);

    private sealed class MutableTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
