using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// The header of a window in the list of tabs: its name, or « Fenêtre N » when it has none, and a pencil that turns
/// it into a field to rename the window. Enter, the keyboard's Done key or the focus leaving keeps the name typed,
/// Escape leaves it as it was; either way the edit ends once, and the owner hears which.
/// </summary>
internal sealed class WindowHeader : Grid
{
    private readonly string? _name;
    private readonly Action<string> _renamed;
    private readonly Action _cancelled;
    private readonly TextBlock _label;
    private readonly Button _pencil;
    private TextBox? _field;

    /// <summary>Creates the header.</summary>
    /// <param name="number">The window's position among the open ones, from 1.</param>
    /// <param name="name">The name the user gave the window; null when it has none.</param>
    /// <param name="renamed">Called with the text typed when an edit is kept.</param>
    /// <param name="cancelled">Called when an edit is left without keeping it.</param>
    public WindowHeader(int number, string? name, Action<string> renamed, Action cancelled)
    {
        _name = name;
        _renamed = renamed;
        _cancelled = cancelled;
        ColumnDefinitions = new ColumnDefinitions("*,Auto");
        _label = new TextBlock { Text = name ?? $"Fenêtre {number}", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (name is not null)
        {
            ToolTip.SetTip(_label, $"Fenêtre {number}");
        }
        _pencil = new Button { Content = "✎", FontSize = 13, Padding = new Avalonia.Thickness(8, 0, 8, 2), Background = Brushes.Transparent, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(_pencil, "Renommer la fenêtre");
        _pencil.Click += (_, _) => BeginEdit();
        Grid.SetColumn(_pencil, 1);
        Children.Add(_label);
        Children.Add(_pencil);
    }

    /// <summary>True while the name is being typed.</summary>
    public bool IsEditing { get; private set; }

    /// <summary>Turns the name into a field holding it, and puts the cursor there.</summary>
    public void BeginEdit()
    {
        if (IsEditing)
        {
            return;
        }
        IsEditing = true;
        _field = new TextBox { Text = _name ?? "", MaxLength = 200, VerticalAlignment = VerticalAlignment.Center };
        _field.KeyDown += OnFieldKey;
        _field.LostFocus += (_, _) => Keep();
        Children.Clear();
        Children.Add(_field);
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEditing && _field is not null)
            {
                _field.Focus();
                _field.SelectAll();
            }
        }, DispatcherPriority.Input);
    }

    private void OnFieldKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keep();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
    }

    private void Keep()
    {
        if (!IsEditing)
        {
            return;
        }
        string typed = _field?.Text ?? "";
        End();
        _renamed(typed);
    }

    private void Cancel()
    {
        if (!IsEditing)
        {
            return;
        }
        End();
        _cancelled();
    }

    // The flag drops before the field leaves, so that the focus it loses does not keep the name a second time.
    private void End()
    {
        IsEditing = false;
        Children.Clear();
        Children.Add(_label);
        Children.Add(_pencil);
        _field = null;
    }
}
