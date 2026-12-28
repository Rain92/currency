using Android.App;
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
}
