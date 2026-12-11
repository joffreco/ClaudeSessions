using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The colors of Conversations, those of the ClaudeSessions terminals: the near-black background and soft grey text
/// of Campbell in dark mode, those of One Half Light in light mode. Controls take them by key, so they follow the
/// system's mode as it changes.
/// </summary>
internal static class Palette
{
    public const string Background = "ConversationsBackground";
    public const string Text = "ConversationsText";
    public const string Secondary = "ConversationsSecondary";
    public const string Tertiary = "ConversationsTertiary";
    public const string Card = "ConversationsCard";
    public const string Bubble = "ConversationsBubble";
    public const string Stroke = "ConversationsStroke";
    public const string Subtle = "ConversationsSubtle";
    public const string AnswerRule = "ConversationsAnswerRule";
    public const string Accent = "ConversationsAccent";
    public const string Success = "ConversationsSuccess";
    public const string Critical = "ConversationsCritical";
    public const string Finished = "ConversationsFinished";
    public const string Approval = "ConversationsApproval";
    public const string Strong = "ConversationsStrong";
    public const string Heading = "ConversationsHeading";
    public const string InlineCode = "ConversationsInlineCode";
    public const string InlineCodeBackground = "ConversationsInlineCodeBackground";
    public const string UserBubble = "ConversationsUserBubble";
    public const string ToolCommand = "ConversationsToolCommand";
    public const string ToolEdit = "ConversationsToolEdit";
    public const string ToolRead = "ConversationsToolRead";
    public const string ToolAgent = "ConversationsToolAgent";

    /// <summary>Font of code.</summary>
    public static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, Menlo, monospace");

    /// <summary>Font size of the body text.</summary>
    public const double BodySize = 15;

    /// <summary>Font size of code and of secondary text.</summary>
    public const double CodeSize = 13;

    // Three levels of surface over the background (card, bubble, subtle), one accent kept for what acts, and
    // muted signal colors. Each line names its color in plain words, as a person describing the screen would, so
    // that a search for "yellow" or "white" lands here.
    private static readonly Dictionary<string, uint> Dark = new()
    {
        [Background] = 0xFF0C0C0C, // near black
        [Text] = 0xFFE6E6E6, // body text: light grey, reads as white (soft grey #CCCCCC on a computer, below)
        [Secondary] = 0xFFA3A3A3, // mid grey
        [Tertiary] = 0xFF737373, // dim grey
        [Card] = 0xFF131313, // near black
        [Bubble] = 0xFF1E1E1E, // dark grey
        [Stroke] = 0xFF2A2A2A, // dark grey
        [Subtle] = 0xFF262626, // dark grey
        [AnswerRule] = 0x994C8DF6, // translucent blue
        [Accent] = 0xFF4C8DF6, // blue
        [Success] = 0xFF3FB950, // green
        [Critical] = 0xFFF85149, // red
        [Finished] = 0x333FB950, // faint green
        [Approval] = 0x66F7931E, // translucent orange
        [Strong] = 0xFF79B8FF, // bold text: light blue
        [Heading] = 0xFF58A6FF, // headings: blue
        [InlineCode] = 0xFFE3A86B, // inline code: amber orange, often called yellow
        [InlineCodeBackground] = 0xFF1E1E1E, // dark grey
        [UserBubble] = 0xFF1A2433, // dark navy blue
        [ToolCommand] = 0xFFC297FF, // Bash lines: violet, purple
        [ToolEdit] = 0xFFE3A86B, // Edit and Write lines: amber orange, often called yellow
        [ToolRead] = 0xFF56D4DD, // Read and Grep lines: cyan, turquoise
        [ToolAgent] = 0xFF3FB950, // agent lines: green
    };

    private static readonly Dictionary<string, uint> Light = new()
    {
        [Background] = 0xFFFAFAFA,
        [Text] = 0xFF1F2328,
        [Secondary] = 0xFF59636E,
        [Tertiary] = 0xFF8C959F,
        [Card] = 0xFFF3F3F3,
        [Bubble] = 0xFFECECEC,
        [Stroke] = 0xFFDEDEDE,
        [Subtle] = 0xFFE6E6E6,
        [AnswerRule] = 0x992563EB,
        [Accent] = 0xFF2563EB,
        [Success] = 0xFF1A7F37,
        [Critical] = 0xFFCF222E,
        [Finished] = 0x331A7F37,
        [Approval] = 0x66F7931E,
        [Strong] = 0xFF0550AE,
        [Heading] = 0xFF033D8B,
        [InlineCode] = 0xFF953800,
        [InlineCodeBackground] = 0xFFEAEAEA,
        [UserBubble] = 0xFFE3ECF8,
        [ToolCommand] = 0xFF8250DF,
        [ToolEdit] = 0xFF953800,
        [ToolRead] = 0xFF1B7C83,
        [ToolAgent] = 0xFF1A7F37,
    };

    // On a computer, the colors of the former WPF app (its Views/Palette.cs), which kept the stock Fluent roles: softer
    // text, the Windows green for an idle tab and a stronger green for a finished one.
    private static readonly Dictionary<string, uint> DesktopDark = new()
    {
        [Text] = 0xFFCCCCCC, // body text on a computer: soft grey, reads as white
        [Secondary] = 0xFF9A9A9A,
        [Tertiary] = 0xFF767676,
        [Card] = 0xFF141414,
        [Bubble] = 0xFF1C1C1C,
        [Stroke] = 0xFF262626,
        [Subtle] = 0xFF1E1E1E,
        [AnswerRule] = 0x993A96DD,
        [Success] = 0xFF16C60C,
        [Finished] = 0x5516C60C,
    };

    private static readonly Dictionary<string, uint> DesktopLight = new()
    {
        [Text] = 0xFF383A42,
        [Secondary] = 0xFF5C5F69,
        [Tertiary] = 0xFF8A8C94,
        [Card] = 0xFFF2F2F2,
        [Bubble] = 0xFFECECEC,
        [Stroke] = 0xFFE0E0E0,
        [Subtle] = 0xFFEAEAEA,
        [AnswerRule] = 0x990184BC,
        [Success] = 0xFF16C60C,
        [Finished] = 0x5516C60C,
    };

    // The resources of the Fluent theme that its controls draw with, given the colors above, so that buttons,
    // fields and menus share them without a style on each.
    private static readonly (string Fluent, string Ours)[] FluentColors =
    [
        ("ButtonBackground", Subtle),
        ("ButtonBackgroundPointerOver", Stroke),
        ("ButtonBackgroundPressed", Bubble),
        ("ButtonForeground", Text),
        ("ButtonForegroundPointerOver", Text),
        ("ButtonForegroundPressed", Text),
        ("ButtonForegroundDisabled", Tertiary),
        ("AccentButtonBackground", Accent),
        ("AccentButtonBackgroundDisabled", Subtle),
        ("AccentButtonForegroundDisabled", Tertiary),
        ("TextControlBackground", Bubble),
        ("TextControlBackgroundPointerOver", Bubble),
        ("TextControlBackgroundFocused", Bubble),
        ("TextControlBorderBrush", Stroke),
        ("TextControlBorderBrushPointerOver", Stroke),
        ("TextControlBorderBrushFocused", Accent),
        ("TextControlForeground", Text),
        ("TextControlForegroundPointerOver", Text),
        ("TextControlForegroundFocused", Text),
        ("TextControlPlaceholderForeground", Tertiary),
        ("TextControlPlaceholderForegroundPointerOver", Tertiary),
        ("TextControlPlaceholderForegroundFocused", Tertiary),
        ("MenuFlyoutPresenterBackground", Bubble),
        ("MenuFlyoutPresenterBorderBrush", Stroke),
        ("FlyoutPresenterBackground", Bubble),
        ("FlyoutBorderThemeBrush", Stroke),
    ];

    // The accent button's states and text, which have no color of their own above.
    private static readonly Dictionary<string, uint> DarkAccentStates = new()
    {
        ["AccentButtonBackgroundPointerOver"] = 0xFF6AA1F8,
        ["AccentButtonBackgroundPressed"] = 0xFF3B7BE0,
        ["AccentButtonForeground"] = 0xFFFFFFFF,
        ["AccentButtonForegroundPointerOver"] = 0xFFFFFFFF,
        ["AccentButtonForegroundPressed"] = 0xFFFFFFFF,
        ["ButtonBorderBrush"] = 0x00000000,
        ["ButtonBorderBrushPointerOver"] = 0x00000000,
        ["ButtonBorderBrushPressed"] = 0x00000000,
        ["ButtonBorderBrushDisabled"] = 0x00000000,
        ["AccentButtonBorderBrush"] = 0x00000000,
        ["AccentButtonBorderBrushPointerOver"] = 0x00000000,
        ["AccentButtonBorderBrushPressed"] = 0x00000000,
    };

    private static readonly Dictionary<string, uint> LightAccentStates = new(DarkAccentStates)
    {
        ["AccentButtonBackgroundPointerOver"] = 0xFF3B76EE,
        ["AccentButtonBackgroundPressed"] = 0xFF1D4FC4,
    };

    /// <summary>Puts the colors of both modes in an application's resources.</summary>
    /// <param name="resources">The application's resources.</param>
    public static void AddTo(IResourceDictionary resources)
    {
        // On a phone's OLED screen, true black turns the pixels off; cards and bubbles stay a shade lighter.
        Dictionary<string, uint> dark = new(Dark);
        Dictionary<string, uint> light = new(Light);
        if (OperatingSystem.IsAndroid())
        {
            dark[Background] = 0xFF000000;
        }
        else
        {
            Override(dark, DesktopDark);
            Override(light, DesktopLight);
        }
        resources.ThemeDictionaries[ThemeVariant.Dark] = DictionaryOf(dark, DarkAccentStates);
        resources.ThemeDictionaries[ThemeVariant.Light] = DictionaryOf(light, LightAccentStates);
        resources["ControlCornerRadius"] = new CornerRadius(Look.RadiusSmall + 4);
        resources["OverlayCornerRadius"] = new CornerRadius(Look.RadiusMedium);
    }

    private static void Override(Dictionary<string, uint> colors, Dictionary<string, uint> overrides)
    {
        foreach ((string key, uint color) in overrides)
        {
            colors[key] = color;
        }
    }

    /// <summary>Binds a property of a control to one of the colors, so that it follows the mode.</summary>
    /// <typeparam name="T">The control's type.</typeparam>
    /// <param name="control">The control.</param>
    /// <param name="property">A brush property, such as Foreground or Background.</param>
    /// <param name="key">One of the keys of this class.</param>
    /// <returns>The control.</returns>
    public static T Paint<T>(this T control, AvaloniaProperty property, string key)
        where T : Control
    {
        control.Bind(property, control.GetResourceObservable(key));
        return control;
    }

    private static ResourceDictionary DictionaryOf(Dictionary<string, uint> colors, Dictionary<string, uint> accentStates)
    {
        ResourceDictionary dictionary = [];
        foreach ((string key, uint color) in colors)
        {
            dictionary[key] = new ImmutableSolidColorBrush(Color.FromUInt32(color));
        }
        foreach ((string fluent, string ours) in FluentColors)
        {
            dictionary[fluent] = dictionary[ours];
        }
        foreach ((string key, uint color) in accentStates)
        {
            dictionary[key] = new ImmutableSolidColorBrush(Color.FromUInt32(color));
        }
        return dictionary;
    }
}
