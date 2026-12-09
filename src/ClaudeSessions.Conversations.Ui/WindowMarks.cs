using System.Collections.Generic;
using Avalonia.Controls;
using ClaudeSessions.Core.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>A window's header in the tab list, painted with the colors and the spinner of its tabs while it is folded.</summary>
/// <param name="Id">The window.</param>
/// <param name="Frame">The header's frame, which takes the most urgent color of the hidden tabs.</param>
/// <param name="Spinner">The spinner shown while a hidden tab works.</param>
/// <param name="Tabs">The window's tabs.</param>
internal sealed record WindowMarks(WindowId Id, Border Frame, Spinner Spinner, IReadOnlyList<TabId> Tabs);
