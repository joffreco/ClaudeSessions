using System.Threading;
using System.Threading.Tasks;

namespace ClaudeSessions.Adapters.ModelChat;

/// <summary>
/// The free chat with the local model that the joff-quizz API keeps (<c>/v1/chats/libre</c>). Every answer is the
/// API's JSON body, <c>{"id","messages":[…],"busy"}</c>, passed through unchanged so that the bridge only relays it.
/// </summary>
public interface IModelChat
{
    /// <summary>Reads the chat, waiting up to <paramref name="waitSeconds"/> for more than <paramref name="after"/> messages and no turn under way.</summary>
    /// <param name="after">How many messages the caller already has.</param>
    /// <param name="waitSeconds">How long the API may hold the answer; 0 answers at once.</param>
    /// <param name="cancellation">Cancels the wait.</param>
    /// <returns>The chat, as the API's JSON.</returns>
    /// <exception cref="System.Net.Http.HttpRequestException">The API is unreachable or refused the call.</exception>
    Task<string> ReadAsync(int after, int waitSeconds, CancellationToken cancellation = default);

    /// <summary>Sends a message; the model answers in the background.</summary>
    /// <param name="text">The owner's message.</param>
    /// <param name="cancellation">Cancels the call.</param>
    /// <returns>The message recorded, as the API's JSON.</returns>
    /// <exception cref="System.Net.Http.HttpRequestException">The API is unreachable or refused the message.</exception>
    Task<string> SendAsync(string text, CancellationToken cancellation = default);

    /// <summary>Clears the chat; the API refuses while the model is answering.</summary>
    /// <param name="cancellation">Cancels the call.</param>
    /// <exception cref="System.Net.Http.HttpRequestException">The API is unreachable or refused, with status 409 while busy.</exception>
    Task ClearAsync(CancellationToken cancellation = default);
}
