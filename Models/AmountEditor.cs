using System.Globalization;

namespace CurrencyConverter.Models;

/// <summary>
/// A key on the on-screen keypad. The digits carry their own value, so <c>(int)key</c> is the
/// digit itself.
/// </summary>
public enum KeypadKey
{
    Digit0 = 0, Digit1 = 1, Digit2 = 2, Digit3 = 3, Digit4 = 4,
    Digit5 = 5, Digit6 = 6, Digit7 = 7, Digit8 = 8, Digit9 = 9,

    Decimal, Backspace, Clear, Accept,
    Add, Subtract, Multiply, Divide,
}

/// <summary>
/// The amount being entered in one row, as a tiny calculator: a number being typed, optionally
/// with an arithmetic expression pending in front of it.
///
/// It exists because the app types its own amounts. The Android keyboard could only hand back
/// text, which then had to be parsed — and "1.234" is genuinely ambiguous, so a value already
/// carrying grouping separators could flip meaning the moment it was edited. Here the digits, the
/// decimal separator and the grouping are three different things the whole way through: the
/// separators are never typed, only rendered, so there is nothing left to guess.
///
/// Expressions follow the usual precedence — × and ÷ bind tighter than + and − — using one
/// pending operand per level rather than a parser, which is all a keypad with no parentheses
/// needs.
/// </summary>
public sealed class AmountEditor
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static CultureInfo Ui => CultureInfo.CurrentCulture;

    /// <summary>
    /// Digits accepted before the decimal separator. Thirteen is the width of
    /// <see cref="Fmt.MaxAmount"/>, so the cap and the limit on a usable amount agree.
    /// </summary>
    private const int MaxIntegerDigits = 13;

    /// <summary>Digits accepted after the separator — enough for the smallest rate worth quoting.</summary>
    private const int MaxFractionDigits = 8;

    /// <summary>The row currency's own precision, used to format a folded running total.</summary>
    private readonly int currencyDecimals;

    /// <summary>
    /// The operand being typed: invariant, ungrouped, "." as the decimal mark, and possibly
    /// trailing ("12." right after the separator key). Empty means nothing has been typed, which
    /// stands in as the pending operator's identity — see <see cref="Term"/>.
    /// </summary>
    private string operand;

    /// <summary>
    /// True until a digit or the separator is pressed. The editor opens seeded with the value the
    /// row was already showing, and that first keystroke replaces it rather than appending to it,
    /// the way focusing a text field selects its contents. An operator does *not* clear it: "× 3"
    /// is meant to multiply what is on screen.
    /// </summary>
    private bool fresh = true;

    private decimal sum;        // left-hand side of a pending + or −
    private char? sumOp;
    private decimal factor;     // left-hand side of a pending × or ÷
    private char? factorOp;

    /// <param name="seed">
    /// The amount the row is showing, as <see cref="Fmt.Editable"/> writes it. It is the starting
    /// operand, so backspacing edits exactly the number that was on screen.
    /// </param>
    /// <param name="currencyDecimals">ISO 4217 minor units of the row's currency.</param>
    public AmountEditor(string seed, int currencyDecimals)
    {
        this.currencyDecimals = currencyDecimals;
        operand = decimal.TryParse(seed, NumberStyles.AllowDecimalPoint, Inv, out _) ? seed : "";
    }

    /// <summary>True while an operator is waiting for its right-hand side.</summary>
    public bool HasPending => sumOp is not null || factorOp is not null;

    /// <summary>True until the first digit, i.e. while the seeded value is still "selected".</summary>
    public bool IsFresh => fresh;

    // ---- keys ----------------------------------------------------------------------------------

    public void Press(KeypadKey key)
    {
        switch (key)
        {
            case >= KeypadKey.Digit0 and <= KeypadKey.Digit9:
                Digit((char)('0' + (int)key));
                break;
            case KeypadKey.Decimal:   Separator(); break;
            case KeypadKey.Backspace: Backspace(); break;
            case KeypadKey.Clear:     Clear();     break;
            case KeypadKey.Add:       Operator('+'); break;
            case KeypadKey.Subtract:  Operator('-'); break;
            case KeypadKey.Multiply:  Operator('*'); break;
            case KeypadKey.Divide:    Operator('/'); break;
            case KeypadKey.Accept:    break;   // the host closes the keypad; nothing to fold here
        }
    }

    private void Digit(char d)
    {
        if (fresh) { operand = ""; fresh = false; }

        var dot = operand.IndexOf('.');
        if (dot < 0)
        {
            if (operand.Length >= MaxIntegerDigits) return;
            // "0" then "5" is 5, not 05 — a leading zero is a placeholder, not a digit.
            operand = operand == "0" ? d.ToString() : operand + d;
        }
        else
        {
            if (operand.Length - dot - 1 >= MaxFractionDigits) return;
            operand += d;
        }
    }

    private void Separator()
    {
        if (fresh) { operand = ""; fresh = false; }
        if (operand.Contains('.')) return;
        operand = operand.Length == 0 ? "0." : operand + ".";
    }

    /// <summary>
    /// Deletes the last character typed. The seeded value is real text rather than a placeholder,
    /// so this is also how an amount is corrected in place instead of retyped: one backspace and
    /// the rest of the number stays.
    /// </summary>
    private void Backspace()
    {
        fresh = false;
        if (operand.Length > 0)
        {
            operand = operand[..^1];
            return;
        }
        Undo();   // nothing left to delete: take the pending operator back instead
    }

    private void Clear()
    {
        fresh = false;
        operand = "";
        sumOp = null;
        factorOp = null;
    }

    /// <summary>
    /// Cancels the innermost pending operator, putting the value it was waiting on back into the
    /// operand. Backspacing past an operator undoes it, and pressing two operators in a row
    /// replaces the first rather than stacking them.
    /// </summary>
    private void Undo()
    {
        if (factorOp is not null) { operand = Raw(factor); factorOp = null; }
        else if (sumOp is not null) { operand = Raw(sum); sumOp = null; }
    }

    private void Operator(char op)
    {
        if (operand.Length == 0) Undo();
        fresh = false;

        // Refuse to build on an expression that has no value (a division by zero); the user has
        // to take that back first.
        if (!Term(out var term)) return;

        // Term folded any pending × or ÷ into the value, so that operator is spent. Leaving it
        // set would apply it a second time to the next operand: 2 + 3 × 4 + 1 came out as 17.
        factorOp = null;

        if (op is '*' or '/')
        {
            factor = term;
            factorOp = op;
        }
        else
        {
            if (sumOp is char s && !Apply(sum, s, term, out term)) return;
            sum = term;
            sumOp = op;
        }

        operand = "";
    }

    // ---- value ---------------------------------------------------------------------------------

    /// <summary>
    /// The amount the expression currently stands for — what every other row converts from.
    ///
    /// False when it cannot produce a usable amount: a division by zero, a negative result (this
    /// app has no negative amounts) or one past <see cref="Fmt.MaxAmount"/>. The caller then
    /// leaves the other rows on their last good value and shows the expression as unresolved.
    /// </summary>
    public bool TryValue(out decimal value)
    {
        value = 0m;
        if (!Term(out var term)) return false;
        if (sumOp is char s && !Apply(sum, s, term, out term)) return false;
        if (term < 0m || term > Fmt.MaxAmount) return false;

        value = term;
        return true;
    }

    /// <summary>Folds the typed operand into a pending × or ÷ — the multiplicative term.</summary>
    private bool Term(out decimal term)
    {
        term = Typed();
        return factorOp is not char f || Apply(factor, f, term, out term);
    }

    /// <summary>
    /// The operand as a number. With nothing typed yet it stands in as the pending operator's
    /// identity, so the running total is simply what has been entered so far: "100 +" is still
    /// 100, and so is "100 ×".
    /// </summary>
    private decimal Typed()
    {
        var s = operand.TrimEnd('.');
        if (s.Length == 0) return factorOp is not null ? 1m : 0m;
        return decimal.TryParse(s, NumberStyles.AllowDecimalPoint, Inv, out var v) ? v : 0m;
    }

    private static bool Apply(decimal left, char op, decimal right, out decimal result)
    {
        result = 0m;
        if (op == '/' && right == 0m) return false;

        try
        {
            result = op switch
            {
                '+' => left + right,
                '-' => left - right,
                '*' => left * right,
                _   => left / right,
            };
        }
        catch (OverflowException)
        {
            return false;
        }
        return true;
    }

    // ---- display -------------------------------------------------------------------------------

    /// <summary>
    /// What the row's amount field shows.
    ///
    /// While a plain number is being typed this is that number, grouped as it grows ("1.234") and
    /// keeping a trailing separator ("1,") so what is on screen matches the keys pressed. Once an
    /// operator is pending it switches to the running total instead, so the row being edited never
    /// contradicts the rows converting from it — the expression itself is shown on the keypad.
    /// </summary>
    public string Display =>
        HasPending && TryValue(out var v) ? Fmt.Amount(v, currencyDecimals) : Grouped(operand);

    /// <summary>The whole expression, for the keypad's display strip: "1.000 + 20".</summary>
    public string Expression
    {
        get
        {
            var parts = new List<string>(5);
            if (sumOp is char s) { parts.Add(Fmt.Term(sum)); parts.Add(Glyph(s)); }
            if (factorOp is char f) { parts.Add(Fmt.Term(factor)); parts.Add(Glyph(f)); }
            if (operand.Length > 0 || parts.Count == 0) parts.Add(Grouped(operand));
            return string.Join(' ', parts);
        }
    }

    /// <summary>The typographic operator, not the ASCII one the state machine stores.</summary>
    private static string Glyph(char op) => op switch
    {
        '+' => "+",
        '-' => "−",
        '*' => "×",
        _   => "÷",
    };

    /// <summary>
    /// Renders a typed operand the way the device writes numbers: the integer part grouped, the
    /// culture's decimal separator, and a trailing separator kept while the fraction is still
    /// empty. The fraction digits are passed through untouched — they are what was typed, and
    /// rounding them here would fight the next keystroke.
    /// </summary>
    private static string Grouped(string raw)
    {
        var dot = raw.IndexOf('.');
        var head = dot < 0 ? raw : raw[..dot];
        var frac = dot < 0 ? null : raw[(dot + 1)..];

        var value = decimal.TryParse(head, NumberStyles.None, Inv, out var v) ? v : 0m;
        var text = value.ToString("#,##0", Ui);

        return frac is null ? text : text + Ui.NumberFormat.NumberDecimalSeparator + frac;
    }

    private static string Raw(decimal v) => v.ToString(Inv);
}
