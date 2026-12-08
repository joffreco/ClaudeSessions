using System.Windows;
using System.Windows.Controls;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Windows.Views;

/// <summary>What a sleeping tab shows in place of its terminal: a short note and a button that wakes it.</summary>
internal sealed class SleepingPanel : StackPanel
{
    /// <summary>Note of a tab put to sleep because nobody used it for the chosen delay.</summary>
    private const string IdleNote = "Session en veille : l'onglet était inactif, sa mémoire est libérée.";

    /// <summary>Note of a tab put to sleep because its session ran an older Claude Code than the installed one.</summary>
    private const string OutdatedNote = "Session en veille : Claude Code a été mis à jour, l'onglet reprendra sur la nouvelle version.";

    /// <summary>Note of a tab the user put to sleep from the menu.</summary>
    private const string ManualNote = "Session en veille : mise en veille à la demande, sa mémoire est libérée.";

    /// <summary>Tells whether a dormant tab shows this panel: only a tab put to sleep, not one never started.</summary>
    /// <param name="reason">Why the tab has no process.</param>
    /// <returns>True when the tab was put to sleep.</returns>
    public static bool Explains(DormancyReason reason)
    {
        return reason != DormancyReason.NotStarted;
    }

    /// <summary>Creates the panel.</summary>
    /// <param name="reason">Why the tab sleeps.</param>
    /// <param name="wake">Wakes the tab: launches its session again, resumed.</param>
    public SleepingPanel(DormancyReason reason, System.Action wake)
    {
        string note = NoteFor(reason);
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        Children.Add(new TextBlock
        {
            Text = note,
            Foreground = ChromePalette.Text,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 12),
        });
        Button button = new() { Content = "Réveiller", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => wake();
        Children.Add(button);
    }

    private static string NoteFor(DormancyReason reason)
    {
        return reason switch
        {
            DormancyReason.Idle => IdleNote,
            DormancyReason.Outdated => OutdatedNote,
            _ => ManualNote,
        };
    }
}
