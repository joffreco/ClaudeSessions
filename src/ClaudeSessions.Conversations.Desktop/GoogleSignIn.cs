using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Bridge;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// Google's sign-in for an installed app on a computer: the browser opens Google's page, which sends its answer
/// back to a port of this computer; the code it gives is traded, with a PKCE verifier, for the user's identity
/// token, signed for the project's desktop client. A small TCP listener takes the answer, since HttpListener needs
/// an administrator's URL reservation on Windows.
/// </summary>
internal static class GoogleSignIn
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Signs the user in with the desktop client of the settings and gives the identity token.</summary>
    /// <param name="home">The settings, with the desktop client.</param>
    /// <returns>The identity token.</returns>
    /// <exception cref="IOException">No desktop client in the settings, or the sign-in was cancelled, timed out or refused.</exception>
    public static async Task<string> IdTokenAsync(HomeAddressSettings home)
    {
        if (string.IsNullOrEmpty(home.DesktopClientId) || string.IsNullOrEmpty(home.DesktopClientSecret))
        {
            throw new IOException("bridge.json ne nomme pas de client OAuth de bureau (desktopClientId, desktopClientSecret).");
        }
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        string challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        string state = Base64Url(RandomNumberGenerator.GetBytes(16));
        using TcpListener listener = new(IPAddress.Loopback, 0);
        listener.Start();
        string redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        string url = "https://accounts.google.com/o/oauth2/v2/auth?" + Query(new()
        {
            ["client_id"] = home.DesktopClientId,
            ["redirect_uri"] = redirect,
            ["response_type"] = "code",
            ["scope"] = "openid email",
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            ["prompt"] = "select_account",
        });
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });

        using CancellationTokenSource timeout = new(Patience);
        Dictionary<string, string> answer;
        try
        {
            answer = await AnswerAsync(listener, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw new IOException("La connexion Google n'a pas abouti dans les 5 minutes.");
        }
        if (answer.GetValueOrDefault("state") != state || !answer.TryGetValue("code", out string? code))
        {
            throw new IOException("La connexion Google a été annulée" + (answer.TryGetValue("error", out string? error) ? $" ({error})." : "."));
        }
        using FormUrlEncodedContent form = new(new Dictionary<string, string>
        {
            ["code"] = code,
            ["client_id"] = home.DesktopClientId,
            ["client_secret"] = home.DesktopClientSecret,
            ["redirect_uri"] = redirect,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = verifier,
        });
        using HttpResponseMessage response = await Http.PostAsync(new Uri("https://oauth2.googleapis.com/token"), form).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || JsonNode.Parse(body)?["id_token"]?.GetValue<string>() is not { Length: > 0 } idToken)
        {
            throw new IOException($"Google a refusé la connexion ({(int)response.StatusCode}).");
        }
        return idToken;
    }

    // Answers the browser's requests until one carries Google's answer (the browser may ask for its icon too).
    private static async Task<Dictionary<string, string>> AnswerAsync(TcpListener listener, CancellationToken cancellation)
    {
        while (true)
        {
            using TcpClient client = await listener.AcceptTcpClientAsync(cancellation).ConfigureAwait(false);
            using NetworkStream stream = client.GetStream();
            using StreamReader reader = new(stream, Encoding.ASCII, leaveOpen: true);
            string requestLine = await reader.ReadLineAsync(cancellation).ConfigureAwait(false) ?? "";
            string target = requestLine.Split(' ').ElementAtOrDefault(1) ?? "";
            int question = target.IndexOf('?', StringComparison.Ordinal);
            Dictionary<string, string> fields = question < 0 ? [] : ParseQuery(target[(question + 1)..]);
            bool done = fields.ContainsKey("code") || fields.ContainsKey("error");
            string page = done
                ? "<!doctype html><meta charset=\"utf-8\"><title>Conversations</title><p style=\"font:16px sans-serif\">Connexion réussie. Tu peux fermer cet onglet et revenir à Conversations.</p>"
                : "";
            byte[] content = Encoding.UTF8.GetBytes(page);
            string head = $"HTTP/1.1 {(done ? "200 OK" : "404 Not Found")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {content.Length}\r\nConnection: close\r\n\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head), cancellation).ConfigureAwait(false);
            await stream.WriteAsync(content, cancellation).ConfigureAwait(false);
            if (done)
            {
                return fields;
            }
        }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        Dictionary<string, string> fields = [];
        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int equals = pair.IndexOf('=', StringComparison.Ordinal);
            string name = Uri.UnescapeDataString(equals < 0 ? pair : pair[..equals]);
            fields[name] = equals < 0 ? "" : Uri.UnescapeDataString(pair[(equals + 1)..].Replace('+', ' '));
        }
        return fields;
    }

    private static string Query(Dictionary<string, string> fields)
    {
        return string.Join('&', fields.Select(field => field.Key + "=" + Uri.EscapeDataString(field.Value)));
    }

    private static string Base64Url(byte[] bytes)
    {
        return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }
}
