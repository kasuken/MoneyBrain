using Microsoft.AspNetCore.Components;

namespace MoneyBrain.Web.Components.Shared;

/// <summary>Cancels pending reads when a page or dialog leaves the render tree.</summary>
public abstract class CancellableComponentBase : ComponentBase, IAsyncDisposable
{
    private readonly CancellationTokenSource _lifetime = new();

    /// <summary>Captures the token before disposal so delayed continuations can still check it.</summary>
    protected CancellableComponentBase() => LoadToken = _lifetime.Token;

    /// <summary>Cancellation token for reads owned by this component, not submitted writes.</summary>
    protected CancellationToken LoadToken { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _lifetime.CancelAsync();
        _lifetime.Dispose();
    }
}
