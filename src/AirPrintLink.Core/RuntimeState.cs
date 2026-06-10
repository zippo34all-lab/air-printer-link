namespace AirPrintLink.Core;

/// <summary>Live, non-persisted service state (whether sharing is currently active).</summary>
public sealed class RuntimeState
{
    private bool _running = true;

    /// <summary>Raised when <see cref="Running"/> changes.</summary>
    public event Action? Changed;

    public bool Running
    {
        get => _running;
        set
        {
            if (_running == value) return;
            _running = value;
            Changed?.Invoke();
        }
    }
}
