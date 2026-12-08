using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// The header of a window in the list of tabs: its name, or « Fenêtre N » when it has none, and a pencil that turns
/// it into a field to rename the window. Enter or a click elsewhere keeps the name typed, Escape leaves it as it was;
/// either way the edit ends once, and the owner hears which.
/// </summary>
internal sealed class WindowHeader : StackPanel
{
    private readonly int _number;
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
        _number = number;
        _name = name;
        _renamed = renamed;
        _cancelled = cancelled;
        Orientation = Orientation.Horizontal;
        _label = new TextBlock { Text = name ?? DefaultName(number), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        if (name is not null)
        {
            _label.ToolTip = DefaultName(number);
        }
        _pencil = new Button
        {
            Content = "✎",
            FontSize = 11,
            Padding = new Thickness(4, 0, 4, 0),
            Margin = new Thickness(6, 0, 0, 0),
            Background = System.Windows.Media.Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Renommer la fenêtre",
        };
        _pencil.SetResourceReference(Control.ForegroundProperty, "TextFillColorSecondaryBrush");
        _pencil.Click += (_, e) =>
        {
            e.Handled = true;
            BeginEdit();
        };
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
        _field = new TextBox { Text = _name ?? "", MinWidth = 140, MaxLength = 200, VerticalAlignment = VerticalAlignment.Center };
        _field.KeyDown += OnFieldKey;
        _field.LostFocus += (_, _) => Keep();
        Children.Clear();
        Children.Add(_field);
        // After a menu closes, the focus goes back where it was: the field takes it once that is done.
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsEditing && _field is not null)
            {
                _field.Focus();
                _field.SelectAll();
            }
        });
    }

    private static string DefaultName(int number)
    {
        return $"Fenêtre {number}";
    }

    // Enter keeps the name, Escape leaves it; the keys that would fold the window or move in the list stay in the field.
    private void OnFieldKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                Keep();
                e.Handled = true;
                break;
            case Key.Escape:
                Cancel();
                e.Handled = true;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.Space or Key.Add or Key.Subtract or Key.Multiply:
                e.Handled = true;
                break;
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
