using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using ClaudeSessions.Adapters.Consignes;
using ClaudeSessions.Adapters.Consignes.Markdown;
using ClaudeSessions.Core.Consignes.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The consignes of the selected tab, above the messages: their list on the left, under the name of their tab when
/// there are several; the one chosen on the right, its tasks to tick, its fields to send, its sections to fold, its archive.
/// The list is drawn again only when what it shows changed, and the consigne only when it was deposited again.
/// </summary>
internal sealed class ConsignesPanel : DockPanel
{
    private readonly ConsigneDesk _desk;
    private readonly Grid _dialogHost;
    private readonly Action _changed;
    private readonly TextBlock _subtitle = new() { FontSize = Look.CaptionSize, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly StackPanel _list = new() { Margin = new Thickness(0, 0, Look.Space2, Look.Space2) };
    private readonly ScrollViewer _detail = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly Dictionary<ConsigneKey, Button> _rows = [];
    private IReadOnlyList<TabGroup> _groups = [];
    private string _shape = "";
    private ConsigneKey? _selected;
    private DateTimeOffset _shownUpdate;

    /// <summary>Creates the panel.</summary>
    /// <param name="desk">What reads the consignes and keeps the reading state.</param>
    /// <param name="dialogHost">Where a failure is told.</param>
    /// <param name="changed">Called when the reading state changed here, such as a consigne opened, so that the count is shown again.</param>
    public ConsignesPanel(ConsigneDesk desk, Grid dialogHost, Action changed)
    {
        _desk = desk;
        _dialogHost = dialogHost;
        _changed = changed;
        DockPanel head = new() { Margin = new Thickness(Look.Space4, Look.Space2, Look.Space2, Look.Space2) };
        StackPanel titles = new() { Orientation = Orientation.Horizontal, Spacing = Look.Space2, VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(new TextBlock { Text = "Consignes", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        titles.Children.Add(_subtitle.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
        head.Children.Add(titles);
        SetDock(head, Dock.Top);
        Children.Add(head);
        Grid body = new() { ColumnDefinitions = new ColumnDefinitions("240,Auto,*"), Margin = new Thickness(Look.Space2, 0, 0, 0) };
        body.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Border rule = new Border { Width = 1, Margin = new Thickness(0, 0, 0, Look.Space2) }.Paint(Border.BackgroundProperty, Palette.Stroke);
        Grid.SetColumn(rule, 1);
        body.Children.Add(rule);
        _detail.Padding = new Thickness(Look.Space4, 0, Look.Space4, Look.Space2);
        Grid.SetColumn(_detail, 2);
        body.Children.Add(_detail);
        Children.Add(body);
        this.Paint(BackgroundProperty, Palette.Card);
    }

    /// <summary>The number of consignes changed since the user last opened them.</summary>
    /// <param name="groups">The groups.</param>
    /// <returns>The count.</returns>
    public static int UnreadOf(IReadOnlyList<TabGroup> groups)
    {
        return groups.Sum(group => group.UnreadCount);
    }

    /// <summary>
    /// Shows consignes: the list again when it changed, the consigne shown again when it was deposited again, and
    /// the first unread one, or else the latest, when none is chosen.
    /// </summary>
    /// <param name="groups">The consignes, grouped by tab.</param>
    /// <param name="source">What they belong to, such as the tab's title, written beside « Consignes ».</param>
    public void Show(IReadOnlyList<TabGroup> groups, string source)
    {
        _groups = groups;
        _subtitle.Text = source;
        string shape = ShapeOf(groups);
        if (shape != _shape)
        {
            _shape = shape;
            Rebuild();
        }
        Consigne? chosen = _selected is ConsigneKey key ? Find(key) : null;
        chosen ??= groups.SelectMany(group => group.Consignes.Where(consigne => group.Unread.Contains(consigne.Key))).FirstOrDefault()
            ?? groups.SelectMany(group => group.Consignes).OrderByDescending(consigne => consigne.Updated).FirstOrDefault();
        if (chosen is null)
        {
            _selected = null;
            _detail.Content = new TextBlock { Text = "Aucune consigne pour cet onglet.", Margin = new Thickness(0, Look.Space4, 0, 0), TextWrapping = TextWrapping.Wrap }.Paint(TextBlock.ForegroundProperty, Palette.Secondary);
            return;
        }
        if (chosen.Key != _selected || chosen.Updated != _shownUpdate)
        {
            Open(chosen);
        }
    }

    private Consigne? Find(ConsigneKey key)
    {
        return _groups.SelectMany(group => group.Consignes).FirstOrDefault(consigne => consigne.Key == key);
    }

    private void Rebuild()
    {
        _list.Children.Clear();
        _rows.Clear();
        foreach (TabGroup group in _groups)
        {
            // The tab's name heads its consignes only when the list holds several tabs.
            if (_groups.Count > 1)
            {
                string label = group.UnreadCount > 0 ? $"{group.Label}  ({group.UnreadCount})" : group.Label;
                _list.Children.Add(new TextBlock
                {
                    Text = label,
                    FontSize = Look.CaptionSize,
                    FontWeight = FontWeight.SemiBold,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    Margin = new Thickness(Look.Space2, Look.Space3, 0, Look.Space1),
                }.Paint(TextBlock.ForegroundProperty, Palette.Secondary));
            }
            foreach (Consigne consigne in group.Consignes)
            {
                Button row = RowOf(consigne, group.Unread.Contains(consigne.Key));
                _rows[consigne.Key] = row;
                _list.Children.Add(row);
            }
        }
        PaintSelection();
    }

    private Button RowOf(Consigne consigne, bool unread)
    {
        Border dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = unread ? 1 : 0 }
            .Paint(Border.BackgroundProperty, Palette.Accent);
        TextBlock title = new() { Text = consigne.Title, FontWeight = unread ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        StackPanel detail = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        detail.Children.Add(new TextBlock { Text = TimeOf(consigne.Updated), FontSize = Look.CaptionSize }.Paint(TextBlock.ForegroundProperty, Palette.Tertiary));
        if (consigne.Status == ConsigneStatus.InReview)
        {
            detail.Children.Add(new TextBlock { Text = "en révision", FontSize = Look.CaptionSize }.Paint(TextBlock.ForegroundProperty, Palette.Approval));
        }
        StackPanel lines = new() { Children = { title, detail } };
        DockPanel content = new();
        SetDock(dot, Dock.Left);
        content.Children.Add(dot);
        content.Children.Add(lines);
        Button row = new()
        {
            Content = content,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(Look.Space2, 6, Look.Space2, 6),
            CornerRadius = new CornerRadius(Look.RadiusSmall),
        };
        row.Classes.Add(Look.TextButton);
        ToolTip.SetTip(row, consigne.Title);
        row.Click += (_, _) => Open(consigne);
        return row;
    }

    private void PaintSelection()
    {
        foreach ((ConsigneKey key, Button row) in _rows)
        {
            if (key == _selected)
            {
                row.Paint(BackgroundProperty, Palette.Subtle);
            }
            else
            {
                row.ClearValue(BackgroundProperty);
            }
        }
    }

    // Shows a consigne, keeping the place read when it is the same one deposited again, and marks it read.
    private void Open(Consigne consigne)
    {
        double offset = consigne.Key == _selected ? _detail.Offset.Y : 0;
        _selected = consigne.Key;
        _shownUpdate = consigne.Updated;
        TabGroup? group = _groups.FirstOrDefault(found => found.Folder == consigne.Key.Folder);
        StackPanel page = new() { Margin = new Thickness(0, Look.Space2, 0, 0) };
        page.Children.Add(HeaderOf(consigne, group));
        page.Children.Add(MarkdownView.Of(consigne.Body, new ShownActions(this, consigne.Key)));
        _detail.Content = page;
        if (offset > 0)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _detail.Offset = new Vector(0, offset), Avalonia.Threading.DispatcherPriority.Background);
        }
        PaintSelection();
        if (_desk.Open(consigne))
        {
            _changed();
        }
    }

    private Grid HeaderOf(Consigne consigne, TabGroup? group)
    {
        Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, Look.Space2) };
        StackPanel titles = new();
        titles.Children.Add(new SelectableTextBlock { Text = consigne.Title, FontSize = 18, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
        string status = consigne.Status == ConsigneStatus.InReview ? "en révision — ne pas exécuter" : "prête";
        titles.Children.Add(new TextBlock
        {
            Text = $"{group?.Label ?? consigne.TabTitle} · {status} · mise à jour {TimeOf(consigne.Updated)}",
            FontSize = Look.CaptionSize,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        }.Paint(TextBlock.ForegroundProperty, consigne.Status == ConsigneStatus.InReview ? Palette.Approval : Palette.Secondary));
        header.Children.Add(titles);
        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(Look.Space2, 0, 0, 0) };
        if (OperatingSystem.IsWindows())
        {
            Button folder = new() { Content = "Ouvrir le dossier", Padding = new Thickness(10, 4, 10, 4) };
            folder.Click += (_, _) => _desk.OpenFolder(consigne.Key.Folder);
            actions.Children.Add(folder);
        }
        Button archive = new() { Content = "Archiver", Padding = new Thickness(10, 4, 10, 4) };
        ToolTip.SetTip(archive, "Range la consigne dans les archives ; elle quitte la liste");
        archive.Click += async (_, _) => await ArchiveAsync(consigne).ConfigureAwait(true);
        actions.Children.Add(archive);
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        return header;
    }

    private async Task ArchiveAsync(Consigne consigne)
    {
        if (await _desk.ArchiveAsync(consigne.Key).ConfigureAwait(true) is string failure)
        {
            await ConfirmDialog.TellAsync(_dialogHost, "Archivage impossible", failure).ConfigureAwait(true);
            return;
        }
        _selected = null;
        _changed();
    }

    private void Tell(string title, string failure)
    {
        _ = ConfirmDialog.TellAsync(_dialogHost, title, failure);
    }

    private static string TimeOf(DateTimeOffset moment)
    {
        DateTime local = moment.LocalDateTime;
        return local.Date == DateTime.Today ? local.ToString("HH:mm", CultureInfo.CurrentCulture) : local.ToString("d MMM HH:mm", CultureInfo.CurrentCulture);
    }

    private static string ShapeOf(IReadOnlyList<TabGroup> groups)
    {
        return string.Join('\n', groups.Select(group =>
            $"{group.Folder}\t{group.Label}\t{group.UnreadCount}\t"
            + string.Join(';', group.Consignes.Select(consigne => $"{consigne.Key.Id},{consigne.Updated.UtcTicks},{consigne.Status},{consigne.Title},{group.Unread.Contains(consigne.Key)}"))));
    }

    // The actions on the consigne shown, each failure told in a dialog.
    private sealed class ShownActions(ConsignesPanel panel, ConsigneKey key) : IConsigneActions
    {
        public bool IsTicked(int index)
        {
            return panel._desk.State.IsTicked(key, index);
        }

        public bool Tick(ListItemBlock item, bool ticked)
        {
            if (item.TaskIndex is not int index)
            {
                return false;
            }
            if (panel._desk.Tick(key, index, ticked, item.Callback ? item.Text : null) is string failure)
            {
                panel.Tell("La session n'a pas pu être prévenue", "La case reste décochée.\n\n" + failure);
                return false;
            }
            return true;
        }

        public string ResultOf(string name)
        {
            return panel._desk.State.ResultOf(key, name);
        }

        public bool SendResult(string name, string text)
        {
            if (panel._desk.SendResult(key, name, text) is string failure)
            {
                panel.Tell("Le résultat n'a pas été envoyé", failure);
                return false;
            }
            return true;
        }

        public bool IsFolded(string heading, bool byDefault)
        {
            return panel._desk.State.IsFolded(key, heading, byDefault);
        }

        public void SetFolded(string heading, bool folded, bool byDefault)
        {
            panel._desk.SetFolded(key, heading, folded, byDefault);
        }
    }
}
