using MoneyBrain.Web.Application.Common.Helpers;
using MoneyBrain.Web.Application.Common.Interfaces;
using MoneyBrain.Web.Application.Reporting;

namespace MoneyBrain.Web.Application.Transactions;

/// <summary>
/// Shared helper that invalidates the month-level caches touched by any transaction mutation.
/// Extracted to avoid duplicating cache-key logic across <see cref="TransactionService"/> and
/// <see cref="Transfers.TransferService"/>.
/// </summary>
internal static class TransactionCacheHelper
{
    /// <summary>
    /// Evicts each affected month once and all dependent net worth reports after commit.
    /// </summary>
    internal static async Task InvalidateRelatedCachesAsync(
        ICacheService cacheService,
        string userId,
        params IEnumerable<DateTime> transactionDates)
    {
        var months = transactionDates.Select(date => (date.Year, date.Month)).ToHashSet();
        if (months.Count == 0)
            return;

        foreach (var (year, month) in months)
        {
            await cacheService.RemoveAsync(CacheKeyHelper.ForMonthCashflow(userId, year, month));
            await cacheService.InvalidateBudgetMonthAsync(userId, year, month);
        }
        await cacheService.InvalidateNetWorthAsync(userId);
    }
}
