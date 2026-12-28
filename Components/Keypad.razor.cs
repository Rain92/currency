using System.Globalization;
using CurrencyConverter.Models;
using CurrencyConverter.Resources.Strings;
using Microsoft.AspNetCore.Components;

namespace CurrencyConverter.Components;

public partial class Keypad
{
    /// <summary>Code of the currency being typed into, shown at the left of the display strip.</summary>
    [Parameter] public string Code { get; set; } = "";

    /// <summary>The expression as entered so far, e.g. "1.000 + 20".</summary>
    [Parameter] public string Expression { get; set; } = "";

    /// <summary>Its value, shown as "= …" — empty unless an operator is pending.</summary>
    [Parameter] public string Result { get; set; } = "";

    /// <summary>True when the expression has no usable value: a division by zero, or a result
    /// that is negative or too large to convert.</summary>
    [Parameter] public bool Invalid { get; set; }

    [Parameter] public EventCallback<KeypadKey> OnKey { get; set; }

    private sealed record Key(KeypadKey Value, string Glyph, string Class, string? Label = null, string? Icon = null);

    /// <summary>
    /// The keys in grid order, four to a row. Digits sit under the thumb in phone-pad order, the
    /// operators run down the right-hand edge, and the bottom row is the two keys that are not
    /// part of a number.
    /// </summary>
    private Key[] layout = [];

    protected override void OnInitialized()
    {
        // The device's own decimal mark, and only that one: a keypad that offered both separators
        // would be asking the same ambiguous question the parser used to have to answer.
        var dec = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

        layout =
        [
            Digit(7), Digit(8), Digit(9), Op(KeypadKey.Divide,   "÷", AppStrings.KeypadDivide),
            Digit(4), Digit(5), Digit(6), Op(KeypadKey.Multiply, "×", AppStrings.KeypadMultiply),
            Digit(1), Digit(2), Digit(3), Op(KeypadKey.Subtract, "−", AppStrings.KeypadSubtract),

            new Key(KeypadKey.Decimal, dec, "key-num", AppStrings.KeypadDecimal),
            Digit(0),
            new Key(KeypadKey.Backspace, "", "key-fn", AppStrings.KeypadBackspace, "#ic-backspace"),
            Op(KeypadKey.Add, "+", AppStrings.KeypadAdd),

            new Key(KeypadKey.Clear, "C", "key-fn", AppStrings.KeypadClear),
            new Key(KeypadKey.Accept, "", "key-accept", AppStrings.Done, "#ic-check"),
        ];
    }

    /// <summary>A digit needs no label — screen readers read the glyph.</summary>
    private static Key Digit(int d) =>
        new((KeypadKey)d, d.ToString(CultureInfo.InvariantCulture), "key-num");

    private static Key Op(KeypadKey key, string glyph, string label) =>
        new(key, glyph, "key-op", label);
}
