using CurrencyConverter.Models;
using Xunit;

namespace CurrencyConverter.Tests;

public sealed class AmountEditorTests
{
    [Theory]
    [InlineData("2+3*4", "14")]
    [InlineData("2+3*4+1", "15")]
    [InlineData("10-4/2", "8")]
    [InlineData("5+*3", "15")]        // the second operator replaces the first
    [InlineData("12<", "1")]          // backspace
    [InlineData("8*<", "8")]          // backspace over an operator
    [InlineData("1.50", "1.50")]
    [InlineData("7+", "7")]
    [InlineData("5/0", null)]
    [InlineData("3-4", null)]
    [InlineData("9999999999999", null)]
    public void Keys_make_an_amount(string keys, string? expected)
    {
        var editor = new AmountEditor("100", 2);
        foreach (var k in keys)
            editor.Press(k switch
            {
                '+' => KeypadKey.Add, '-' => KeypadKey.Subtract, '*' => KeypadKey.Multiply, '/' => KeypadKey.Divide,
                '.' => KeypadKey.Decimal, '<' => KeypadKey.Backspace, _ => (KeypadKey)(k - '0'),
            });
        decimal? value = editor.TryValue(out var v) ? v : null;
        Assert.Equal(expected, value?.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void An_operator_builds_on_the_amount_that_was_there()
    {
        var editor = new AmountEditor("100", 2);
        editor.Press(KeypadKey.Multiply);
        editor.Press(KeypadKey.Digit3);
        Assert.True(editor.TryValue(out var v));
        Assert.Equal(300m, v);
    }
}
