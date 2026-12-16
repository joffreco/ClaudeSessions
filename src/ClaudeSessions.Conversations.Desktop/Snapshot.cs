using System.Collections.Generic;
using System;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// For development: <c>--snapshot &lt;png&gt; [--size &lt;w&gt;x&lt;h&gt;] [--tab &lt;n&gt;] [--dark] [--rewind] [--consignes]
/// [--drag &lt;x1,y1,x2,y2&gt;] [--away &lt;n&gt;,&lt;pixels&gt;]</c> sizes the window, selects the n-th tab, waits for the conversation, opens the rewind
/// dialog or the consignes, or drags the mouse between two points of the window, if asked, printing what the drag
/// selected, saves the window as an image and quits, so that a layout can be looked at without a screen, the phone's
/// width and dark look included.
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
        bool bench = args.Contains("--bench");
        double[]? drag = ValueAfter(args, "--drag")?.Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        double[]? away = ValueAfter(args, "--away")?.Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        int last = away is { Length: 2 } ? 14 : 9;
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
            if ((ticks == 4 || (ticks == 11 && away is { Length: 2 })) && tab > 0)
            {
                ClickTab(window, tab);
            }
            if (ticks == 7 && away is { Length: 2 } && Thread(window) is ScrollViewer thread)
            {
                thread.Offset = new Vector(0, Math.Max(0, thread.Offset.Y - away[1]));
                thread.UpdateLayout();
                Console.WriteLine($"[away] left at: {TopText(window, thread)}");
            }
            if (ticks == 8 && away is { Length: 2 })
            {
                ClickTab(window, (int)away[0]);
            }
            if (ticks == 13 && away is { Length: 2 } && Thread(window) is ScrollViewer back)
            {
                Console.WriteLine($"[away] back at: {TopText(window, back)}");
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
            if (ticks == 6 && bench && Menu(window) is (Button menuButton, MenuFlyout menu))
            {
                menu.ShowAt(menuButton);  // filled as it opens, once the services are there
            }
            if (ticks == 7 && bench && Menu(window) is (_, MenuFlyout opened))
            {
                MenuItem? entry = opened.Items.OfType<MenuItem>().FirstOrDefault(item => item.Header as string == "Banc d'avis");
                opened.Hide();
                entry?.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Console.WriteLine(entry is null ? "[bench] no Banc d'avis entry: the roots name no bench folder" : "[bench] opened");
            }
            if (ticks == 7 && consignes)
            {
                Button? open = window.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate => candidate.Content is string text && text.StartsWith("Consignes", StringComparison.Ordinal));
                open?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if (ticks == 8 && drag is { Length: 4 })
            {
                Drag(window, new Point(drag[0], drag[1]), new Point(drag[2], drag[3]));
            }
            if (ticks == last)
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

    private static void ClickTab(Window window, int tab)
    {
        Button? button = window.GetVisualDescendants().OfType<Button>().Where(candidate => candidate.Content is DockPanel).Skip(tab - 1).FirstOrDefault();
        button?.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }

    // The conversation's scroller: the tallest one holding texts.
    private static (Button, MenuFlyout)? Menu(Window window)
    {
        return window.GetVisualDescendants().OfType<Button>().FirstOrDefault(candidate => AutomationProperties.GetName(candidate) == "Menu" && candidate.IsEffectivelyVisible) is Button button
            && button.Flyout is MenuFlyout flyout ? (button, flyout) : null;
    }

    private static ScrollViewer? Thread(Window window)
    {
        return window.GetVisualDescendants().OfType<ScrollViewer>().Where(viewer => viewer.GetVisualDescendants().OfType<SelectableTextBlock>().Any()).MaxBy(viewer => viewer.Extent.Height);
    }

    // The start of the first text whose bottom is in sight, and where it sits.
    private static string TopText(Window window, ScrollViewer thread)
    {
        List<string> seen = [];
        foreach (SelectableTextBlock block in thread.GetVisualDescendants().OfType<SelectableTextBlock>().Where(block => block.IsEffectivelyVisible))
        {
            if (seen.Count < 3 && block.TranslatePoint(default, thread) is Point at && at.Y + block.Bounds.Height > 0)
            {
                string text = block.Inlines?.Text ?? block.Text ?? "";
                seen.Add($"y={at.Y:0} {text[..Math.Min(50, text.Length)].Replace('\n', ' ')}");
            }
        }
        return $"offset={thread.Offset.Y:0}/{thread.Extent.Height:0} | " + string.Join(" | ", seen);
    }

    // A left-button drag, as the mouse makes it: a press, moves by small steps, a release; then what each text took.
    private static void Drag(Window window, Point from, Point to)
    {
        Pointer pointer = new(Pointer.GetNextFreeId(), PointerType.Mouse, true);
        PointerPointProperties pressed = new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        PointerPointProperties moving = new(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other);
        PointerPointProperties released = new(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
        ulong time = 1;
        Interactive? Target(Point at) => (pointer.Captured ?? window.InputHitTest(at)) as Interactive;
        Target(from)?.RaiseEvent(new PointerPressedEventArgs(window, pointer, window, from, time++, pressed, KeyModifiers.None));
        const int Steps = 20;
        for (int step = 1; step <= Steps; step++)
        {
            Point at = from + ((to - from) * step / Steps);
            Target(at)?.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, window, pointer, window, at, time++, moving, KeyModifiers.None));
        }
        // The button held a moment at the end, as a hand does, so that a drag past the view scrolls it.
        DispatcherTimer.RunOnce(() =>
        {
            Target(to)?.RaiseEvent(new PointerReleasedEventArgs(window, pointer, window, to, time, released, KeyModifiers.None, MouseButton.Left));
            foreach (SelectableTextBlock block in window.GetVisualDescendants().OfType<SelectableTextBlock>().Where(block => block.SelectedText.Length > 0))
            {
                Console.WriteLine($"[drag] {block.SelectionStart}-{block.SelectionEnd}: {block.SelectedText.Replace('\n', ' ')}");
            }
        }, HoldAtEnd);
    }

    private static readonly TimeSpan HoldAtEnd = TimeSpan.FromMilliseconds(600);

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
