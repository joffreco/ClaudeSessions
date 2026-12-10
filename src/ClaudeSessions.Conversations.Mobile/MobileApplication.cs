using System;
using System.IO;
using System.Threading.Tasks;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using ClaudeSessions.Adapters;
using ClaudeSessions.Adapters.Bridge;
using ClaudeSessions.Conversations.Ui;

namespace ClaudeSessions.Conversations.Mobile;

/// <summary>Starts Avalonia with <see cref="ConversationsApplication"/>, connected to the bridge of the computer.</summary>
[Application(Icon = "@mipmap/ic_launcher", RoundIcon = "@mipmap/ic_launcher")]
public sealed class MobileApplication : AvaloniaAndroidApplication<ConversationsApplication>
{
    /// <summary>Creates the application; called by Android.</summary>
    /// <param name="javaReference">The Java object.</param>
    /// <param name="transfer">Who owns the reference.</param>
    public MobileApplication(IntPtr javaReference, JniHandleOwnership transfer)
        : base(javaReference, transfer)
    {
    }

    /// <inheritdoc />
    protected override AppBuilder CustomizeAppBuilder(AppBuilder builder)
    {
        string folder = GetExternalFilesDir(null)?.AbsolutePath ?? FilesDir!.AbsolutePath;
        string accountFile = Path.Combine(FilesDir!.AbsolutePath, "firebase-refresh-token");
        string snapshots = Path.Combine(CacheDir!.AbsolutePath, "transcripts");
        string preferences = Path.Combine(FilesDir!.AbsolutePath, "conversations.json");
        // The zoom pinched on the thread is kept between starts.
        ConversationsApplication.Connect = async () => (await BridgeSetup.ConnectAsync(folder, accountFile, snapshots, SignInAsync).ConfigureAwait(false)) with { Layout = new ConversationLayoutFile(preferences) };
        return base.CustomizeAppBuilder(builder);
    }

    // Google's sign-in through Credential Manager, over the activity shown.
    private static Task<string> SignInAsync(HomeAddressSettings home)
    {
        Activity activity = MainActivity.Current ?? throw new IOException("L'app n'est pas affichée.");
        return GoogleSignIn.IdTokenAsync(activity, home.WebClientId);
    }
}
