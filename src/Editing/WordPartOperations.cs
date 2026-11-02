using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace FreePressIde.Editing
{
    // ── Word Part Operations ──────────────────────────────────────────
    // 对应 VS Code: editor/contrib/wordPartOperations/browser/wordPartOperations.ts
    // 支持驼峰/蛇形词段之间的导航和删除

    public static class WordPartOperations
    {
        // 识别词段边界：camelCase、PascalCase、snake_case、kebab-case
        private static bool IsWordPartChar(char c) => char.IsLetterOrDigit(c) || c == '_';

        private static bool IsWordBoundary(char prev, char curr)
        {
            if (prev == '_' || curr == '_') return true;
            if (char.IsUpper(curr) && char.IsLower(prev)) return true;
            if (char.IsDigit(curr) && !char.IsDigit(prev)) return true;
            if (!IsWordPartChar(curr) && IsWordPartChar(prev)) return true;
            if (IsWordPartChar(curr) && !IsWordPartChar(prev)) return true;
            return false;
        }

        /// <summary>
        /// Move the caret to the start of the next word part.
        /// </summary>
        public static void MoveWordPartRight(TextEditor editor)
        {
            var doc = editor.Document;
            int offset = editor.CaretOffset;
            if (offset >= doc.TextLength) return;

            char prev = doc.GetCharAt(offset);
            offset++;

            while (offset < doc.TextLength)
            {
                char curr = doc.GetCharAt(offset);
                if (IsWordBoundary(prev, curr))
                    break;
                prev = curr;
                offset++;
            }
            editor.CaretOffset = offset;
        }

        /// <summary>
        /// Move the caret to the start of the previous word part.
        /// </summary>
        public static void MoveWordPartLeft(TextEditor editor)
        {
            var doc = editor.Document;
            int offset = editor.CaretOffset;
            if (offset <= 0) return;

            offset--;

            // Skip non-word chars if we're on a non-word char
            while (offset > 0 && !IsWordPartChar(doc.GetCharAt(offset)))
                offset--;

            // Skip word chars until boundary
            while (offset > 0)
            {
                char prev = doc.GetCharAt(offset - 1);
                char curr = doc.GetCharAt(offset);
                if (IsWordBoundary(prev, curr))
                    break;
                offset--;
            }
            editor.CaretOffset = offset;
        }

        /// <summary>
        /// Delete the word part to the right of the caret.
        /// </summary>
        public static void DeleteWordPartRight(TextEditor editor)
        {
            var doc = editor.Document;
            int start = editor.CaretOffset;
            if (start >= doc.TextLength) return;

            int offset = start;
            char prev = doc.GetCharAt(offset);
            offset++;

            while (offset < doc.TextLength)
            {
                char curr = doc.GetCharAt(offset);
                if (IsWordBoundary(prev, curr))
                    break;
                prev = curr;
                offset++;
            }
            doc.Remove(start, offset - start);
        }

        /// <summary>
        /// Delete the word part to the left of the caret.
        /// </summary>
        public static void DeleteWordPartLeft(TextEditor editor)
        {
            var doc = editor.Document;
            int end = editor.CaretOffset;
            if (end <= 0) return;

            int offset = end - 1;

            // Skip non-word chars if we're on a non-word char
            while (offset > 0 && !IsWordPartChar(doc.GetCharAt(offset)))
                offset--;

            // Skip word chars until boundary
            while (offset > 0)
            {
                char prev = doc.GetCharAt(offset - 1);
                char curr = doc.GetCharAt(offset);
                if (IsWordBoundary(prev, curr))
                    break;
                offset--;
            }
            doc.Remove(offset, end - offset);
        }
    }

    // ── Word Distance ─────────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/suggest/browser/wordDistance.ts
    // 用于补全排序时的词距评分

    public sealed class WordDistance
    {
        private readonly Dictionary<string, int> _lineDistances = new();

        public void SetBasePosition(int line)
        {
            _lineDistances.Clear();
            _lineDistances["base"] = line;
        }

        public int GetDistance(string word, int wordLine)
        {
            if (!_lineDistances.TryGetValue("base", out var baseLine))
                return 0;
            return Math.Abs(wordLine - baseLine);
        }
    }

    // ── Word Context Key ──────────────────────────────────────────────
    // 对应 VS Code: editor/contrib/suggest/browser/wordContextKey.ts

    public sealed class WordContextTracker
    {
        private readonly TextEditor _editor;
        private string _currentWord = "";
        private int _wordStart = -1;
        private int _wordEnd = -1;

        public string CurrentWord => _currentWord;
        public int WordStart => _wordStart;
        public int WordEnd => _wordEnd;

        public WordContextTracker(TextEditor editor)
        {
            _editor = editor;
            _editor.TextArea.Caret.PositionChanged += (s, e) => UpdateWord();
            UpdateWord();
        }

        private void UpdateWord()
        {
            var doc = _editor.Document;
            int offset = _editor.CaretOffset;
            int start = offset;
            int end = offset;

            while (start > 0 && (char.IsLetterOrDigit(doc.GetCharAt(start - 1)) || doc.GetCharAt(start - 1) == '_'))
                start--;
            while (end < doc.TextLength && (char.IsLetterOrDigit(doc.GetCharAt(end)) || doc.GetCharAt(end) == '_'))
                end++;

            _wordStart = start;
            _wordEnd = end;
            _currentWord = doc.GetText(start, end - start);
        }
    }
}
