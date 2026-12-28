using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using CurrencyConverter.Models;
using Xunit;

namespace CurrencyConverter.Tests;

public sealed class FormatTests
{
    [Theory]
    [InlineData("0.00577", 2, "0.00577")]
    [InlineData("0.00483", 2, "0.00483")]
    [InlineData("0.0149", 2, "0.0149")]
    [InlineData("0.05", 2, "0.05")]
    [InlineData("0.09999", 2, "0.10")]
    [InlineData("0.1", 2, "0.10")]
    [InlineData("0.567", 2, "0.57")]
    [InlineData("1234.5", 2, "1,234.50")]
    [InlineData("1.5", 0, "1.5")]
    [InlineData("9.999", 0, "10")]
    [InlineData("173.31", 0, "173")]
    [InlineData("0.0123", 3, "0.012")]
    [InlineData("0.00123", 3, "0.00123")]
    [InlineData("0", 2, "0.00")]
    [InlineData("0.0000476", 2, "0.0000476")]
    public void Amounts_keep_at_least_two_digits(string value, int decimals, string expected)
    {
        using var _ = new Device("en-US");
        Assert.Equal(expected, Fmt.Amount(decimal.Parse(value, CultureInfo.InvariantCulture), decimals));
    }

    [Theory]
    [InlineData("en-US", "28 Dec 2026", "28 Dec", "Dec 2026", "+1.23%", "-4.50%")]
    [InlineData("de-DE", "28. Dez. 2026", "28. Dez.", "Dez 2026", "+1,23 %", "-4,50 %")]
    // Not translated: English text, but still the device's own separators — and no year 2569.
    [InlineData("th-TH", "28 Dec 2026", "28 Dec", "Dec 2026", "+1.23%", "-4.50%")]
    public void Dates_and_percentages_follow_the_language(
        string culture, string date, string day, string month, string up, string down)
    {
        using var _ = new Device(culture);
        var d = new DateOnly(2026, 12, 28);
        Assert.Equal((date, day, month), (Fmt.Date(d), Fmt.DayMonth(d), Fmt.MonthYear(d)));
        Assert.Equal((up, down), (Plain(Fmt.PercentChange(1.23m)), Plain(Fmt.PercentChange(-4.5m))));

        static string Plain(string s) => s.Replace('\u00a0', ' ').Replace('\u202f', ' ').Replace('−', '-').Replace("\u200e", "");
    }

    [Fact]
    public void Currency_names_order_and_search_follow_the_language()
    {
        using (new Device("de-DE"))
        {
            Assert.Equal("Schweizer Franken", CurrencyCatalog.Get("CHF").Name);
            // Ä sorts with A, not after Z.
            Assert.Equal('Ä', CurrencyCatalog.ByName[1].Name[0]);
            Assert.Equal("EGP", CurrencyCatalog.Search("agyptisch", new HashSet<string>()).Single().Code);
        }
        using (new Device("en-US"))
        {
            Assert.Equal("Swiss Franc", CurrencyCatalog.Get("CHF").Name);
            Assert.Equal("USD", CurrencyCatalog.Search("usd", new HashSet<string>()).First().Code);
        }
    }

    [Theory]
    [InlineData("AppStrings")]
    [InlineData("CurrencyNames")]
    public void Every_text_is_translated_with_the_same_placeholders(string file)
    {
        var dir = Path.Combine(Root(), "Resources", "Strings");
        var english = Load(Path.Combine(dir, $"{file}.resx"));
        foreach (var path in Directory.GetFiles(dir, $"{file}.*.resx"))
        {
            var other = Load(path);
            Assert.Equal(english.Keys.Order(), other.Keys.Order());
            foreach (var (key, text) in english) Assert.Equal(Holes(text), Holes(other[key]));
        }
        if (file == "CurrencyNames") Assert.Equal(CurrencyCatalog.All.Keys.Order(), english.Keys.Order());

        static Dictionary<string, string> Load(string path) => XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => d.Attribute("name")!.Value, d => d.Element("value")!.Value);
        static IEnumerable<string> Holes(string s) => Regex.Matches(s, @"\{\d\}").Select(m => m.Value).Order();
    }

    [Fact]
    public void Every_currency_has_a_flag() => Assert.All(CurrencyCatalog.All.Values,
        c => Assert.True(File.Exists(Path.Combine(Root(), "wwwroot", c.FlagSrc)), c.Code));

    private static string Root()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "CurrencyConverter.csproj"))) dir = Path.GetDirectoryName(dir)!;
        return dir;
    }
}
