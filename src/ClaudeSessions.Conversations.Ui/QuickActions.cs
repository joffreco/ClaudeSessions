using System.Collections.Generic;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>An entry of the ✦ menu beside the field: a command written for the user to finish and send.</summary>
/// <param name="Label">What the menu shows.</param>
/// <param name="Detail">What it does, in a few words under the label.</param>
/// <param name="Icon">Its outline, one of <see cref="Icons"/>.</param>
/// <param name="Command">What it puts at the start of the field; <c>/rewind</c> opens the dialog instead.</param>
internal sealed record QuickAction(string Label, string Detail, string Icon, string Command);

/// <summary>
/// The owner's own functions, offered by the ✦ menu beside the field, in this order. Add one here to have it on
/// Windows and on Android alike.
/// </summary>
internal static class QuickActions
{
    /// <summary>The command that opens the dialog to go back, rather than being written.</summary>
    public const string Rewind = "/rewind";

    /// <summary>Gets the functions, in the order of the menu.</summary>
    public static IReadOnlyList<QuickAction> All { get; } =
    [
        new("Continuer", "Laisser Claude poursuivre ; envoie « continue » tout de suite", Icons.Continue, Continue),
        new("Regard neuf", "Contre-vérifier par un agent vierge ; précise quoi, puis envoie", Icons.Eye, "/regard-neuf "),
        new("Compacter", "Résumer la conversation ; ajoute ce qu'il faut garder, puis envoie", Icons.Compact, "/compact "),
        new("Revenir en arrière", "Reprendre la conversation avant un de tes messages", Icons.Undo, Rewind),
        new("Joindre des images", "Choisir des images à envoyer avec le message", Icons.Attach, Attach),
    ];

    /// <summary>The word that lets Claude go on, sent at once when the field is empty.</summary>
    public const string Continue = "continue";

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
