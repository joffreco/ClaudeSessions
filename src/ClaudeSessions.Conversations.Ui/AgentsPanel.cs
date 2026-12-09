using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The subagents of the shown session, under the activity line, as the CLI lists them: one row per agent, a ring
/// while it runs, a filled dot once done, muted once stopped, its kind, what it does, its time and tokens. While
/// none runs, the last turn's agents fold under one line that opens them. A row opens the agent's conversation.
/// </summary>
internal sealed class AgentsPanel : StackPanel
{
    private readonly StackPanel _rows = new();
    private readonly TextBlock _folded = new() { FontSize = Look.CaptionSize, Cursor = new Cursor(StandardCursorType.Hand) };
    private bool _unfolded;
    private IReadOnlyList<AgentRun> _shown = [];

    /// <summary>Creates the panel, hidden until a session has agents.</summary>
    public AgentsPanel()
    {
        IsVisible = false;
        Margin = new Thickness(Look.IsDesktop ? 14 : Look.Space1, 0, 0, 6);
        _folded.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
        _folded.PointerPressed += (_, _) =>
        {
            _unfolded = !_unfolded;
            Draw();
        };
        Children.Add(_folded);
        Children.Add(_rows);
    }

    /// <summary>Shows the agents of the shown session.</summary>
    /// <param name="runs">The agents, as <c>AgentRuns.Of</c> lists them.</param>
    public void Show(IReadOnlyList<AgentRun> runs)
    {
        if (runs.SequenceEqual(_shown))
        {
            return;
        }
        _shown = runs;
        Draw();
    }

    /// <summary>Forgets the agents shown, when another tab is shown.</summary>
    public void Clear()
    {
        _shown = [];
        _unfolded = false;
        Draw();
    }

    private void Draw()
    {
        bool running = _shown.Any(run => run.State == AgentRunState.Running);
        IsVisible = _shown.Count > 0;
        _folded.IsVisible = !running && _shown.Count > 0;
        _folded.Text = Wording.AgentsFolded(_shown.Count, _unfolded);
        _rows.IsVisible = running || _unfolded;
        _rows.Children.Clear();
        foreach (AgentRun run in _shown)
        {
            _rows.Children.Add(Row(run));
        }
    }

    private static DockPanel Row(AgentRun run)
    {
        TextBlock mark = new()
        {
            Text = run.State == AgentRunState.Running ? "○" : "●",
            FontSize = Look.CaptionSize,
            Width = 16,
            VerticalAlignment = VerticalAlignment.Center,
        };
        mark.Paint(TextBlock.ForegroundProperty, run.State == AgentRunState.Done ? Palette.Success : Palette.Secondary);
        TextBlock line = new()
        {
            Text = Wording.AgentRow(run),
            FontSize = Look.CaptionSize,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        line.Paint(TextBlock.ForegroundProperty, run.State == AgentRunState.Stopped ? Palette.Tertiary : Palette.Secondary);
        DockPanel row = new() { Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, MinHeight = Look.IsDesktop ? 20 : Look.TouchSize };
        DockPanel.SetDock(mark, Dock.Left);
        row.Children.Add(mark);
        row.Children.Add(line);
        row.PointerPressed += (_, _) => row.RaiseEvent(new AgentLinkEventArgs(run.AgentId));
        ToolTip.SetTip(row, Wording.OpenAgent);
        return row;
    }
}
