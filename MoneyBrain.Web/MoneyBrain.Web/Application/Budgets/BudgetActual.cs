using Microsoft.EntityFrameworkCore;
using MoneyBrain.Web.Application.Common;
using MoneyBrain.Web.Data;
using MoneyBrain.Web.Domain.Enums;

namespace MoneyBrain.Web.Application.Budgets;

/// <summary>Posted spending and distinct contributing transactions for one category.</summary>
internal sealed record BudgetActual(int CategoryId, decimal Amount, int TransactionCount)
{
    internal static IQueryable<BudgetActual> ForMonth(
        ApplicationDbContext context, string userId, int year, int month, int? categoryId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var start = new DateTime(year, month, 1);
        var end = start.AddMonths(1);
        var categories = context.Categories.ForUser(userId);
        if (categoryId.HasValue)
            categories = categories.Where(c => c.Id == categoryId.Value);

        // The left join yields the parent only when there are no splits. An uncategorized
        // split must never fall back to a category still present on a legacy parent.
        var expenses =
            from transaction in context.Transactions.AsNoTracking().ForUser(userId)
            where transaction.Status == TransactionStatus.Posted && transaction.TransferTransactionId == null
                && transaction.Date >= start && transaction.Date < end
            from split in transaction.Splits.DefaultIfEmpty()
            let amount = split == null ? transaction.Amount : split.Amount
            where amount < 0
            join category in categories on (split == null ? transaction.CategoryId : split.CategoryId) equals category.Id
            select new { CategoryId = category.Id, TransactionId = transaction.Id, Amount = amount };

        return expenses
            .GroupBy(line => line.CategoryId)
            .Select(group => new BudgetActual(group.Key, -group.Sum(line => line.Amount),
                group.Select(line => line.TransactionId).Distinct().Count()));
    }
}
