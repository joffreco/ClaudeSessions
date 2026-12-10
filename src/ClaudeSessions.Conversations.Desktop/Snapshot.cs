using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// For development: <c>--snapshot &lt;png&gt; [--size &lt;w&gt;x&lt;h&gt;] [--tab &lt;n&gt;] [--dark] [--rewind] [--consignes]</c>
/// sizes the window, selects the n-th tab, waits for the conversation, opens the rewind dialog or the consignes if
/// asked, saves the window as
/// an image and quits, so that a layout can be looked at without a screen, the phone's width and dark look included.
/// </summary>
internal static class Snapshot
{
    /// <summary>Arms the snapshot when the command line asks for one.</summary>
    /// <param name="args">The command line.</param>
    public static void ArmIfAsked(string[] args)
    {
        int index = Array.IndexOf(args, "--snapshot");
        if (index < 0 || args.Length <= index + 1)
        {
            return;
        }
        string path = args[index + 1];
        (double width, double height) = SizeOf(args);
        int tab = ValueAfter(args, "--tab") is string number ? int.Parse(number, CultureInfo.InvariantCulture) : 0;
        bool rewind = args.Contains("--rewind");
        bool consignes = args.Contains("--consignes");
        if (args.Contains("--dark") && Application.Current is Application application)
        {
            // The phone's look: dark whatever the system's mode.
            application.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Dark;
        }
        int ticks = 0;
        DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: Window window } desktop)
            {
                return;
            }
            ticks++;
            if (ticks == 1)
            {
                window.Width = width;
                window.Height = height;
            }
            if (ticks == 4 && tab > 0)
            {
                Button? button = window.GetVisualDescendants().OfType<Button>().Where(candidate => candidate.Content is DockPanel).Skip(tab - 1).FirstOrDefault();
                button?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (ticks == 7 && rewind)
            {
                // "/rewind" never leaves the app: it opens the dialog, the one to look at.
                TextBox? field = window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(candidate => candidate.AcceptsReturn);
                Button? send = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate => AutomationProperties.GetName(candidate) == "Envoyer");
                if (field is not null && send is not null)
                {
                    field.Text = "/rewind";
                    send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }
            }
            if (ticks == 7 && consignes)
            {
                Button? open = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate => candidate.Content is string text && text.StartsWith("Consignes", StringComparison.Ordinal));
                open?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (ticks == 9)
            {
                timer.Stop();
                PixelSize size = new((int)window.Bounds.Width, (int)window.Bounds.Height);
                using RenderTargetBitmap bitmap = new(size);
                bitmap.Render(window);
                bitmap.Save(path, new PngBitmapEncoderOptions());
                desktop.Shutdown();
            }
        };
        timer.Start();
    }

    private static (double Width, double Height) SizeOf(string[] args)
    {
        string[] parts = (ValueAfter(args, "--size") ?? "1200x860").Split('x');
        return (double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    private static string? ValueAfter(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && args.Length > index + 1 ? args[index + 1] : null;
    }
}
