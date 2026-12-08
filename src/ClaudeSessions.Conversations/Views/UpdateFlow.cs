using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ClaudeSessions.Adapters;

namespace ClaudeSessions.Conversations.Views;

/// <summary>
/// Updates Conversations alone, whether ClaudeSessions runs or not: Conversations lives in its own folder, with its own
/// copy of its assemblies, so it is replaced while ClaudeSessions, its sessions and Consignes keep running. The steps
/// are those of ClaudeSessions' update: pull and compare, ask, publish Conversations while it keeps running, then quit
/// and let install.ps1 -ConversationsOnly replace its folder and start it again.
/// </summary>
/// <param name="owner">The window that owns the messages.</param>
/// <param name="settings">The wsl.exe to run.</param>
internal sealed class UpdateFlow(Window owner, AppSettings settings)
{
    private const string Caption = "Mise à jour";

    /// <summary>Runs the update to its end, or until the user declines or a step fails.</summary>
    /// <returns>A task that completes when the update is declined or failed; on success the app quits.</returns>
    public async Task RunAsync()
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
            build = await SelfUpdater.PublishAsync(settings.WslExecutable, source, conversationsOnly: true).ConfigureAwait(true);
        }
        if (!build.Succeeded)
        {
            Inform("La compilation a échoué ; l'app continue avec la version actuelle.\n\n" + build.Tail, MessageBoxImage.Error);
            return;
        }
        if (SelfUpdater.StartInstaller(source, "Conversations", conversationsOnly: true) is string error)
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
        return text
            + "\n\nSeul Conversations se ferme pendant l'installation et revient ensuite : ClaudeSessions, ses sessions et Consignes continuent."
            + "\n\nCe qui touche aussi ClaudeSessions n'agit qu'après sa propre mise à jour (☰ de ClaudeSessions) : une nouvelle commande, que Conversations signale par « ClaudeSessions ne répond pas », ou un changement de ce que ClaudeSessions écrit pour Conversations (l'espace de travail, l'état des onglets), qu'une version plus récente de Conversations pourrait mal lire sans rien dire."
            + "\n\nInstaller maintenant ?";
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
