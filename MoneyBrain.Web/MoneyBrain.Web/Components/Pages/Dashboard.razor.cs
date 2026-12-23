using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using MoneyBrain.Web.Application.Reporting.BudgetComparison;
using MoneyBrain.Web.Application.Reporting.Cashflow;
using MoneyBrain.Web.Application.Reporting.NetWorth;
using MoneyBrain.Web.Application.Settings;
using MoneyBrain.Web.Application.Tips;
using MoneyBrain.Web.Application.Tips.DTOs;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Resources;
using MoneyBrain.Web.Services;
using MudBlazor;

namespace MoneyBrain.Web.Components.Pages;

public partial class Dashboard
{
    [Inject] private IStringLocalizer<SharedResource> L { get; set; } = default!;
    [Inject] private ILogger<Dashboard> Logger { get; set; } = default!;
    [Inject] private IUserSettingsService SettingsService { get; set; } = default!;
    [Inject] private ICashflowService CashflowService { get; set; } = default!;
    [Inject] private INetWorthService NetWorthService { get; set; } = default!;
    [Inject] private IBudgetComparisonService BudgetComparisonService { get; set; } = default!;
    [Inject] private IEducationalTipService EducationalTipService { get; set; } = default!;
    [Inject] private AuthenticationStateProvider AuthStateProvider { get; set; } = default!;
    [Inject] private IDialogService DialogService { get; set; } = default!;
    [Inject] private ISnackbar SnackbarService { get; set; } = default!;
    [Inject] private ICurrencyFormattingService CurrencyFormattingService { get; set; } = default!;

    private bool _loading = true;
    private string? _userId;
    private string _currencyCode = "USD";
    private UserSettings? _userSettings;
    
    private DateTime _periodStart;
    private bool _loadingMonth;
    private bool _showTransactionDialog;
    private bool _refreshing;
    private bool IsBusy => _loadingMonth || _loadingBudget || _refreshing;
    
    private decimal _totalBalance;
    private MonthlyCashflowDto _cashflow = new();
    private double[] _categoryPieData = [];
    private string[] _categoryPieLabels = [];
    
    // Tips & Insights
    private List<EducationalTipDto> _educationalTips = [];
    
    // Trend chart data
    private List<ChartSeries> _netWorthTrendSeries = [];
    private string[] _netWorthTrendLabels = [];
    private List<ChartSeries> _cashflowTrendSeries = [];
    private string[] _cashflowTrendLabels = [];
    private bool _hasTrendData = false;
    
    // Budget data
    private MonthlyBudgetComparisonDto? _budgetComparison;
    private bool _budgetUnavailable;
    private bool _loadingBudget;

    protected override async Task OnInitializedAsync()
    {
        // Set period to current month
        var today = DateTime.Today;
        _periodStart = new DateTime(today.Year, today.Month, 1);
        
        await LoadDataAsync();
        _loading = false;
    }

    private async Task LoadDataAsync()
    {
        var authState = await AuthStateProvider.GetAuthenticationStateAsync();
        _userId = authState.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        
        if (string.IsNullOrEmpty(_userId)) return;
        
        // Load user settings
        _userSettings = await SettingsService.GetSettingsAsync(_userId);
        if (_userSettings != null)
        {
            _currencyCode = _userSettings.CurrencyCode;
        }
        
        // Load educational tips if enabled
        if (_userSettings?.ShowTipsAndInsights == true && _userSettings.ShowEducationalTips)
        {
            var allTips = await EducationalTipService.GetActiveTipsAsync(_userId);
            // Randomize and take 2 tips
            _educationalTips = allTips.OrderBy(_ => Guid.NewGuid()).Take(2).ToList();
        }
        
        await LoadFinancialDataAsync();
    }

    private async Task LoadFinancialDataAsync()
    {
        if (string.IsNullOrEmpty(_userId)) return;

        var netWorth = await NetWorthService.GetNetWorthSnapshotAsync(_userId, DateTime.Today);
        _totalBalance = netWorth.NetWorth;

        await LoadMonthAsync();
        await LoadTrendDataAsync();
    }

    private void OpenTransactionDialog()
    {
        // Keep the button focusable while the dialog returns focus after saving.
        if (!IsBusy)
            _showTransactionDialog = true;
    }

    private async Task OnTransactionSavedAsync()
    {
        _showTransactionDialog = false;
        _refreshing = true;
        try
        {
            await LoadFinancialDataAsync();
            SnackbarService.Add(L["Trans_CreatedSuccess"], Severity.Success);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or TimeoutException or IOException)
        {
            Logger.LogError(ex, "Unable to refresh dashboard after creating a transaction");
            SnackbarService.Add(L["Dashboard_SavedRefreshFailed"], Severity.Warning);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private async Task LoadMonthAsync()
    {
        if (string.IsNullOrEmpty(_userId)) return;

        _cashflow = await CashflowService.GetMonthCashflowAsync(_userId, _periodStart.Year, _periodStart.Month);
        var topCategories = _cashflow.ExpensesByCategory.OrderByDescending(c => c.Amount).Take(5).ToList();
        _categoryPieData = topCategories.Select(c => (double)c.Amount).ToArray();
        _categoryPieLabels = topCategories.Select(c => c.CategoryName).ToArray();

        await LoadBudgetDataAsync();
    }
    
    private async Task LoadBudgetDataAsync()
    {
        if (string.IsNullOrEmpty(_userId) || _loadingBudget) return;

        _loadingBudget = true;
        _budgetUnavailable = false;
        try
        {
            _budgetComparison = await BudgetComparisonService.GetMonthlyBudgetComparisonAsync(
                _userId, 
                _periodStart.Year, 
                _periodStart.Month);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException or InvalidOperationException or TimeoutException or IOException)
        {
            Logger.LogError(ex, "Unable to load budget comparison for {Month:yyyy-MM}", _periodStart);
            _budgetUnavailable = true;
            _budgetComparison = null;
        }
        finally
        {
            _loadingBudget = false;
        }
    }

    private async Task CreateBudgetAsync()
    {
        if (string.IsNullOrEmpty(_userId)) return;

        var dialog = await DialogService.ShowAsync<BudgetDialog>(L["Budget_DialogCreateTitle"],
            new DialogParameters<BudgetDialog>
            {
                { x => x.UserId, _userId },
                { x => x.InitialPeriod, _periodStart }
            },
            new DialogOptions { MaxWidth = MaxWidth.Medium, FullWidth = true });
        if (await dialog.Result is { Canceled: false })
            await LoadBudgetDataAsync();
    }
    
    private async Task LoadTrendDataAsync()
    {
        if (string.IsNullOrEmpty(_userId)) return;
        
        var endDate = DateTime.Today;
        var startDate = new DateTime(endDate.Year, endDate.Month, 1).AddMonths(-5);
        
        // Load cashflow trend
        var cashflowData = await CashflowService.GetMonthlyCashflowAsync(_userId, startDate, endDate);
        
        if (cashflowData.Any())
        {
            _hasTrendData = true;
            
            // Prepare cashflow trend chart
            var orderedCashflow = cashflowData.OrderBy(c => c.Year).ThenBy(c => c.Month).ToList();
            _cashflowTrendLabels = orderedCashflow.Select(c => new DateTime(c.Year, c.Month, 1).ToString("MMM")).ToArray();
            _cashflowTrendSeries = new List<ChartSeries>
            {
                new ChartSeries { Name = L["Dashboard_Income"], Data = orderedCashflow.Select(c => (double)c.TotalIncome).ToArray() },
                new ChartSeries { Name = L["Dashboard_Expenses"], Data = orderedCashflow.Select(c => (double)c.TotalExpenses).ToArray() }
            };
        }
        
        // Load net worth trend
        var netWorthHistory = await NetWorthService.GetNetWorthHistoryAsync(_userId, startDate, endDate, intervalDays: 30);
        
        if (netWorthHistory.Snapshots.Any())
        {
            _hasTrendData = true;
            
            _netWorthTrendLabels = netWorthHistory.Snapshots.Select(s => s.Date.ToString("d MMM")).ToArray();
            _netWorthTrendSeries = new List<ChartSeries>
            {
                new ChartSeries { Name = L["Nav_NetWorth"], Data = netWorthHistory.Snapshots.Select(s => (double)s.NetWorth).ToArray() }
            };
        }
    }

    private async Task ChangeMonthAsync(int offset)
    {
        if (IsBusy || _periodStart.AddMonths(offset) > DateTime.Today) return;
        _loadingMonth = true;
        _periodStart = _periodStart.AddMonths(offset);
        try
        {
            await LoadMonthAsync();
        }
        finally
        {
            _loadingMonth = false;
        }
    }

    private string FormatCurrency(decimal amount)
    {
        var sign = amount < 0 ? "-" : "";
        return $"{sign}{CurrencyFormattingService.FormatCurrency(Math.Abs(amount), _currencyCode)}";
    }

    private string GetBalanceClass(decimal amount) => amount switch
    {
        > 0 => "positive",
        < 0 => "negative",
        _ => "neutral"
    };

    private readonly ChartOptions _chartOptions = new()
    {
        YAxisTicks = 1,
        MaxNumYAxisTicks = 5,
        LineStrokeWidth = 3,
        ChartPalette = ["var(--mb-success)", "var(--mb-accent)", "var(--mb-info)", "var(--mb-warning)", "var(--mb-danger)"]
    };
    
    private string GetCategoryIcon(string category) => category switch
    {
        "Saving" => Icons.Material.Filled.Savings,
        "Spending" => Icons.Material.Filled.ShoppingCart,
        "Investing" => Icons.Material.Filled.TrendingUp,
        "Budgeting" => Icons.Material.Filled.AccountBalanceWallet,
        "General" => Icons.Material.Filled.Lightbulb,
        _ => Icons.Material.Filled.Lightbulb
    };
}
