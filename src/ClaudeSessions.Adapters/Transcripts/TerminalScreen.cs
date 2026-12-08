using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ClaudeSessions.Adapters.Transcripts;

/// <summary>
/// The screen of a terminal, rebuilt from what the session writes, to read what Claude Code shows: its field, its
/// menus. A small emulator: the cursor moves, erasures, scrolling and the alternate screen that ConPTY emits, and of
/// the attributes only the faint one, which Claude Code gives the hints shown in an empty field. Not thread safe.
/// </summary>
public sealed class TerminalScreen
{
    private enum State
    {
        Ground,
        Escape,
        EscapeIntermediate,
        Csi,
        Osc,
        OscEscape,
        Dcs,
        DcsEscape,
    }

    private readonly StringBuilder _parameters = new();
    private Cell[][] _main;
    private Cell[][]? _alternate;
    private Cell[][] _cells;
    private int _x;
    private int _y;
    private int _savedX;
    private int _savedY;
    private int _top;
    private int _bottom;
    private bool _faint;
    private bool _wrapPending;
    private State _state = State.Ground;
    private char _highSurrogate;

    /// <summary>Creates a blank screen.</summary>
    /// <param name="columns">Its width, in cells.</param>
    /// <param name="rows">Its height, in rows.</param>
    public TerminalScreen(int columns, int rows)
    {
        Columns = Math.Max(1, columns);
        Rows = Math.Max(1, rows);
        _main = Blank(Columns, Rows);
        _cells = _main;
        _bottom = Rows - 1;
    }

    /// <summary>Gets the screen's width, in cells.</summary>
    public int Columns { get; private set; }

    /// <summary>Gets the screen's height, in rows.</summary>
    public int Rows { get; private set; }

    /// <summary>Takes a new size, keeping what fits; ConPTY draws the whole screen again after a resize.</summary>
    /// <param name="columns">The new width.</param>
    /// <param name="rows">The new height.</param>
    public void Resize(int columns, int rows)
    {
        columns = Math.Max(1, columns);
        rows = Math.Max(1, rows);
        if (columns == Columns && rows == Rows)
        {
            return;
        }
        _main = Copy(_main, columns, rows);
        _alternate = _alternate is null ? null : Copy(_alternate, columns, rows);
        _cells = ReferenceEquals(_cells, _main) ? _main : _alternate ?? _main;
        Columns = columns;
        Rows = rows;
        _top = 0;
        _bottom = rows - 1;
        _x = Math.Min(_x, columns - 1);
        _y = Math.Min(_y, rows - 1);
        _wrapPending = false;
    }

    /// <summary>Takes what the terminal was written.</summary>
    /// <param name="output">The output, escape sequences included.</param>
    public void Feed(string output)
    {
        foreach (char c in output)
        {
            Take(c);
        }
    }

    /// <summary>A row as text, without its trailing blanks.</summary>
    /// <param name="row">The row, from 0 at the top.</param>
    /// <param name="withFaint">False to leave out the faint cells, such as the hint of an empty field.</param>
    /// <returns>The text.</returns>
    public string Line(int row, bool withFaint = true)
    {
        StringBuilder line = new(Columns);
        foreach (Cell cell in _cells[row])
        {
            if (!cell.Covered)
            {
                line.Append(cell.Text is null || (cell.Faint && !withFaint) ? " " : cell.Text);
            }
        }
        return line.ToString().TrimEnd();
    }

    /// <summary>The whole screen as text, one line per row, without trailing blanks.</summary>
    /// <returns>The text.</returns>
    public override string ToString()
    {
        List<string> lines = [];
        for (int row = 0; row < Rows; row++)
        {
            lines.Add(Line(row));
        }
        return string.Join('\n', lines).TrimEnd();
    }

    private void Take(char c)
    {
        switch (_state)
        {
            case State.Ground:
                Ground(c);
                break;
            case State.Escape:
                Escape(c);
                break;
            case State.EscapeIntermediate:
                // A charset choice such as ESC ( B: its final character ends it.
                _state = State.Ground;
                break;
            case State.Csi:
                if (c is >= '@' and <= '~')
                {
                    Csi(c, _parameters.ToString());
                    _state = State.Ground;
                }
                else
                {
                    _parameters.Append(c);
                }
                break;
            case State.Osc:
                _state = c == '\a' ? State.Ground : c == '\u001b' ? State.OscEscape : State.Osc;
                break;
            case State.OscEscape:
                _state = c == '\\' ? State.Ground : State.Osc;
                break;
            case State.Dcs:
                _state = c == '\u001b' ? State.DcsEscape : State.Dcs;
                break;
            case State.DcsEscape:
                _state = c == '\\' ? State.Ground : State.Dcs;
                break;
        }
    }

    private void Ground(char c)
    {
        switch (c)
        {
            case '\u001b':
                _state = State.Escape;
                return;
            case '\r':
                _x = 0;
                _wrapPending = false;
                return;
            case '\n' or '\v' or '\f':
                LineFeed();
                return;
            case '\b':
                _x = Math.Max(0, _x - 1);
                _wrapPending = false;
                return;
            case '\t':
                _x = Math.Min(Columns - 1, ((_x / 8) + 1) * 8);
                return;
        }
        if (char.IsHighSurrogate(c))
        {
            _highSurrogate = c;
            return;
        }
        if (char.IsLowSurrogate(c))
        {
            if (_highSurrogate != 0)
            {
                Print(string.Concat(_highSurrogate.ToString(), c.ToString()));
            }
            _highSurrogate = '\0';
            return;
        }
        if (!char.IsControl(c))
        {
            Print(c.ToString());
        }
    }

    private void Escape(char c)
    {
        _state = State.Ground;
        switch (c)
        {
            case '[':
                _parameters.Clear();
                _state = State.Csi;
                break;
            case ']':
                _state = State.Osc;
                break;
            case 'P':
                _state = State.Dcs;
                break;
            case '(' or ')' or '*' or '+' or '#' or '%':
                _state = State.EscapeIntermediate;
                break;
            case '7':
                SaveCursor();
                break;
            case '8':
                RestoreCursor();
                break;
            case 'D':
                LineFeed();
                break;
            case 'E':
                _x = 0;
                LineFeed();
                break;
            case 'M':
                ReverseIndex();
                break;
            case 'c':
                Reset();
                break;
        }
    }

    private void Csi(char final, string parameters)
    {
        bool isPrivate = parameters.StartsWith('?');
        string[] parts = parameters.TrimStart('?', '>', '<', '=').Split(';');
        int Arg(int index, int fallback)
        {
            return index < parts.Length && int.TryParse(parts[index], NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0 ? value : fallback;
        }

        if (isPrivate)
        {
            if (final is 'h' or 'l' && Array.Exists(parts, part => part is "1049" or "47" or "1047"))
            {
                SwitchScreen(final == 'h');
            }
            return;
        }
        _wrapPending = false;
        switch (final)
        {
            case 'A':
                _y = Math.Max(_y >= _top ? _top : 0, _y - Arg(0, 1));
                break;
            case 'B':
                _y = Math.Min(_y <= _bottom ? _bottom : Rows - 1, _y + Arg(0, 1));
                break;
            case 'C':
                _x = Math.Min(Columns - 1, _x + Arg(0, 1));
                break;
            case 'D':
                _x = Math.Max(0, _x - Arg(0, 1));
                break;
            case 'E':
                _x = 0;
                _y = Math.Min(Rows - 1, _y + Arg(0, 1));
                break;
            case 'F':
                _x = 0;
                _y = Math.Max(0, _y - Arg(0, 1));
                break;
            case 'G' or '`':
                _x = Math.Clamp(Arg(0, 1) - 1, 0, Columns - 1);
                break;
            case 'd':
                _y = Math.Clamp(Arg(0, 1) - 1, 0, Rows - 1);
                break;
            case 'H' or 'f':
                _y = Math.Clamp(Arg(0, 1) - 1, 0, Rows - 1);
                _x = Math.Clamp(Arg(1, 1) - 1, 0, Columns - 1);
                break;
            case 'J':
                EraseDisplay(int.TryParse(parts[0], CultureInfo.InvariantCulture, out int mode) ? mode : 0);
                break;
            case 'K':
                EraseLine(int.TryParse(parts[0], CultureInfo.InvariantCulture, out int lineMode) ? lineMode : 0);
                break;
            case 'X':
                Fill(_y, _x, Math.Min(Columns, _x + Arg(0, 1)));
                break;
            case 'P':
                DeleteCells(Arg(0, 1));
                break;
            case '@':
                InsertCells(Arg(0, 1));
                break;
            case 'L':
                InsertLines(Arg(0, 1));
                break;
            case 'M':
                DeleteLines(Arg(0, 1));
                break;
            case 'S':
                ScrollUp(Arg(0, 1));
                break;
            case 'T':
                ScrollDown(Arg(0, 1));
                break;
            case 'r':
                _top = Math.Clamp(Arg(0, 1) - 1, 0, Rows - 1);
                _bottom = Math.Clamp(Arg(1, Rows) - 1, _top, Rows - 1);
                _x = 0;
                _y = 0;
                break;
            case 's':
                SaveCursor();
                break;
            case 'u':
                RestoreCursor();
                break;
            case 'm':
                Attributes(parts);
                break;
        }
    }

    // Only the faint attribute counts; the colors are skipped with their own parameters.
    private void Attributes(string[] parts)
    {
        for (int index = 0; index < parts.Length; index++)
        {
            string part = parts[index].Split(':')[0];
            switch (part)
            {
                case "" or "0" or "22":
                    _faint = false;
                    break;
                case "2":
                    _faint = true;
                    break;
                case "38" or "48" or "58":
                    index += index + 1 < parts.Length && parts[index + 1] == "5" ? 2 : index + 1 < parts.Length && parts[index + 1] == "2" ? 4 : 0;
                    break;
            }
        }
    }

    private void Print(string text)
    {
        int width = WidthOf(text);
        if (_wrapPending || _x + width > Columns)
        {
            _x = 0;
            LineFeed();
        }
        _cells[_y][_x] = new Cell(text, _faint, false);
        if (width == 2 && _x + 1 < Columns)
        {
            _cells[_y][_x + 1] = new Cell(null, _faint, true);
        }
        _x += width;
        if (_x >= Columns)
        {
            _x = Columns - 1;
            _wrapPending = true;
        }
    }

    private void LineFeed()
    {
        _wrapPending = false;
        if (_y == _bottom)
        {
            ScrollUp(1);
        }
        else if (_y < Rows - 1)
        {
            _y++;
        }
    }

    private void ReverseIndex()
    {
        if (_y == _top)
        {
            ScrollDown(1);
        }
        else if (_y > 0)
        {
            _y--;
        }
    }

    private void ScrollUp(int count)
    {
        for (int step = 0; step < count; step++)
        {
            for (int row = _top; row < _bottom; row++)
            {
                _cells[row] = _cells[row + 1];
            }
            _cells[_bottom] = BlankRow(Columns);
        }
    }

    private void ScrollDown(int count)
    {
        for (int step = 0; step < count; step++)
        {
            for (int row = _bottom; row > _top; row--)
            {
                _cells[row] = _cells[row - 1];
            }
            _cells[_top] = BlankRow(Columns);
        }
    }

    private void InsertLines(int count)
    {
        if (_y < _top || _y > _bottom)
        {
            return;
        }
        int top = _top;
        _top = _y;
        ScrollDown(Math.Min(count, _bottom - _y + 1));
        _top = top;
        _x = 0;
    }

    private void DeleteLines(int count)
    {
        if (_y < _top || _y > _bottom)
        {
            return;
        }
        int top = _top;
        _top = _y;
        ScrollUp(Math.Min(count, _bottom - _y + 1));
        _top = top;
        _x = 0;
    }

    private void DeleteCells(int count)
    {
        Cell[] row = _cells[_y];
        count = Math.Min(count, Columns - _x);
        Array.Copy(row, _x + count, row, _x, Columns - _x - count);
        Array.Fill(row, default, Columns - count, count);
    }

    private void InsertCells(int count)
    {
        Cell[] row = _cells[_y];
        count = Math.Min(count, Columns - _x);
        Array.Copy(row, _x, row, _x + count, Columns - _x - count);
        Array.Fill(row, default, _x, count);
    }

    private void EraseDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                Fill(_y, _x, Columns);
                for (int row = _y + 1; row < Rows; row++)
                {
                    _cells[row] = BlankRow(Columns);
                }
                break;
            case 1:
                Fill(_y, 0, _x + 1);
                for (int row = 0; row < _y; row++)
                {
                    _cells[row] = BlankRow(Columns);
                }
                break;
            default:
                for (int row = 0; row < Rows; row++)
                {
                    _cells[row] = BlankRow(Columns);
                }
                break;
        }
    }

    private void EraseLine(int mode)
    {
        switch (mode)
        {
            case 0:
                Fill(_y, _x, Columns);
                break;
            case 1:
                Fill(_y, 0, _x + 1);
                break;
            default:
                Fill(_y, 0, Columns);
                break;
        }
    }

    private void Fill(int row, int from, int to)
    {
        Array.Fill(_cells[row], default, from, Math.Max(0, Math.Min(Columns, to) - from));
    }

    private void SaveCursor()
    {
        _savedX = _x;
        _savedY = _y;
    }

    private void RestoreCursor()
    {
        _x = Math.Min(_savedX, Columns - 1);
        _y = Math.Min(_savedY, Rows - 1);
        _wrapPending = false;
    }

    private void SwitchScreen(bool alternate)
    {
        if (alternate)
        {
            SaveCursor();
            _alternate = Blank(Columns, Rows);
            _cells = _alternate;
        }
        else
        {
            _cells = _main;
            _alternate = null;
            RestoreCursor();
        }
    }

    private void Reset()
    {
        _main = Blank(Columns, Rows);
        _alternate = null;
        _cells = _main;
        _x = 0;
        _y = 0;
        _top = 0;
        _bottom = Rows - 1;
        _faint = false;
        _wrapPending = false;
    }

    // Two cells for the wide characters of East Asian scripts and for most emoji, one for the rest.
    private static int WidthOf(string text)
    {
        int code = char.ConvertToUtf32(text, 0);
        return code is (>= 0x1100 and <= 0x115F) or (>= 0x2E80 and <= 0xA4CF) or (>= 0xAC00 and <= 0xD7A3)
            or (>= 0xF900 and <= 0xFAFF) or (>= 0xFE30 and <= 0xFE4F) or (>= 0xFF00 and <= 0xFF60) or (>= 0xFFE0 and <= 0xFFE6)
            or (>= 0x1F300 and <= 0x1F64F) or (>= 0x1F900 and <= 0x1F9FF) or (>= 0x20000 and <= 0x3FFFD)
            ? 2
            : 1;
    }

    private static Cell[][] Blank(int columns, int rows)
    {
        Cell[][] cells = new Cell[rows][];
        for (int row = 0; row < rows; row++)
        {
            cells[row] = BlankRow(columns);
        }
        return cells;
    }

    private static Cell[] BlankRow(int columns)
    {
        return new Cell[columns];
    }

    private static Cell[][] Copy(Cell[][] source, int columns, int rows)
    {
        Cell[][] cells = Blank(columns, rows);
        int offset = Math.Max(0, source.Length - rows);
        for (int row = 0; row < Math.Min(rows, source.Length); row++)
        {
            Array.Copy(source[row + offset], cells[row], Math.Min(columns, source[row + offset].Length));
        }
        return cells;
    }

    // One cell: its character, null when blank; covered by the wide character before it, it shows nothing.
    private readonly record struct Cell(string? Text, bool Faint, bool Covered);
}
