using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Tests.Fakes;
using Xunit;

namespace ClaudeSessions.Tests.Bridge;

/// <summary>Reading the house's public address from ipTracker's Firestore collection, with a Firebase account.</summary>
public sealed class HomeAddressTests : IDisposable
{
    private readonly TempFolder _folder = new();
    private readonly ScriptedHandler _handler = new();

    /// <summary>Deletes the folder.</summary>
    public void Dispose()
    {
        _folder.Dispose();
        _handler.Dispose();
    }

    /// <summary>The address of the most recent document comes back, read with the identity token.</summary>
    [Fact]
    public async Task Reads_the_latest_address()
    {
        _handler.Answer(HttpStatusCode.OK, "[{\"document\":{\"fields\":{\"Ip\":{\"stringValue\":\"64.72.255.19\"},\"Timestamp\":{\"timestampValue\":\"2026-11-12T15:28:26Z\"}}}}]");
        using HttpClient http = new(_handler);

        string? address = await HomeAddress.LatestAsync(http, "myiptracker-455319", "ipAddress", "jeton");

        Assert.Equal("64.72.255.19", address);
        HttpRequestMessage request = Assert.Single(_handler.Requests);
        Assert.Equal("https://firestore.googleapis.com/v1/projects/myiptracker-455319/databases/(default)/documents:runQuery", request.RequestUri!.ToString());
        Assert.Equal("Bearer jeton", request.Headers.Authorization!.ToString());
        Assert.Contains("\"collectionId\":\"ipAddress\"", _handler.Bodies[0], StringComparison.Ordinal);
    }

    /// <summary>An empty collection has no address, and a refused read says so.</summary>
    [Fact]
    public async Task Reports_no_address_and_refusals()
    {
        _handler.Answer(HttpStatusCode.OK, "[{\"readTime\":\"2026-11-30T00:00:00Z\"}]");
        _handler.Answer(HttpStatusCode.Forbidden, "{}");
        using HttpClient http = new(_handler);

        Assert.Null(await HomeAddress.LatestAsync(http, "p", "ipAddress", "jeton"));
        await Assert.ThrowsAsync<IOException>(() => HomeAddress.LatestAsync(http, "p", "ipAddress", "jeton"));
    }

    /// <summary>The account signed in with Google is kept, and gives fresh identity tokens.</summary>
    [Fact]
    public async Task Keeps_the_account_signed_in_with_Google()
    {
        string file = _folder.File("refresh");
        _handler.Answer(HttpStatusCode.OK, "{\"idToken\":\"a\",\"refreshToken\":\"rafraichir\"}");
        _handler.Answer(HttpStatusCode.OK, "{\"id_token\":\"frais\",\"refresh_token\":\"rafraichir\"}");
        using HttpClient http = new(_handler);
        FirebaseAccount account = new(http, "cle", file);

        Assert.Null(await account.IdTokenAsync());
        await account.SignInWithGoogleAsync("google");
        string? token = await account.IdTokenAsync();

        Assert.Equal("frais", token);
        Assert.Contains("id_token=google", _handler.Bodies[0], StringComparison.Ordinal);
        Assert.Contains("refresh_token=rafraichir", _handler.Bodies[1], StringComparison.Ordinal);
    }

    /// <summary>An account Firebase no longer accepts is forgotten, so that the next read signs in again.</summary>
    [Fact]
    public async Task Forgets_a_refused_account()
    {
        string file = _folder.Write("refresh", "revoque");
        _handler.Answer(HttpStatusCode.BadRequest, "{\"error\":{\"message\":\"TOKEN_EXPIRED\"}}");
        using HttpClient http = new(_handler);

        Assert.Null(await new FirebaseAccount(http, "cle", file).IdTokenAsync());
        Assert.False(File.Exists(file));
    }

    private sealed class ScriptedHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Status, string Body)> _answers = new();

        public List<HttpRequestMessage> Requests { get; } = [];

        public List<string> Bodies { get; } = [];

        public void Answer(HttpStatusCode status, string body) => _answers.Enqueue((status, body));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));
            (HttpStatusCode status, string body) = _answers.Dequeue();
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
