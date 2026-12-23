using Microsoft.Extensions.Localization;
using MoneyBrain.Web.Application.Common.Helpers;
using MoneyBrain.Web.Application.Common.Interfaces;
using MoneyBrain.Web.Application.Tips.DTOs;
using MoneyBrain.Web.Resources;

namespace MoneyBrain.Web.Application.Tips;

/// <summary>
/// Service implementation for managing educational financial tips.
/// </summary>
public class EducationalTipService(
    ICacheService cacheService,
    ITipPreferenceService tipPreferenceService,
    IStringLocalizer<SharedResource> localizer) : IEducationalTipService
{
    /// <inheritdoc />
    public async Task<List<EducationalTipDto>> GetActiveTipsAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var cacheKey = CacheKeyHelper.ForEducationalTips(userId);
        var cached = await cacheService.GetAsync<List<EducationalTipDto>>(cacheKey);
        if (cached != null)
        {
            return await FilterDismissedTipsAsync(userId, cached, cancellationToken);
        }

        // For now, return a curated list of educational tips
        // In a production system, this would query a Tips table in the database
        var tips = new List<EducationalTipDto>
        {
            new()
            {
                Id = 1,
                Title = localizer["Tip_Spending_Tracking_Title"],
                Description = localizer["Tip_Spending_Tracking_Content"],
                Category = "Budgeting",
                Priority = 5,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Tags = ["budgeting", "tracking", "basics"],
                ResourceUrl = null
            },
            new()
            {
                Id = 2,
                Title = localizer["Tip_Saving_Emergency_Title"],
                Description = localizer["Tip_Saving_Emergency_Content"],
                Category = "Saving",
                Priority = 5,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Tags = ["saving", "emergency", "security"],
                ResourceUrl = null
            },
            new()
            {
                Id = 3,
                Title = localizer["Tip_Spending_Subscriptions_Title"],
                Description = localizer["Tip_Spending_Subscriptions_Content"],
                Category = "Spending",
                Priority = 4,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Tags = ["spending", "subscriptions", "saving"],
                ResourceUrl = null
            },
            new()
            {
                Id = 4,
                Title = localizer["Tip_Budgeting_Rule_Title"],
                Description = localizer["Tip_Budgeting_Rule_Content"],
                Category = "Budgeting",
                Priority = 4,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Tags = ["budgeting", "allocation", "strategy"],
                ResourceUrl = null
            },
            new()
            {
                Id = 5,
                Title = localizer["Tip_General_Automation_Title"],
                Description = localizer["Tip_General_Automation_Content"],
                Category = "Saving",
                Priority = 4,
                IsActive = true,
                CreatedAt = DateTime.UtcNow,
                Tags = ["saving", "automation", "consistency"],
                ResourceUrl = null
            }
        };

        await cacheService.SetAsync(cacheKey, tips, TimeSpan.FromHours(24));

        return await FilterDismissedTipsAsync(userId, tips, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<List<EducationalTipDto>> GetTipsByCategoryAsync(
        string userId,
        string category,
        CancellationToken cancellationToken = default)
    {
        var allTips = await GetActiveTipsAsync(userId, cancellationToken);
        return allTips
            .Where(t => t.Category.Equals(category, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <inheritdoc />
    public async Task<EducationalTipDto?> GetTipByIdAsync(
        string userId,
        int tipId,
        CancellationToken cancellationToken = default)
    {
        var allTips = await GetActiveTipsAsync(userId, cancellationToken);
        return allTips.FirstOrDefault(t => t.Id == tipId);
    }

    /// <inheritdoc />
    public async Task<int> GetUnseenTipCountAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        var allTips = await GetActiveTipsAsync(userId, cancellationToken);
        return allTips.Count;
    }

    private async Task<List<EducationalTipDto>> FilterDismissedTipsAsync(
        string userId,
        IEnumerable<EducationalTipDto> tips,
        CancellationToken cancellationToken)
    {
        var dismissedIds = await tipPreferenceService.GetDismissedTipIdsAsync(userId, cancellationToken);
        if (dismissedIds.Count == 0)
            return tips.ToList();

        var dismissedSet = dismissedIds.ToHashSet();
        return tips.Where(t => !dismissedSet.Contains(t.Id)).ToList();
    }
}
