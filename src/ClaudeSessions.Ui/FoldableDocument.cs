using System.Collections.Generic;
using System.Windows.Documents;

namespace ClaudeSessions.Ui;

/// <summary>A drawn Markdown document whose sections the user can fold.</summary>
/// <param name="Flow">The document.</param>
/// <param name="Sections">Its foldable sections, nested ones included.</param>
public sealed record FoldableDocument(FlowDocument Flow, IReadOnlyList<FoldableSection> Sections);
