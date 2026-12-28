# CurrencyConverter

A mobile **Android** currency converter built with **.NET 10 / MAUI 10 Blazor** (Blazor UI in a
`BlazorWebView`). No API keys.

## Features

- **156 currencies.** Type an amount in any row and every other row recomputes to the equal value.
- **Its own keypad**, in place of the Android keyboard: digits, the device's decimal separator,
  and `+ − × ÷` for the arithmetic a converter is usually next to — see below.
- **Two modes.** The main view is static — just rates and amounts. **Edit** unlocks adding,
  removing, drag-to-reorder, and changing the home currency (tap a row to promote it).
- **Searchable picker** for adding a currency, by name or code.
- Flat SVG flags, bundled offline. (Emoji flags are not usable here: Android's system font has no
  regional-indicator glyphs, so 🇺🇸 renders as a bare "US".)
- Locale-aware number formatting and currency-aware rounding — see below.
- English and German UI, following the device language.
- History chart (pure SVG, offline) for 149 of the 156 currencies — ranges 1M/3M/6M/1Y, plus
  5Y/MAX where the ECB publishes a deep series.
- Rates are cached, so a launch with no network shows the last known rates and the date they were
  taken rather than an error.
- Home currency, currency list, order and amounts persist across launches.
- **Portrait only.** The UI is one scrolling column of rows; landscape would only shorten it.
  (From API 36 Android treats the lock as advisory on displays wider than 600dp, so a tablet or an
  unfolded foldable can still rotate — `MainActivity` keeps handling the configuration change.)

## Data sources

| Feed | Used for | Coverage | Depth |
|------|----------|----------|-------|
| [open.er-api.com](https://open.er-api.com) | every conversion rate | 156 currencies | latest only |
| [Frankfurter](https://frankfurter.dev) (ECB) | history charts | 30 currencies | back to 1999 |
| [fxratesapi.com](https://fxratesapi.com) | history charts | 149 currencies | 366 days |

All displayed rates come from one feed with one timestamp, so cross-rates stay mutually consistent.

Charts route through `HistoryService`: the ECB feed wherever it covers both sides of the pair —
authoritative, and deep enough for 5Y and MAX — otherwise fxratesapi, whose free tier stops at
366 days, so those pairs only offer 1M/3M/6M/1Y and the longer buttons are not rendered. Seven
obscure currencies (MRU, SLE, SSP, STN, VES, XCG, ZWG) are in neither history feed; the picker
labels them "no chart".

The catalog in `Models/CurrencyCatalog.g.cs` is generated: names, country codes and ISO 4217 minor
units come from ICU via `System.Globalization`, cross-referenced against all three feeds. It only
needs regenerating if an upstream currency list changes.

## Formatting

Amounts round to the currency's own precision — VND, JPY and KRW show no decimals, KWD three, most
two — falling back to significant digits when a converted value is too small to survive that
(1 IDR in GBP stays `0.0000476` rather than collapsing to `0.00`).

Separators follow the device locale: `1.234,56` on a German phone, `1,234.56` on a US one.
Grouping appears as the number is typed, and no displayed number is ever read back: the keypad
keeps the digits, the decimal separator and the grouping apart the whole way through, so there is
nothing left to guess at — a shown `1.234` cannot come back as one-and-a-bit. Persisted values stay
invariant, so a stored amount never changes meaning when the device language does.

## Entering amounts

Tapping an amount opens the app's own keypad, not the Android one. An app can ask the system for a
numeric IME but cannot lay one out, and what comes back carries both separators, a keyboard
switcher and no way to do arithmetic. So the amount is a `<button>` rather than an `<input>`:
there is no text field for Android to open a keyboard over, and no typed text to parse.

The keys are the digits, the device's own decimal separator, backspace, clear, the four operators
and one key to put the pad away. Expressions follow the usual precedence — `2 + 3 × 4` is 14 — and
every keystroke converts, so the other rows track the running total while it is being built and
the strip above the keys shows the arithmetic behind it. An expression with no usable value (a
division by zero, a negative result, a total past the convertible maximum) leaves every row on its
last good amount and says why.

Tapping an amount also selects it, so the first digit replaces it; a backspace instead edits the
number already there. `Models/AmountEditor.cs` is that state machine, and knows nothing about the
UI — `Components/Keypad.razor` only sends it keys.

## Localization

UI strings live in `Resources/Strings/AppStrings.resx` with a German translation in
`AppStrings.de.resx`; the SDK generates the strongly-typed accessor and a `de` satellite assembly,
so no localization package is needed. To add a language, drop in `AppStrings.<culture>.resx`.

## Prerequisites (this machine)

| Tool | Path / version |
|------|----------------|
| .NET SDK 10 (with `maui-android` workload) | `/usr/share/dotnet` → 10.0.110, workload 10.0.100 |
| Android SDK | `~/opt/Android/Sdk` (platforms `android-35`, `android-36`) |
| JDK 21 | `/usr/lib/jvm/java-21-openjdk` |

Two traps worth knowing about:

- **Use the system `dotnet`, not `~/.dotnet/dotnet`.** The user-local install is SDK 9.0.316 and
  cannot build `net10.0-android`. `global.json` pins the SDK to 10.0.100+, so the wrong one fails
  with a clear "compatible SDK not found" rather than a confusing framework error.
- **The default `java` on PATH is OpenJDK 26**, which the Android SDK rejects (`error XA0030`).
  `Directory.Build.props` resolves JDK 21 automatically; only set `JAVA_HOME` if you want a
  different one.

## Build

`Directory.Build.props` resolves the Android SDK and JDK paths (from `ANDROID_HOME` /
`ANDROID_SDK_ROOT` / `JAVA_HOME`, then from the known locations above), so a plain build works:

```sh
dotnet build
```

The APK lands in `bin/Debug/net10.0-android/com.companyname.currencyconverter-Signed.apk`.

If the Android SDK lives somewhere else, either export `ANDROID_HOME` or pass
`-p:AndroidSdkDirectory=/path/to/sdk`. A first-time SDK install may also need
`-p:AcceptAndroidSDKLicenses=true`.

Every configuration builds **arm64-v8a only**. 64-bit ARM is the one slice a real device
executes, so the x86/x86_64 emulator code is left out of the APK; an Intel emulator needs
`-p:RuntimeIdentifiers=android-x64` on the command line.

Every configuration also builds an **APK**, Release included, where the Android SDK would
otherwise default to an `.aab`. A bundle cannot be given to `adb install`: it deploys through
bundletool, whose install path runs `adb uninstall` first, so each `-t:Run` was a fresh install
and Android discarded the app's data with it — the saved home currency, list, order and amounts
were gone after every deploy. An APK updates in place and keeps them. The bundle to upload to
Play still builds on demand, and is the one thing that cannot be deployed locally:

```sh
dotnet build -c Release -p:StoreBundle=true
```

### Release and AOT

Release builds are **AOT compiled** (`RunAOTCompilation`): all 101 assemblies are compiled to
native `.so` libraries at build time, so the first screen costs no JIT warm-up. This is *profiled*
AOT — the default once AOT is on — which compiles the methods on the recorded startup path rather
than the whole program; `-p:AndroidEnableProfiledAot=false` compiles everything, trading APK size
for steady-state speed.

```sh
dotnet build -c Release      # self-contained, trimmed, AOT, arm64: ~19 MB
```

Debug deliberately stays JIT: AOT there would recompile the world on every incremental build, and
the JIT is what hot reload needs. An AOT Release build takes ~35 s from clean on this machine.

### Sideload APK

A plain Debug build uses fast deployment: the APK (~12 MB) does **not** contain the managed
assemblies, so it only runs if it was deployed over ADB. To get an APK you can copy onto a phone
and install by hand:

```sh
dotnet build -p:SideloadApk=true
```

That embeds the assemblies and drops the managed debug symbols — ~45 MB, versus ~119 MB when Debug
was forced to embed everything for both ABIs with symbols. Leave the flag off for day-to-day work:
embedding disables fast deployment, so every incremental build re-packs and re-signs the whole
package.

### Run on a device / emulator

```sh
dotnet build -c Release -f net10.0-android -t:Run
```

The `-f` is required: with `TargetFrameworks` (plural) MSBuild runs an outer cross-targeting build
that has no `Run` target, and fails with `MSB4057: The target "Run" does not exist`.

(Or open the project in Rider and run an Android emulator/device.)

## Notes

- Chart data is ECB reference rates, published on business days — the latest point is the most
  recent business day, not today.
- Not every currency has continuous history: ISK has a nine-year gap (2008-12 → 2018-02) where the
  ECB suspended publication. The chart positions points by date, so such a gap reads as a gap.
- Drag-to-reorder uses Pointer Events (`wwwroot/js/reorder.js`), not HTML5 drag-and-drop, which
  does not fire on Android touch.
- Only `net10.0-android` is targeted. `Platforms/{iOS,MacCatalyst,Windows,Tizen}` still hold the
  template scaffolding; add the target frameworks and the matching MAUI workloads to
  `CurrencyConverter.csproj` to build for those.
- `ApplicationId` is still the template default `com.companyname.currencyconverter`. Changing it
  makes Android treat the app as a different package, so anything already saved on a device
  (home currency, list, amounts) is lost — pick a final id before wider installs.
