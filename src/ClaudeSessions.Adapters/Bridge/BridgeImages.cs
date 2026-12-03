namespace ClaudeSessions.Adapters.Bridge;

/// <summary>
/// The only folder a device may write to through the bridge: where the images sent with a message are saved,
/// as the computer running the bridge reaches it and as the sessions read it.
/// </summary>
/// <param name="Folder">The folder, as the bridge writes to it, such as <c>\\wsl.localhost\Ubuntu\home\joff\.claude\session-images</c>.</param>
/// <param name="WslFolder">The same folder as the sessions name it, such as <c>/home/joff/.claude/session-images</c>.</param>
public sealed record BridgeImages(string Folder, string WslFolder);
