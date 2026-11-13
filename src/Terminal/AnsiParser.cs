using System.Globalization;
using System.Text;

namespace CmdDock.Terminal;

/// <summary>
/// 足够覆盖 Windows 控制台输出的 VT100/xterm 解析器。
/// </summary>
public sealed class AnsiParser
{
    private enum State
    {
        Ground,
        Escape,
        EscapeIntermediate,
        Charset,
        Csi,
        Osc,
        OscEscape,
        Dcs,
        DcsEscape,
        IgnoreString,
        IgnoreStringEscape,
    }

    private readonly TerminalBuffer _buffer;
    private readonly List<int> _parameters = new(8);
    private readonly StringBuilder _osc = new();
    private State _state = State.Ground;
    private int _parameter;
    private bool _parameterStarted;
    private char _privateMarker;
    private char _intermediate;
    private char _charsetTarget;
    private bool _g0Graphics;
    private bool _applicationCursorKeys;
    private bool _bracketedPaste;

    public AnsiParser(TerminalBuffer buffer)
    {
        _buffer = buffer;
    }

    public bool ApplicationCursorKeys => _applicationCursorKeys;
    public bool BracketedPaste => _bracketedPaste;

    public void Reset()
    {
        _state = State.Ground;
        _parameters.Clear();
        _parameter = 0;
        _parameterStarted = false;
        _privateMarker = '\0';
        _intermediate = '\0';
        _osc.Clear();
        _g0Graphics = false;
        _applicationCursorKeys = false;
        _bracketedPaste = false;
    }

    public void Feed(string text)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (_state == State.Ground && char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                _buffer.PutText(text.Substring(i, 2));
                i++;
                continue;
            }

            Handle(ch);
        }
    }

    private void Handle(char ch)
    {
        switch (_state)
        {
            case State.Ground:
                Ground(ch);
                break;
            case State.Escape:
                Escape(ch);
                break;
            case State.EscapeIntermediate:
                EscapeIntermediate(ch);
                break;
            case State.Charset:
                DesignateCharset(ch);
                break;
            case State.Csi:
                Csi(ch);
                break;
            case State.Osc:
                Osc(ch);
                break;
            case State.OscEscape:
                if (ch == '\\')
                {
                    DispatchOsc();
                    _state = State.Ground;
                }
                else
                {
                    DispatchOsc();
                    _state = State.Ground;
                    Handle(ch);
                }

                break;
            case State.Dcs:
                if (ch == 0x1B)
                {
                    _state = State.DcsEscape;
                }
                else if (ch == 0x07)
                {
                    _state = State.Ground;
                }

                break;
            case State.DcsEscape:
                _state = ch == '\\' ? State.Ground : State.Dcs;
                break;
            case State.IgnoreString:
                if (ch == 0x1B)
                {
                    _state = State.IgnoreStringEscape;
                }
                else if (ch == 0x07)
                {
                    _state = State.Ground;
                }

                break;
            case State.IgnoreStringEscape:
                _state = ch == '\\' ? State.Ground : State.IgnoreString;
                break;
        }
    }

    private void Ground(char ch)
    {
        if (ch == 0x1B)
        {
            _state = State.Escape;
            return;
        }

        if (ch < 0x20)
        {
            Control(ch);
            return;
        }

        if (ch == 0x7F)
        {
            return;
        }

        var text = ch.ToString();
        if (char.IsSurrogate(ch))
        {
            return;
        }

        if (_g0Graphics)
        {
            text = MapDecGraphics(ch);
        }

        _buffer.PutText(text);
    }

    private void Control(char ch)
    {
        switch (ch)
        {
            case '\a':
                _buffer.BellRing();
                break;
            case '\b':
                _buffer.Backspace();
                break;
            case '\t':
                _buffer.Tab();
                break;
            case '\n':
            case '\v':
            case '\f':
                _buffer.LineFeed();
                break;
            case '\r':
                _buffer.CarriageReturn();
                break;
            case (char)0x0E:
                _g0Graphics = true;
                break;
            case (char)0x0F:
                _g0Graphics = false;
                break;
        }
    }

    private void Escape(char ch)
    {
        switch (ch)
        {
            case '[':
                ResetCsi();
                _state = State.Csi;
                return;
            case ']':
                _osc.Clear();
                _state = State.Osc;
                return;
            case 'P':
            case 'X':
            case '^':
            case '_':
                _state = ch == 'P' ? State.Dcs : State.IgnoreString;
                return;
            case '(':
            case ')':
            case '*':
            case '+':
            case '-':
            case '.':
            case '/':
                _charsetTarget = ch;
                _state = State.Charset;
                return;
            case '7':
                _buffer.SaveCursor();
                break;
            case '8':
                _buffer.RestoreCursor();
                break;
            case 'D':
                _buffer.LineFeed();
                break;
            case 'E':
                _buffer.CarriageReturn();
                _buffer.LineFeed();
                break;
            case 'M':
                _buffer.ReverseLineFeed();
                break;
            case 'c':
                _buffer.Reset();
                Reset();
                break;
            case '#':
                _intermediate = '#';
                _state = State.EscapeIntermediate;
                return;
            case 'N':
            case 'O':
            case '=':
            case '>':
            case '\\':
                break;
        }

        _state = State.Ground;
    }

    private void EscapeIntermediate(char ch)
    {
        if (_intermediate == '#' && ch == '8')
        {
            for (var r = 0; r < _buffer.Rows; r++)
            {
                _buffer.SetCursor(0, r);
                for (var c = 0; c < _buffer.Columns; c++)
                {
                    _buffer.PutText("E");
                }
            }

            _buffer.SetCursor(0, 0);
        }

        _intermediate = '\0';
        _state = State.Ground;
    }

    private void DesignateCharset(char ch)
    {
        if (_charsetTarget == '(')
        {
            _g0Graphics = ch == '0';
        }

        _state = State.Ground;
    }

    private static string MapDecGraphics(char ch)
    {
        return ch switch
        {
            '`' => "◆",
            'a' => "▒",
            'b' => "␉",
            'c' => "␌",
            'd' => "␍",
            'e' => "␊",
            'f' => "°",
            'g' => "±",
            'h' => "␤",
            'i' => "␋",
            'j' => "┘",
            'k' => "┐",
            'l' => "┌",
            'm' => "└",
            'n' => "┼",
            'o' => "⎺",
            'p' => "⎻",
            'q' => "─",
            'r' => "⎼",
            's' => "⎽",
            't' => "├",
            'u' => "┤",
            'v' => "┴",
            'w' => "┬",
            'x' => "│",
            'y' => "≤",
            'z' => "≥",
            '{' => "π",
            '|' => "≠",
            '}' => "£",
            '~' => "·",
            _ => ch.ToString(),
        };
    }

    private void ResetCsi()
    {
        _parameters.Clear();
        _parameter = 0;
        _parameterStarted = false;
        _privateMarker = '\0';
        _intermediate = '\0';
    }

    private void Csi(char ch)
    {
        if (ch == 0x1B)
        {
            ResetCsi();
            _state = State.Escape;
            return;
        }

        if (ch is >= '0' and <= '9')
        {
            _parameterStarted = true;
            _parameter = Math.Min(_parameter * 10 + (ch - '0'), 1_000_000);
            return;
        }

        if (ch == ';' || ch == ':')
        {
            _parameters.Add(_parameterStarted ? _parameter : -1);
            _parameter = 0;
            _parameterStarted = false;
            return;
        }

        if (ch is '?' or '>' or '<' or '=' && _parameters.Count == 0 && !_parameterStarted)
        {
            _privateMarker = ch;
            return;
        }

        if (ch is >= ' ' and <= '/')
        {
            _intermediate = ch;
            return;
        }

        if (ch is >= '@' and <= '~')
        {
            if (_parameterStarted || _parameters.Count > 0)
            {
                _parameters.Add(_parameterStarted ? _parameter : -1);
            }

            DispatchCsi(ch);
            ResetCsi();
            _state = State.Ground;
            return;
        }

        if (ch < 0x20)
        {
            Control(ch);
            return;
        }

        ResetCsi();
        _state = State.Ground;
    }

    private int Arg(int index, int fallback)
    {
        if (index >= _parameters.Count)
        {
            return fallback;
        }

        var value = _parameters[index];
        return value < 0 ? fallback : value;
    }

    private int Count(int index, int fallback)
    {
        var value = Arg(index, fallback);
        return value <= 0 ? fallback : value;
    }

    private void DispatchCsi(char final)
    {
        switch (final)
        {
            case 'A':
                _buffer.MoveCursor(0, -Count(0, 1));
                break;
            case 'B':
            case 'e':
                _buffer.MoveCursor(0, Count(0, 1));
                break;
            case 'C':
            case 'a':
                _buffer.MoveCursor(Count(0, 1), 0);
                break;
            case 'D':
                _buffer.MoveCursor(-Count(0, 1), 0);
                break;
            case 'E':
                _buffer.MoveCursor(0, Count(0, 1));
                _buffer.SetCursorColumn(0);
                break;
            case 'F':
                _buffer.MoveCursor(0, -Count(0, 1));
                _buffer.SetCursorColumn(0);
                break;
            case 'G':
            case '`':
                _buffer.SetCursorColumn(Count(0, 1) - 1);
                break;
            case 'd':
                _buffer.SetCursorRow(Count(0, 1) - 1);
                break;
            case 'H':
            case 'f':
                _buffer.SetCursor(Count(1, 1) - 1, Count(0, 1) - 1);
                break;
            case 'I':
                _buffer.Tab(Count(0, 1));
                break;
            case 'Z':
                for (var i = 0; i < Count(0, 1); i++)
                {
                    _buffer.Backspace();
                }

                break;
            case 'J':
                _buffer.EraseInDisplay(Arg(0, 0));
                break;
            case 'K':
                _buffer.EraseInLine(Arg(0, 0));
                break;
            case 'L':
                _buffer.InsertLines(Count(0, 1));
                break;
            case 'M':
                _buffer.DeleteLines(Count(0, 1));
                break;
            case 'P':
                _buffer.DeleteChars(Count(0, 1));
                break;
            case 'X':
                _buffer.EraseChars(Count(0, 1));
                break;
            case '@':
                _buffer.InsertChars(Count(0, 1));
                break;
            case 'S':
                _buffer.ScrollUp(Count(0, 1));
                break;
            case 'T':
                _buffer.ScrollDown(Count(0, 1));
                break;
            case 'b':
                _buffer.RepeatLast(Count(0, 1));
                break;
            case 'g':
                break;
            case 'h':
                SetModes(true);
                break;
            case 'l':
                SetModes(false);
                break;
            case 'm':
                _buffer.SetSgr(_parameters);
                break;
            case 'r':
            {
                var top = Count(0, 1) - 1;
                var bottom = Arg(1, _buffer.Rows) - 1;
                if (bottom < 0 || bottom >= _buffer.Rows)
                {
                    bottom = _buffer.Rows - 1;
                }

                _buffer.SetScrollRegion(top, bottom);
                break;
            }
            case 's':
                _buffer.SaveCursor();
                break;
            case 'u':
                _buffer.RestoreCursor();
                break;
            case 'n':
                if (Arg(0, 0) == 6)
                {
                    _buffer.Respond($"\u001b[{_buffer.CursorY + 1};{_buffer.CursorX + 1}R");
                }
                else if (Arg(0, 0) == 5)
                {
                    _buffer.Respond("\u001b[0n");
                }

                break;
            case 'c':
                _buffer.Respond("\u001b[?1;2c");
                break;
            case 'p':
                if (_intermediate == '!')
                {
                    _buffer.SetScrollRegion(0, _buffer.Rows - 1);
                    _buffer.SetSgr(Array.Empty<int>());
                    _buffer.CursorVisible = true;
                }

                break;
            case 'q':
                break;
        }
    }

    private void SetModes(bool enable)
    {
        if (_privateMarker == '?')
        {
            foreach (var parameter in _parameters)
            {
                var mode = parameter < 0 ? 0 : parameter;
                switch (mode)
                {
                    case 1:
                        _applicationCursorKeys = enable;
                        break;
                    case 7:
                        _buffer.SetAutoWrap(enable);
                        break;
                    case 12:
                        _buffer.CursorVisible = enable;
                        break;
                    case 25:
                        _buffer.CursorVisible = enable;
                        break;
                    case 47:
                    case 1047:
                    case 1049:
                        if (enable)
                        {
                            _buffer.EnterAlternateScreen(true);
                        }
                        else
                        {
                            _buffer.ExitAlternateScreen();
                        }

                        break;
                    case 1048:
                        if (enable)
                        {
                            _buffer.SaveCursor();
                        }
                        else
                        {
                            _buffer.RestoreCursor();
                        }

                        break;
                    case 2004:
                        _bracketedPaste = enable;
                        break;
                }
            }

            return;
        }

        foreach (var parameter in _parameters)
        {
            if (parameter == 4)
            {
                _buffer.SetInsertMode(enable);
            }
        }
    }

    private void Osc(char ch)
    {
        if (ch == 0x07)
        {
            DispatchOsc();
            _state = State.Ground;
            return;
        }

        if (ch == 0x1B)
        {
            _state = State.OscEscape;
            return;
        }

        if (_osc.Length < 8192)
        {
            _osc.Append(ch);
        }
    }

    private void DispatchOsc()
    {
        var content = _osc.ToString();
        _osc.Clear();
        var separator = content.IndexOf(';');
        if (separator <= 0)
        {
            return;
        }

        var code = content[..separator];
        var value = content[(separator + 1)..];
        if (code is "0" or "1" or "2")
        {
            _buffer.SetTitle(value);
        }
    }
}
