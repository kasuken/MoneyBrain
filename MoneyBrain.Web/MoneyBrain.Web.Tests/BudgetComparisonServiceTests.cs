using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MoneyBrain.Web.Application.Budgets;
using MoneyBrain.Web.Application.Categories;
using MoneyBrain.Web.Application.CreditCardBilling;
using MoneyBrain.Web.Application.Reporting.BudgetComparison;
using MoneyBrain.Web.Application.Tips;
using MoneyBrain.Web.Application.Transactions.Ledger;
using MoneyBrain.Web.Application.Transactions.Splits;
using MoneyBrain.Web.Application.Transactions.StatusManagement;
using MoneyBrain.Web.Application.Transactions.Transfers;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Domain.Enums;
using MoneyBrain.Web.Tests.Infrastructure;

namespace MoneyBrain.Web.Tests;

/// <summary>Checks that the dashboard and category budgets use the same posted activity.</summary>
[TestClass]
public sealed class BudgetComparisonServiceTests
{
    private const string Owner = FinanceDatabase.Owner;

    /// <summary>Posting one charge refreshes a warm comparison without counting the rest of the pending balance.</summary>
    [TestMethod]
    public async Task Posting_one_pending_charge_refreshes_comparison_and_budget_insight()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var comparison = await CreateComparisonAsync(database);
        var monthly = new MonthlyBudgetService(database);
        var insights = new BudgetInsightService(database.Cache, comparison);
        await database.CreateTransactionAsync(-38.75m);
        var charge = await PendingAsync(database, -85m, new DateTime(2026, 1, 16));
        await PendingAsync(database, -315m, new DateTime(2026, 1, 17));

        var before = await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1);
        Assert.AreEqual(311.25m, before.Remaining);
        Assert.AreEqual(1, before.Categories.Single().TransactionCount);
        Assert.AreEqual(38.75m, (await monthly.GetAllCategoriesActualSpendingAsync(Owner, 2026, 1))[database.Category.Id]);
        Assert.AreEqual(38.75m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 1)).TotalActual);

        await database.Transactions.BulkUpdateStatusAsync(Owner, new StatusUpdateRequest
        {
            TransactionIds = [charge.Id], NewStatus = TransactionStatus.Posted
        });

        var after = await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1);
        Assert.AreEqual(123.75m, after.TotalActual);
        Assert.AreEqual(2, after.Categories.Single().TransactionCount);
        Assert.AreEqual(123.75m, await monthly.GetCategoryActualSpendingAsync(database.Category.Id, Owner, 2026, 1));
        Assert.AreEqual(123.75m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 1)).TotalActual);
    }

    /// <summary>Posting all pending entries and moving a charge both invalidate only the affected months.</summary>
    [TestMethod]
    public async Task Posting_and_moving_a_charge_refreshes_both_months_and_preserves_unrelated_comparisons()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var comparison = await CreateComparisonAsync(database);
        var charge = await PendingAsync(database, -85m, new DateTime(2026, 1, 15));
        var march = await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 3);
        var foreign = await comparison.GetMonthlyBudgetComparisonAsync(FinanceDatabase.Other, 2026, 1);
        Assert.AreEqual(0m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1)).TotalActual);
        Assert.AreEqual(0m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 2)).TotalActual);

        await database.Transactions.PostAllPendingTransactionsAsync(Owner);
        Assert.AreEqual(85m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1)).TotalActual);
        await database.Transactions.UpdateTransactionAsync(charge.Id, Owner, charge.Date.AddMonths(1), charge.Amount,
            null, database.Category.Id, null, TransactionStatus.Posted, false, null, null);

        Assert.AreEqual(0m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1)).TotalActual);
        Assert.AreEqual(85m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 2)).TotalActual);
        Assert.AreSame(march, await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 3));
        Assert.AreSame(foreign, await comparison.GetMonthlyBudgetComparisonAsync(FinanceDatabase.Other, 2026, 1));
    }

    /// <summary>Changing an override's period restores the old default and replaces the new month's default.</summary>
    [TestMethod]
    public async Task Moving_a_budget_override_refreshes_both_periods()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var comparison = await CreateComparisonAsync(database);
        var budgets = new BudgetService(database, database.Cache, NullLogger<BudgetService>.Instance);
        var plan = await budgets.CreateBudgetAsync(Owner, "Travel", null, false, 2026, 1);
        await budgets.AddCategoryToBudgetAsync(plan.Id, Owner, database.Category.Id, 500m, false);
        var insights = new BudgetInsightService(database.Cache, comparison);
        Assert.AreEqual(500m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 1)).TotalBudgeted);
        Assert.AreEqual(350m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 2)).TotalBudgeted);

        await budgets.UpdateBudgetAsync(plan.Id, Owner, plan.Name, null, false, 2026, 2);

        Assert.AreEqual(350m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 1)).TotalBudgeted);
        Assert.AreEqual(500m, (await insights.GetMonthlyBudgetInsightAsync(Owner, 2026, 2)).TotalBudgeted);
    }

    /// <summary>Split amounts replace the parent, even with a legacy parent category and repeated identical lines.</summary>
    [TestMethod]
    public async Task Only_owned_posted_expense_lines_in_the_month_count_once_per_transaction_and_category()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var comparison = await CreateComparisonAsync(database);
        var monthly = new MonthlyBudgetService(database);
        var categoryId = database.Category.Id;
        var lastEvening = new DateTime(2026, 1, 31, 23, 59, 59);
        var split = await database.Transactions.CreateTransactionWithSplitsAsync(Owner,
            database.Checking.Id, lastEvening, -25m, null, null, TransactionStatus.Posted, false, null, null,
            [
                new TransactionSplitDto { CategoryId = categoryId, Amount = -10m },
                new TransactionSplitDto { CategoryId = categoryId, Amount = -10m },
                new TransactionSplitDto { Amount = -5m }
            ]);
        var transfer = await database.Transfers.CreateTransferAsync(Owner, new TransferDto
        {
            FromAccountId = database.Checking.Id, ToAccountId = database.Savings.Id, Amount = 50m, Date = lastEvening.Date
        });
        // Simulate old rows where a parent or transfer retained its category.
        await using (var context = database.CreateDbContext())
        {
            await context.Transactions.Where(t => t.Id == split.Id || t.Id == transfer.FromTransaction.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(t => t.CategoryId, categoryId));
            context.Transactions.AddRange(
                new Transaction { UserId = FinanceDatabase.Other, AccountId = database.ForeignAccount.Id, Date = lastEvening,
                    Amount = -100m, CategoryId = categoryId, Status = TransactionStatus.Posted },
                new Transaction { UserId = Owner, AccountId = database.Checking.Id, Date = lastEvening,
                    Amount = 50m, CategoryId = categoryId, Status = TransactionStatus.Posted },
                new Transaction { UserId = Owner, AccountId = database.Checking.Id, Date = lastEvening.AddSeconds(1),
                    Amount = -75m, CategoryId = categoryId, Status = TransactionStatus.Posted });
            await context.SaveChangesAsync();
        }

        var january = await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 1);
        Assert.AreEqual(20m, january.TotalActual);
        Assert.AreEqual(1, january.Categories.Single().TransactionCount);
        Assert.AreEqual(20m, (await monthly.GetAllCategoriesActualSpendingAsync(Owner, 2026, 1))[categoryId]);
        Assert.AreEqual(20m, await monthly.GetCategoryActualSpendingAsync(categoryId, Owner, 2026, 1));
        Assert.AreEqual(0m, await monthly.GetCategoryActualSpendingAsync(categoryId, FinanceDatabase.Other, 2026, 1));
        Assert.AreEqual(75m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2026, 2)).TotalActual);
    }

    /// <summary>Automatic card posting affects the original charge months, not just the billing month.</summary>
    [TestMethod]
    public async Task Billing_refreshes_every_month_with_newly_posted_charges()
    {
        await using var database = new FinanceDatabase();
        await database.InitializeAsync();
        var comparison = await CreateComparisonAsync(database);
        await using (var context = database.CreateDbContext())
        {
            var card = await context.Accounts.SingleAsync(a => a.Id == database.Checking.Id);
            card.Type = AccountType.Liability;
            card.SubType = AccountSubType.CreditCard;
            card.LinkedPaymentAccountId = database.Savings.Id;
            await context.SaveChangesAsync();
        }
        await PendingAsync(database, -25m, new DateTime(2025, 1, 15));
        await PendingAsync(database, -45m, new DateTime(2025, 2, 15));
        Assert.AreEqual(0m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2025, 1)).TotalActual);
        Assert.AreEqual(0m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2025, 2)).TotalActual);

        var billing = new CreditCardBillingService(database, new LedgerService(database), database.Cache,
            NullLogger<CreditCardBillingService>.Instance);
        var result = await billing.ProcessBillingCycleAsync(database.Checking.Id, Owner);

        Assert.AreEqual(2, result.TransactionsPosted);
        Assert.AreEqual(25m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2025, 1)).TotalActual);
        Assert.AreEqual(45m, (await comparison.GetMonthlyBudgetComparisonAsync(Owner, 2025, 2)).TotalActual);
    }

    private static Task<Transaction> PendingAsync(FinanceDatabase database, decimal amount, DateTime date) =>
        database.Transactions.CreateTransactionAsync(Owner, database.Checking.Id, date, amount,
            null, database.Category.Id, null, TransactionStatus.Pending, false, null, null);

    private static async Task<BudgetComparisonService> CreateComparisonAsync(FinanceDatabase database)
    {
        var budgets = new BudgetService(database, database.Cache, NullLogger<BudgetService>.Instance);
        var budget = await budgets.CreateBudgetAsync(Owner, "Everyday", null, true, null, null);
        await budgets.AddCategoryToBudgetAsync(budget.Id, Owner, database.Category.Id, 350m, false);
        return new BudgetComparisonService(database, budgets, database.Cache);
    }
}
