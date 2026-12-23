using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MoneyBrain.Web.Application.Accounts;
using MoneyBrain.Web.Application.Reporting.NetWorth;
using MoneyBrain.Web.Application.Tips;
using MoneyBrain.Web.Application.Transactions.Ledger;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Domain.Enums;
using MoneyBrain.Web.Tests.Infrastructure;

namespace MoneyBrain.Web.Tests;

/// <summary>Protects account history through the public service rather than tool-only validation.</summary>
[TestClass]
public sealed class AccountServiceTests
{
    /// <summary>Account creation refreshes every cached snapshot for its owner, without evicting other users.</summary>
    [TestMethod]
    public async Task Creating_an_account_refreshes_only_its_owners_net_worth()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var netWorth = new NetWorthService(database, new LedgerService(database), database.Cache);
        var date = new DateTime(2026, 1, 31);
        var foreign = await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Other, date);
        Assert.AreEqual(2000m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);
        Assert.AreEqual(2000m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date.AddDays(1))).NetWorth);

        await Service(database).CreateAccountAsync(new Account
        {
            UserId = FinanceDatabase.Owner, Name = "New savings", Type = AccountType.Asset,
            SubType = AccountSubType.Checking, OpeningBalance = 123.45m
        });

        Assert.AreEqual(2123.45m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);
        Assert.AreEqual(2123.45m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date.AddDays(1))).NetWorth);
        Assert.AreSame(foreign, await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Other, date));
    }

    /// <summary>An audited opening balance change refreshes snapshots and derived insights immediately.</summary>
    [TestMethod]
    public async Task Adjusting_opening_balance_refreshes_net_worth_and_trend()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var netWorth = new NetWorthService(database, new LedgerService(database), database.Cache);
        var insights = new NetWorthInsightService(database.Cache, netWorth);
        var date = new DateTime(2026, 1, 31);
        Assert.AreEqual(2000m, (await insights.GetNetWorthInsightAsync(FinanceDatabase.Owner, date)).CurrentNetWorth);

        await Service(database).AdjustOpeningBalanceAsync(database.Checking.Id, 950m, "Correction", FinanceDatabase.Owner);

        var refreshed = await insights.GetNetWorthInsightAsync(FinanceDatabase.Owner, date);
        Assert.AreEqual(1950m, refreshed.CurrentNetWorth);
        Assert.AreEqual(1950m, refreshed.TrendData.Last().NetWorth);
        Assert.AreEqual(1950m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);
    }

    /// <summary>Both adding and removing a manual balance adjustment refresh the cached balance.</summary>
    [TestMethod]
    public async Task Manual_adjustment_and_its_removal_refresh_net_worth()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var accounts = Service(database);
        var netWorth = new NetWorthService(database, new LedgerService(database), database.Cache);
        var date = new DateTime(2026, 1, 31);
        Assert.AreEqual(2000m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);

        var adjustment = await accounts.CreateManualAdjustmentAsync(database.Checking.Id, -10m, date,
            "Correction", null, FinanceDatabase.Owner);
        Assert.AreEqual(1990m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);

        await accounts.DeleteManualAdjustmentAsync(adjustment.Id, FinanceDatabase.Owner);
        Assert.AreEqual(2000m, (await netWorth.GetNetWorthSnapshotAsync(FinanceDatabase.Owner, date)).NetWorth);
    }

    /// <summary>Deleting an account with transactions cannot cascade away its accounting history.</summary>
    [TestMethod]
    public async Task Account_with_transaction_cannot_be_deleted_and_history_is_preserved()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var transaction = await database.CreateTransactionAsync();
        var service = Service(database);

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            service.DeleteAccountAsync(database.Checking.Id, FinanceDatabase.Owner));

        await using var context = database.CreateDbContext();
        Assert.IsTrue(await context.Accounts.AnyAsync(account => account.Id == database.Checking.Id));
        Assert.AreEqual(transaction.Id, (await context.Transactions.SingleAsync()).Id);
        Assert.IsTrue(await context.LedgerEntries.AnyAsync(entry => entry.TransactionId == transaction.Id));
    }

    /// <summary>Truly unused accounts can still be removed without affecting the user's other accounts.</summary>
    [TestMethod]
    public async Task Empty_owned_account_can_be_deleted()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();

        Assert.IsTrue(await Service(database).DeleteAccountAsync(database.Savings.Id, FinanceDatabase.Owner));

        await using var context = database.CreateDbContext();
        Assert.IsFalse(await context.Accounts.AnyAsync(account => account.Id == database.Savings.Id));
        Assert.IsTrue(await context.Accounts.AnyAsync(account => account.Id == database.Checking.Id));
        Assert.IsTrue(await context.Accounts.AnyAsync(account => account.Id == database.ForeignAccount.Id));
    }

    /// <summary>Knowing an account identifier never grants deletion rights to another user.</summary>
    [TestMethod]
    public async Task Foreign_account_cannot_be_deleted()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();

        Assert.IsFalse(await Service(database).DeleteAccountAsync(database.ForeignAccount.Id, FinanceDatabase.Owner));

        await using var context = database.CreateDbContext();
        Assert.IsTrue(await context.Accounts.AnyAsync(account => account.Id == database.ForeignAccount.Id));
    }

    /// <summary>Linked payment references block deletion even when the account has no transactions.</summary>
    [TestMethod]
    public async Task Referenced_payment_account_cannot_be_deleted()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        await using (var context = database.CreateDbContext())
        {
            var linked = await context.Accounts.SingleAsync(account => account.Id == database.Savings.Id);
            linked.LinkedPaymentAccountId = database.Checking.Id;
            await context.SaveChangesAsync();
        }

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            Service(database).DeleteAccountAsync(database.Checking.Id, FinanceDatabase.Owner));

        await using var verification = database.CreateDbContext();
        Assert.AreEqual(database.Checking.Id,
            (await verification.Accounts.SingleAsync(account => account.Id == database.Savings.Id)).LinkedPaymentAccountId);
        Assert.IsTrue(await verification.Accounts.AnyAsync(account => account.Id == database.Checking.Id));
    }

    private static AccountService Service(FinanceDatabase database) => new(database,
        NullLogger<AccountService>.Instance, new LedgerService(database), database.Cache);
}
