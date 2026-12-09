using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// A dialog drawn over the view, built the same way on the phone and the computer: a sheet rising from the bottom
/// on a narrow view, a card in the middle of a wide one, over the view dimmed. A title, a body, the actions at the
/// bottom right. A touch outside or Escape dismisses it.
/// </summary>
internal sealed class Sheet
{
    private const double WideFrom = 600;
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(150);

    private readonly Grid _host;
    private readonly Border _scrim;

    private Sheet(Grid host, Border scrim)
    {
        _host = host;
        _scrim = scrim;
    }

    /// <summary>Opens a dialog over the host.</summary>
    /// <param name="host">The grid the dialog is drawn over, whole.</param>
    /// <param name="title">The title, short.</param>
    /// <param name="body">What the dialog holds between its title and its actions.</param>
    /// <param name="actions">The buttons at the bottom, the main one first.</param>
    /// <param name="maxWidth">The width of the card on a wide view.</param>
    /// <param name="dismissed">Called after a touch outside or Escape has closed it.</param>
    /// <returns>The dialog, to close.</returns>
    public static Sheet Open(Grid host, string title, Control body, IReadOnlyList<Button> actions, double maxWidth, Action dismissed)
    {
        bool wide = host.Bounds.Width >= WideFrom;
        StackPanel content = new();
        if (!wide)
        {
            // The grip of a sheet, as on the phone's own.
            content.Children.Add(new Border
            {
                Width = 36,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, Look.Space3),
            }.Paint(Border.BackgroundProperty, Palette.Stroke));
        }
        content.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = Look.TitleSize,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, Look.Space2),
        });
        content.Children.Add(body);
        if (actions.Count == 0)
        {
            // A list of choices closes on a choice or a touch outside, as the phone's own sheets do.
            body.Margin = new Thickness(body.Margin.Left, body.Margin.Top, body.Margin.Right, Look.Space2);
        }
        WrapPanel buttons = new() { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Look.Space4, 0, 0) };
        foreach (Button action in actions)
        {
            action.Margin = new Thickness(Look.Space2, 0, 0, Look.Space2);
            buttons.Children.Add(action);
        }
        content.Children.Add(buttons);
        Border card = new Border
        {
            Child = new ScrollViewer { Content = content },
            MaxWidth = wide ? maxWidth : double.PositiveInfinity,
            Margin = wide ? new Thickness(Look.Space4) : default,
            Padding = new Thickness(20, wide ? 20 : Look.Space3, 20, Look.Space3),
            CornerRadius = wide ? new CornerRadius(Look.RadiusMedium) : new CornerRadius(Look.RadiusLarge, Look.RadiusLarge, 0, 0),
            BorderThickness = wide ? new Thickness(1) : new Thickness(0, 1, 0, 0),
            VerticalAlignment = wide ? VerticalAlignment.Center : VerticalAlignment.Bottom,
            RenderTransform = TransformOperations.Parse(wide ? "scale(0.96)" : "translateY(48px)"),
            Transitions = [new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Duration, Easing = new CubicEaseOut() }],
        }.Paint(Border.BackgroundProperty, Palette.Card).Paint(Border.BorderBrushProperty, Palette.Stroke);
        if (host.Bounds.Height > 0)
        {
            card.MaxHeight = host.Bounds.Height * (wide ? 0.9 : 0.85);
        }
        Border scrim = new()
        {
            Child = card,
            Background = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
            Opacity = 0,
            Transitions = [new DoubleTransition { Property = Visual.OpacityProperty, Duration = Duration }],
        };
        Sheet sheet = new(host, scrim);

        void Dismiss()
        {
            if (sheet.Close())
            {
                dismissed();
            }
        }

        scrim.PointerPressed += (_, e) =>
        {
            if (ReferenceEquals(e.Source, scrim))
            {
                Dismiss();
            }
        };
        scrim.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Dismiss();
            }
        };
        Grid.SetColumnSpan(scrim, Math.Max(1, host.ColumnDefinitions.Count));
        Grid.SetRowSpan(scrim, Math.Max(1, host.RowDefinitions.Count));
        host.Children.Add(scrim);
        // Once drawn at its start, so that the transitions run.
        Dispatcher.UIThread.Post(() =>
        {
            scrim.Opacity = 1;
            card.RenderTransform = TransformOperations.Parse(wide ? "scale(1)" : "translateY(0px)");
        }, DispatcherPriority.Background);
        return sheet;
    }

    /// <summary>Closes the dialog.</summary>
    /// <returns>Whether it was still open.</returns>
    public bool Close()
    {
        return _host.Children.Remove(_scrim);
    }
}
