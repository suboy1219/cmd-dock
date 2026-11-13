using System.Text;

namespace CmdDock.Terminal;

/// <summary>
/// 终端屏幕模型：主屏 + 备用屏、滚动回看、宽字符与 VT 光标操作。
/// 所有方法都在 UI 线程调用（解析器同样在 UI 线程泵入）。
/// </summary>
public sealed class TerminalBuffer
{
    private List<TerminalLine> _scrollback = new();
    private TerminalLine[] _primary;
    private TerminalLine[] _alternate;
    private bool _alternateActive;
    private int _cursorX;
    private int _cursorY;
    private int _savedX;
    private int _savedY;
    private bool _wrapPending;
    private bool _autoWrap = true;
    private bool _insertMode;
    private int _scrollTop;
    private int _scrollBottom;
    private CellStyle _style;
    private uint _fg;
    private uint _bg;
    private int _lastPrintedWidth = 1;
    private string _lastPrintedText = " ";

    public TerminalBuffer(int columns = 100, int rows = 30, int scrollbackLimit = 5000)
    {
        Columns = Math.Max(2, columns);
        Rows = Math.Max(2, rows);
        ScrollbackLimit = Math.Max(100, scrollbackLimit);
        _primary = CreateScreen(Columns, Rows);
        _alternate = CreateScreen(Columns, Rows);
        _scrollBottom = Rows - 1;
    }

    public int Columns { get; private set; }
    public int Rows { get; private set; }
    public int ScrollbackLimit { get; set; }
    public int ScrollOffset { get; private set; }
    public bool CursorVisible { get; set; } = true;
    public bool IsAlternate => _alternateActive;
    public int CursorX => _cursorX;
    public int CursorY => _cursorY;
    public int TotalLineCount => _alternateActive ? Rows : _scrollback.Count + Rows;
    public int ScrollbackCount => _alternateActive ? 0 : _scrollback.Count;
    public bool WrapPending => _wrapPending;

    public event Action? Bell;
    public event Action<string>? TitleChanged;
    public event Action<string>? ResponseRequested;

    private TerminalLine[] Screen => _alternateActive ? _alternate : _primary;

    public TerminalLine GetScreenLine(int row) => Screen[Math.Clamp(row, 0, Rows - 1)];

    public TerminalLine GetLine(int absoluteIndex)
    {
        if (_alternateActive)
        {
            return _alternate[Math.Clamp(absoluteIndex, 0, Rows - 1)];
        }

        if (absoluteIndex < _scrollback.Count)
        {
            return _scrollback[absoluteIndex];
        }

        return _primary[Math.Clamp(absoluteIndex - _scrollback.Count, 0, Rows - 1)];
    }

    public int ViewportStart => Math.Max(0, TotalLineCount - Rows - ScrollOffset);

    public void ScrollView(int delta)
    {
        var maxOffset = Math.Max(0, TotalLineCount - Rows);
        ScrollOffset = Math.Clamp(ScrollOffset + delta, 0, maxOffset);
    }

    public void ScrollToBottom() => ScrollOffset = 0;

    public void ScrollToLine(int absoluteIndex)
    {
        var targetTop = absoluteIndex - Rows / 3;
        var maxTop = Math.Max(0, TotalLineCount - Rows);
        targetTop = Math.Clamp(targetTop, 0, maxTop);
        ScrollOffset = Math.Clamp(TotalLineCount - Rows - targetTop, 0, maxTop);
    }

    public void Reset()
    {
        _scrollback.Clear();
        _primary = CreateScreen(Columns, Rows);
        _alternate = CreateScreen(Columns, Rows);
        _alternateActive = false;
        _cursorX = 0;
        _cursorY = 0;
        _savedX = 0;
        _savedY = 0;
        _wrapPending = false;
        _autoWrap = true;
        _insertMode = false;
        _scrollTop = 0;
        _scrollBottom = Rows - 1;
        _style = CellStyle.None;
        _fg = 0;
        _bg = 0;
        ScrollOffset = 0;
        CursorVisible = true;
    }

    public void Resize(int columns, int rows)
    {
        columns = Math.Max(2, columns);
        rows = Math.Max(2, rows);
        if (columns == Columns && rows == Rows)
        {
            return;
        }

        var oldColumns = Columns;
        var oldRows = Rows;
        var oldPrimary = _primary;
        var oldAlternate = _alternate;
        _primary = ResizeScreen(oldPrimary, oldRows, oldColumns, rows, columns);
        _alternate = ResizeScreen(oldAlternate, oldRows, oldColumns, rows, columns);
        Columns = columns;
        Rows = rows;

        _cursorX = Math.Clamp(_cursorX, 0, Columns - 1);
        _cursorY = Math.Clamp(_cursorY, 0, Rows - 1);
        _scrollTop = 0;
        _scrollBottom = Rows - 1;
        _wrapPending = false;
        ScrollOffset = Math.Clamp(ScrollOffset, 0, Math.Max(0, TotalLineCount - Rows));
    }

    private static TerminalLine[] CreateScreen(int columns, int rows)
    {
        var screen = new TerminalLine[rows];
        for (var i = 0; i < rows; i++)
        {
            screen[i] = new TerminalLine(columns);
        }

        return screen;
    }

    private TerminalLine[] ResizeScreen(TerminalLine[] source, int oldRows, int oldColumns, int rows, int columns)
    {
        var target = CreateScreen(columns, rows);
        var copyRows = Math.Min(oldRows, rows);
        var copyColumns = Math.Min(oldColumns, columns);
        for (var r = 0; r < copyRows; r++)
        {
            Array.Copy(source[r].Cells, target[r].Cells, copyColumns);
            target[r].Wrapped = source[r].Wrapped;
            if (copyColumns < columns)
            {
                for (var c = copyColumns; c < columns; c++)
                {
                    target[r].Cells[c] = BlankCell(0);
                }
            }
        }

        return target;
    }

    private TerminalCell BlankCell(uint? bg = null)
    {
        return new TerminalCell { Text = " ", Fg = 0, Bg = bg ?? _bg, Style = CellStyle.None };
    }

    public void PutText(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var codePoint = char.ConvertToUtf32(text, 0);
        var width = CharWidth.Measure(codePoint);
        if (width == 0)
        {
            AppendCombining(text);
            return;
        }

        if (_wrapPending && _autoWrap)
        {
            _wrapPending = false;
            CarriageReturn();
            LineFeed();
        }

        if (width == 2 && _cursorX == Columns - 1)
        {
            if (_autoWrap)
            {
                CarriageReturn();
                LineFeed();
            }
            else
            {
                return;
            }
        }

        if (width > 1)
        {
            ClearWideAt(_cursorX);
            ClearWideAt(_cursorX + 1);
        }
        else
        {
            ClearWideAt(_cursorX);
        }

        if (_insertMode)
        {
            InsertCharsCore(width);
        }

        var line = Screen[_cursorY];
        line.Wrapped = false;
        line.Cells[_cursorX] = new TerminalCell
        {
            Text = text,
            Fg = _fg,
            Bg = _bg,
            Style = _style | (width == 2 ? CellStyle.Wide : CellStyle.None),
        };

        if (width == 2 && _cursorX + 1 < Columns)
        {
            line.Cells[_cursorX + 1] = new TerminalCell
            {
                Text = "",
                Fg = _fg,
                Bg = _bg,
                Style = _style | CellStyle.WideTail,
            };
        }

        _lastPrintedText = text;
        _lastPrintedWidth = width;

        _cursorX += width;
        if (_cursorX >= Columns)
        {
            _cursorX = Columns - 1;
            if (_autoWrap)
            {
                _wrapPending = true;
                line.Wrapped = true;
            }
        }
    }

    public void RepeatLast(int count)
    {
        for (var i = 0; i < Math.Min(count, 4096); i++)
        {
            PutText(_lastPrintedText);
        }
    }

    private void AppendCombining(string text)
    {
        var x = _cursorX;
        var line = Screen[_cursorY];
        if (x < Columns && line.Cells[x].Style.HasFlag(CellStyle.WideTail))
        {
            x--;
        }
        else if (x > 0)
        {
            x--;
        }

        if (x >= 0 && x < Columns)
        {
            var cell = line.Cells[x];
            if (!string.IsNullOrEmpty(cell.Text))
            {
                cell.Text += text;
                line.Cells[x] = cell;
            }
        }
    }

    private void ClearWideAt(int x)
    {
        if (x < 0 || x >= Columns)
        {
            return;
        }

        var line = Screen[_cursorY];
        var cell = line.Cells[x];
        if (cell.Style.HasFlag(CellStyle.WideTail))
        {
            if (x > 0)
            {
                line.Cells[x - 1] = BlankCell(cell.Bg);
            }
        }
        else if (cell.Style.HasFlag(CellStyle.Wide) && x + 1 < Columns)
        {
            line.Cells[x + 1] = BlankCell(cell.Bg);
        }
    }

    public void CarriageReturn()
    {
        _cursorX = 0;
        _wrapPending = false;
    }

    public void LineFeed()
    {
        _wrapPending = false;
        if (_cursorY == _scrollBottom)
        {
            ScrollUp(1);
        }
        else if (_cursorY < Rows - 1)
        {
            _cursorY++;
        }
    }

    public void ReverseLineFeed()
    {
        _wrapPending = false;
        if (_cursorY == _scrollTop)
        {
            ScrollDown(1);
        }
        else if (_cursorY > 0)
        {
            _cursorY--;
        }
    }

    public void Backspace()
    {
        _wrapPending = false;
        if (_cursorX > 0)
        {
            _cursorX--;
        }
    }

    public void Tab(int count = 1)
    {
        _wrapPending = false;
        for (var i = 0; i < Math.Min(count, 32); i++)
        {
            var next = ((_cursorX / 8) + 1) * 8;
            _cursorX = Math.Min(next, Columns - 1);
        }
    }

    public void SetCursor(int x, int y)
    {
        _cursorX = Math.Clamp(x, 0, Columns - 1);
        _cursorY = Math.Clamp(y, 0, Rows - 1);
        _wrapPending = false;
    }

    public void MoveCursor(int dx, int dy)
    {
        _wrapPending = false;
        if (dy != 0)
        {
            var top = _cursorY >= _scrollTop && _cursorY <= _scrollBottom ? _scrollTop : 0;
            var bottom = _cursorY >= _scrollTop && _cursorY <= _scrollBottom ? _scrollBottom : Rows - 1;
            _cursorY = Math.Clamp(_cursorY + dy, top, bottom);
        }

        _cursorX = Math.Clamp(_cursorX + dx, 0, Columns - 1);
    }

    public void SetCursorColumn(int x)
    {
        _cursorX = Math.Clamp(x, 0, Columns - 1);
        _wrapPending = false;
    }

    public void SetCursorRow(int y)
    {
        _cursorY = Math.Clamp(y, 0, Rows - 1);
        _wrapPending = false;
    }

    public void SaveCursor()
    {
        _savedX = _cursorX;
        _savedY = _cursorY;
    }

    public void RestoreCursor()
    {
        _cursorX = Math.Clamp(_savedX, 0, Columns - 1);
        _cursorY = Math.Clamp(_savedY, 0, Rows - 1);
        _wrapPending = false;
    }

    public void SetScrollRegion(int top, int bottom)
    {
        top = Math.Clamp(top, 0, Rows - 1);
        bottom = Math.Clamp(bottom, 0, Rows - 1);
        if (bottom <= top)
        {
            _scrollTop = 0;
            _scrollBottom = Rows - 1;
        }
        else
        {
            _scrollTop = top;
            _scrollBottom = bottom;
        }

        SetCursor(0, 0);
    }

    public void SetAutoWrap(bool value)
    {
        _autoWrap = value;
        if (!value)
        {
            _wrapPending = false;
        }
    }

    public void SetInsertMode(bool value) => _insertMode = value;

    public void ScrollUp(int count)
    {
        count = Math.Clamp(count, 1, Rows);
        for (var i = 0; i < count; i++)
        {
            var removed = Screen[_scrollTop];
            for (var r = _scrollTop; r < _scrollBottom; r++)
            {
                Screen[r] = Screen[r + 1];
            }

            Screen[_scrollBottom] = new TerminalLine(Columns);
            if (!_alternateActive && _scrollTop == 0 && _scrollBottom == Rows - 1)
            {
                _scrollback.Add(removed);
                TrimScrollback();
                if (ScrollOffset > 0)
                {
                    ScrollOffset = Math.Min(ScrollOffset + 1, Math.Max(0, TotalLineCount - Rows));
                }
            }
        }
    }

    public void ScrollDown(int count)
    {
        count = Math.Clamp(count, 1, Rows);
        for (var i = 0; i < count; i++)
        {
            for (var r = _scrollBottom; r > _scrollTop; r--)
            {
                Screen[r] = Screen[r - 1];
            }

            Screen[_scrollTop] = new TerminalLine(Columns);
        }
    }

    private void TrimScrollback()
    {
        var limit = Math.Max(100, ScrollbackLimit);
        if (_scrollback.Count > limit + 1000)
        {
            var remove = _scrollback.Count - limit;
            _scrollback.RemoveRange(0, remove);
            ScrollOffset = Math.Max(0, ScrollOffset - remove);
        }
    }

    public void EraseInDisplay(int mode)
    {
        switch (mode)
        {
            case 0:
                EraseInLine(0);
                for (var r = _cursorY + 1; r < Rows; r++)
                {
                    ClearLine(_primarySafeLine(r), false);
                }
                break;
            case 1:
                EraseInLine(1);
                for (var r = 0; r < _cursorY; r++)
                {
                    ClearLine(_primarySafeLine(r), false);
                }
                break;
            case 2:
                for (var r = 0; r < Rows; r++)
                {
                    ClearLine(Screen[r], false);
                }
                break;
            case 3:
                if (!_alternateActive)
                {
                    _scrollback.Clear();
                    ScrollOffset = 0;
                }
                break;
        }

        _wrapPending = false;
    }

    private TerminalLine _primarySafeLine(int row) => Screen[Math.Clamp(row, 0, Rows - 1)];

    public void EraseInLine(int mode)
    {
        var line = Screen[_cursorY];
        switch (mode)
        {
            case 0:
                for (var c = _cursorX; c < Columns; c++)
                {
                    line.Cells[c] = BlankCell();
                }
                break;
            case 1:
                for (var c = 0; c <= _cursorX && c < Columns; c++)
                {
                    line.Cells[c] = BlankCell();
                }
                break;
            case 2:
                ClearLine(line, false);
                break;
        }

        _wrapPending = false;
    }

    public void ClearLine(TerminalLine line, bool resetWrapped)
    {
        for (var c = 0; c < Columns; c++)
        {
            line.Cells[c] = BlankCell();
        }

        if (resetWrapped)
        {
            line.Wrapped = false;
        }
    }

    public void EraseChars(int count)
    {
        var line = Screen[_cursorY];
        var end = Math.Min(Columns, _cursorX + Math.Max(1, count));
        for (var c = _cursorX; c < end; c++)
        {
            line.Cells[c] = BlankCell();
        }

        _wrapPending = false;
    }

    public void InsertChars(int count)
    {
        InsertCharsCore(Math.Max(1, count));
    }

    private void InsertCharsCore(int count)
    {
        var line = Screen[_cursorY];
        count = Math.Clamp(count, 1, Columns - _cursorX);
        for (var c = Columns - 1; c >= _cursorX + count; c--)
        {
            line.Cells[c] = line.Cells[c - count];
        }

        for (var c = _cursorX; c < _cursorX + count; c++)
        {
            line.Cells[c] = BlankCell();
        }

        _wrapPending = false;
    }

    public void DeleteChars(int count)
    {
        var line = Screen[_cursorY];
        count = Math.Clamp(count, 1, Columns - _cursorX);
        for (var c = _cursorX; c < Columns - count; c++)
        {
            line.Cells[c] = line.Cells[c + count];
        }

        for (var c = Columns - count; c < Columns; c++)
        {
            line.Cells[c] = BlankCell();
        }

        _wrapPending = false;
    }

    public void InsertLines(int count)
    {
        if (_cursorY < _scrollTop || _cursorY > _scrollBottom)
        {
            return;
        }

        count = Math.Clamp(count, 1, _scrollBottom - _cursorY + 1);
        for (var i = 0; i < count; i++)
        {
            for (var r = _scrollBottom; r > _cursorY; r--)
            {
                Screen[r] = Screen[r - 1];
            }

            Screen[_cursorY] = new TerminalLine(Columns);
        }

        SetCursor(0, _cursorY);
    }

    public void DeleteLines(int count)
    {
        if (_cursorY < _scrollTop || _cursorY > _scrollBottom)
        {
            return;
        }

        count = Math.Clamp(count, 1, _scrollBottom - _cursorY + 1);
        for (var i = 0; i < count; i++)
        {
            for (var r = _cursorY; r < _scrollBottom; r++)
            {
                Screen[r] = Screen[r + 1];
            }

            Screen[_scrollBottom] = new TerminalLine(Columns);
        }

        SetCursor(0, _cursorY);
    }

    public void SetSgr(IReadOnlyList<int> parameters)
    {
        if (parameters.Count == 0)
        {
            _style = CellStyle.None;
            _fg = 0;
            _bg = 0;
            return;
        }

        for (var i = 0; i < parameters.Count; i++)
        {
            var p = parameters[i];
            switch (p)
            {
                case 0:
                    _style = CellStyle.None;
                    _fg = 0;
                    _bg = 0;
                    break;
                case 1:
                    _style |= CellStyle.Bold;
                    break;
                case 2:
                    _style |= CellStyle.Dim;
                    break;
                case 3:
                    _style |= CellStyle.Italic;
                    break;
                case 4:
                    _style |= CellStyle.Underline;
                    break;
                case 5:
                case 6:
                    _style |= CellStyle.Blink;
                    break;
                case 7:
                    _style |= CellStyle.Reverse;
                    break;
                case 8:
                    _style |= CellStyle.Hidden;
                    break;
                case 9:
                    _style |= CellStyle.Strike;
                    break;
                case 21:
                    _style &= ~CellStyle.Bold;
                    break;
                case 22:
                    _style &= ~(CellStyle.Bold | CellStyle.Dim);
                    break;
                case 23:
                    _style &= ~CellStyle.Italic;
                    break;
                case 24:
                    _style &= ~CellStyle.Underline;
                    break;
                case 25:
                    _style &= ~CellStyle.Blink;
                    break;
                case 27:
                    _style &= ~CellStyle.Reverse;
                    break;
                case 28:
                    _style &= ~CellStyle.Hidden;
                    break;
                case 29:
                    _style &= ~CellStyle.Strike;
                    break;
                case >= 30 and <= 37:
                    _fg = TerminalPalette.Standard[p - 30];
                    break;
                case 38:
                {
                    var color = ReadExtendedColor(parameters, ref i);
                    if (color != 0)
                    {
                        _fg = color;
                    }

                    break;
                }
                case 39:
                    _fg = 0;
                    break;
                case >= 40 and <= 47:
                    _bg = TerminalPalette.Standard[p - 40];
                    break;
                case 48:
                {
                    var color = ReadExtendedColor(parameters, ref i);
                    if (color != 0)
                    {
                        _bg = color;
                    }

                    break;
                }
                case 49:
                    _bg = 0;
                    break;
                case >= 90 and <= 97:
                    _fg = TerminalPalette.Standard[p - 90 + 8];
                    break;
                case >= 100 and <= 107:
                    _bg = TerminalPalette.Standard[p - 100 + 8];
                    break;
            }
        }
    }

    private static uint ReadExtendedColor(IReadOnlyList<int> parameters, ref int index)
    {
        if (index + 1 >= parameters.Count)
        {
            return 0;
        }

        var mode = parameters[index + 1];
        if (mode == 5 && index + 2 < parameters.Count)
        {
            index += 2;
            return TerminalPalette.From256(parameters[index]);
        }

        if (mode == 2 && index + 4 < parameters.Count)
        {
            var r = Math.Clamp(parameters[index + 2], 0, 255);
            var g = Math.Clamp(parameters[index + 3], 0, 255);
            var b = Math.Clamp(parameters[index + 4], 0, 255);
            index += 4;
            return 0xFF000000u | (uint)(r << 16) | (uint)(g << 8) | (uint)b;
        }

        return 0;
    }

    public void EnterAlternateScreen(bool clear)
    {
        if (_alternateActive)
        {
            if (clear)
            {
                for (var r = 0; r < Rows; r++)
                {
                    ClearLine(_alternate[r], true);
                }
            }

            return;
        }

        SaveCursor();
        _alternateActive = true;
        if (clear)
        {
            for (var r = 0; r < Rows; r++)
            {
                ClearLine(_alternate[r], true);
            }
        }

        _scrollTop = 0;
        _scrollBottom = Rows - 1;
        ScrollOffset = 0;
    }

    public void ExitAlternateScreen()
    {
        if (!_alternateActive)
        {
            return;
        }

        _alternateActive = false;
        RestoreCursor();
        _scrollTop = 0;
        _scrollBottom = Rows - 1;
    }

    public void BellRing() => Bell?.Invoke();

    public void SetTitle(string title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            TitleChanged?.Invoke(title.Trim());
        }
    }

    public void Respond(string sequence) => ResponseRequested?.Invoke(sequence);

    public string GetLineText(int absoluteIndex, bool trimEnd = true)
    {
        var line = GetLine(absoluteIndex);
        var builder = new StringBuilder(Columns);
        foreach (var cell in line.Cells)
        {
            if (cell.Style.HasFlag(CellStyle.WideTail))
            {
                continue;
            }

            builder.Append(string.IsNullOrEmpty(cell.Text) ? " " : cell.Text);
        }

        var text = builder.ToString();
        return trimEnd ? text.TrimEnd() : text;
    }

    public string GetRangeText(int startLine, int startColumn, int endLine, int endColumn)
    {
        if (startLine > endLine || (startLine == endLine && startColumn > endColumn))
        {
            (startLine, endLine) = (endLine, startLine);
            (startColumn, endColumn) = (endColumn, startColumn);
        }

        var builder = new StringBuilder();
        for (var lineIndex = startLine; lineIndex <= endLine && lineIndex < TotalLineCount; lineIndex++)
        {
            if (lineIndex < 0)
            {
                continue;
            }

            var line = GetLine(lineIndex);
            var from = lineIndex == startLine ? Math.Max(0, startColumn) : 0;
            var to = lineIndex == endLine ? Math.Min(Columns - 1, endColumn) : Columns - 1;
            var lineBuilder = new StringBuilder();
            for (var c = from; c <= to && c < Columns; c++)
            {
                var cell = line.Cells[c];
                if (cell.Style.HasFlag(CellStyle.WideTail))
                {
                    continue;
                }

                lineBuilder.Append(string.IsNullOrEmpty(cell.Text) ? " " : cell.Text);
            }

            builder.Append(lineBuilder.ToString().TrimEnd());
            if (lineIndex < endLine)
            {
                builder.AppendLine();
            }
        }

        return builder.ToString();
    }

    public string GetAllText()
    {
        var builder = new StringBuilder();
        for (var i = 0; i < TotalLineCount; i++)
        {
            builder.AppendLine(GetLineText(i));
        }

        return builder.ToString().TrimEnd() + Environment.NewLine;
    }

    public List<SearchMatch> FindAll(string query, bool caseSensitive = false)
    {
        var results = new List<SearchMatch>();
        if (string.IsNullOrEmpty(query))
        {
            return results;
        }

        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        var total = TotalLineCount;
        for (var lineIndex = 0; lineIndex < total; lineIndex++)
        {
            var line = GetLine(lineIndex);
            var text = new StringBuilder();
            var columns = new List<int>(Columns);
            for (var c = 0; c < Columns; c++)
            {
                var cell = line.Cells[c];
                if (cell.Style.HasFlag(CellStyle.WideTail))
                {
                    continue;
                }

                var value = string.IsNullOrEmpty(cell.Text) ? " " : cell.Text;
                for (var i = 0; i < value.Length; i++)
                {
                    columns.Add(c);
                }

                text.Append(value);
            }

            columns.Add(Columns);
            var haystack = text.ToString();
            var searchIndex = 0;
            while (searchIndex <= haystack.Length - query.Length)
            {
                var found = haystack.IndexOf(query, searchIndex, comparison);
                if (found < 0)
                {
                    break;
                }

                var endIndex = Math.Min(found + query.Length, columns.Count - 1);
                results.Add(new SearchMatch(lineIndex, columns[found], columns[endIndex]));
                searchIndex = found + Math.Max(1, query.Length);
            }
        }

        return results;
    }
}
