using Microsoft.EntityFrameworkCore;
using MoneyBrain.Web.Application.Budgets;
using MoneyBrain.Web.Application.Common.Helpers;
using MoneyBrain.Web.Application.Common.Interfaces;
using MoneyBrain.Web.Data;

namespace MoneyBrain.Web.Application.Reporting.BudgetComparison;

/// <summary>
/// Service for comparing budgeted amounts against posted category spending.
/// </summary>
public class BudgetComparisonService : IBudgetComparisonService
{
    private readonly IDbContextFactory<ApplicationDbContext> _contextFactory;
    private readonly IBudgetService _budgetService;
    private readonly ICacheService _cacheService;

    public BudgetComparisonService(IDbContextFactory<ApplicationDbContext> contextFactory, IBudgetService budgetService, ICacheService cacheService)
    {
        _contextFactory = contextFactory;
        _budgetService = budgetService;
        _cacheService = cacheService;
    }

    /// <inheritdoc />
    public async Task<BudgetComparisonSummaryDto> GetBudgetComparisonSummaryAsync(
        string userId,
        DateTime startDate,
        DateTime endDate,
        CancellationToken cancellationToken = default)
    {
        var monthlyComparisons = new List<MonthlyBudgetComparisonDto>();

        // Generate list of months in the date range
        var currentDate = new DateTime(startDate.Year, startDate.Month, 1);
        var endDateMonth = new DateTime(endDate.Year, endDate.Month, 1);

        while (currentDate <= endDateMonth)
        {
            var monthlyComparison = await GetMonthlyBudgetComparisonAsync(
                userId, 
                currentDate.Year, 
                currentDate.Month, 
                cancellationToken);

            monthlyComparisons.Add(monthlyComparison);
            currentDate = currentDate.AddMonths(1);
        }

        return new BudgetComparisonSummaryDto
        {
            StartDate = startDate,
            EndDate = endDate,
            TotalBudgeted = monthlyComparisons.Sum(m => m.TotalBudgeted),
            TotalActual = monthlyComparisons.Sum(m => m.TotalActual),
            MonthlyComparisons = monthlyComparisons.OrderByDescending(m => m.Year).ThenByDescending(m => m.Month).ToList()
        };
    }

    /// <inheritdoc />
    public async Task<MonthlyBudgetComparisonDto> GetMonthlyBudgetComparisonAsync(
        string userId,
        int year,
        int month,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = CacheKeyHelper.ForBudgetComparison(userId, year, month);
        var cached = await _cacheService.GetAsync<MonthlyBudgetComparisonDto>(cacheKey);
        if (cached != null)
            return cached;

        // Get all budgets for this month (period-specific or default)
        var budgetsForPeriod = await _budgetService.GetBudgetsForPeriodAsync(userId, year, month, cancellationToken);
        var allBudgets = budgetsForPeriod.Count > 0
            ? budgetsForPeriod
            : await _budgetService.GetDefaultBudgetsAsync(userId, cancellationToken);
        
        // Flatten all budget categories from all budgets
        var budgetedCategories = allBudgets
            .SelectMany(b => b.BudgetCategories)
            .Where(bc => bc.Category.UserId == userId)
            .GroupBy(bc => bc.CategoryId)
            .Select(g => new
            {
                CategoryId = g.Key,
                Category = g.First().Category,
                PlannedAmount = g.Sum(bc => bc.PlannedAmount)
            })
            .ToList();

        await using var context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        var actualSpendingByCategoryId = await BudgetActual.ForMonth(context, userId, year, month)
            .ToDictionaryAsync(actual => actual.CategoryId, cancellationToken);

        // Build category comparisons
        var categoryComparisons = new List<CategoryBudgetComparisonDto>(budgetedCategories.Count);

        // Only show categories that have a budget defined (exclude unbudgeted spending)
        foreach (var budgetedCategory in budgetedCategories)
        {
            actualSpendingByCategoryId.TryGetValue(budgetedCategory.CategoryId, out var spending);

            categoryComparisons.Add(new CategoryBudgetComparisonDto
            {
                CategoryId = budgetedCategory.CategoryId,
                CategoryName = budgetedCategory.Category?.Name ?? "Unknown",
                CategoryGroupName = budgetedCategory.Category?.CategoryGroup?.Name,
                Budgeted = budgetedCategory.PlannedAmount,
                Actual = spending?.Amount ?? 0,
                TransactionCount = spending?.TransactionCount ?? 0
            });
        }

        // Sort by budgeted amount descending
        categoryComparisons = categoryComparisons
            .OrderByDescending(c => c.Budgeted)
            .ThenBy(c => c.CategoryName, StringComparer.Ordinal)
            .ThenBy(c => c.CategoryId)
            .ToList();

        var result = new MonthlyBudgetComparisonDto
        {
            BudgetNames = allBudgets.Select(b => b.Name).ToArray(),
            Year = year,
            Month = month,
            TotalBudgeted = categoryComparisons.Sum(c => c.Budgeted),
            TotalActual = categoryComparisons.Sum(c => c.Actual),
            Categories = categoryComparisons
        };

        await _cacheService.SetAsync(cacheKey, result, TimeSpan.FromMinutes(30));

        return result;
    }
}
