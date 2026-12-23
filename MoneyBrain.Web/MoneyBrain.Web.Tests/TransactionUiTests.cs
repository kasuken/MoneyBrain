using System.Globalization;
using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MoneyBrain.Web.Application.Common.Helpers;
using MoneyBrain.Web.Application.Common.Interfaces;
using MoneyBrain.Web.Application.Reporting.Cashflow;
using MoneyBrain.Web.Components.Pages;
using MoneyBrain.Web.Data;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Domain.Enums;
using MoneyBrain.Web.Resources;
using MoneyBrain.Web.Tests.Infrastructure;
using MudBlazor;

namespace MoneyBrain.Web.Tests;

/// <summary>Renders the transaction UI with the application's services and a private SQLite ledger.</summary>
[TestClass]
public sealed class TransactionUiTests
{
    private readonly MoneyBrainFactory _factory = new(enabled: false);
    private readonly Account _bank = new()
    {
        UserId = FinanceDatabase.Owner, Name = "Checking", Type = AccountType.Asset, SubType = AccountSubType.Checking
    };
    private readonly Account _card = new()
    {
        UserId = FinanceDatabase.Owner, Name = "My card", Type = AccountType.Liability, SubType = AccountSubType.CreditCard
    };
    private readonly Category _expense = new()
    {
        UserId = FinanceDatabase.Owner, Name = "Groceries",
        CategoryGroup = new CategoryGroup { UserId = FinanceDatabase.Owner, Name = "Food", Type = CategoryType.Expense }
    };

    /// <summary>Sets up a choice of accounts and a category that normalizes amounts to expenses.</summary>
    [TestInitialize]
    public async Task Initialize()
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
        await _factory.InitializeAsync();
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Users.Add(new ApplicationUser { Id = FinanceDatabase.Owner, UserName = "owner@example.test" });
        db.AddRange(_bank, _card, _expense);
        await db.SaveChangesAsync();
    }

    /// <summary>Releases the test web host and its database.</summary>
    [TestCleanup]
    public async Task Cleanup() => await _factory.DisposeAsync();

    [TestMethod]
    [DataRow(null)]
    [DataRow(987654)]
    public async Task New_entry_requires_a_choice_without_a_valid_account_context(int? accountId)
    {
        var html = await Render<TransactionDialog>(new()
        {
            [nameof(TransactionDialog.UserId)] = FinanceDatabase.Owner,
            [nameof(TransactionDialog.PreselectedAccountId)] = accountId
        });

        var summary = Summary(html);
        StringAssert.Contains(summary, "Select Account");
        Assert.IsFalse(summary.Contains(_bank.Name));
        Assert.IsFalse(summary.Contains(_card.Name));
        StringAssert.Matches(html, new Regex("role=\"dialog\"[^>]*aria-labelledby=\"([^\"]+)\".*?id=\"\\1\"[^>]*>Add Transaction", RegexOptions.Singleline));
    }

    [TestMethod]
    public async Task Card_context_is_reflected_in_the_pending_entry_preview()
    {
        var html = await Render<TransactionDialog>(new()
        {
            [nameof(TransactionDialog.UserId)] = FinanceDatabase.Owner,
            [nameof(TransactionDialog.PreselectedAccountId)] = _card.Id
        });

        StringAssert.Contains(Summary(html), _card.Name);
        StringAssert.Contains(Summary(html), "Pending");
    }

    [TestMethod]
    public async Task Expense_preview_shows_the_signed_amount_that_will_be_saved()
    {
        var entry = Entry(42.50m);
        var html = await Render<TransactionDialog>(new()
        {
            [nameof(TransactionDialog.UserId)] = FinanceDatabase.Owner,
            [nameof(TransactionDialog.IsNew)] = false,
            [nameof(TransactionDialog.Transaction)] = entry
        });

        var summary = Summary(html);
        StringAssert.Contains(summary, "Outflow");
        StringAssert.Contains(summary, "-$42.50");
        StringAssert.Contains(summary, "Posted");
        StringAssert.Contains(summary, _bank.Name);
    }

    [TestMethod]
    public async Task Pending_deep_link_only_offers_to_post_matching_unlocked_entries()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Transactions.AddRange(Entry(-5m, TransactionStatus.Pending), Entry(-20m, TransactionStatus.Pending, true), Entry(-30m));
        await db.SaveChangesAsync();

        var html = await Render<Transactions>(new(), "?status=Pending&unreconciled=true");

        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<SharedResource>>();
        StringAssert.Contains(html, localizer["Trans_PostMatches", 1].Value);
        StringAssert.Contains(html, "-$5.00");
        Assert.IsFalse(html.Contains("-$20.00"));
        Assert.IsFalse(html.Contains("-$30.00"));
        StringAssert.Contains(html, "aria-pressed=\"true\"");
    }

    [TestMethod]
    public async Task Compact_row_shows_a_summary_and_reserves_the_memo_for_details()
    {
        var entry = Entry(-12.50m);
        entry.Payee = new Payee { UserId = FinanceDatabase.Owner, Name = "Market" };
        entry.Memo = "Private note";
        entry.Account = _bank;
        entry.Category = _expense;

        var html = await Render<TransactionLedger>(new()
        {
            [nameof(TransactionLedger.Items)] = new[] { entry },
            [nameof(TransactionLedger.CurrencyCode)] = "USD"
        });

        var row = Regex.Match(html, "<button[^>]*class=\"ledger-entry\".*?</button>", RegexOptions.Singleline).Value;
        StringAssert.Contains(row, "aria-haspopup=\"dialog\"");
        StringAssert.Contains(row, entry.Payee.Name);
        StringAssert.Contains(row, "-$12.50");
        StringAssert.Contains(row, "1/15/2026");
        StringAssert.Contains(row, _expense.Name);
        StringAssert.Contains(row, "Posted");
        Assert.IsFalse(row.Contains(entry.Memo));
    }

    [TestMethod]
    public async Task Unfiltered_ledger_shows_locked_rows_without_mutation_actions_or_bulk_posting()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Transactions.AddRange(Entry(-20m, TransactionStatus.Posted, true), Entry(-45m, TransactionStatus.Pending));
        await db.SaveChangesAsync();

        var html = await Render<Transactions>(new());

        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<SharedResource>>();
        Assert.IsFalse(html.Contains(localizer["Trans_PostMatches", 1].Value));
        StringAssert.Contains(html, "Reconciled");
        StringAssert.Contains(html, "aria-label=\"Edit transaction:");
        Assert.AreEqual(1, Regex.Matches(html, "aria-label=\"Edit transaction:").Count);
        StringAssert.Contains(html, "aria-haspopup=\"dialog\"");
        StringAssert.Contains(html, "aria-expanded=\"true\"");
    }

    [TestMethod]
    public async Task No_matches_keeps_filter_context_instead_of_offering_a_first_transaction()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Transactions.Add(Entry(-10m));
        await db.SaveChangesAsync();

        var html = await Render<Transactions>(new(), $"?accountId={_card.Id}&status=Pending");

        var localizer = scope.ServiceProvider.GetRequiredService<IStringLocalizer<SharedResource>>();
        StringAssert.Contains(html, localizer["Trans_NoMatches"].Value);
        StringAssert.Contains(html, localizer["Trans_ResetFilters"].Value);
        StringAssert.Contains(html, _card.Name);
        Assert.IsFalse(html.Contains("No transactions yet"));
    }

    [TestMethod]
    [DataRow(300, 120, "+$180.00")]
    [DataRow(120, 300, "-$180.00")]
    [DataRow(0, 300, "-$300.00")]
    public async Task Dashboard_compares_posted_amounts_on_one_scale_even_when_pending_is_larger(
        int income, int expenses, string net)
    {
        var summary = await RenderCashflowSummary(new()
        {
            TotalIncome = income, TotalExpenses = expenses, PendingExpenses = 950.50m
        });

        var bars = Regex.Matches(summary, """<[^>]*role="progressbar"[^>]*>""");
        Assert.AreEqual(2, bars.Count);
        StringAssert.Contains(bars[0].Value, $"aria-valuenow=\"{income}\"");
        StringAssert.Contains(bars[1].Value, $"aria-valuenow=\"{expenses}\"");
        foreach (Match bar in bars)
            StringAssert.Contains(bar.Value, "aria-valuemax=\"300\"");
        StringAssert.Contains(summary, net);
        StringAssert.Contains(summary, "$950.50");
    }

    [TestMethod]
    public async Task Empty_dashboard_offers_transaction_entry_without_opening_the_dialog()
    {
        var html = await Render<Dashboard>(new());

        var button = Regex.Match(html, """<button\b[^>]*aria-label="Add Transaction"[^>]*>""").Value;
        StringAssert.Contains(button, "aria-haspopup=\"dialog\"");
        Assert.IsFalse(button.Contains("disabled"));
        Assert.IsFalse(html.Contains("role=\"dialog\""));
    }

    [TestMethod]
    public async Task Dashboard_separates_the_currency_code_from_signed_net_worth()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.UserSettings.Add(new UserSettings { UserId = FinanceDatabase.Owner, CurrencyCode = "CHF", TimeZoneId = "UTC" });
        db.Accounts.Attach(_card);
        _card.OpeningBalance = -1234.50m;
        await db.SaveChangesAsync();

        var html = await Render<Dashboard>(new());
        var header = Regex.Match(html, "<header.*?</header>", RegexOptions.Singleline).Value;
        StringAssert.Contains(Regex.Replace(header, "<[^>]+>", ""), "CHF -1,234.50");
    }

    [TestMethod]
    public async Task Pending_only_month_shows_the_amount_without_a_posted_comparison_or_empty_message()
    {
        var summary = await RenderCashflowSummary(new() { PendingIncome = 45.25m });

        StringAssert.Contains(summary, "$45.25");
        StringAssert.Contains(summary, "$0.00");
        Assert.IsFalse(summary.Contains("role=\"progressbar\""));
        Assert.IsFalse(summary.Contains("No transactions this month"));
    }

    private async Task<string> RenderCashflowSummary(MonthlyCashflowDto cashflow)
    {
        var today = DateTime.Today;
        var cache = _factory.Services.GetRequiredService<ICacheService>();
        await cache.SetAsync(CacheKeyHelper.ForMonthCashflow(FinanceDatabase.Owner, today.Year, today.Month), cashflow);

        var html = await Render<Dashboard>(new());
        return Regex.Match(html, """<section[^>]*aria-labelledby="income-expenses".*?</section>""", RegexOptions.Singleline).Value;
    }

    private Transaction Entry(decimal amount, TransactionStatus status = TransactionStatus.Posted, bool locked = false) => new()
    {
        UserId = FinanceDatabase.Owner, AccountId = _bank.Id, CategoryId = _expense.Id,
        Date = new DateTime(2026, 1, 15), Amount = amount, Status = status, IsReconciled = locked
    };

    private static string Summary(string html) =>
        Regex.Match(html, "class=\"entry-summary\".*?</div>", RegexOptions.Singleline).Value;

    private async Task<string> Render<T>(Dictionary<string, object?> parameters, string query = "") where T : IComponent
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var navigation = (IHostEnvironmentNavigationManager)services.GetRequiredService<NavigationManager>();
        navigation.Initialize("https://localhost/", "https://localhost/transactions" + query);
        var auth = (IHostEnvironmentAuthenticationStateProvider)services.GetRequiredService<AuthenticationStateProvider>();
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, FinanceDatabase.Owner)], "test"));
        auth.SetAuthenticationState(Task.FromResult(new AuthenticationState(user)));
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        return await renderer.Dispatcher.InvokeAsync(async () =>
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en-US");
            await renderer.RenderComponentAsync<MudPopoverProvider>();
            var root = await renderer.RenderComponentAsync<T>(ParameterView.FromDictionary(parameters));
            return WebUtility.HtmlDecode(root.ToHtmlString());
        });
    }
}
