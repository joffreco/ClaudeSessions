using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The application, the same on every platform: the Fluent theme following the system's light or dark mode, the
/// colors of Conversations, and <see cref="MainView"/> as a window on a computer or the whole screen on a phone.
/// Each platform's entry point sets <see cref="Connect"/> before starting it.
/// </summary>
public sealed class ConversationsApplication : Application
{
    /// <summary>Gets or sets how the platform opens the services; set before the application starts.</summary>
    public static Func<Task<ConversationServices>>? Connect { get; set; }

    /// <summary>Gets or sets the icon of the window on a computer; set by its entry point, none elsewhere.</summary>
    public static WindowIcon? WindowIcon { get; set; }

    /// <inheritdoc />
    public override void Initialize()
    {
        Styles.Add(new FluentTheme());
        Styles.Add(Look.Styles());
        // A phone's OLED screen stays dark: black background, whatever the system's mode.
        RequestedThemeVariant = OperatingSystem.IsAndroid() ? ThemeVariant.Dark : ThemeVariant.Default;
        Palette.AddTo(Resources);
    }

    /// <inheritdoc />
    public override void OnFrameworkInitializationCompleted()
    {
        Func<Task<ConversationServices>> connect = Connect ?? throw new InvalidOperationException("No way to open the services was set.");
        switch (ApplicationLifetime)
        {
            case IClassicDesktopStyleApplicationLifetime desktop:
                // The size and the font of the former WPF app.
                desktop.MainWindow = new Window
                {
                    Title = "Conversations",
                    Icon = WindowIcon,
                    Width = 1100,
                    Height = 820,
                    MinWidth = 640,
                    MinHeight = 400,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
                    Content = new MainView(connect),
                };
                break;
            case ISingleViewApplicationLifetime single:
                single.MainView = new MainView(connect);
                break;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
