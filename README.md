# Currency

A currency converter for Android. Type an amount into any row and all the others follow, so you see one
price in every currency you care about at once. No ads, no account, and it works without a connection.

<p align="center">
  <img src="docs/img/list.png" width="24%" alt="A list of nine currencies, all showing the value of 292 US dollars">
  <img src="docs/img/keypad.png" width="24%" alt="The keypad open on the dollar row, adding 267 and 25">
  <img src="docs/img/chart.png" width="24%" alt="A chart of the dollar against the euro over one year, with the rate on 14 July 2026 marked">
  <img src="docs/img/edit.png" width="24%" alt="Edit mode, with handles to reorder the currencies and buttons to remove them">
</p>

## What it can do

- **155 currencies**, in a list you put together and sort yourself.
- **A keypad that calculates.** Three nights at 89 plus 25 for breakfast is `89 × 3 + 25`, and every
  row shows the running total while you type.
- **History charts**: up to one year for nearly all currencies, and back to 1999 for the 30 the European
  Central Bank publishes. Drag across a chart to read the rate on any day.
- **Works offline** with the last rates it has seen, and tells you which day they are from.
- **English and German**, including the currency names, dates and number formats. You can pick the
  language for this app alone in the Android settings (Android 13 or newer).

## Good to know

| To do this | do that |
|---|---|
| Change an amount | Tap it. The first digit replaces the old number, an operator continues with it. |
| Change the home currency | `Edit`, then tap the name of a currency |
| Sort the list | `Edit`, then drag a row by its handle |
| Get the latest rates | Tap the arrow at the top. They are also fetched whenever the app starts. |

The rates are daily reference rates. Your bank or an exchange office will add its own margin, so expect
to get a little less. For countries with several exchange rates or a black market, such as Sudan or Iran,
the published rate can be far from the one you actually get.

## Install

### ➜ [Download the APK](https://github.com/Rain92/currency/releases/latest)

Open the downloaded file on your phone. Android asks once whether your browser may install apps; that is
normal for anything that does not come from the Play Store. The app needs Android 7 or newer on a 64-bit
ARM phone, which is practically every phone since 2019.

The only thing it asks for is internet access, to fetch the rates.

### Build it yourself

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download), the Android SDK (platform 37) and a JDK
(21 works, 27 is too new).

```sh
git clone https://github.com/Rain92/currency && cd currency
dotnet workload install maui-android      # with sudo if .NET is installed system-wide

export ANDROID_HOME=/path/to/Android/Sdk JAVA_HOME=/path/to/jdk-21
dotnet build CurrencyConverter.csproj -c Release
```

Connect the phone with USB debugging switched on, and install it:

```sh
adb install -r bin/Release/net11.0-android/com.rain92.currency-Signed.apk
```

An app you build yourself is signed with your own key. To switch between it and the download, uninstall
the other one first.

For an Intel emulator, add `-p:RuntimeIdentifiers=android-x64` to the build.

## Where the rates come from

| Source | Used for |
|---|---|
| [Exchange Rate API](https://www.exchangerate-api.com) | Every conversion, updated once a day |
| [Frankfurter](https://frankfurter.dev) (European Central Bank) | Charts, when it has both currencies |
| [fxratesapi.com](https://fxratesapi.com) | All other charts, up to one year |

None of them needs a key. The app sends them nothing but the currencies and dates it wants rates for.

All conversions use a single set of rates against the euro. Asking for rates against a weak currency
directly would lose too many digits: one Iranian rial is $0.00000049, which the source rounds to
$0.000001.

## The code

The app is made with .NET MAUI and Blazor: the interface is HTML and CSS in a web view, the logic is C#.

| Folder | |
|---|---|
| `Components` | The interface: the list, the keypad, the chart and the currency picker |
| `Models` | Currencies, number formats and the calculator behind the keypad |
| `Services` | Fetching rates and storing settings |
| `Resources/Strings` | All text, by language |
| `wwwroot` | Styles, flags, and the scripts for dragging and for reading the chart |
| `tests` | Runs on the desktop: `dotnet run --project tests/CurrencyConverter.Tests.csproj` |

### Adding a language

For French, for example:

1. Copy `Resources/Strings/AppStrings.resx` to `AppStrings.fr.resx` and translate it.
2. Run `node tools/currency-names.mjs fr` to get the currency names.
3. Copy `Platforms/Android/Resources/values-de` to `values-fr` and translate the app name.
4. Add `fr` to `Platforms/Android/Resources/xml/locales_config.xml` and to `AndroidAapt2LinkExtraArgs`
   in `CurrencyConverter.csproj`.

The tests check that no text is missing.

## Licence

[GPL-3.0](LICENSE). Some parts have licences of their own: the flags are from
[flag-icons](https://github.com/lipis/flag-icons) (MIT), the currency names from
[Unicode CLDR](https://cldr.unicode.org), and the font is
[Open Sans](https://fonts.google.com/specimen/Open+Sans).
