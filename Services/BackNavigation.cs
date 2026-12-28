namespace CurrencyConverter.Services;

/// <summary>
/// Carries Android's Back button or gesture from the native page to the Blazor UI, which is the
/// only side that knows whether something is open that Back should close first.
/// </summary>
public sealed class BackNavigation
{
    /// <summary>Closes the topmost open layer and returns true, or returns false when there is none.</summary>
    public Func<bool>? Handler { get; set; }

    public bool TryGoBack() => Handler?.Invoke() ?? false;
}
