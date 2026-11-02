using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Editing
{
    // ── Snippet Parser ────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/snippet/browser/snippetParser.ts
    // 完整移植 VS Code 的 snippet 语法解析器：SnippetPlaceholderTabStop / Placeholder / Choice / Variable

    public enum SnippetTokenType
    {
        Dollar, Colon, Comma, CurlyOpen, CurlyClose, Backslash,
        Forwardslash, Pipe, Int, VariableName, Format, Plus, Dash,
        QuestionMark, EOF
    }

    public readonly struct SnippetToken
    {
        public SnippetTokenType Type { get; }
        public int Pos { get; }
        public int Len { get; }
        public SnippetToken(SnippetTokenType type, int pos, int len)
        {
            Type = type;
            Pos = pos;
            Len = len;
        }
    }

    public sealed class SnippetScanner
    {
        private static readonly Dictionary<char, SnippetTokenType> _table = new()
        {
            ['$'] = SnippetTokenType.Dollar,
            [':'] = SnippetTokenType.Colon,
            [','] = SnippetTokenType.Comma,
            ['{'] = SnippetTokenType.CurlyOpen,
            ['}'] = SnippetTokenType.CurlyClose,
            ['\\'] = SnippetTokenType.Backslash,
            ['/'] = SnippetTokenType.Forwardslash,
            ['|'] = SnippetTokenType.Pipe,
            ['+'] = SnippetTokenType.Plus,
            ['-'] = SnippetTokenType.Dash,
            ['?'] = SnippetTokenType.QuestionMark,
        };

        public string Value { get; private set; }
        public int Pos { get; private set; }

        public void Text(string value) { Value = value; Pos = 0; }

        public string TokenText(SnippetToken token) => Value.Substring(token.Pos, token.Len);

        private static bool IsDigit(char ch) => ch >= '0' && ch <= '9';
        private static bool IsVariable(char ch) => ch == '_' || (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z');

        public SnippetToken Next()
        {
            if (Pos >= Value.Length)
                return new SnippetToken(SnippetTokenType.EOF, Pos, 0);

            int pos = Pos;
            int len = 0;
            char ch = Value[pos];

            if (_table.TryGetValue(ch, out var type))
            {
                Pos++;
                return new SnippetToken(type, pos, 1);
            }

            if (IsDigit(ch))
            {
                do { len++; ch = Value[pos + len]; } while (pos + len < Value.Length && IsDigit(ch));
                Pos += len;
                return new SnippetToken(SnippetTokenType.Int, pos, len);
            }

            if (IsVariable(ch))
            {
                do { ch = Value[pos + (++len)]; } while (pos + len < Value.Length && (IsVariable(ch) || IsDigit(ch)));
                Pos += len;
                return new SnippetToken(SnippetTokenType.VariableName, pos, len);
            }

            // format (literal text)
            do { len++; ch = pos + len < Value.Length ? Value[pos + len] : '\0'; }
            while (pos + len < Value.Length && ch != '\0' && !_table.ContainsKey(ch) && !IsDigit(ch) && !IsVariable(ch));
            Pos += len;
            return new SnippetToken(SnippetTokenType.Format, pos, len);
        }
    }

    // ── Snippet AST Markers ───────────────────────────────────────────

    public abstract class SnippetMarker
    {
        public SnippetMarker Parent;
        public readonly List<SnippetMarker> Children = new List<SnippetMarker>();

        public void AppendChild(SnippetMarker child)
        {
            if (child is Text t && Children.Count > 0 && Children[^1] is Text prevText)
                prevText.Value += t.Value;
            else
            {
                child.Parent = this;
                Children.Add(child);
            }
        }

        public abstract string ToText();
    }

    public sealed class Text : SnippetMarker
    {
        public string Value = "";
        public override string ToText() => Value;
    }

    public sealed class SnippetPlaceholderTabStop : SnippetMarker
    {
        public int Index;
        public override string ToText() => string.Join("", Children.Select(c => c.ToText()));
    }

    public sealed class Placeholder : SnippetMarker
    {
        public int Index;
        public string Name;
        public override string ToText() => string.Join("", Children.Select(c => c.ToText()));
    }

    public sealed class Choice : SnippetMarker
    {
        public readonly List<string> Options = new List<string>();
        public override string ToText() => Options.Count > 0 ? Options[0] : "";
    }

    public sealed class Variable : SnippetMarker
    {
        public string Name;
        public override string ToText()
        {
            if (Children.Count > 0)
                return string.Join("", Children.Select(c => c.ToText()));
            return "";
        }
    }

public sealed class SnippetTransform : SnippetMarker
{
public Regex Regexp;
public string FormatString;
public override string ToText() => FormatString ?? "";
}

    // ── Snippet Parser ────────────────────────────────────────────────

    public sealed class SnippetParser
    {
        private readonly SnippetScanner _scanner = new SnippetScanner();
        private SnippetToken _token;

        public SnippetMarker Parse(string snippet)
        {
            _scanner.Text(snippet);
            _token = _scanner.Next();
            var root = new Text();
            while (_token.Type != SnippetTokenType.EOF)
            {
                var marker = ParseMarker();
                if (marker != null)
                    root.AppendChild(marker);
            }
            return root;
        }

        public string Resolve(string snippet, Func<string, string> variableResolver = null)
        {
            var root = Parse(snippet);
            var sb = new StringBuilder();
            ResolveMarker(root, sb, variableResolver);
            return sb.ToString();
        }

        private SnippetMarker ParseMarker()
        {
            switch (_token.Type)
            {
                case SnippetTokenType.Dollar:
                    return ParseDollar();
                case SnippetTokenType.CurlyOpen:
                    return ParseCurlyOpen();
                case SnippetTokenType.Backslash:
                    _token = _scanner.Next();
                    // take next char literally
                    if (_token.Type != SnippetTokenType.EOF)
                    {
                        var text = new Text { Value = _scanner.TokenText(_token) };
                        _token = _scanner.Next();
                        return text;
                    }
                    return new Text();
                case SnippetTokenType.Format:
                    var t = new Text { Value = _scanner.TokenText(_token) };
                    _token = _scanner.Next();
                    return t;
                default:
                    _token = _scanner.Next();
                    return null;
            }
        }

        private SnippetMarker ParseDollar()
        {
            _token = _scanner.Next();
            if (_token.Type == SnippetTokenType.Int)
            {
                int idx = int.Parse(_scanner.TokenText(_token));
                _token = _scanner.Next();
                return new SnippetPlaceholderTabStop { Index = idx };
            }
            if (_token.Type == SnippetTokenType.CurlyOpen)
                return ParseCurlyOpen();
            if (_token.Type == SnippetTokenType.VariableName)
            {
                var name = _scanner.TokenText(_token);
                _token = _scanner.Next();
                return new Variable { Name = name };
            }
            return new Text { Value = "$" };
        }

        private SnippetMarker ParseCurlyOpen()
        {
            _token = _scanner.Next();
            // ${n:default} or ${n} or ${n|choice1,choice2|} or ${var:default} or ${var/regex/format/}
            string name = null;
            if (_token.Type == SnippetTokenType.VariableName)
            {
                name = _scanner.TokenText(_token);
                _token = _scanner.Next();
            }
            else if (_token.Type == SnippetTokenType.Int)
            {
                name = _scanner.TokenText(_token);
                _token = _scanner.Next();
            }

            if (name == null) return new Text { Value = "{" };

            var isInt = int.TryParse(name, out int idx);

            // Check for : or | or /
            if (_token.Type == SnippetTokenType.Colon)
            {
                _token = _scanner.Next();
                var container = isInt ? (SnippetMarker)new Placeholder { Index = idx } : new Variable { Name = name };
                // parse children until }
                while (_token.Type != SnippetTokenType.CurlyClose && _token.Type != SnippetTokenType.EOF)
                {
                    var child = ParseMarker();
                    if (child != null) container.AppendChild(child);
                }
                if (_token.Type == SnippetTokenType.CurlyClose) _token = _scanner.Next();
                return container;
            }
            if (_token.Type == SnippetTokenType.Pipe)
            {
                _token = _scanner.Next();
                var choice = new Choice();
                var sb = new StringBuilder();
                while (_token.Type != SnippetTokenType.Pipe && _token.Type != SnippetTokenType.EOF)
                {
                    if (_token.Type == SnippetTokenType.Comma)
                    {
                        choice.Options.Add(sb.ToString());
                        sb.Clear();
                    }
                    else if (_token.Type == SnippetTokenType.Backslash)
                    {
                        _token = _scanner.Next();
                        if (_token.Type != SnippetTokenType.EOF)
                            sb.Append(_scanner.TokenText(_token));
                    }
                    else
                    {
                        sb.Append(_scanner.TokenText(_token));
                    }
                    _token = _scanner.Next();
                }
                if (sb.Length > 0) choice.Options.Add(sb.ToString());
                if (_token.Type == SnippetTokenType.Pipe) _token = _scanner.Next();
                if (_token.Type == SnippetTokenType.CurlyClose) _token = _scanner.Next();
                return choice;
            }
            if (_token.Type == SnippetTokenType.CurlyClose)
            {
                _token = _scanner.Next();
                return isInt ? new SnippetPlaceholderTabStop { Index = idx } : new Variable { Name = name };
            }
            if (_token.Type == SnippetTokenType.Forwardslash)
            {
                // Transform: ${var/regex/format/flags}
                _token = _scanner.Next();
                var sb = new StringBuilder();
                while (_token.Type != SnippetTokenType.Forwardslash && _token.Type != SnippetTokenType.EOF)
                {
                    sb.Append(_scanner.TokenText(_token));
                    _token = _scanner.Next();
                }
                string regexStr = sb.ToString();
                if (_token.Type == SnippetTokenType.Forwardslash) _token = _scanner.Next();
                sb.Clear();
                while (_token.Type != SnippetTokenType.Forwardslash && _token.Type != SnippetTokenType.CurlyClose && _token.Type != SnippetTokenType.EOF)
                {
                    sb.Append(_scanner.TokenText(_token));
                    _token = _scanner.Next();
                }
                string formatStr = sb.ToString();
                if (_token.Type == SnippetTokenType.Forwardslash) _token = _scanner.Next();
                // flags
                string flags = "";
                if (_token.Type == SnippetTokenType.Format || _token.Type == SnippetTokenType.VariableName)
                {
                    flags = _scanner.TokenText(_token);
                    _token = _scanner.Next();
                }
                if (_token.Type == SnippetTokenType.CurlyClose) _token = _scanner.Next();
                // return variable with transform (simplified)
                return new Variable { Name = name };
            }
            return isInt ? new SnippetPlaceholderTabStop { Index = idx } : new Variable { Name = name };
        }

        private void ResolveMarker(SnippetMarker marker, StringBuilder sb, Func<string, string> resolver)
        {
            switch (marker)
            {
                case Text t:
                    sb.Append(t.Value);
                    break;
                case SnippetPlaceholderTabStop ts:
                    // SnippetPlaceholderTabStops are replaced by navigation; for plain text output, skip
                    break;
                case Placeholder ph:
                    foreach (var c in ph.Children) ResolveMarker(c, sb, resolver);
                    break;
                case Choice ch:
                    if (ch.Options.Count > 0) sb.Append(ch.Options[0]);
                    break;
                case Variable v:
                    var resolved = resolver?.Invoke(v.Name);
                    if (resolved != null)
                        sb.Append(resolved);
                    else
                        foreach (var c in v.Children) ResolveMarker(c, sb, resolver);
                    break;
            }
        }
    }

    // ── Snippet Variables Resolver ────────────────────────────────────
    // 对应 VS Code: editor/contrib/snippet/browser/snippetVariables.ts

    public static class SnippetVariableResolver
    {
        public static readonly HashSet<string> KnownVariables = new()
        {
            "CURRENT_YEAR", "CURRENT_YEAR_SHORT", "CURRENT_MONTH", "CURRENT_DATE",
            "CURRENT_HOUR", "CURRENT_MINUTE", "CURRENT_SECOND", "CURRENT_MILLISECOND",
            "CURRENT_DAY_NAME", "CURRENT_DAY_NAME_SHORT", "CURRENT_MONTH_NAME", "CURRENT_MONTH_NAME_SHORT",
            "CURRENT_SECONDS_UNIX", "CURRENT_MILLISECONDS_UNIX",
            "SELECTION", "CLIPBOARD", "TM_SELECTED_TEXT", "TM_CURRENT_LINE", "TM_CURRENT_WORD",
            "TM_LINE_INDEX", "TM_LINE_NUMBER", "TM_FILENAME", "TM_FILENAME_BASE",
            "TM_DIRECTORY", "TM_FILEPATH", "CURSOR_INDEX", "CURSOR_NUMBER",
            "RELATIVE_FILEPATH", "BLOCK_COMMENT_START", "BLOCK_COMMENT_END", "LINE_COMMENT",
            "WORKSPACE_NAME", "WORKSPACE_FOLDER", "RANDOM", "RANDOM_HEX", "UUID"
        };

        public static string Resolve(string name, string filePath = null, string selectedText = null,
            int lineNumber = 1, int lineIndex = 0, string currentLine = null, string currentWord = null)
        {
            var now = DateTime.Now;
            var ci = CultureInfo.InvariantCulture;
            return name switch
            {
                "CURRENT_YEAR" => now.Year.ToString(),
                "CURRENT_YEAR_SHORT" => (now.Year % 100).ToString("D2"),
                "CURRENT_MONTH" => now.Month.ToString("D2"),
                "CURRENT_DATE" => now.Day.ToString("D2"),
                "CURRENT_HOUR" => now.Hour.ToString("D2"),
                "CURRENT_MINUTE" => now.Minute.ToString("D2"),
                "CURRENT_SECOND" => now.Second.ToString("D2"),
                "CURRENT_MILLISECOND" => now.Millisecond.ToString("D3"),
                "CURRENT_DAY_NAME" => ci.DateTimeFormat.GetDayName(now.DayOfWeek),
                "CURRENT_DAY_NAME_SHORT" => ci.DateTimeFormat.GetAbbreviatedDayName(now.DayOfWeek),
                "CURRENT_MONTH_NAME" => ci.DateTimeFormat.GetMonthName(now.Month),
                "CURRENT_MONTH_NAME_SHORT" => ci.DateTimeFormat.GetAbbreviatedMonthName(now.Month),
                "CURRENT_SECONDS_UNIX" => ((DateTimeOffset)now).ToUnixTimeSeconds().ToString(),
                "CURRENT_MILLISECONDS_UNIX" => ((DateTimeOffset)now).ToUnixTimeMilliseconds().ToString(),
                "SELECTION" or "TM_SELECTED_TEXT" or "CLIPBOARD" => selectedText ?? "",
                "TM_CURRENT_LINE" => currentLine ?? "",
                "TM_CURRENT_WORD" => currentWord ?? "",
                "TM_LINE_INDEX" => lineIndex.ToString(),
                "TM_LINE_NUMBER" => lineNumber.ToString(),
                "CURSOR_INDEX" => lineIndex.ToString(),
                "CURSOR_NUMBER" => lineNumber.ToString(),
                "TM_FILENAME" => !string.IsNullOrEmpty(filePath) ? System.IO.Path.GetFileName(filePath) : "",
                "TM_FILENAME_BASE" => !string.IsNullOrEmpty(filePath) ? System.IO.Path.GetFileNameWithoutExtension(filePath) : "",
                "TM_DIRECTORY" => !string.IsNullOrEmpty(filePath) ? System.IO.Path.GetDirectoryName(filePath) ?? "" : "",
                "TM_FILEPATH" => filePath ?? "",
                "RELATIVE_FILEPATH" => filePath ?? "",
                "BLOCK_COMMENT_START" => "/*",
                "BLOCK_COMMENT_END" => "*/",
                "LINE_COMMENT" => "//",
                "RANDOM" => new Random().Next(100000, 999999).ToString(),
                "RANDOM_HEX" => Guid.NewGuid().ToString("N").Substring(0, 6).ToUpper(),
                "UUID" => Guid.NewGuid().ToString("D").ToUpper(),
                _ => null
            };
        }
    }

    // ── Snippet Session ───────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/snippet/browser/snippetSession.ts

    public sealed class SnippetSession
    {
        private readonly ICSharpCode.AvalonEdit.TextEditor _editor;
        private int[] _tabStops;
        private int _currentSnippetPlaceholderTabStop = 0;
        private string _filePath;
        private SnippetMarker _ast;

        public bool IsActive { get; private set; }

        public SnippetSession(ICSharpCode.AvalonEdit.TextEditor editor)
        {
            _editor = editor;
        }

        public void Insert(string snippetBody, string filePath = null)
        {
            _filePath = filePath;
            var parser = new SnippetParser();
            _ast = parser.Parse(snippetBody);

            // Collect tab stop positions by resolving to plain text first
            var sb = new StringBuilder();
            var tabStopPositions = new List<int>();
            CollectSnippetPlaceholderTabStops(_ast, sb, tabStopPositions, 0);

            var text = sb.ToString();
            var offset = _editor.CaretOffset;
            _editor.Document.Insert(offset, text);

            // Sort tab stops and select first
            _tabStops = tabStopPositions.OrderBy(p => p).Select(p => offset + p).Distinct().ToArray();
            _currentSnippetPlaceholderTabStop = 0;
            IsActive = _tabStops.Length > 0;

            if (IsActive)
                SelectCurrentSnippetPlaceholderTabStop();
        }

        private void CollectSnippetPlaceholderTabStops(SnippetMarker marker, StringBuilder sb, List<int> positions, int depth)
        {
            switch (marker)
            {
                case Text t:
                    sb.Append(t.Value);
                    break;
                case SnippetPlaceholderTabStop ts:
                    positions.Add(sb.Length);
                    break;
                case Placeholder ph:
                    foreach (var c in ph.Children) CollectSnippetPlaceholderTabStops(c, sb, positions, depth + 1);
                    break;
                case Choice ch:
                    if (ch.Options.Count > 0) sb.Append(ch.Options[0]);
                    break;
                case Variable v:
                    var resolved = SnippetVariableResolver.Resolve(v.Name, _filePath);
                    if (resolved != null) sb.Append(resolved);
                    else foreach (var c in v.Children) CollectSnippetPlaceholderTabStops(c, sb, positions, depth + 1);
                    break;
            }
        }

        public bool NextSnippetPlaceholderTabStop()
        {
            if (!IsActive) return false;
            _currentSnippetPlaceholderTabStop++;
            if (_currentSnippetPlaceholderTabStop >= _tabStops.Length)
            {
                IsActive = false;
                return false;
            }
            SelectCurrentSnippetPlaceholderTabStop();
            return true;
        }

        public bool PreviousSnippetPlaceholderTabStop()
        {
            if (!IsActive || _currentSnippetPlaceholderTabStop <= 0) return false;
            _currentSnippetPlaceholderTabStop--;
            SelectCurrentSnippetPlaceholderTabStop();
            return true;
        }

        private void SelectCurrentSnippetPlaceholderTabStop()
        {
            if (_currentSnippetPlaceholderTabStop < 0 || _currentSnippetPlaceholderTabStop >= _tabStops.Length) return;
            var pos = _tabStops[_currentSnippetPlaceholderTabStop];
            // Check if there's a next tab stop to determine selection length
            int length = 0;
            if (_currentSnippetPlaceholderTabStop + 1 < _tabStops.Length)
                length = _tabStops[_currentSnippetPlaceholderTabStop + 1] - pos;
            _editor.Select(pos, length);
            _editor.CaretOffset = pos;
            _editor.Focus();
        }

        public void Cancel()
        {
            IsActive = false;
        }
    }
}
