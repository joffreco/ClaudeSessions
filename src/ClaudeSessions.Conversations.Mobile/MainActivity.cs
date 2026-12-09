using System;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Avalonia.Android;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]

namespace ClaudeSessions.Conversations.Mobile;

/// <summary>The only screen of the app; Avalonia draws <see cref="Ui.MainView"/> in it.</summary>
[Activity(
    Label = "Conversations",
    Theme = "@style/Theme.Conversations",
    Icon = "@mipmap/ic_launcher",
    RoundIcon = "@mipmap/ic_launcher",
    MainLauncher = true,
    WindowSoftInputMode = Android.Views.SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private static WeakReference<MainActivity>? _current;

    /// <summary>The activity shown, over which the Google account picker opens; null when none is.</summary>
    public static MainActivity? Current => _current is not null && _current.TryGetTarget(out MainActivity? activity) ? activity : null;

    /// <inheritdoc />
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        _current = new WeakReference<MainActivity>(this);
        base.OnCreate(savedInstanceState);
    }
}
