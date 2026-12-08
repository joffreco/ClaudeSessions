using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClaudeSessions.Adapters;
using ClaudeSessions.Core.Transcripts.Domain;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// Updates the apps from Conversations. When ClaudeSessions runs, it holds files the update replaces and has
/// its own sessions to end in order, so the update is handed to it: it asks in its window, then quits with
/// the other apps and comes back with them. Otherwise Conversations runs the update itself, as ClaudeSessions
/// would: pull and compare, ask, publish while everything keeps running, then quit and let install.ps1
/// replace the apps and start Conversations again.
/// </summary>
/// <param name="owner">The window that owns the messages.</param>
/// <param name="settings">The wsl.exe to run.</param>
/// <param name="commands">The channel to ClaudeSessions.</param>
internal sealed class UpdateFlow(Window owner, AppSettings settings, ISessionCommands commands)
{
    private const string Caption = "Mise à jour";

    /// <summary>Runs the update to its end, or until the user declines or a step fails.</summary>
    /// <returns>A task that completes when the update is handed over, declined or failed; on success the app quits.</returns>
    public async Task RunAsync()
    {
        WindowOutcome delegated = await commands.UpdateAsync().ConfigureAwait(true);
        if (delegated == WindowOutcome.Done)
        {
            Inform("ClaudeSessions mène la mise à jour : réponds à ses questions dans sa fenêtre. Conversations se fermera avec lui et reviendra avec la nouvelle version.", MessageBoxImage.Information);
            return;
        }
        if (delegated == WindowOutcome.NoSuchWindow)
        {
            Inform("ClaudeSessions tourne sans fenêtre ouverte et ne peut pas mener la mise à jour. Quitte-le, puis recommence.", MessageBoxImage.Warning);
            return;
        }
        await RunHereAsync().ConfigureAwait(true);
    }

    private async Task RunHereAsync()
    {
        InstallSource? source = SelfUpdater.Source;
        if (source is null)
        {
            Inform("Cette installation ne vient pas d'un dépôt WSL. Relance install.ps1 depuis le dépôt pour activer la mise à jour.", MessageBoxImage.Information);
            return;
        }
        (UpdateCheck? check, string failure) result;
        using (Progress($"Vérification des mises à jour : git pull dans {source.RepoPath}…"))
        {
            result = await SelfUpdater.CheckAsync(settings.WslExecutable, source).ConfigureAwait(true);
        }
        if (result.check is not UpdateCheck check)
        {
            Inform("La vérification a échoué ; l'app continue avec la version actuelle.\n\n" + result.failure, MessageBoxImage.Error);
            return;
        }
        if (check.IsInstalled(SelfUpdater.InstalledRevision))
        {
            Inform($"Conversations est à jour (commit {check.Head[..7]}).", MessageBoxImage.Information);
            return;
        }
        if (!Confirm(Question(check)))
        {
            return;
        }
        WslRun build;
        using (Progress("Compilation de la nouvelle version…"))
        {
            build = await SelfUpdater.PublishAsync(settings.WslExecutable, source).ConfigureAwait(true);
        }
        if (!build.Succeeded)
        {
            Inform("La compilation a échoué ; l'app continue avec la version actuelle.\n\n" + build.Tail, MessageBoxImage.Error);
            return;
        }
        if (SelfUpdater.StartInstaller(source, "Conversations", waitForExit: true) is string error)
        {
            Inform("L'installeur n'a pas démarré ; l'app continue avec la version actuelle.\n\n" + error, MessageBoxImage.Error);
            return;
        }
        Application.Current.Shutdown();
    }

    private static string Question(UpdateCheck check)
    {
        string text = check.Changes.Count > 0
            ? "Une nouvelle version est disponible :\n\n" + SelfUpdater.BulletList(check.Changes)
            : $"Une autre version est disponible (commit {check.Head[..7]}).";
        if (check.HasUncommittedFiles)
        {
            text += $"\n\nLe dépôt a {check.UncommittedFiles} fichier(s) modifié(s) non commité(s) : la mise à jour les installe aussi.";
        }
        return text + "\n\nConversations se ferme pendant l'installation et revient ensuite. Installer maintenant ?";
    }

    private void Inform(string text, MessageBoxImage image)
    {
        MessageBox.Show(owner, text, Caption, MessageBoxButton.OK, image);
    }

    private bool Confirm(string text)
    {
        return MessageBox.Show(owner, text, Caption, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
    }

    // A small window shown while a step runs in WSL; it cancels nothing when closed.
    private ProgressWindow Progress(string message)
    {
        ProgressWindow window = new(message) { Owner = owner };
        window.Show();
        return window;
    }

    private sealed class ProgressWindow : Window, IDisposable
    {
        public ProgressWindow(string message)
        {
            Title = Caption;
            Width = 460;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Content = new TextBlock { Text = message + "\n\nLes sessions continuent pendant ce temps.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16) };
        }

        public void Dispose()
        {
            Close();
        }
    }
}
