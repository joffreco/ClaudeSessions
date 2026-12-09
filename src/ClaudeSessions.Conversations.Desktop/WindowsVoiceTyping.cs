using System.Runtime.InteropServices;
using ClaudeSessions.Core.Transcripts.Interfaces;

namespace ClaudeSessions.Conversations.Desktop;

/// <summary>
/// Turns the voice typing of Windows on and off by pressing Win+H for the user, the shortcut that toggles it. Windows
/// does not tell whether voice typing listens, so the state kept here drifts when Windows stops listening by itself,
/// after a long silence or when the focus leaves the field.
/// </summary>
internal sealed partial class WindowsVoiceTyping : IVoiceTyping
{
    private const byte LeftWindowsKey = 0x5B;
    private const byte HKey = 0x48;
    private const uint KeyUp = 0x0002;

    /// <inheritdoc />
    public bool IsOn { get; private set; }

    /// <inheritdoc />
    public void Toggle()
    {
        KeyboardEvent(LeftWindowsKey, 0, 0, 0);
        KeyboardEvent(HKey, 0, 0, 0);
        KeyboardEvent(HKey, 0, KeyUp, 0);
        KeyboardEvent(LeftWindowsKey, 0, KeyUp, 0);
        IsOn = !IsOn;
    }

    /// <inheritdoc />
    public void Forget()
    {
        IsOn = false;
    }

    [LibraryImport("user32.dll", EntryPoint = "keybd_event")]
    private static partial void KeyboardEvent(byte virtualKey, byte scanCode, uint flags, nuint extraInfo);
}
