using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;
using Microsoft.AspNetCore.Components;

namespace CurrencyConverter.Components;

public partial class CurrencyRow
{
    [Parameter] public CurrencyEntry Entry { get; set; } = null!;
    [Parameter] public string HomeCode { get; set; } = "";
    [Parameter] public bool EditMode { get; set; }

    /// <summary>False until the first rate set arrives, when no row has a rate yet.</summary>
    [Parameter] public bool RatesLoaded { get; set; }

    /// <summary>
    /// Not every pair has a history feed, so the button is hidden rather than offered and then
    /// failing.
    /// </summary>
    [Parameter] public bool ChartAvailable { get; set; }

    /// <summary>True while the keypad is open on this row.</summary>
    [Parameter] public bool AmountEditing { get; set; }

    /// <summary>
    /// True while the next digit would replace the whole amount rather than extend it. Drawn as a
    /// text selection, because that is exactly what it is.
    /// </summary>
    [Parameter] public bool AmountSelected { get; set; }

    [Parameter] public EventCallback OnAmountTap { get; set; }
    [Parameter] public EventCallback OnRemove { get; set; }
    [Parameter] public EventCallback OnShowChart { get; set; }
    [Parameter] public EventCallback OnMakeHome { get; set; }

    private string RowClass =>
        "row"
        + (Entry.IsHome ? " is-home" : "")
        + (!Entry.RateAvailable ? " is-unavailable" : "")
        + (EditMode ? " is-editing" : "")
        // keypad.js scrolls this row clear of the keypad, and finds it by this class.
        + (AmountEditing ? " is-editing-amount" : "");

    private string AmountClass =>
        "amount"
        // A long number gets smaller print. Cutting it off would turn billions into millions.
        + (Entry.AmountText.Length switch { > 16 => " is-longer", > 11 => " is-long", _ => "" })
        + (AmountEditing ? " is-active" : "")
        + (AmountSelected ? " is-selected" : "");

    private string NoRateText => RatesLoaded ? AppStrings.NoRatePublished : AppStrings.RateNotLoaded;

    /// <summary>
    /// The label carries the value as well as the currency: an <c>aria-label</c> replaces the
    /// button's own text, so without it the amount would simply not be announced.
    /// </summary>
    private string AmountLabel =>
        $"{string.Format(AppStrings.AmountIn, Entry.Info.Name)}: {Entry.AmountText}";
}
