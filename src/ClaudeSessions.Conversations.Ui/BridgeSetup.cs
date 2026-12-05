using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading.Tasks;
using ClaudeSessions.Adapters.Bridge;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>
/// How a device away from the computer reaches the bridge, the same on a phone and on a laptop, from the files
/// copied in a folder: <c>bridge.json</c>, the addresses of the computer to try in order (on the home network
/// first) and the port, then the authority and the device's certificate made by ClaudeSessions. When no address
/// answers and <c>bridge.json</c> names where ipTracker keeps the house's public address, the device signs in with
/// Google the first time, reads that address and tries it last. Only the Google sign-in differs by platform.
/// </summary>
public static class BridgeSetup
{
    /// <summary>The settings file, in the folder of the certificates.</summary>
    public const string SettingsFile = "bridge.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>Tells whether a folder holds the settings of the bridge.</summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when <c>bridge.json</c> is there.</returns>
    public static bool IsIn(string folder)
    {
        return File.Exists(Path.Combine(folder, SettingsFile));
    }

    /// <summary>Connects to the first address of the computer that answers.</summary>
    /// <param name="folder">The folder holding the settings and the certificates.</param>
    /// <param name="accountFile">The private file keeping the Firebase account between two runs.</param>
    /// <param name="snapshots">The folder keeping what was read of the transcripts.</param>
    /// <param name="googleIdToken">Signs the user in with Google, for the clients the settings name, and gives the identity token.</param>
    /// <returns>The services, through the bridge.</returns>
    /// <exception cref="IOException">No address answered, or a file is missing.</exception>
    public static async Task<ConversationServices> ConnectAsync(string folder, string accountFile, string snapshots, Func<HomeAddressSettings, Task<string>> googleIdToken)
    {
        string settingsPath = Path.Combine(folder, SettingsFile);
        if (!File.Exists(settingsPath))
        {
            throw new IOException($"Il manque {SettingsFile} dans {folder}.");
        }
        Settings settings = JsonSerializer.Deserialize<Settings>(await File.ReadAllTextAsync(settingsPath).ConfigureAwait(false), JsonSerializerOptions.Web)
            ?? throw new IOException($"{SettingsFile} est illisible.");
        X509Certificate2 device = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(folder, BridgeCertificates.DeviceFile), null);
        X509Certificate2 authority = X509CertificateLoader.LoadCertificateFromFile(Path.Combine(folder, BridgeCertificates.AuthorityFile));
        List<string> failures = [];
        foreach (string host in settings.Hosts)
        {
            if (await TryAsync(host, settings.Port, device, authority, snapshots, failures).ConfigureAwait(false) is ConversationServices services)
            {
                return services;
            }
        }
        if (settings.HomeAddress is HomeAddressSettings home)
        {
            string? address = await HouseAddressAsync(home, accountFile, googleIdToken, failures).ConfigureAwait(false);
            if (address is not null && !settings.Hosts.Contains(address)
                && await TryAsync(address, settings.Port, device, authority, snapshots, failures).ConfigureAwait(false) is ConversationServices services)
            {
                return services;
            }
        }
        throw new IOException("Aucune adresse du PC ne répond.\n" + string.Join("\n", failures));
    }

    private static async Task<ConversationServices?> TryAsync(string host, int port, X509Certificate2 device, X509Certificate2 authority, string snapshots, List<string> failures)
    {
        BridgeConnection connection = new(host, port, device, authority);
        try
        {
            BridgeRoots roots = await connection.HelloAsync().ConfigureAwait(false);
            return ConversationServices.Remote(connection, roots, snapshots);
        }
        catch (IOException exception)
        {
            connection.Dispose();
            failures.Add($"{host} : {exception.InnerException?.Message ?? exception.Message}");
            return null;
        }
    }

    // The house's public address from ipTracker's collection, signing in with Google the first time.
    private static async Task<string?> HouseAddressAsync(HomeAddressSettings home, string accountFile, Func<HomeAddressSettings, Task<string>> googleIdToken, List<string> failures)
    {
        try
        {
            FirebaseAccount account = new(Http, home.ApiKey, accountFile);
            string? idToken = await account.IdTokenAsync().ConfigureAwait(false);
            if (idToken is null)
            {
                await account.SignInWithGoogleAsync(await googleIdToken(home).ConfigureAwait(false)).ConfigureAwait(false);
                idToken = await account.IdTokenAsync().ConfigureAwait(false) ?? throw new IOException("Firebase n'a pas gardé le compte.");
            }
            string? address = await HomeAddress.LatestAsync(Http, home.Project, home.Collection, idToken).ConfigureAwait(false);
            if (address is null)
            {
                failures.Add("ipTracker : aucune adresse enregistrée.");
            }
            return address;
        }
        catch (Exception exception) when (exception is IOException or HttpRequestException or TaskCanceledException or JsonException)
        {
            failures.Add("Adresse de la maison : " + exception.Message);
            return null;
        }
    }

    private sealed record Settings(IReadOnlyList<string> Hosts, int Port, HomeAddressSettings? HomeAddress);
}
