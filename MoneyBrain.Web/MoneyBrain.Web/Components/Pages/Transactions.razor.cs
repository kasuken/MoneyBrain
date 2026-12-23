using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using MoneyBrain.Web.Application.Accounts;
using MoneyBrain.Web.Application.Reporting.CsvExport;
using MoneyBrain.Web.Application.Settings;
using MoneyBrain.Web.Application.Transactions;
using MoneyBrain.Web.Application.Transactions.BulkEdit;
using MoneyBrain.Web.Application.Transactions.Filtering;
using MoneyBrain.Web.Application.Transactions.StatusManagement;
using MoneyBrain.Web.Application.Transactions.Transfers;
using MoneyBrain.Web.Domain.Entities;
using MoneyBrain.Web.Domain.Enums;
using MoneyBrain.Web.Resources;
using MoneyBrain.Web.Services;
using MudBlazor;

namespace MoneyBrain.Web.Components.Pages;

public partial class Transactions : IAsyncDisposable
{
    [Inject] private IStringLocalizer<SharedResource> L { get; set; } = default!;
    [Inject] private ITransactionService TransactionService { get; set; } = default!;
    [Inject] private ITransferService TransferService { get; set; } = default!;
    [Inject] private IAccountService AccountService { get; set; } = default!;
    [Inject] private IUserSettingsService SettingsService { get; set; } = default!;
    [Inject] private ISnackbar SnackbarService { get; set; } = default!;
    [Inject] private ICurrencyFormattingService CurrencyFormattingService { get; set; } = default!;
    [Inject] private ICsvExportService CsvExportService { get; set; } = default!;
    [Inject] private IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<Transactions> Logger { get; set; } = default!;
    [CascadingParameter] private Task<AuthenticationState> AuthenticationState { get; set; } = default!;

    [SupplyParameterFromQuery(Name = "accountId")] private int? QueryAccountId { get; set; }
    [SupplyParameterFromQuery(Name = "startDate")] private string? QueryStartDate { get; set; }
    [SupplyParameterFromQuery(Name = "endDate")] private string? QueryEndDate { get; set; }
    [SupplyParameterFromQuery(Name = "status")] private string? QueryStatus { get; set; }
    [SupplyParameterFromQuery(Name = "transactionType")] private string? QueryTransactionType { get; set; }
    [SupplyParameterFromQuery(Name = "includeTransfers")] private bool? QueryIncludeTransfers { get; set; }
    [SupplyParameterFromQuery(Name = "unreconciled")] private bool? QueryUnreconciled { get; set; }
    [SupplyParameterFromQuery(Name = "cleared")] private bool? QueryCleared { get; set; }

    private string? _userId;
    private string _currencyCode = "USD";
    private IReadOnlyList<Domain.Entities.Account> _accounts = [];
    private List<Transaction> _transactions = [];
    private TransactionFilter _filter = new();
    private string? _filterUri;
    private CancellationTokenSource? _loading;
    private bool _isLoading = true;
    private bool _loadFailed;
    private bool _showFilters;
    private bool _countsLoaded;
    private int _pendingCount;
    private int _unreconciledCount;
    private bool _selecting;
    private HashSet<int> _selected = [];
    private bool SelectMode => _selecting || _selected.Count > 0;
    private List<int> _eligiblePending = [];
    private List<int> _postIds = [];
    private int PostCount => SelectMode ? _selected.Count : _eligiblePending.Count;

    private enum LedgerDialog { Entry, Transfer, Import, Bulk, Delete, Post }
    private LedgerDialog? _dialog;
    private Transaction? _entry;
    private TransferResult? _transfer;
    private string _confirmationTitle = string.Empty;
    private string _confirmationMessage = string.Empty;
    private bool _saving;

    protected override async Task OnParametersSetAsync()
    {
        var userId = (await AuthenticationState).User.FindFirstValue(ClaimTypes.NameIdentifier);
        var ownerChanged = _userId != userId;
        if (ownerChanged)
        {
            _userId = userId;
            _transactions = [];
            _accounts = [];
            _countsLoaded = false;
            _pendingCount = _unreconciledCount = 0;
        }

        if (ownerChanged || Navigation.Uri != _filterUri)
        {
            _transactions = [];
            _filter = ReadQuery();
            _filterUri = Navigation.Uri;
        }

        CloseDialog();
        await LoadTransactions(refreshCounts: ownerChanged);
    }

    private TransactionFilter ReadQuery() => new()
    {
        AccountId = QueryAccountId,
        StartDate = ParseDate(QueryStartDate),
        EndDate = ParseDate(QueryEndDate),
        Status = Enum.TryParse<TransactionStatus>(QueryStatus, true, out var status) && Enum.IsDefined(status) ? status : null,
        TransactionType = Enum.TryParse<TransactionType>(QueryTransactionType, true, out var type) && Enum.IsDefined(type) ? type : null,
        IncludeTransfers = QueryIncludeTransfers ?? true,
        IsReconciled = !QueryUnreconciled,
        IsCleared = QueryCleared
    };

    private static DateTime? ParseDate(string? value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private Task ApplyFilters(TransactionFilter filter)
    {
        _filter = filter;
        _showFilters = false;
        _transactions = [];
        // Only allowlisted context travels through history. Search and amounts stay in this component.
        _filterUri = Navigation.GetUriWithQueryParameters(Navigation.ToAbsoluteUri("transactions").AbsoluteUri,
            new Dictionary<string, object?>
            {
                ["accountId"] = filter.AccountId,
                ["startDate"] = filter.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["endDate"] = filter.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["status"] = filter.Status?.ToString(),
                ["transactionType"] = filter.TransactionType?.ToString(),
                ["includeTransfers"] = filter.IncludeTransfers ? null : false,
                ["unreconciled"] = !filter.IsReconciled,
                ["cleared"] = filter.IsCleared
            });

        if (_filterUri == Navigation.Uri)
            return LoadTransactions();

        _isLoading = true;
        Navigation.NavigateTo(_filterUri);
        return Task.CompletedTask;
    }

    private Task TogglePending()
    {
        var filter = TransactionFilters.Copy(_filter);
        filter.Status = filter.Status == TransactionStatus.Pending ? null : TransactionStatus.Pending;
        return ApplyFilters(filter);
    }

    private Task ToggleUnreconciled()
    {
        var filter = TransactionFilters.Copy(_filter);
        filter.IsReconciled = filter.IsReconciled == false ? null : false;
        return ApplyFilters(filter);
    }

    private async Task LoadTransactions(bool refreshCounts = false)
    {
        _loading?.Cancel();
        using var loading = new CancellationTokenSource();
        _loading = loading;
        var token = loading.Token;
        var filter = _filter;
        _loadFailed = false;
        _isLoading = true;
        ClearSelection();
        try
        {
            if (string.IsNullOrWhiteSpace(_userId))
            {
                _loadFailed = true;
                return;
            }

            if (!_countsLoaded)
            {
                var settings = await SettingsService.GetSettingsAsync(_userId, token);
                var accounts = await AccountService.GetUserAccountsAsync(_userId, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                _currencyCode = settings?.CurrencyCode ?? "USD";
                _accounts = accounts;
            }

            var results = await TransactionService.SearchTransactionsAsync(_userId, filter, token);
            token.ThrowIfCancellationRequested();
            if (!filter.HasActiveFilters)
            {
                _pendingCount = results.Count(t => t.Status == TransactionStatus.Pending);
                _unreconciledCount = results.Count(t => !t.IsReconciled);
            }
            else if (refreshCounts || !_countsLoaded)
            {
                var pending = await TransactionService.GetPendingTransactionCountAsync(_userId, token);
                var unreconciled = await TransactionService.SearchTransactionsAsync(_userId, new() { IsReconciled = false }, token);
                token.ThrowIfCancellationRequested();
                _pendingCount = pending;
                _unreconciledCount = unreconciled.Count;
            }
            _transactions = results;
            _countsLoaded = true;
            _eligiblePending = filter.Status == TransactionStatus.Pending
                ? results.Where(t => t.Status == TransactionStatus.Pending && !TransactionLedger.Locked(t)).Select(t => t.Id).ToList()
                : [];
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A more recent filter or navigation owns the result now.
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Unable to load transactions");
            if (!token.IsCancellationRequested)
                _loadFailed = true;
        }
        finally
        {
            if (_loading == loading)
            {
                _loading = null;
                _isLoading = false;
            }
        }
    }

    private void ToggleSelectMode()
    {
        if (SelectMode)
            ClearSelection();
        else
            _selecting = true;
    }

    private void ClearSelection()
    {
        _selecting = false;
        _selected = [];
    }

    private void SelectAll() => _selected = _transactions.Where(t => !TransactionLedger.Locked(t)).Select(t => t.Id).ToHashSet();

    private void CloseDialog()
    {
        _dialog = null;
        _entry = null;
        _transfer = null;
        _postIds = [];
    }

    private async Task Edit(Transaction item)
    {
        if (TransactionLedger.Locked(item) || _userId is null)
            return;

        if (item.TransferTransactionId.HasValue)
        {
            var transfer = await TransferService.GetTransferAsync(_userId, item.Id);
            if (transfer is null || transfer.FromTransaction.IsReconciled || transfer.ToTransaction.IsReconciled)
            {
                SnackbarService.Add(transfer is null ? L["Trans_TransferNotFound"] : L["Trans_ReconciledLocked"], Severity.Warning);
                return;
            }
            _transfer = transfer;
            _dialog = LedgerDialog.Transfer;
        }
        else
        {
            _entry = item;
            _dialog = LedgerDialog.Entry;
        }
    }

    private void ConfirmDelete(Transaction item)
    {
        if (TransactionLedger.Locked(item))
            return;

        if (item.TransferTransactionId.HasValue)
        {
            if (item.TransferTransaction is not { } other)
            {
                SnackbarService.Add(L["Trans_TransferNotFound"], Severity.Error);
                return;
            }

            var (from, to) = item.Amount < 0 ? (item, other) : (other, item);
            _confirmationTitle = L["Trans_DialogDeleteTransferTitle"];
            _confirmationMessage = L["Trans_ConfirmDeleteTransferMessage",
                CurrencyFormattingService.FormatCurrency(Math.Abs(item.Amount), _currencyCode), from.Account.Name, to.Account.Name];
        }
        else
        {
            _confirmationTitle = L["Trans_DialogDeleteTitle"];
            _confirmationMessage = L["Trans_ConfirmDeleteMessage"];
        }
        _entry = item;
        _dialog = LedgerDialog.Delete;
    }

    private void ConfirmPosting()
    {
        if (_filter.Status != TransactionStatus.Pending || _isLoading || PostCount == 0)
            return;

        _postIds = _selected.Count == 0 ? [.. _eligiblePending] : _eligiblePending.Where(_selected.Contains).ToList();
        if (_postIds.Count == 0)
            return;

        _confirmationTitle = L["Trans_PostCount", _postIds.Count];
        _confirmationMessage = L[_selected.Count == 0 ? "Trans_ConfirmPostMatches" : "Trans_ConfirmPostSelected", _postIds.Count];
        _dialog = LedgerDialog.Post;
    }

    private async Task Confirm()
    {
        if (_saving || _userId is null)
            return;

        _saving = true;
        try
        {
            if (_dialog == LedgerDialog.Post && _filter.Status == TransactionStatus.Pending && _postIds.Count > 0)
            {
                var result = await TransactionService.BulkUpdateStatusAsync(_userId, new StatusUpdateRequest
                {
                    TransactionIds = _postIds, NewStatus = TransactionStatus.Posted, SkipReconciled = true
                });
                await Saved(result.UpdatedCount > 0 ? L["Trans_PostedCount", result.UpdatedCount] : L["Trans_NoTransactionsPosted"],
                    result.UpdatedCount > 0 ? Severity.Success : Severity.Info);
            }
            else if (_dialog == LedgerDialog.Delete && _entry is { } item && !TransactionLedger.Locked(item))
            {
                var transfer = item.TransferTransactionId.HasValue;
                var deleted = transfer
                    ? await TransferService.DeleteTransferAsync(_userId, item.Id)
                    : await TransactionService.DeleteTransactionAsync(item.Id, _userId);
                if (deleted)
                    await Saved(transfer ? L["Trans_TransferDeletedSuccess"] : L["Trans_DeletedSuccess"]);
                else
                    SnackbarService.Add(transfer ? L["Trans_TransferDeleteFailed"] : L["Trans_DeleteFailed"], Severity.Error);
            }
        }
        catch (InvalidOperationException ex)
        {
            SnackbarService.Add(ex.Message, Severity.Error);
        }
        finally
        {
            _saving = false;
            CloseDialog();
        }
    }

    private async Task ToggleCleared(Transaction item)
    {
        if (_userId is null || TransactionLedger.Locked(item) || item.TransferTransactionId.HasValue)
            return;

        try
        {
            if (await TransactionService.ToggleClearedFlagAsync(_userId, item.Id))
                await Saved(item.IsCleared ? L["Trans_MarkedUncleared"] : L["Trans_MarkedCleared"]);
            else
                SnackbarService.Add(L["Trans_FailedToUpdate"], Severity.Error);
        }
        catch (InvalidOperationException ex)
        {
            SnackbarService.Add(ex.Message, Severity.Error);
        }
    }

    private Task ImportClosed(int count)
    {
        if (count > 0)
            return Saved(L["Trans_ImportedCount", count]);

        CloseDialog();
        return Task.CompletedTask;
    }

    private Task BulkEdited(BulkEditResult result)
    {
        if (result.UpdatedCount == 0)
            return Saved(L["Trans_AllSkipped", result.SkipReason ?? L["Msg_SaveFailed"].Value], Severity.Warning);

        string message = L["Trans_UpdatedCount", result.UpdatedCount];
        if (result.SkippedTransactionIds.Count > 0)
            message += " " + L["Trans_SkippedCount", result.SkippedTransactionIds.Count, result.SkipReason ?? L["Msg_SaveFailed"].Value];
        return Saved(message);
    }

    private Task Saved(string message, Severity severity = Severity.Success)
    {
        CloseDialog();
        SnackbarService.Add(message, severity);
        return LoadTransactions(refreshCounts: true);
    }

    private async Task ExportToCsv()
    {
        if (_isLoading || _loadFailed || _transactions.Count == 0)
        {
            SnackbarService.Add(L["Trans_ExportEmpty"], Severity.Info);
            return;
        }

        var csvBytes = CsvExportService.ExportTransactionsToCsv(_transactions);
        try
        {
            await JSRuntime.InvokeVoidAsync("downloadFile", $"transactions_{DateTime.Now:yyyyMMdd_HHmmss}.csv", Convert.ToBase64String(csvBytes));
        }
        catch (JSException ex)
        {
            Logger.LogWarning(ex, "Unable to download transaction export");
            SnackbarService.Add(L["Msg_UnexpectedError"], Severity.Error);
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_loading is not null)
            await _loading.CancelAsync();
    }
}
