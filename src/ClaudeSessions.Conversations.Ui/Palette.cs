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

    /// <summary>Font of code.</summary>
    public static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas, Menlo, monospace");

    /// <summary>Font size of the body text.</summary>
    public const double BodySize = 15;

    /// <summary>Font size of code and of secondary text.</summary>
    public const double CodeSize = 13;

    private static readonly Dictionary<string, uint> Dark = new()
    {
        [Background] = 0xFF0C0C0C,
        [Text] = 0xFFCCCCCC,
        [Secondary] = 0xFF9A9A9A,
        [Tertiary] = 0xFF767676,
        [Card] = 0xFF141414,
        [Bubble] = 0xFF1C1C1C,
        [Stroke] = 0xFF262626,
        [Subtle] = 0xFF1E1E1E,
        [AnswerRule] = 0x993A96DD,
        [Accent] = 0xFF3A96DD,
        [Success] = 0xFF16C60C,
        [Critical] = 0xFFE74856,
        [Finished] = 0x3316C60C,
        [Approval] = 0x66F7931E,
    };

    private static readonly Dictionary<string, uint> Light = new()
    {
        [Background] = 0xFFFAFAFA,
        [Text] = 0xFF383A42,
        [Secondary] = 0xFF5C5F69,
        [Tertiary] = 0xFF8A8C94,
        [Card] = 0xFFF2F2F2,
        [Bubble] = 0xFFECECEC,
        [Stroke] = 0xFFE0E0E0,
        [Subtle] = 0xFFEAEAEA,
        [AnswerRule] = 0x990184BC,
        [Accent] = 0xFF0184BC,
        [Success] = 0xFF50A14F,
        [Critical] = 0xFFE45649,
        [Finished] = 0x3350A14F,
        [Approval] = 0x66F7931E,
    };

    /// <summary>Puts the colors of both modes in an application's resources.</summary>
    /// <param name="resources">The application's resources.</param>
    public static void AddTo(IResourceDictionary resources)
    {
        // On a phone's OLED screen, true black turns the pixels off; cards and bubbles stay a shade lighter.
        Dictionary<string, uint> dark = new(Dark);
        if (OperatingSystem.IsAndroid())
        {
            dark[Background] = 0xFF000000;
        }
        resources.ThemeDictionaries[ThemeVariant.Dark] = DictionaryOf(dark);
        resources.ThemeDictionaries[ThemeVariant.Light] = DictionaryOf(Light);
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

    private static ResourceDictionary DictionaryOf(Dictionary<string, uint> colors)
    {
        ResourceDictionary dictionary = [];
        foreach ((string key, uint color) in colors)
        {
            dictionary[key] = new ImmutableSolidColorBrush(Color.FromUInt32(color));
        }
        return dictionary;
    }
}
