using System;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudeSessions.Adapters.ModelChat;

/// <summary>The model chat read straight from the joff-quizz API, over plain HTTP on the computer that runs it.</summary>
public sealed class HttpModelChat : IModelChat, IDisposable
{
    /// <summary>Longest wait the API grants, in seconds; a longer one is shortened.</summary>
    public const int MaxWaitSeconds = 60;

    // Beyond the wait itself, how long a call may take before it is given up.
    private static readonly TimeSpan CallMargin = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly Uri _chat;

    /// <summary>Creates the client.</summary>
    /// <param name="chat">The chat's address, such as <c>http://127.0.0.1:8080/v1/chats/libre</c>.</param>
    /// <param name="handler">The HTTP handler; the default one when null, replaced in tests.</param>
    public HttpModelChat(Uri chat, HttpMessageHandler? handler = null)
    {
        _chat = chat;
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = System.Threading.Timeout.InfiniteTimeSpan;
    }

    /// <inheritdoc />
    public async Task<string> ReadAsync(int after, int waitSeconds, CancellationToken cancellation = default)
    {
        int wait = Math.Clamp(waitSeconds, 0, MaxWaitSeconds);
        Uri address = new(_chat + string.Create(CultureInfo.InvariantCulture, $"?after={Math.Max(after, 0)}&wait={wait}"));
        using CancellationTokenSource call = Bounded(TimeSpan.FromSeconds(wait), cancellation);
        using HttpResponseMessage response = await _http.GetAsync(address, call.Token).ConfigureAwait(false);
        return await BodyAsync(response, call.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<string> SendAsync(string text, CancellationToken cancellation = default)
    {
        using CancellationTokenSource call = Bounded(TimeSpan.Zero, cancellation);
        using HttpResponseMessage response = await _http.PostAsJsonAsync(_chat, new { text }, call.Token).ConfigureAwait(false);
        return await BodyAsync(response, call.Token).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ClearAsync(CancellationToken cancellation = default)
    {
        using CancellationTokenSource call = Bounded(TimeSpan.Zero, cancellation);
        using HttpResponseMessage response = await _http.DeleteAsync(_chat, call.Token).ConfigureAwait(false);
        await BodyAsync(response, call.Token).ConfigureAwait(false);
    }

    /// <summary>Releases the HTTP client.</summary>
    public void Dispose()
    {
        _http.Dispose();
    }

    private static CancellationTokenSource Bounded(TimeSpan wait, CancellationToken cancellation)
    {
        CancellationTokenSource call = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        call.CancelAfter(wait + CallMargin);
        return call;
    }

    // The body of a successful answer; any other status becomes an HttpRequestException carrying it.
    private static async Task<string> BodyAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        string body = await response.Content.ReadAsStringAsync(cancellation).ConfigureAwait(false);
        return response.IsSuccessStatusCode
            ? body
            : throw new HttpRequestException($"The model chat answered {(int)response.StatusCode}.", null, response.StatusCode);
    }
}
