using Android.App;
using System.Globalization;
using Android.Content.PM;
using Android.OS;

namespace CurrencyConverter;

// Portrait only. The converter is a single scrolling column of rows; landscape just shortens it
// to a couple of visible rows without widening anything that benefits from the space.
//
// ScreenOrientation.Portrait (rather than SensorPortrait or UserPortrait) also rules out the
// upside-down variant, which a phone would otherwise adopt on a desk. ConfigChanges.Orientation
// stays: the activity still handles the configuration change itself when Android ignores the
// request - it does so from API 36 on displays wider than 600dp, i.e. tablets and unfolded
// foldables, where the lock is advisory only.
[Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, ScreenOrientation = ScreenOrientation.Portrait, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
public class MainActivity : MauiAppCompatActivity
{
	protected override void OnCreate(Bundle? savedInstanceState)
	{
		ApplyDeviceLanguage();
		base.OnCreate(savedInstanceState);
	}

	/// <summary>
	/// .NET reads the language once, when the process starts. Android recreates only the activity
	/// when the user changes the phone's or the app's language, so it has to be read again here.
	/// </summary>
	private void ApplyDeviceLanguage()
	{
		// Android has already picked the best translation for the user's list of languages: with
		// French first and German second the app is German, just like its name in the launcher.
		CultureInfo.DefaultThreadCurrentUICulture =
			CultureInfo.GetCultureInfo(Resources!.GetString(Resource.String.language_code));

		// Numbers follow the region, whether or not the app speaks its language.
		if (Resources.Configuration?.Locales.Get(0) is not { } locale) return;
		try
		{
			// Without extensions such as "-u-mu-celsius", which .NET does not know.
			var plain = new Java.Util.Locale.Builder().SetLocale(locale)!.ClearExtensions()!.Build()!;
			CultureInfo.DefaultThreadCurrentCulture = CultureInfo.GetCultureInfo(plain.ToLanguageTag());
		}
		catch (Exception e) when (e is CultureNotFoundException or Java.Util.IllformedLocaleException)
		{
			// Keep what the process started with.
		}
	}
}
