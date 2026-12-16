using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The word shown for a moment at the bottom of the conversation after Ctrl+C: « Copié », or that the clipboard
/// refused. The mouse goes through it.
/// </summary>
internal sealed class CopyNotice : Border
{
    private static readonly TimeSpan Shown = TimeSpan.FromSeconds(2);

    private readonly TextBlock _word = new() { FontSize = Look.SmallSize };
    private readonly DispatcherTimer _hiding = new() { Interval = Shown };

    /// <summary>Creates the notice, hidden.</summary>
    public CopyNotice()
    {
        Child = _word;
        IsVisible = false;
        IsHitTestVisible = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 0, Look.Space3);
        Padding = new Thickness(Look.Space3, Look.Space1 + 2, Look.Space3, Look.Space1 + 2);
        CornerRadius = new CornerRadius(Look.RadiusMedium);
        BorderThickness = new Thickness(1);
        this.Paint(BackgroundProperty, Palette.Bubble).Paint(BorderBrushProperty, Palette.Stroke);
        _hiding.Tick += (_, _) =>
        {
            _hiding.Stop();
            IsVisible = false;
        };
    }

    /// <summary>Shows what became of a copy, then hides by itself.</summary>
    /// <param name="copied">Whether the clipboard took the text.</param>
    public void Show(bool copied)
    {
        _word.Text = Wording.Copied(copied);
        IsVisible = true;
        _hiding.Stop();
        _hiding.Start();
    }
}
