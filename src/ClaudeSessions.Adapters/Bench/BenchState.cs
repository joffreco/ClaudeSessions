using System;
using System.Collections.Generic;

namespace ClaudeSessions.Adapters.Bench;

/// <summary>The bench of second opinions as it stands.</summary>
/// <param name="Running">The question a model is answering, or null between two.</param>
/// <param name="Answers">The answers recorded, the oldest first.</param>
public sealed record BenchState(BenchRunning? Running, IReadOnlyList<BenchAnswer> Answers);

/// <summary>The question a model is answering.</summary>
/// <param name="Model">The model.</param>
/// <param name="Question">The question's id, such as <c>cache</c>.</param>
/// <param name="Started">When the request left.</param>
public sealed record BenchRunning(string Model, string Question, DateTimeOffset Started);

/// <summary>One answer of one model to one question.</summary>
/// <param name="Model">The model.</param>
/// <param name="Question">The question's id.</param>
/// <param name="Date">When the answer came.</param>
/// <param name="Seconds">How long the request took, load included.</param>
/// <param name="LoadSeconds">How long the model took to load, 0 when it was loaded.</param>
/// <param name="PromptTps">Tokens read per second.</param>
/// <param name="AnswerTps">Tokens written per second.</param>
/// <param name="AnswerTokens">Tokens written, thinking included.</param>
/// <param name="Answer">The answer's text; null after a failure.</param>
/// <param name="Error">Why the request failed; null when it was answered.</param>
/// <param name="Note">The note given to it; null until a Claude session notes it.</param>
public sealed record BenchAnswer(
    string Model,
    string Question,
    DateTimeOffset? Date,
    double? Seconds,
    double? LoadSeconds,
    double? PromptTps,
    double? AnswerTps,
    int? AnswerTokens,
    string? Answer,
    string? Error,
    BenchNote? Note);

/// <summary>The note of an answer against the question's key.</summary>
/// <param name="Score">Errors found, minus false alarms, plus one when the order of gravity holds.</param>
/// <param name="Found">The ids of the planted errors found.</param>
/// <param name="FalseAlarms">The weak points given that are not.</param>
/// <param name="Neutral">The remarks that count neither way.</param>
/// <param name="OrderOk">Whether the order of gravity holds; null when it does not apply.</param>
/// <param name="Comment">One or two sentences on the answer.</param>
public sealed record BenchNote(int Score, IReadOnlyList<string> Found, IReadOnlyList<string> FalseAlarms, IReadOnlyList<string> Neutral, bool? OrderOk, string Comment);
