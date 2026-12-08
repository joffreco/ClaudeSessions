using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClaudeSessions.Core.Domain;

/// <summary>
/// Tells whether what the terminal wrote to a session may have changed its prompt: a typed or pasted
/// character, a key pressed in win32-input-mode. Focus reports, key releases, lone modifiers, answers of
/// the terminal to the session's queries and mouse reports change nothing. Anything it cannot read counts
/// as typing, so that a doubt never lets a draft be lost.
/// </summary>
public static class TypingFilter
{
    private const char Escape = '\u001b';
    private const char Bell = '\u0007';

    private static readonly HashSet<int> ModifierKeys = [16, 17, 18, 20, 91, 92, 144, 145, 160, 161, 162, 163, 164, 165];

    /// <summary>Tells whether a write may have changed the prompt.</summary>
    /// <param name="data">Everything written to the session at once.</param>
    /// <returns>True when it holds a character or a key press; false when it holds only neutral sequences.</returns>
    public static bool IsTyping(string data)
    {
        int index = 0;
        while (index < data.Length)
        {
            if (data[index] != Escape)
            {
                return true;
            }
            int next = index + 1;
            if (next < data.Length && data[next] == '[')
            {
                if (!TrySkipNeutralCsi(data, next + 1, out index))
                {
                    return true;
                }
            }
            else if (next < data.Length && data[next] == ']')
            {
                if (!TrySkipOsc(data, next + 1, out index))
                {
                    return true;
                }
            }
            else
            {
                return true;
            }
        }
        return false;
    }

    private static bool TrySkipNeutralCsi(string data, int start, out int end)
    {
        int index = start;
        while (index < data.Length && data[index] is >= ' ' and <= '?')
        {
            index++;
        }
        end = index + 1;
        return index < data.Length && data[index] is >= '@' and <= '~' && IsNeutralCsi(data[start..index], data[index]);
    }

    private static bool IsNeutralCsi(string parameters, char final)
    {
        return final switch
        {
            'I' or 'O' => parameters.Length == 0,
            'M' or 'm' => parameters.StartsWith('<'),
            'R' => IsNumberList(parameters),
            'c' => parameters.StartsWith('?') || parameters.StartsWith('>'),
            '~' => parameters is "200" or "201",
            '_' => IsNeutralKeyRecord(parameters),
            _ => false,
        };
    }

    private static bool IsNeutralKeyRecord(string parameters)
    {
        string[] fields = parameters.Split(';');
        if (fields.Length < 4 || !TryReadField(fields[3], out int keyDown) || !TryReadField(fields[0], out int virtualKey))
        {
            return false;
        }
        return keyDown == 0 || ModifierKeys.Contains(virtualKey);
    }

    private static bool TryReadField(string field, out int value)
    {
        return int.TryParse(field, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsNumberList(string parameters)
    {
        string[] fields = parameters.Split(';');
        return fields.Length == 2 && Array.TrueForAll(fields, field => TryReadField(field, out _));
    }

    private static bool TrySkipOsc(string data, int start, out int end)
    {
        for (int index = start; index < data.Length; index++)
        {
            if (data[index] == Bell)
            {
                end = index + 1;
                return true;
            }
            if (data[index] == Escape && index + 1 < data.Length && data[index + 1] == '\\')
            {
                end = index + 2;
                return true;
            }
        }
        end = data.Length;
        return false;
    }
}
