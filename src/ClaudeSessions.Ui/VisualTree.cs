using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClaudeSessions.Ui;

/// <summary>Searches in the visual tree of a control.</summary>
public static class VisualTree
{
    /// <summary>Finds the first scroll viewer inside a control, such as the one of a FlowDocumentScrollViewer.</summary>
    /// <param name="parent">The control.</param>
    /// <returns>The scroll viewer; null when there is none yet.</returns>
    public static ScrollViewer? ScrollerOf(DependencyObject parent)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if ((child as ScrollViewer ?? ScrollerOf(child)) is ScrollViewer found)
            {
                return found;
            }
        }
        return null;
    }
}
