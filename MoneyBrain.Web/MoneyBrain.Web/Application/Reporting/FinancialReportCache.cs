using MoneyBrain.Web.Application.Common.Helpers;
using MoneyBrain.Web.Application.Common.Interfaces;

namespace MoneyBrain.Web.Application.Reporting;

/// <summary>Evicts reports together with the insights derived from them.</summary>
internal static class FinancialReportCache
{
    // Snapshots, insights and trends all depend on account balances across dates.
    internal static Task InvalidateNetWorthAsync(this ICacheService cache, string userId) =>
        cache.RemoveByPatternAsync($"user:{userId}:networth*");

    internal static Task InvalidateAllBudgetMonthsAsync(this ICacheService cache, string userId) =>
        cache.RemoveByPatternAsync($"user:{userId}:budget*");

    internal static async Task InvalidateBudgetMonthAsync(this ICacheService cache, string userId, int year, int month)
    {
        await cache.RemoveAsync(CacheKeyHelper.ForBudgetComparison(userId, year, month));
        await cache.RemoveAsync(CacheKeyHelper.ForBudgetInsight(userId, year, month));
    }
}
