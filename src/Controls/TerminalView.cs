using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CmdDock.Models;
using CmdDock.Terminal;

namespace CmdDock.Controls;

public sealed class TerminalView : FrameworkElement
{
    private const double PaddingSize = 7;

    private readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
    private readonly Dictionary<uint, Pen> _penCache = new();
    private readonly DispatcherTimer _blinkTimer;
    private readonly DispatcherTimer _resizeTimer;
    private readonly StringBuilder _commandLine = new();

    private double _cellWidth;
    private double _lineHeight;
    private double _fontSize;
    private string _fontFamilyName;
    private bool _cursorOn = true;
    private bool _selecting;
    private bool _mouseMoved;
    private (int Line, int Column) _selectionAnchor;
    private (int Line, int Column) _selectionEnd;
    private bool _hasSelection;
    private Point _dragStartPoint;
    private string _searchText = string.Empty;
    private List<SearchMatch> _matches = new();
    private int _activeMatch = -1;
    private SearchMatch? _lastScrolledMatch;

    public TerminalView(TerminalSession session, ThemePalette theme, string fontFamily, double fontSize, bool cursorBlink)
    {
        Session = session;
        Theme = theme;
        _fontFamilyName = fontFamily;
        _fontSize = fontSize;
        CursorBlinkEnabled = cursorBlink;

        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Ideal);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

        Session.Updated += OnSessionUpdated;
        Session.Exited += _ => InvalidateVisual();
        Session.TitleChanged += _ => InvalidateVisual();

        _blinkTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(530),
        };
        _blinkTimer.Tick += (_, _) =>
        {
            _cursorOn = !_cursorOn;
            InvalidateVisual();
        };

        _resizeTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(120),
        };
        _resizeTimer.Tick += (_, _) =>
        {
            _resizeTimer.Stop();
            ApplyViewportSize();
        };

        GotKeyboardFocus += (_, _) =>
        {
            _cursorOn = true;
            if (CursorBlinkEnabled)
            {
                _blinkTimer.Start();
            }

            InvalidateVisual();
        };
        LostKeyboardFocus += (_, _) =>
        {
            _blinkTimer.Stop();
            _cursorOn = true;
            InvalidateVisual();
        };
    }

    public TerminalSession Session { get; }
    public ThemePalette Theme { get; private set; }
    public bool CursorBlinkEnabled { get; set; }
    public bool CopyOnSelect { get; set; }
    public bool HasSelection => _hasSelection;
    public string SearchText => _searchText;
    public int MatchCount => _matches.Count;
    public int ActiveMatchNumber => _activeMatch >= 0 ? _activeMatch + 1 : 0;

    public event Action? RestartRequested;
    public event Action<double>? FontZoomRequested;
    public event Action<TerminalView>? ContextMenuRequested;

    public string FontFamilyName
    {
        get => _fontFamilyName;
        set
        {
            if (_fontFamilyName == value)
            {
                return;
            }

            _fontFamilyName = value;
            ResetMetrics();
        }
    }

    public double FontSize
    {
        get => _fontSize;
        set
        {
            var clamped = Math.Clamp(value, 8, 48);
            if (Math.Abs(_fontSize - clamped) < 0.01)
            {
                return;
            }

            _fontSize = clamped;
            ResetMetrics();
        }
    }

    public void ApplyTheme(ThemePalette theme)
    {
        Theme = theme;
        _brushCache.Clear();
        _penCache.Clear();
        InvalidateVisual();
    }

    public void ApplyFont(string family, double size)
    {
        _fontFamilyName = family;
        _fontSize = Math.Clamp(size, 8, 48);
        ResetMetrics();
    }

    private void ResetMetrics()
    {
        _cellWidth = 0;
        _lineHeight = 0;
        InvalidateMeasure();
        InvalidateVisual();
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void OnSessionUpdated()
    {
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        _resizeTimer.Stop();
        _resizeTimer.Start();
    }

    private void EnsureMetrics()
    {
        if (_cellWidth > 0 && _lineHeight > 0)
        {
            return;
        }

        var typeface = new Typeface(
            new FontFamily(_fontFamilyName),
            FontStyles.Normal,
            FontWeights.Normal,
            FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this);
        var probe = new FormattedText(
            "0000000000",
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            typeface,
            _fontSize,
            Brushes.White,
            dpi.PixelsPerDip);
        _cellWidth = Math.Max(1, probe.WidthIncludingTrailingWhitespace / 10.0);
        _lineHeight = Math.Max(10, Math.Ceiling(probe.Height * 1.06));
    }

    private void ApplyViewportSize()
    {
        EnsureMetrics();
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }

        var columns = Math.Max(10, (int)((ActualWidth - PaddingSize * 2) / _cellWidth));
        var rows = Math.Max(3, (int)((ActualHeight - PaddingSize * 2) / _lineHeight));
        if (columns != Session.Buffer.Columns || rows != Session.Buffer.Rows)
        {
            Session.Resize(columns, rows);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        EnsureMetrics();
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        var buffer = Session.Buffer;
        var backgroundBrush = GetBrush(ToArgb(Theme.Background));
        dc.DrawRectangle(backgroundBrush, null, new Rect(0, 0, width, height));

        var visibleRows = Math.Min(buffer.Rows, (int)((height - PaddingSize * 2) / _lineHeight));
        var viewportStart = buffer.ViewportStart;
        var selection = GetSelection();
        var typeface = GetTypeface();
        var dpi = VisualTreeHelper.GetDpi(this);
        var pixelsPerDip = dpi.PixelsPerDip;

        for (var row = 0; row < visibleRows; row++)
        {
            var absoluteLine = viewportStart + row;
            if (absoluteLine >= buffer.TotalLineCount)
            {
                break;
            }

            var line = buffer.GetLine(absoluteLine);
            var y = PaddingSize + row * _lineHeight;

            if (selection.HasValue)
            {
                var (startLine, startColumn, endLine, endColumn) = selection.Value;
                if (absoluteLine >= startLine && absoluteLine <= endLine)
                {
                    var from = absoluteLine == startLine ? startColumn : 0;
                    var to = absoluteLine == endLine ? endColumn : buffer.Columns - 1;
                    if (to >= from)
                    {
                        dc.DrawRectangle(
                            GetBrush(ToArgb(Theme.Selection)),
                            null,
                            new Rect(PaddingSize + from * _cellWidth, y, (to - from + 1) * _cellWidth, _lineHeight));
                    }
                }
            }

            foreach (var match in _matches)
            {
                if (match.Line != absoluteLine)
                {
                    continue;
                }

                var isActive = _matches.Count > 0 && _matches[_activeMatch] == match;
                var color = isActive ? Theme.SearchActive : Theme.SearchHit;
                var from = Math.Max(0, match.StartColumn);
                var to = Math.Min(buffer.Columns - 1, match.EndColumn - 1);
                if (to >= from)
                {
                    dc.DrawRectangle(
                        GetBrush(ToArgb(color)),
                        null,
                        new Rect(PaddingSize + from * _cellWidth, y, (to - from + 1) * _cellWidth, _lineHeight));
                }
            }

            DrawLine(dc, buffer, line, row, typeface, pixelsPerDip);
        }

        if (buffer.CursorVisible && buffer.ScrollOffset == 0 && IsKeyboardFocusWithin && !Session.HasExited)
        {
            var cursorVisible = !CursorBlinkEnabled || _cursorOn;
            if (cursorVisible)
            {
                var cx = PaddingSize + buffer.CursorX * _cellWidth;
                var cy = PaddingSize + buffer.CursorY * _lineHeight;
                var cursorBrush = GetBrush((ToArgb(Theme.Cursor) & 0x00FFFFFF) | 0x66000000);
                var cursorPen = GetPen(ToArgb(Theme.Cursor), 1.4);
                dc.DrawRectangle(cursorBrush, cursorPen, new Rect(cx, cy, _cellWidth, _lineHeight));
            }
        }

        if (Session.HasExited)
        {
            var hint = new FormattedText(
                "进程已退出 · 按 Enter 重新启动 · Ctrl+W 关闭",
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                typeface,
                12,
                GetBrush(ToArgb(Theme.Muted)),
                pixelsPerDip);
            dc.DrawText(hint, new Point(PaddingSize + 4, height - hint.Height - 4));
        }

        DrawScrollIndicator(dc, buffer, width, height);
    }

    private void DrawLine(DrawingContext dc, TerminalBuffer buffer, TerminalLine line, int row, Typeface typeface, double pixelsPerDip)
    {
        var y = PaddingSize + row * _lineHeight;
        var last = FindLastVisibleCell(line, buffer.Columns);
        if (last < 0)
        {
            return;
        }

        var runStart = 0;
        var runStyle = line.Cells[0].Style;
        var runFg = line.Cells[0].Fg;
        var runBg = line.Cells[0].Bg;
        var builder = new StringBuilder();

        for (var column = 0; column <= last; column++)
        {
            var cell = line.Cells[column];
            var style = cell.Style & ~(CellStyle.Wide | CellStyle.WideTail);
            var same = style == (runStyle & ~(CellStyle.Wide | CellStyle.WideTail)) && cell.Fg == runFg && cell.Bg == runBg;
            if (!same && builder.Length > 0)
            {
                DrawRun(dc, builder, runStart, column, runFg, runBg, runStyle, typeface, y, pixelsPerDip);
                builder.Clear();
                runStart = column;
                runStyle = cell.Style;
                runFg = cell.Fg;
                runBg = cell.Bg;
            }

            if (!cell.Style.HasFlag(CellStyle.WideTail))
            {
                builder.Append(string.IsNullOrEmpty(cell.Text) ? " " : cell.Text);
            }
        }

        if (builder.Length > 0)
        {
            DrawRun(dc, builder, runStart, last + 1, runFg, runBg, runStyle, typeface, y, pixelsPerDip);
        }
    }

    private int FindLastVisibleCell(TerminalLine line, int columns)
    {
        for (var c = columns - 1; c >= 0; c--)
        {
            var cell = line.Cells[c];
            if (cell.Style.HasFlag(CellStyle.WideTail))
            {
                continue;
            }

            var isBlank = string.IsNullOrEmpty(cell.Text) || cell.Text == " ";
            if (!isBlank || cell.Bg != 0 || (cell.Style & ~(CellStyle.Wide | CellStyle.WideTail)) != CellStyle.None)
            {
                return c;
            }
        }

        return -1;
    }

    private void DrawRun(
        DrawingContext dc,
        StringBuilder text,
        int startColumn,
        int endColumn,
        uint fg,
        uint bg,
        CellStyle style,
        Typeface typeface,
        double y,
        double pixelsPerDip)
    {
        var content = text.ToString();
        if (content.Length == 0)
        {
            return;
        }

        var light = Theme.IsLight;
        var foreground = fg == 0 ? Theme.Foreground : FromArgb(TerminalPalette.Resolve(fg, light));
        var background = bg == 0 ? Theme.Background : FromArgb(TerminalPalette.Resolve(bg, light));
        var bold = style.HasFlag(CellStyle.Bold);
        if (bold && fg == 0)
        {
            foreground = Theme.BrightForeground;
        }

        if (style.HasFlag(CellStyle.Reverse))
        {
            (foreground, background) = (background, foreground);
        }

        if (style.HasFlag(CellStyle.Dim))
        {
            foreground = Color.FromArgb(160, foreground.R, foreground.G, foreground.B);
        }

        var x = PaddingSize + startColumn * _cellWidth;
        var runWidth = (endColumn - startColumn) * _cellWidth;
        if (background != Theme.Background)
        {
            dc.DrawRectangle(GetBrush(ToArgb(background)), null, new Rect(x, y, runWidth, _lineHeight));
        }

        if (style.HasFlag(CellStyle.Hidden))
        {
            return;
        }

        var runTypeface = bold
            ? new Typeface(typeface.FontFamily, typeface.Style, FontWeights.Bold, typeface.Stretch)
            : style.HasFlag(CellStyle.Italic)
                ? new Typeface(typeface.FontFamily, FontStyles.Italic, typeface.Weight, typeface.Stretch)
                : typeface;
        var formatted = new FormattedText(
            content,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            runTypeface,
            _fontSize,
            GetBrush(ToArgb(foreground)),
            pixelsPerDip)
        {
            Trimming = TextTrimming.None,
        };
        var textY = y + (_lineHeight - formatted.Height) / 2;
        dc.DrawText(formatted, new Point(x, textY));

        var underlinePen = GetPen(ToArgb(foreground), 1);
        var baseline = textY + formatted.Baseline;
        if (style.HasFlag(CellStyle.Underline))
        {
            dc.DrawLine(underlinePen, new Point(x, baseline + 1.5), new Point(x + Math.Max(runWidth, formatted.WidthIncludingTrailingWhitespace), baseline + 1.5));
        }

        if (style.HasFlag(CellStyle.Strike))
        {
            dc.DrawLine(underlinePen, new Point(x, baseline - _fontSize * 0.32), new Point(x + Math.Max(runWidth, formatted.WidthIncludingTrailingWhitespace), baseline - _fontSize * 0.32));
        }
    }

    private void DrawScrollIndicator(DrawingContext dc, TerminalBuffer buffer, double width, double height)
    {
        if (buffer.ScrollbackCount <= 0 && buffer.ScrollOffset == 0)
        {
            return;
        }

        var total = Math.Max(1, buffer.TotalLineCount);
        var thumbHeight = Math.Max(24, height * buffer.Rows / total);
        var maxOffset = Math.Max(1, total - buffer.Rows);
        var progress = 1.0 - (double)buffer.ScrollOffset / maxOffset;
        var trackTop = 4.0;
        var trackHeight = height - 8;
        var top = trackTop + (trackHeight - thumbHeight) * Math.Clamp(progress, 0, 1);
        var alpha = buffer.ScrollOffset > 0 ? (byte)0xAA : (byte)0x66;
        var color = Theme.Muted;
        var brush = GetBrush(ToArgb(Color.FromArgb(alpha, color.R, color.G, color.B)));
        dc.DrawRoundedRectangle(brush, null, new Rect(width - 5, top, 3, thumbHeight), 1.5, 1.5);
    }

    private Typeface GetTypeface() => new(
        new FontFamily(_fontFamilyName),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    private SolidColorBrush GetBrush(uint argb)
    {
        if (!_brushCache.TryGetValue(argb, out var brush))
        {
            brush = new SolidColorBrush(FromArgb(argb));
            brush.Freeze();
            _brushCache[argb] = brush;
        }

        return brush;
    }

    private Pen GetPen(uint argb, double thickness)
    {
        var key = argb ^ (uint)(thickness * 10) << 28;
        if (!_penCache.TryGetValue(key, out var pen))
        {
            pen = new Pen(GetBrush(argb), thickness);
            pen.Freeze();
            _penCache[key] = pen;
        }

        return pen;
    }

    private static uint ToArgb(Color color) => ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;

    private static Color FromArgb(uint argb) => Color.FromArgb(
        (byte)(argb >> 24),
        (byte)(argb >> 16),
        (byte)(argb >> 8),
        (byte)argb);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Keyboard.Modifiers;
        var ctrl = (modifiers & ModifierKeys.Control) != 0;
        var alt = (modifiers & ModifierKeys.Alt) != 0;
        var shift = (modifiers & ModifierKeys.Shift) != 0;

        if (ctrl && !alt && key == Key.C)
        {
            if (_hasSelection)
            {
                CopySelection();
            }
            else
            {
                SendText("\u0003", false);
                _commandLine.Clear();
            }

            e.Handled = true;
            return;
        }

        if ((ctrl && key == Key.V) || (shift && key == Key.Insert))
        {
            Paste();
            e.Handled = true;
            return;
        }

        if (ctrl && key == Key.Insert)
        {
            CopySelection();
            e.Handled = true;
            return;
        }

        if (Session.HasExited)
        {
            if (key == Key.Enter)
            {
                RestartRequested?.Invoke();
            }

            e.Handled = true;
            return;
        }

        if (Session.Buffer.ScrollOffset > 0)
        {
            Session.Buffer.ScrollToBottom();
            InvalidateVisual();
        }

        if (ctrl && alt)
        {
            return;
        }

        if (ctrl && SendControlKey(key))
        {
            e.Handled = true;
            return;
        }

        if (alt)
        {
            if (TryGetPrintable(key, shift, out var altChar))
            {
                SendText("\u001b" + altChar);
                e.Handled = true;
                return;
            }
        }

        var sequence = key switch
        {
            Key.Enter => "\r",
            Key.Back => "\u007f",
            Key.Tab => shift ? "\u001b[Z" : "\t",
            Key.Escape => "\u001b",
            Key.Up => CursorSequence('A', modifiers),
            Key.Down => CursorSequence('B', modifiers),
            Key.Right => CursorSequence('C', modifiers),
            Key.Left => CursorSequence('D', modifiers),
            Key.Home => HomeEndSequence('H', modifiers),
            Key.End => HomeEndSequence('F', modifiers),
            Key.Insert => TildeSequence(2, modifiers),
            Key.Delete => TildeSequence(3, modifiers),
            Key.PageUp => TildeSequence(5, modifiers),
            Key.PageDown => TildeSequence(6, modifiers),
            Key.F1 => FunctionSequence(1, modifiers),
            Key.F2 => FunctionSequence(2, modifiers),
            Key.F3 => FunctionSequence(3, modifiers),
            Key.F4 => FunctionSequence(4, modifiers),
            Key.F5 => TildeSequence(15, modifiers),
            Key.F6 => TildeSequence(17, modifiers),
            Key.F7 => TildeSequence(18, modifiers),
            Key.F8 => TildeSequence(19, modifiers),
            Key.F9 => TildeSequence(20, modifiers),
            Key.F10 => TildeSequence(21, modifiers),
            Key.F11 => TildeSequence(23, modifiers),
            Key.F12 => TildeSequence(24, modifiers),
            _ => null,
        };

        if (sequence != null)
        {
            SendText(sequence, false);
            if (key == Key.Enter)
            {
                CommitCommand();
            }

            e.Handled = true;
        }
    }

    private bool SendControlKey(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
        {
            SendText(((char)('A' + (key - Key.A) - 'A' + 1)).ToString(), false);
            _commandLine.Clear();
            return true;
        }

        if (key is >= Key.D0 and <= Key.D9 && (Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            var value = key - Key.D0;
            if (value == 0)
            {
                SendText("\0", false);
                return true;
            }

            return false;
        }

        switch (key)
        {
            case Key.Space:
                SendText("\0", false);
                return true;
            case Key.Oem4:
                SendText("\u001b", false);
                return true;
            case Key.Oem5:
                SendText("\u001c", false);
                return true;
            case Key.Oem6:
                SendText("\u001d", false);
                return true;
            case Key.OemMinus:
                SendText("\u001f", false);
                return true;
            case Key.Back:
                SendText("\u007f", false);
                return true;
        }

        return false;
    }

    private static string CursorSequence(char final, ModifierKeys modifiers)
    {
        var code = ModifierCode(modifiers);
        return code == 1 ? $"\u001b[{final}" : $"\u001b[1;{code}{final}";
    }

    private static string HomeEndSequence(char final, ModifierKeys modifiers)
    {
        var code = ModifierCode(modifiers);
        return code == 1 ? $"\u001b[{final}" : $"\u001b[1;{code}{final}";
    }

    private static string TildeSequence(int number, ModifierKeys modifiers)
    {
        var code = ModifierCode(modifiers);
        return code == 1 ? $"\u001b[{number}~" : $"\u001b[{number};{code}~";
    }

    private static string FunctionSequence(int number, ModifierKeys modifiers)
    {
        var code = ModifierCode(modifiers);
        var final = (char)('P' + number - 1);
        return code == 1 ? $"\u001bO{final}" : $"\u001b[1;{code}{final}";
    }

    private static int ModifierCode(ModifierKeys modifiers)
    {
        var code = 1;
        if ((modifiers & ModifierKeys.Shift) != 0) code += 1;
        if ((modifiers & ModifierKeys.Alt) != 0) code += 2;
        if ((modifiers & ModifierKeys.Control) != 0) code += 4;
        return code;
    }

    private static bool TryGetPrintable(Key key, bool shift, out char value)
    {
        value = '\0';
        if (key is >= Key.A and <= Key.Z)
        {
            value = (char)('a' + (key - Key.A));
            if (shift)
            {
                value = char.ToUpperInvariant(value);
            }

            return true;
        }

        if (key is >= Key.D0 and <= Key.D9)
        {
            value = (char)('0' + (key - Key.D0));
            return true;
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            value = (char)('0' + (key - Key.NumPad0));
            return true;
        }

        return false;
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        var text = e.Text;
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        var filtered = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch >= 0x20 && ch != 0x7F)
            {
                filtered.Append(ch);
            }
        }

        if (filtered.Length > 0)
        {
            SendText(filtered.ToString());
            e.Handled = true;
        }
    }

    private void SendText(string text, bool trackCommand = true)
    {
        if (Session.HasExited)
        {
            return;
        }

        if (Session.Buffer.ScrollOffset > 0)
        {
            Session.Buffer.ScrollToBottom();
        }

        _cursorOn = true;
        Session.Write(text);
        if (trackCommand)
        {
            TrackCommand(text);
        }

        InvalidateVisual();
    }

    private void TrackCommand(string text)
    {
        foreach (var ch in text)
        {
            if (ch == '\r' || ch == '\n')
            {
                CommitCommand();
            }
            else if (ch == '\b' || ch == 0x7F)
            {
                if (_commandLine.Length > 0)
                {
                    _commandLine.Length--;
                }
            }
            else if (ch >= 0x20)
            {
                _commandLine.Append(ch);
            }
        }
    }

    private void CommitCommand()
    {
        var command = _commandLine.ToString();
        _commandLine.Clear();
        if (!string.IsNullOrWhiteSpace(command))
        {
            Session.RememberCommand(command);
        }
    }

    public string SelectedText
    {
        get
        {
            if (!_hasSelection)
            {
                return string.Empty;
            }

            var (start, end) = NormalizeSelection();
            return Session.Buffer.GetRangeText(start.Line, start.Column, end.Line, end.Column);
        }
    }

    public void InsertCommandText(string text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            SendText(text);
        }
    }

    public void RunCommand(string text)
    {
        if (!string.IsNullOrEmpty(text))
        {
            SendText(text + "\r");
        }
    }

    public void Paste()
    {
        if (Session.HasExited)
        {
            return;
        }

        string? text = null;
        try
        {
            if (Clipboard.ContainsText())
            {
                text = Clipboard.GetText();
            }
        }
        catch (Exception)
        {
        }

        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        text = text.Replace("\r\n", "\n").Replace('\n', '\r').Replace("\t", "\t");
        if (Session.Parser.BracketedPaste)
        {
            text = "\u001b[200~" + text + "\u001b[201~";
        }

        SendText(text);
    }

    public void CopySelection()
    {
        if (!_hasSelection)
        {
            return;
        }

        var (start, end) = NormalizeSelection();
        var text = Session.Buffer.GetRangeText(start.Line, start.Column, end.Line, end.Column);
        try
        {
            if (!string.IsNullOrEmpty(text))
            {
                Clipboard.SetText(text);
            }
        }
        catch (Exception)
        {
        }
    }

    public void SelectAll()
    {
        var buffer = Session.Buffer;
        _selectionAnchor = (0, 0);
        _selectionEnd = (Math.Max(0, buffer.TotalLineCount - 1), Math.Max(0, buffer.Columns - 1));
        _hasSelection = true;
        buffer.ScrollToBottom();
        InvalidateVisual();
    }

    public void ClearSelection()
    {
        _hasSelection = false;
        InvalidateVisual();
    }

    public void SetSearch(string text)
    {
        _searchText = text ?? string.Empty;
        _matches = Session.Buffer.FindAll(_searchText);
        _activeMatch = _matches.Count > 0 ? _matches.Count - 1 : -1;
        _lastScrolledMatch = null;
        ScrollToActiveMatch();
        InvalidateVisual();
    }

    public void FindNext(int direction)
    {
        if (_matches.Count == 0)
        {
            return;
        }

        _activeMatch = (_activeMatch + direction + _matches.Count) % _matches.Count;
        ScrollToActiveMatch();
        InvalidateVisual();
    }

    private void ScrollToActiveMatch()
    {
        if (_activeMatch < 0 || _activeMatch >= _matches.Count)
        {
            return;
        }

        var match = _matches[_activeMatch];
        if (_lastScrolledMatch == match)
        {
            return;
        }

        _lastScrolledMatch = match;
        Session.Buffer.ScrollToLine(match.Line);
    }

    public void ScrollPage(int direction)
    {
        Session.Buffer.ScrollView(direction * Math.Max(1, Session.Buffer.Rows - 2));
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        var point = e.GetPosition(this);
        var cell = HitTestCell(point);

        if (e.ClickCount == 2)
        {
            SelectWordAt(cell);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0 && _hasSelection)
        {
            _selectionEnd = cell;
        }
        else
        {
            _selectionAnchor = cell;
            _selectionEnd = cell;
            _hasSelection = false;
        }

        _selecting = true;
        _mouseMoved = false;
        _dragStartPoint = point;
        CaptureMouse();
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_selecting)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (Math.Abs(point.Y - _dragStartPoint.Y) > 1 || Math.Abs(point.X - _dragStartPoint.X) > 1)
        {
            _mouseMoved = true;
        }

        if (point.Y < 0)
        {
            Session.Buffer.ScrollView(1);
        }
        else if (point.Y > ActualHeight)
        {
            Session.Buffer.ScrollView(-1);
        }

        _selectionEnd = HitTestCell(point);
        _hasSelection = true;
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_selecting)
        {
            return;
        }

        _selecting = false;
        ReleaseMouseCapture();
        if (!_mouseMoved && !_hasSelection)
        {
            _hasSelection = false;
        }

        if (_hasSelection && CopyOnSelect)
        {
            CopySelection();
        }

        InvalidateVisual();
    }

    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseRightButtonDown(e);
        Focus();
        ContextMenuRequested?.Invoke(this);
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            FontZoomRequested?.Invoke(e.Delta > 0 ? 1 : -1);
            e.Handled = true;
            return;
        }

        var lines = Math.Max(1, (int)(e.Delta / 120.0 * 3));
        Session.Buffer.ScrollView(e.Delta > 0 ? lines : -lines);
        InvalidateVisual();
        e.Handled = true;
    }

    private (int Line, int Column) HitTestCell(Point point)
    {
        EnsureMetrics();
        var buffer = Session.Buffer;
        var column = (int)((point.X - PaddingSize) / _cellWidth);
        var row = (int)((point.Y - PaddingSize) / _lineHeight);
        row = Math.Clamp(row, 0, buffer.Rows - 1);
        column = Math.Clamp(column, 0, buffer.Columns - 1);
        return (buffer.ViewportStart + row, column);
    }

    private void SelectWordAt((int Line, int Column) cell)
    {
        var buffer = Session.Buffer;
        var line = buffer.GetLine(cell.Line);
        var isWordChar = (TerminalCell c) =>
        {
            var text = string.IsNullOrEmpty(c.Text) ? " " : c.Text;
            return text.Length > 0 && (char.IsLetterOrDigit(text[0]) || text[0] is '_' or '-' or '.' or '/' or '\\' or ':');
        };

        var start = cell.Column;
        var end = cell.Column;
        while (start > 0 && isWordChar(line.Cells[start - 1]))
        {
            start--;
        }

        while (end < buffer.Columns - 1 && isWordChar(line.Cells[end + 1]))
        {
            end++;
        }

        _selectionAnchor = (cell.Line, start);
        _selectionEnd = (cell.Line, end);
        _hasSelection = true;
        InvalidateVisual();
    }

    private ((int Line, int Column) Start, (int Line, int Column) End) NormalizeSelection()
    {
        var a = _selectionAnchor;
        var b = _selectionEnd;
        if (a.Line > b.Line || (a.Line == b.Line && a.Column > b.Column))
        {
            (a, b) = (b, a);
        }

        return (a, b);
    }

    private (int StartLine, int StartColumn, int EndLine, int EndColumn)? GetSelection()
    {
        if (!_hasSelection)
        {
            return null;
        }

        var (start, end) = NormalizeSelection();
        if (start == end)
        {
            return null;
        }

        return (start.Line, start.Column, end.Line, end.Column);
    }
}
