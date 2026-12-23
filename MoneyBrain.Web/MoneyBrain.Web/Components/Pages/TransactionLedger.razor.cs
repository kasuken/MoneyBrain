using Microsoft.AspNetCore.Components;
using MoneyBrain.Web.Domain.Entities;

namespace MoneyBrain.Web.Components.Pages;

public partial class TransactionLedger
{
    /// <summary>Entries matching the applied filters.</summary>
    [Parameter, EditorRequired] public IReadOnlyList<Transaction> Items { get; set; } = [];
    /// <summary>Currency used for the displayed amounts.</summary>
    [Parameter, EditorRequired] public string CurrencyCode { get; set; } = string.Empty;
    /// <summary>Whether compact rows toggle selection instead of opening details.</summary>
    [Parameter] public bool SelectMode { get; set; }
    /// <summary>Selected IDs across all result pages.</summary>
    [Parameter, EditorRequired] public IReadOnlySet<int> Selected { get; set; } = new HashSet<int>();
    /// <summary>Reports a new selection to the ledger page.</summary>
    [Parameter, EditorRequired] public EventCallback<HashSet<int>> SelectedChanged { get; set; }
    /// <summary>Requests an edit of the transaction or transfer.</summary>
    [Parameter, EditorRequired] public EventCallback<Transaction> OnEdit { get; set; }
    /// <summary>Requests a delete confirmation.</summary>
    [Parameter, EditorRequired] public EventCallback<Transaction> OnDelete { get; set; }
    /// <summary>Requests a change to the cleared flag.</summary>
    [Parameter, EditorRequired] public EventCallback<Transaction> OnClear { get; set; }

    private Transaction? _detail;
    private IReadOnlyList<Transaction>? _previousItems;
    private int _selectableCount;
    private bool AllSelected => _selectableCount > 0 && Selected.Count == _selectableCount;

    protected override void OnParametersSet()
    {
        if (_previousItems == Items)
            return;

        _previousItems = Items;
        _selectableCount = Items.Count(t => !Locked(t));
        CloseDetails();
    }

    internal static bool Locked(Transaction item) =>
        item.IsReconciled || item.TransferTransaction?.IsReconciled == true;

    private string EditLabel(Transaction item) =>
        L[item.TransferTransactionId.HasValue ? "Trans_EditTransfer" : "Trans_EditTransaction"];

    private string DeleteLabel(Transaction item) =>
        L[item.TransferTransactionId.HasValue ? "Trans_DeleteTransfer" : "Trans_DeleteTransaction"];

    private string Payee(Transaction item) => item.TransferTransactionId.HasValue
        ? item.TransferTransaction?.Account?.Name ?? L["Trans_TypeTransfer"].Value
        : item.Payee?.Name ?? L["Trans_NoPayee"].Value;

    private string Describe(string action, Transaction item) =>
        $"{action}: {Payee(item)}, {item.Date:d}, {item.Amount:N2}, {item.Account.Name}";

    private string CategoryName(Transaction item) => item switch
    {
        { TransferTransactionId: not null } => L["Trans_TypeTransfer"],
        { Splits.Count: > 0 } => $"{L["Trans_Split"]} ({item.Splits.Count})",
        _ => item.Category?.Name ?? L["Trans_Uncategorized"].Value
    };

    private Task SelectAll(bool value) =>
        SelectedChanged.InvokeAsync(value ? Items.Where(t => !Locked(t)).Select(t => t.Id).ToHashSet() : []);

    private Task ToggleSelection(Transaction item)
    {
        if (Locked(item))
            return Task.CompletedTask;

        var selection = Selected.ToHashSet();
        if (!selection.Add(item.Id))
            selection.Remove(item.Id);
        return SelectedChanged.InvokeAsync(selection);
    }

    private Task OpenRow(Transaction item)
    {
        if (SelectMode)
            return ToggleSelection(item);

        _detail = item;
        return Task.CompletedTask;
    }

    private void CloseDetails() => _detail = null;

    private Task RunAction(EventCallback<Transaction> action, Transaction item)
    {
        CloseDetails();
        return action.InvokeAsync(item);
    }
}
