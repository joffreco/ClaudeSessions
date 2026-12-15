namespace ClaudeSessions.Core.Transcripts.Domain;

/// <summary>A model a tab's program can switch to, as the ✦ menu offers it.</summary>
/// <param name="Name">The name the program's model command takes, such as <c>opus</c> or <c>qwen3-coder:30b</c>.</param>
/// <param name="Label">What the menu shows.</param>
/// <param name="Detail">A few words under the label, such as its size; empty for none.</param>
/// <param name="Current">True for the model the tab runs now, as far as is known.</param>
public sealed record ModelChoice(string Name, string Label, string Detail, bool Current);
