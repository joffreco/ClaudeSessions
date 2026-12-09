using System;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The shape of Conversations, shared by every view: a spacing grid of 4, three corner radii, a scale of text sizes,
/// and the styles that give its controls one look over the Fluent theme. Colors stay in <see cref="Palette"/>.
/// </summary>
internal static class Look
{
    /// <summary>The class of a round button that shows only an icon (<see cref="Icons.Button"/>).</summary>
    public const string IconButton = "icon";

    /// <summary>The class of the round button that sends, in the accent color.</summary>
    public const string SendButton = "send";

    /// <summary>The class of a button drawn as a link, without a background until pointed at.</summary>
    public const string TextButton = "text";

    /// <summary>The class of a field without its own frame, drawn inside a shape that holds it.</summary>
    public const string BareField = "bare";

    /// <summary>The class of a shape standing for content being read (<see cref="EntryView.Skeleton"/>).</summary>
    public const string Skeleton = "skeleton";

    /// <summary>The class of a <see cref="Spinner"/>, turning once a second.</summary>
    public const string Spin = "spin";

    /// <summary>The class of an entry that has just come in the conversation, which fades in once.</summary>
    public const string Arriving = "arriving";

    /// <summary>
    /// Gets a value indicating whether the view runs on a computer, where it takes the look of the former WPF app:
    /// denser, with a mouse and a keyboard; on a phone it keeps rows sized for a finger.
    /// </summary>
    public static bool IsDesktop => !OperatingSystem.IsAndroid();

    public const double Space1 = 4;
    public const double Space2 = 8;
    public const double Space3 = 12;
    public const double Space4 = 16;

    public const double RadiusSmall = 6;
    public const double RadiusMedium = 12;
    public const double RadiusLarge = 22;

    public const double TitleSize = 17;
    public const double BodySize = 15;
    public const double SmallSize = 13;
    public const double CaptionSize = 12;

    /// <summary>The side of an icon button, a finger's width on a phone.</summary>
    public const double TouchSize = 44;

    /// <summary>The styles, added after the Fluent theme so that they take precedence over it.</summary>
    /// <returns>The styles.</returns>
    public static Styles Styles()
    {
        Styles styles =
        [
            new Style(x => x.OfType<Button>().Class(IconButton))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, Brushes.Transparent),
                    new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                    new Setter(Layoutable.WidthProperty, TouchSize),
                    new Setter(Layoutable.HeightProperty, TouchSize),
                    new Setter(Button.PaddingProperty, new Thickness(0)),
                    new Setter(Button.CornerRadiusProperty, new CornerRadius(TouchSize / 2)),
                    new Setter(Button.HorizontalContentAlignmentProperty, HorizontalAlignment.Center),
                    new Setter(Button.VerticalContentAlignmentProperty, VerticalAlignment.Center),
                    new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Center),
                },
            },
            new Style(x => x.OfType<Button>().Class(SendButton))
            {
                Setters =
                {
                    new Setter(Layoutable.WidthProperty, 36d),
                    new Setter(Layoutable.HeightProperty, 36d),
                    new Setter(Button.CornerRadiusProperty, new CornerRadius(18)),
                    new Setter(Layoutable.MarginProperty, new Thickness(Space1)),
                    new Setter(Layoutable.VerticalAlignmentProperty, VerticalAlignment.Bottom),
                },
            },
            new Style(x => x.OfType<Button>().Class(TextButton))
            {
                Setters =
                {
                    new Setter(Button.BackgroundProperty, Brushes.Transparent),
                    new Setter(Button.BorderThicknessProperty, new Thickness(0)),
                    new Setter(Button.PaddingProperty, new Thickness(Space2, Space1, Space2, Space1)),
                },
            },
        ];
        // A bare field keeps no frame of its own in any state: the shape around it shows the focus.
        foreach (string state in new[] { "", ":pointerover", ":focus", ":disabled" })
        {
            styles.Add(new Style(x => (state.Length == 0 ? x.OfType<TextBox>().Class(BareField) : x.OfType<TextBox>().Class(BareField).Class(state)).Template().OfType<Border>().Name("PART_BorderElement"))
            {
                Setters =
                {
                    new Setter(Border.BackgroundProperty, Brushes.Transparent),
                    new Setter(Border.BorderThicknessProperty, new Thickness(0)),
                },
            });
        }
        styles.Add(new Style(x => x.OfType<MenuFlyoutPresenter>())
        {
            Setters = { new Setter(MenuFlyoutPresenter.CornerRadiusProperty, new CornerRadius(RadiusMedium)) },
        });
        styles.Add(new Style(x => x.OfType<Spinner>().Class(Spin))
        {
            Animations =
            {
                new Animation
                {
                    Duration = TimeSpan.FromSeconds(1),
                    IterationCount = IterationCount.Infinite,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(RotateTransform.AngleProperty, 0d) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(RotateTransform.AngleProperty, 360d) } },
                    },
                },
            },
        });
        // The shapes standing for a conversation being read pulse slowly; the animation ends with the control.
        styles.Add(new Style(x => x.OfType<Border>().Class(Skeleton))
        {
            Animations =
            {
                new Animation
                {
                    Duration = TimeSpan.FromSeconds(0.9),
                    IterationCount = IterationCount.Infinite,
                    PlaybackDirection = PlaybackDirection.Alternate,
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0.45) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                    },
                },
            },
        });
        // A new message fades in once, instead of popping in: the animation runs when the class is added.
        styles.Add(new Style(x => x.OfType<Control>().Class(Arriving))
        {
            Animations =
            {
                new Animation
                {
                    Duration = TimeSpan.FromMilliseconds(220),
                    Easing = new Avalonia.Animation.Easings.CubicEaseOut(),
                    Children =
                    {
                        new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d) } },
                        new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
                    },
                },
            },
        });
        return styles;
    }
}
