using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Adapters.ModelChat;
using ClaudeSessions.Adapters.Transcripts;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Bridge;

/// <summary>The model chat of joff-quizz, relayed by the bridge to another device.</summary>
public sealed class ModelChatBridgeTests : IDisposable
{
    private const string Chat = "{\"id\":\"libre\",\"messages\":[],\"busy\":false}";
    private const string Sent = "{\"role\":\"user\",\"text\":\"Dis ok\"}";

    private readonly TempFolder _home = new();
    private readonly TempFolder _certificates = new();
    private readonly FakeApi _api = new();

    // Never called: the model chat does not go through the session commands.
    private readonly SessionCommandPipe _commands = new("claude-sessions-unused-" + Guid.NewGuid().ToString("N"));
    private readonly HttpModelChat _modelChat;
    private readonly BridgeCertificates _bridgeCertificates;
    private readonly BridgeServer _server;
    private readonly BridgeServer _withoutChat;

    /// <summary>Starts two bridges on the loopback, one relaying the chat to a fake API and one without it.</summary>
    public ModelChatBridgeTests()
    {
        BridgeRoots roots = new(
            Path.Combine(_home.Path, "projects"),
            Path.Combine(_home.Path, "session-status"),
            Path.Combine(_home.Path, "session-tabs"),
            Path.Combine(_home.Path, "workspace.json"),
            Path.Combine(_home.Path, "tab-states.json"));
        _bridgeCertificates = BridgeCertificates.LoadOrCreate(_certificates.Path);
        _modelChat = new HttpModelChat(new Uri("http://quizz.test/v1/chats/libre"), _api);
        _server = new BridgeServer(_bridgeCertificates, roots, _commands, modelChat: _modelChat);
        _server.Start(0, IPAddress.Loopback);
        _withoutChat = new BridgeServer(_bridgeCertificates, roots, _commands);
        _withoutChat.Start(0, IPAddress.Loopback);
    }

    /// <summary>Stops the bridges and deletes the folders.</summary>
    public void Dispose()
    {
        _server.Dispose();
        _withoutChat.Dispose();
        _modelChat.Dispose();
        _api.Dispose();
        _commands.Dispose();
        _bridgeCertificates.Dispose();
        _home.Dispose();
        _certificates.Dispose();
    }

    /// <summary>Reading, sending and clearing reach the API as the device asked, and its JSON comes back unchanged.</summary>
    [Fact]
    public async Task Relays_the_three_calls_to_the_api()
    {
        using BridgeConnection connection = Connect(_server);
        RemoteModelChat chat = new(connection);

        Assert.Equal(Chat, await chat.ReadAsync(2, 99));
        Assert.Equal(Sent, await chat.SendAsync("Dis ok"));
        _api.ClearStatus = HttpStatusCode.NoContent;
        await chat.ClearAsync();

        Assert.Equal(
            ["GET http://quizz.test/v1/chats/libre?after=2&wait=60", "POST http://quizz.test/v1/chats/libre {\"text\":\"Dis ok\"}", "DELETE http://quizz.test/v1/chats/libre"],
            _api.Calls);
    }

    /// <summary>The API's refusal reaches the device with its status, so that it can say the model is still answering.</summary>
    [Fact]
    public async Task Passes_the_api_status_on()
    {
        using BridgeConnection connection = Connect(_server);
        RemoteModelChat chat = new(connection);
        _api.ClearStatus = HttpStatusCode.Conflict;

        HttpRequestException refused = await Assert.ThrowsAsync<HttpRequestException>(() => chat.ClearAsync());

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
    }

    /// <summary>A bridge given no model chat refuses its calls, and a blank message never reaches the API.</summary>
    [Fact]
    public async Task Refuses_without_a_chat_or_a_message()
    {
        using BridgeConnection without = Connect(_withoutChat);
        using BridgeConnection with = Connect(_server);

        HttpRequestException noChat = await Assert.ThrowsAsync<HttpRequestException>(() => new RemoteModelChat(without).ReadAsync(0, 0));
        HttpRequestException blank = await Assert.ThrowsAsync<HttpRequestException>(() => new RemoteModelChat(with).SendAsync("  "));

        Assert.Null(noChat.StatusCode);
        Assert.Null(blank.StatusCode);
        Assert.Empty(_api.Calls);
    }

    /// <summary>The API's JSON becomes the messages the panel draws, the owner's told apart from the model's.</summary>
    [Fact]
    public void Reads_the_api_json()
    {
        ModelChatView view = ModelChatView.Parse("{\"id\":\"libre\",\"messages\":[{\"role\":\"user\",\"text\":\"Dis ok\",\"at\":\"2026-12-10T14:00:00Z\"},"
            + "{\"role\":\"assistant\",\"text\":\"Ok.\",\"at\":\"2026-12-10T14:00:05Z\",\"model\":\"ministral-3:14b\",\"duration_ns\":5000}],\"busy\":true}");

        Assert.True(view.Busy);
        Assert.Equal([(true, "Dis ok"), (false, "Ok.")], view.Messages.Select(message => (message.FromOwner, message.Text)));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 14, 0, 5, TimeSpan.Zero), view.Messages[1].At);
        Assert.Empty(ModelChatView.Parse(Chat).Messages);
    }

    private BridgeConnection Connect(BridgeServer server)
    {
        X509Certificate2 device = X509CertificateLoader.LoadPkcs12FromFile(_certificates.File(BridgeCertificates.DeviceFile), null);
        X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(_certificates.File(BridgeCertificates.AuthorityFile));
        return new BridgeConnection("127.0.0.1", server.Port, device, authority);
    }

    // The joff-quizz API: it records each call and answers as the real one does.
    private sealed class FakeApi : HttpMessageHandler
    {
        public List<string> Calls { get; } = [];

        public HttpStatusCode ClearStatus { get; set; } = HttpStatusCode.NoContent;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content is null ? "" : " " + await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Calls)
            {
                Calls.Add($"{request.Method} {request.RequestUri}{body}");
            }
            return request.Method.Method switch
            {
                "GET" => Answer(HttpStatusCode.OK, Chat),
                "POST" => Answer(HttpStatusCode.Accepted, Sent),
                _ => Answer(ClearStatus, ""),
            };
        }

        private static HttpResponseMessage Answer(HttpStatusCode status, string body)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
