using System.Collections.Generic;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>An entry of the ✦ menu beside the field: a command sent at once, or an action of the app.</summary>
/// <param name="Label">What the menu shows.</param>
/// <param name="Detail">What it does, in a few words under the label.</param>
/// <param name="Icon">Its outline, one of <see cref="Icons"/>.</param>
/// <param name="Command">
/// What it puts at the start of the field; <c>/rewind</c> opens the dialog instead, and <c>/clear</c> is sent alone
/// once confirmed.
/// </param>
/// <param name="Sends">Whether the field is sent as soon as the command is put in it, without Enter.</param>
internal sealed record QuickAction(string Label, string Detail, string Icon, string Command, bool Sends = false);

/// <summary>
/// The owner's own functions, offered by the ✦ menu beside the field, in this order. Add one here to have it on
/// Windows and on Android alike.
/// </summary>
internal static class QuickActions
{
    /// <summary>The command that opens the dialog to go back, rather than being written.</summary>
    public const string Rewind = "/rewind";

    /// <summary>The command that empties the conversation: confirmed first, sent alone, the draft kept.</summary>
    public const string Clear = "/clear";

    /// <summary>Gets the functions, in the order of the menu.</summary>
    public static IReadOnlyList<QuickAction> All { get; } =
    [
        new("Continuer", "Laisser Claude poursuivre ; envoie « continue » tout de suite", Icons.Continue, "continue ", Sends: true),
        new("Regard neuf", "Contre-vérifier par un agent vierge ; envoie tout de suite", Icons.Eye, "/regard-neuf ", Sends: true),
        new("Compacter", "Résumer la conversation ; envoie tout de suite", Icons.Compact, "/compact ", Sends: true),
        new("Effacer la conversation", "Repartir d'une conversation vide (/clear) ; demande confirmation", Icons.Clear, Clear),
        new("Revenir en arrière", "Reprendre la conversation avant un de tes messages", Icons.Undo, Rewind),
        new("Joindre des images", "Choisir des images à envoyer avec le message", Icons.Attach, Attach),
    ];

    /// <summary>The entry that picks images to join, offered only where they can be sent.</summary>
    public const string Attach = "attach";

    /// <summary>Gets the functions offered, without joining images where they cannot be sent.</summary>
    /// <param name="imagesAllowed">Whether this connection can send images.</param>
    /// <returns>The functions, in the order of the menu.</returns>
    public static IReadOnlyList<QuickAction> Offered(bool imagesAllowed)
    {
        return imagesAllowed ? All : [.. System.Linq.Enumerable.Where(All, action => action.Command != Attach)];
    }

    /// <summary>Puts a command at the start of what the field holds, a slash command being read only there.</summary>
    /// <param name="command">The command, ending with a space when it takes words after it.</param>
    /// <param name="field">What the field holds.</param>
    /// <returns>The new text of the field.</returns>
    public static string Prefill(string command, string? field)
    {
        string rest = (field ?? "").TrimStart();
        if (rest.StartsWith(command.TrimEnd(), System.StringComparison.Ordinal))
        {
            return rest;
        }
        return command + rest;
    }
}
