using System.Collections.Generic;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// The colors of Conversations, aligned on the terminals of ClaudeSessions: the near-black background and soft grey
/// text of Campbell in dark mode, the colors of One Half Light in light mode. Each entry overrides a Fluent brush key,
/// or names a brush of Conversations, with a color as 0xAARRGGBB; the values are plain so another UI can reuse them.
/// </summary>
internal static class Palette
{
    /// <summary>Key of the rule on the left of a final response.</summary>
    public const string AnswerRuleKey = "ConversationsAnswerRuleBrush";

    private static readonly Dictionary<string, uint> Dark = new()
    {
        ["ApplicationBackgroundBrush"] = 0xFF0C0C0C,
        ["SolidBackgroundFillColorBaseBrush"] = 0xFF0C0C0C,
        ["SolidBackgroundFillColorTertiaryBrush"] = 0xFF181818,
        ["TextFillColorPrimaryBrush"] = 0xFFCCCCCC,
        ["TextFillColorSecondaryBrush"] = 0xFF9A9A9A,
        ["TextFillColorTertiaryBrush"] = 0xFF767676,
        ["CardBackgroundFillColorDefaultBrush"] = 0xFF141414,
        ["CardBackgroundFillColorSecondaryBrush"] = 0xFF1C1C1C,
        ["CardStrokeColorDefaultBrush"] = 0xFF262626,
        ["SubtleFillColorSecondaryBrush"] = 0xFF1E1E1E,
        ["TextControlBackground"] = 0xFF141414,
        ["TextControlBackgroundPointerOver"] = 0xFF181818,
        ["TextControlBackgroundFocused"] = 0xFF101010,
        ["TextControlForeground"] = 0xFFCCCCCC,
        ["TextControlForegroundPointerOver"] = 0xFFCCCCCC,
        ["TextControlForegroundFocused"] = 0xFFCCCCCC,
        ["TextControlBorderBrush"] = 0xFF262626,
        [AnswerRuleKey] = 0x993A96DD,
    };

    private static readonly Dictionary<string, uint> Light = new()
    {
        ["ApplicationBackgroundBrush"] = 0xFFFAFAFA,
        ["SolidBackgroundFillColorBaseBrush"] = 0xFFFAFAFA,
        ["SolidBackgroundFillColorTertiaryBrush"] = 0xFFF0F0F0,
        ["TextFillColorPrimaryBrush"] = 0xFF383A42,
        ["TextFillColorSecondaryBrush"] = 0xFF5C5F69,
        ["TextFillColorTertiaryBrush"] = 0xFF8A8C94,
        ["CardBackgroundFillColorDefaultBrush"] = 0xFFF2F2F2,
        ["CardBackgroundFillColorSecondaryBrush"] = 0xFFECECEC,
        ["CardStrokeColorDefaultBrush"] = 0xFFE0E0E0,
        ["SubtleFillColorSecondaryBrush"] = 0xFFEAEAEA,
        ["TextControlBackground"] = 0xFFFFFFFF,
        ["TextControlBackgroundPointerOver"] = 0xFFF5F5F5,
        ["TextControlBackgroundFocused"] = 0xFFFFFFFF,
        ["TextControlForeground"] = 0xFF383A42,
        ["TextControlForegroundPointerOver"] = 0xFF383A42,
        ["TextControlForegroundFocused"] = 0xFF383A42,
        ["TextControlBorderBrush"] = 0xFFE0E0E0,
        [AnswerRuleKey] = 0x990184BC,
    };

    /// <summary>The colors of the light or the dark mode.</summary>
    /// <param name="dark">True for the dark mode.</param>
    /// <returns>The colors as 0xAARRGGBB, by resource key.</returns>
    public static IReadOnlyDictionary<string, uint> Of(bool dark)
    {
        return dark ? Dark : Light;
    }
}
