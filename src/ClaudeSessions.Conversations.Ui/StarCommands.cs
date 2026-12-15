using System;
using System.Collections.Generic;
using System.Linq;
using ClaudeSessions.Core.Domain;
using ClaudeSessions.Core.Transcripts.Domain;

namespace ClaudeSessions.Conversations.Ui;

/// <summary>An entry of the ✦ menu beside the field: a command sent at once, or an action of the app.</summary>
/// <param name="Label">What the menu shows.</param>
/// <param name="Detail">What it does, in a few words under the label.</param>
/// <param name="Icon">Its outline, one of <see cref="Icons"/>.</param>
/// <param name="Command">
/// What it puts at the start of the field; <c>/rewind</c> opens the dialog instead, <c>/clear</c> is sent alone
/// once confirmed, and the model entry opens the list of models.
/// </param>
/// <param name="Sends">Whether the field is sent as soon as the command is put in it, without Enter.</param>
internal sealed record StarCommand(string Label, string Detail, string Icon, string Command, bool Sends = false);

/// <summary>
/// The owner's own functions, offered by the ✦ menu beside the field, in this order, each where the tab's program can
/// carry it out. Add one here to have it on Windows and on Android alike.
/// </summary>
internal static class StarCommands
{
    /// <summary>The command that opens the dialog to go back, rather than being written.</summary>
    public const string Rewind = "/rewind";

    /// <summary>The command that empties the conversation: confirmed first, sent alone, the draft kept.</summary>
    public const string Clear = "/clear";

    /// <summary>The entry that picks images to join, offered only where they can be sent.</summary>
    public const string Attach = "attach";

    /// <summary>The entry that opens the list of the models the tab's program can switch to.</summary>
    public const string Model = "model";

    private const string FreshLook = "/regard-neuf ";

    /// <summary>Gets the functions, in the order of the menu.</summary>
    public static IReadOnlyList<StarCommand> All { get; } =
    [
        new("Continuer", "Laisser le modèle poursuivre ; envoie « continue » tout de suite", Icons.Continue, "continue ", Sends: true),
        new("Regard neuf", "Contre-vérifier par un agent vierge ; envoie tout de suite", Icons.Eye, FreshLook, Sends: true),
        new("Compacter", "Résumer la conversation ; envoie tout de suite", Icons.Compact, "/compact ", Sends: true),
        new("Modèle", "Changer le modèle de cet onglet", Icons.Model, Model),
        new("Effacer la conversation", "Repartir d'une conversation vide (/clear) ; demande confirmation", Icons.Clear, Clear),
        new("Revenir en arrière", "Reprendre la conversation avant un de tes messages", Icons.Undo, Rewind),
        new("Joindre des images", "Choisir des images à envoyer avec le message", Icons.Attach, Attach),
    ];

    /// <summary>Gets the functions the tab's program can carry out.</summary>
    /// <param name="traits">What the program can do.</param>
    /// <param name="imagesAllowed">Whether this connection can send images.</param>
    /// <returns>The functions, in the order of the menu.</returns>
    public static IReadOnlyList<StarCommand> Offered(TabKindTraits traits, bool imagesAllowed)
    {
        return
        [
            .. All.Where(command => command.Command switch
            {
                FreshLook => traits.RunsOwnerSkills,
                Rewind => traits.CanRewind,
                Attach => imagesAllowed && traits.TakesImages,
                _ => true,
            }),
        ];
    }

    /// <summary>
    /// Gets Claude Code's models by their aliases, which follow the latest version of each; the one the session runs
    /// is marked from the model id its status line gave.
    /// </summary>
    /// <param name="currentModelId">The id of the model the session runs, such as <c>claude-opus-5-5</c>; null when unknown.</param>
    /// <returns>The models, from the most capable to the fastest.</returns>
    public static IReadOnlyList<ModelChoice> ClaudeModels(string? currentModelId)
    {
        bool Runs(string alias) => currentModelId?.Contains(alias, StringComparison.OrdinalIgnoreCase) == true;
        return
        [
            new("opus", "Opus", "Le plus capable", Runs("opus")),
            new("sonnet", "Sonnet", "L'équilibre entre capacité et vitesse", Runs("sonnet")),
            new("haiku", "Haiku", "Le plus rapide", Runs("haiku")),
        ];
    }

    /// <summary>Writes the command that switches the tab's program to a model.</summary>
    /// <param name="traits">What the program can do.</param>
    /// <param name="model">The model.</param>
    /// <returns>The command, such as <c>/model opus</c> or <c>/modele qwen3-coder:30b</c>.</returns>
    public static string SwitchTo(TabKindTraits traits, ModelChoice model)
    {
        return traits.ModelCommand + " " + model.Name;
    }

    /// <summary>Puts a command at the start of what the field holds, a slash command being read only there.</summary>
    /// <param name="command">The command, ending with a space when it takes words after it.</param>
    /// <param name="field">What the field holds.</param>
    /// <returns>The new text of the field.</returns>
    public static string Prefill(string command, string? field)
    {
        string rest = (field ?? "").TrimStart();
        if (rest.StartsWith(command.TrimEnd(), StringComparison.Ordinal))
        {
            return rest;
        }
        return command + rest;
    }
}
