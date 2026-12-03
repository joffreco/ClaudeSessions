using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.OS;
using AndroidX.Core.Content;
using AndroidX.Credentials;
using Google.Android.Libraries.Identity.GoogleId;

namespace ClaudeSessions.Conversations.Mobile;

/// <summary>
/// Asks Android's Credential Manager for the user's Google identity, signed for a project's web client: the
/// account picker shows the first time, then the choice is remembered.
/// </summary>
internal static class GoogleSignIn
{
    /// <summary>Gets a Google identity token.</summary>
    /// <param name="activity">The activity the account picker shows over.</param>
    /// <param name="webClientId">The OAuth web client the token is signed for.</param>
    /// <returns>The token.</returns>
    /// <exception cref="IOException">The user declined, or no Google account is on the phone.</exception>
    public static Task<string> IdTokenAsync(Activity activity, string webClientId)
    {
        GetGoogleIdOption option = new GetGoogleIdOption.Builder()
            .SetServerClientId(webClientId)
            .SetFilterByAuthorizedAccounts(false)
            .SetAutoSelectEnabled(true)
            .Build();
        GetCredentialRequest request = new GetCredentialRequest.Builder().AddCredentialOption(option).Build();
        TaskCompletionSource<string> done = new();
        ICredentialManager manager = CredentialManager.Companion.Create(activity);
        manager.GetCredentialAsync(activity, request, new CancellationSignal(), ContextCompat.GetMainExecutor(activity)!, new Callback(done));
        return done.Task;
    }

    private sealed class Callback(TaskCompletionSource<string> done) : Java.Lang.Object, ICredentialManagerCallback
    {
        public void OnResult(Java.Lang.Object? result)
        {
            if (result is GetCredentialResponse { Credential: CustomCredential credential } && credential.Type == GoogleIdTokenCredential.TypeGoogleIdTokenCredential)
            {
                done.TrySetResult(GoogleIdTokenCredential.CreateFrom(credential.Data).IdToken);
            }
            else
            {
                done.TrySetException(new IOException("Android n'a pas donné d'identité Google."));
            }
        }

        public void OnError(Java.Lang.Object error)
        {
            done.TrySetException(new IOException("Connexion Google impossible : " + error));
        }
    }
}
