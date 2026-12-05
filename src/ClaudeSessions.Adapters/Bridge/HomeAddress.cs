using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// Where the house's public address is kept, for a device away from the home Wi-Fi: the Firestore collection
/// ipTracker updates, read with a Firebase account of that project.
/// </summary>
/// <param name="Project">The Firebase project, such as <c>myiptracker-455319</c>.</param>
/// <param name="Collection">The collection whose most recent document holds the address, in its field <c>Ip</c>.</param>
/// <param name="ApiKey">The project's web API key, public by design.</param>
/// <param name="WebClientId">The OAuth web client of the project, for which Google signs the user's identity on a phone.</param>
/// <param name="DesktopClientId">The OAuth desktop client of the project, for the sign-in in a computer's browser.</param>
/// <param name="DesktopClientSecret">Its secret, which an installed app cannot keep and Google does not treat as one.</param>
public sealed record HomeAddressSettings(string Project, string Collection, string ApiKey, string WebClientId, string? DesktopClientId = null, string? DesktopClientSecret = null);

/// <summary>
/// A Firebase account signed in with Google, kept as its refresh token in a private file, from which a fresh
/// identity token is obtained for each read; the REST endpoints of Firebase Authentication, no SDK.
/// </summary>
public sealed class FirebaseAccount
{
    private readonly HttpClient _http;
    private readonly string _apiKey;
    private readonly string _refreshTokenFile;

    /// <summary>Creates the account.</summary>
    /// <param name="http">The client for the requests.</param>
    /// <param name="apiKey">The project's web API key.</param>
    /// <param name="refreshTokenFile">The private file keeping the refresh token between two runs.</param>
    public FirebaseAccount(HttpClient http, string apiKey, string refreshTokenFile)
    {
        _http = http;
        _apiKey = apiKey;
        _refreshTokenFile = refreshTokenFile;
    }

    /// <summary>Signs in with the identity Google signed for the project's web client, and keeps the account.</summary>
    /// <param name="googleIdToken">The Google identity token.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>A task.</returns>
    /// <exception cref="IOException">Firebase refused the identity.</exception>
    public async Task SignInWithGoogleAsync(string googleIdToken, CancellationToken cancellation = default)
    {
        using HttpResponseMessage response = await _http.PostAsJsonAsync(
            new Uri("https://identitytoolkit.googleapis.com/v1/accounts:signInWithIdp?key=" + Uri.EscapeDataString(_apiKey)),
            new SignInRequest("id_token=" + Uri.EscapeDataString(googleIdToken) + "&providerId=google.com", "http://localhost", true),
            cancellation).ConfigureAwait(false);
        SignInAnswer answer = await ReadAsync<SignInAnswer>(response, "La connexion à Firebase a été refusée", cancellation).ConfigureAwait(false);
        await File.WriteAllTextAsync(_refreshTokenFile, answer.RefreshToken, cancellation).ConfigureAwait(false);
    }

    /// <summary>Gives a fresh identity token of the kept account.</summary>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The token; null when no account is kept, or when Firebase no longer accepts it, which forgets it.</returns>
    /// <exception cref="HttpRequestException">Firebase could not be reached.</exception>
    public async Task<string?> IdTokenAsync(CancellationToken cancellation = default)
    {
        if (!File.Exists(_refreshTokenFile))
        {
            return null;
        }
        string refreshToken = (await File.ReadAllTextAsync(_refreshTokenFile, cancellation).ConfigureAwait(false)).Trim();
        using FormUrlEncodedContent form = new(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken });
        using HttpResponseMessage response = await _http.PostAsync(
            new Uri("https://securetoken.googleapis.com/v1/token?key=" + Uri.EscapeDataString(_apiKey)), form, cancellation).ConfigureAwait(false);
        if ((int)response.StatusCode is >= 400 and < 500)
        {
            File.Delete(_refreshTokenFile);
            return null;
        }
        return (await ReadAsync<RefreshAnswer>(response, "Le jeton Firebase n'a pas pu être renouvelé", cancellation).ConfigureAwait(false)).IdToken;
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, string failure, CancellationToken cancellation)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"{failure} ({(int)response.StatusCode}).");
        }
        return await response.Content.ReadFromJsonAsync<T>(cancellation).ConfigureAwait(false)
            ?? throw new IOException(failure + " : réponse vide.");
    }

    private sealed record SignInRequest(
        [property: JsonPropertyName("postBody")] string PostBody,
        [property: JsonPropertyName("requestUri")] string RequestUri,
        [property: JsonPropertyName("returnSecureToken")] bool ReturnSecureToken);

    private sealed record SignInAnswer([property: JsonPropertyName("refreshToken")] string RefreshToken);

    private sealed record RefreshAnswer([property: JsonPropertyName("id_token")] string IdToken);
}

/// <summary>Reads the house's public address from the collection ipTracker updates, through the Firestore REST API.</summary>
public static class HomeAddress
{
    /// <summary>Reads the address of the most recent document.</summary>
    /// <param name="http">The client for the request.</param>
    /// <param name="project">The Firebase project.</param>
    /// <param name="collection">The collection.</param>
    /// <param name="idToken">A Firebase identity token of an account the rules let read the collection.</param>
    /// <param name="cancellation">Cancels the request.</param>
    /// <returns>The address; null when the collection holds none.</returns>
    /// <exception cref="IOException">Firestore refused the read.</exception>
    public static async Task<string?> LatestAsync(HttpClient http, string project, string collection, string idToken, CancellationToken cancellation = default)
    {
        object query = new
        {
            structuredQuery = new
            {
                from = new[] { new { collectionId = collection } },
                orderBy = new[] { new { field = new { fieldPath = "Timestamp" }, direction = "DESCENDING" } },
                limit = 1,
            },
        };
        using HttpRequestMessage request = new(HttpMethod.Post, new Uri($"https://firestore.googleapis.com/v1/projects/{Uri.EscapeDataString(project)}/databases/(default)/documents:runQuery"))
        {
            Content = JsonContent.Create(query),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", idToken);
        using HttpResponseMessage response = await http.SendAsync(request, cancellation).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            throw new IOException($"Firestore a refusé la lecture de l'adresse ({(int)response.StatusCode}).");
        }
        using JsonDocument answer = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false), cancellationToken: cancellation).ConfigureAwait(false);
        return answer.RootElement.ValueKind != JsonValueKind.Array ? null : answer.RootElement.EnumerateArray()
            .Select(result => result.TryGetProperty("document", out JsonElement document)
                && document.TryGetProperty("fields", out JsonElement fields)
                && fields.TryGetProperty("Ip", out JsonElement ip)
                && ip.TryGetProperty("stringValue", out JsonElement value) ? value.GetString() : null)
            .FirstOrDefault(address => !string.IsNullOrWhiteSpace(address));
    }
}
