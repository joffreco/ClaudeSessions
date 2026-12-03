using System;
using Android.App;
using Android.Runtime;
using Avalonia;
using Avalonia.Android;
using ClaudeSessions.Conversations.Ui;

namespace ClaudeSessions.Conversations.Mobile;

/// <summary>Starts Avalonia with <see cref="ConversationsApplication"/>, connected to the bridge of the computer.</summary>
[Application]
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
        string privateFolder = FilesDir!.AbsolutePath;
        string cacheFolder = CacheDir!.AbsolutePath;
        ConversationsApplication.Connect = () => BridgeSetup.ConnectAsync(folder, privateFolder, cacheFolder);
        return base.CustomizeAppBuilder(builder);
    }
}
