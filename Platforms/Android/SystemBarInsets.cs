using System.Globalization;
using Android.Webkit;
using AndroidX.Core.View;
using AndroidWebView = Android.Webkit.WebView;

namespace CurrencyConverter;

/// <summary>
/// Tells the page how far the status and navigation bars reach into it, as the CSS variables
/// <c>--bar-t</c> and <c>--bar-b</c>. The app draws behind both bars, and only newer WebViews report
/// them through <c>env(safe-area-inset-*)</c>; without this the title sits under the clock.
/// </summary>
internal sealed class SystemBarInsets(AndroidWebView web)
    : Java.Lang.Object, IOnApplyWindowInsetsListener, IValueCallback
{
    public WindowInsetsCompat? OnApplyWindowInsets(Android.Views.View? view, WindowInsetsCompat? insets)
    {
        if (view is null || insets is null) return insets;

        if (insets.GetInsets(WindowInsetsCompat.Type.SystemBars() | WindowInsetsCompat.Type.DisplayCutout()) is { } bars)
        {
            var density = web.Resources?.DisplayMetrics?.Density ?? 1f;
            web.EvaluateJavascript(string.Create(CultureInfo.InvariantCulture, $$"""
                (() => {
                    if (!document.getElementById('app')) return false;
                    const style = document.documentElement.style;
                    style.setProperty('--bar-t', '{{bars.Top / density:0.##}}px');
                    style.setProperty('--bar-b', '{{bars.Bottom / density:0.##}}px');
                    return true;
                })()
                """), this);
        }

        // The WebView still has to see them itself, for the keyboard and for env().
        return ViewCompat.OnApplyWindowInsets(view, insets);
    }

    /// <summary>The first insets arrive before the page has loaded: ask for them again until it has.</summary>
    public void OnReceiveValue(Java.Lang.Object? value)
    {
        if (value?.ToString() != "true")
            web.PostDelayed(web.RequestApplyInsets, 50);
    }
}
