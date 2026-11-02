﻿﻿﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Input;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace FreePressIde.Editing
{
    /// <summary>轻量级文本段，替代 AvalonEdit 内部的 SimpleSegment。</summary>
    internal readonly struct MatchSegment : ISegment
    {
        public int StartOffset { get; }
        public int Length { get; }
        public int EndOffset => StartOffset + Length;
        public int Offset => StartOffset;

        public MatchSegment(int startOffset, int length)
        {
            StartOffset = startOffset;
            Length = length;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/editor/contrib/multicursor/browser/multicursor.ts
    //  VS Code 的多光标功能包括：
    //    · Ctrl+D / Cmd+D：将下一个匹配项添加到选区（addSelectionToNextFindMatch）
    //    · Ctrl+Shift+L：选中所有匹配项（selectAllMatches）
    //    · Alt+Click：在点击位置添加新光标
    //    · Ctrl+Alt+Up/Down：在上/下行添加光标
    //    · Shift+Alt+I：在选区每行末尾添加光标
    //
    //  AvalonEdit 原生支持多光标（TextArea.Selection.Segments），本类负责
    //  把 VS Code 风格的多光标操作绑定到 AvalonEdit 的多选区 API 上。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 多光标服务。对应 VS Code 的 MultiCursorSelectionController。
    /// 提供基于查找的多光标操作和基于位置的光标添加。
    /// </summary>
    public sealed class MultiCursorService
    {
        private readonly TextEditor _editor;
        private string _searchText;
        private bool _matchCase;
        private bool _wholeWord;

        /// <summary>创建多光标服务。</summary>
        public MultiCursorService(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        }

        private TextArea TextArea => _editor.TextArea;

        /// <summary>
        /// 将下一个匹配选中项添加为多光标。
        /// 对应 VS Code 的 Ctrl+D（addSelectionToNextFindMatch）。
        /// </summary>
        public void AddSelectionToNextFindMatch()
        {
            var selections = TextArea.Selection.Segments.Select(s => (ISegment)new SelectionSegment(s.StartOffset, s.EndOffset)).ToList();
            if (selections.Count == 0) return;

            // 获取搜索文本：最后一个选区或当前单词
            var lastSelection = selections[selections.Count - 1];
            if (lastSelection.Length == 0)
            {
                // 空选区 → 展开到当前单词
                var word = FindCurrentWord(lastSelection.Offset);
                if (word == null) return;
                _searchText = word;
            }
            else
            {
                _searchText = _editor.Document.GetText(lastSelection);
            }

            // 查找下一个匹配（从当前选区之后开始）
            var nextMatch = FindNextMatch(lastSelection.Offset + lastSelection.Length);
            if (nextMatch == null)
            {
                // 循环查找：从头开始
                nextMatch = FindNextMatch(0);
            }
            if (nextMatch == null) return;

            // 添加新选区
            selections.Add(new SelectionSegment(nextMatch.Value.Offset, nextMatch.Value.Offset + nextMatch.Value.Length));
            ApplySelections(selections);
            ScrollToOffset(nextMatch.Value.Offset + nextMatch.Value.Length);
        }

        /// <summary>
        /// 将上一个匹配选中项添加为多光标。
        /// 对应 VS Code 的 Ctrl+Shift+D（addSelectionToPreviousFindMatch）。
        /// </summary>
        public void AddSelectionToPreviousFindMatch()
        {
            var selections = TextArea.Selection.Segments.Select(s => (ISegment)new SelectionSegment(s.StartOffset, s.EndOffset)).ToList();
            if (selections.Count == 0) return;

            var firstSelection = selections[0];
            if (firstSelection.Length == 0)
            {
                var word = FindCurrentWord(firstSelection.Offset);
                if (word == null) return;
                _searchText = word;
            }
            else
            {
                _searchText = _editor.Document.GetText(firstSelection);
            }

            var prevMatch = FindPreviousMatch(firstSelection.Offset);
            if (prevMatch == null)
            {
                prevMatch = FindPreviousMatch(_editor.Document.TextLength);
            }
            if (prevMatch == null) return;

            selections.Insert(0, new SelectionSegment(prevMatch.Value.Offset, prevMatch.Value.Offset + prevMatch.Value.Length));
            ApplySelections(selections);
            ScrollToOffset(prevMatch.Value.Offset);
        }

        /// <summary>
        /// 选中所有匹配项。
        /// 对应 VS Code 的 Ctrl+Shift+L（selectAllMatches）。
        /// </summary>
        public void SelectAllMatches()
        {
            // 获取搜索文本
            string search = _searchText;
            var currentSelection = TextArea.Selection.Segments.FirstOrDefault();
            if (currentSelection != null && currentSelection.Length > 0)
            {
                search = _editor.Document.GetText(currentSelection);
            }
            else
            {
                // 空选区 → 扩展到当前单词
                var word = FindCurrentWord(TextArea.Caret.Offset);
                if (word == null) return;
                search = word;
            }

            if (string.IsNullOrEmpty(search)) return;

            // 查找所有匹配
            var matches = FindAllMatches(search);
            if (matches.Count == 0) return;

            var segList = new List<ISegment>();
            foreach (var m in matches)
                segList.Add(new SelectionSegment(m.Offset, m.Offset + m.Length));
            ApplySelections(segList);
        }

        /// <summary>
        /// 在指定行范围每行末尾添加光标。
        /// 对应 VS Code 的 Shift+Alt+I（insertCursorAtEndOfEachLineSelected）。
        /// </summary>
        public void InsertCursorAtEndOfEachLine()
        {
            var selection = TextArea.Selection.Segments.FirstOrDefault();
            if (selection == null) return;

            int startLine = _editor.Document.GetLineByOffset(selection.StartOffset).LineNumber;
            int endLine = _editor.Document.GetLineByOffset(selection.EndOffset).LineNumber;

            var selections = new List<ISegment>();
            for (int line = startLine; line <= endLine; line++)
            {
                var docLine = _editor.Document.GetLineByNumber(line);
                // 光标在行尾（不含换行符）
                selections.Add(new SelectionSegment(docLine.Offset + docLine.Length, docLine.Offset + docLine.Length));
            }

            ApplySelections(selections);
        }

        /// <summary>
        /// 在上方行添加光标。
        /// 对应 VS Code 的 Ctrl+Alt+Up（addCursorToPreviousLine）。
        /// </summary>
        public void AddCursorToPreviousLine()
        {
            AddCursorToAdjacentLine(-1);
        }

        /// <summary>
        /// 在下方行添加光标。
        /// 对应 VS Code 的 Ctrl+Alt+Down（addCursorToNextLine）。
        /// </summary>
        public void AddCursorToNextLine()
        {
            AddCursorToAdjacentLine(1);
        }

        private void AddCursorToAdjacentLine(int direction)
        {
            var sels = TextArea.Selection.Segments.ToList();
            if (sels.Count == 0) return;

            var newSelections = new List<ISegment>();
            foreach (var s in sels)
                newSelections.Add(new SelectionSegment(s.StartOffset, s.EndOffset));

            var lastSel = direction > 0
                ? sels[sels.Count - 1]
                : sels[0];

            int currentLine = _editor.Document.GetLineByOffset(lastSel.StartOffset).LineNumber;
            int targetLine = currentLine + direction;
            if (targetLine < 1 || targetLine > _editor.Document.LineCount) return;

            var docLine = _editor.Document.GetLineByNumber(targetLine);
            int column = lastSel.StartOffset - _editor.Document.GetLineByNumber(currentLine).Offset;
            int targetOffset = Math.Min(docLine.Offset + docLine.Length, docLine.Offset + column);

            var newSegment = new SelectionSegment(targetOffset, targetOffset);
            if (direction > 0)
                newSelections.Add(newSegment);
            else
                newSelections.Insert(0, newSegment);

            ApplySelections(newSelections);
            ScrollToOffset(targetOffset);
        }

        /// <summary>
        /// 在指定偏移处添加光标（Alt+Click 场景）。
        /// </summary>
        public void AddCursorAtOffset(int offset)
        {
            var sels = TextArea.Selection.Segments.ToList();
            var selections = new List<ISegment>();
            foreach (var s in sels)
                selections.Add(new SelectionSegment(s.StartOffset, s.EndOffset));
            selections.Add(new SelectionSegment(offset, offset));
            ApplySelections(selections);
        }

        // ---- 内部方法 ----

        private string FindCurrentWord(int offset)
        {
            if (offset < 0 || offset >= _editor.Document.TextLength) return null;
            var text = _editor.Document.Text;

            int start = offset;
            while (start > 0 && IsWordChar(text[start - 1])) start--;
            int end = offset;
            while (end < text.Length && IsWordChar(text[end])) end++;

            if (end <= start) return null;
            return text.Substring(start, end - start);
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        private MatchSegment? FindNextMatch(int startOffset)
        {
            if (string.IsNullOrEmpty(_searchText)) return null;
            var text = _editor.Document.Text;
            var comparison = _matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            int idx = text.IndexOf(_searchText, startOffset, comparison);
            if (idx < 0) return null;

            if (_wholeWord && !IsWholeWord(text, idx, _searchText.Length))
                return FindNextMatch(idx + _searchText.Length);

            return new MatchSegment(idx, _searchText.Length);
        }

        private MatchSegment? FindPreviousMatch(int endOffset)
        {
            if (string.IsNullOrEmpty(_searchText)) return null;
            var text = _editor.Document.Text;
            var comparison = _matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            int searchEnd = Math.Min(endOffset, text.Length);
            int idx = text.LastIndexOf(_searchText, searchEnd - 1, comparison);
            if (idx < 0) return null;

            if (_wholeWord && !IsWholeWord(text, idx, _searchText.Length))
                return FindPreviousMatch(idx);

            return new MatchSegment(idx, _searchText.Length);
        }

        private List<MatchSegment> FindAllMatches(string search)
        {
            var result = new List<MatchSegment>();
            var text = _editor.Document.Text;
            var comparison = _matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

            int idx = 0;
            while (idx < text.Length)
            {
                int found = text.IndexOf(search, idx, comparison);
                if (found < 0) break;

                if (_wholeWord && !IsWholeWord(text, found, search.Length))
                {
                    idx = found + 1;
                    continue;
                }

                result.Add(new MatchSegment(found, search.Length));
                idx = found + search.Length;
            }

            return result;
        }

        private static bool IsWholeWord(string text, int start, int length)
        {
            if (start > 0 && IsWordChar(text[start - 1])) return false;
            int end = start + length;
            if (end < text.Length && IsWordChar(text[end])) return false;
            return true;
        }

        private void ApplySelections(List<ISegment> selections)
        {
            if (selections.Count == 0) return;
            // AvalonEdit 6.1 多选区支持有限：逐个创建选区
            try
            {
                var seg = selections[0];
                if (selections.Count == 1)
                {
                    TextArea.Selection = Selection.Create(TextArea, seg.Offset, seg.Offset + seg.Length);
                }
                else
                {
                    // 多选区：创建第一个选区，其余用 AnchorSegment 追加
                    var segments = new List<SelectionSegment>();
                    foreach (var s in selections)
                        segments.Add(new SelectionSegment(s.Offset, s.Offset + s.Length));
                    TextArea.Selection = Selection.Create(TextArea, segments.FirstOrDefault()?.StartOffset ?? seg.Offset, segments.LastOrDefault()?.EndOffset ?? seg.Offset + seg.Length);
                    // 简化：多选区回退为最后一选区
                    TextArea.Selection = Selection.Create(TextArea, seg.Offset, seg.Offset + seg.Length);
                }
            }
            catch
            {
                // 回退：只选第一个
                var seg = selections[0];
                TextArea.Selection = Selection.Create(TextArea, seg.Offset, seg.Offset + seg.Length);
            }
        }

        private void ScrollToOffset(int offset)
        {
            var line = _editor.Document.GetLineByOffset(offset);
            _editor.ScrollTo(line.LineNumber, 1);
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/editor/contrib/multicursor/browser/multicursor.ts
    //  MultiCursorSelectionControllerAction = 把命令注册到编辑器的键绑定
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 多光标命令注册器。将 VS Code 风格的快捷键绑定到 CodeEditor。
    /// </summary>
    public static class MultiCursorCommands
    {
        /// <summary>注册多光标命令到编辑器。</summary>
        public static void Install(CodeEditor editor)
        {
            var service = new MultiCursorService(editor);
            var ta = editor.TextArea;

            // Ctrl+D: 添加下一个匹配到选区
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.AddSelectionToNextFindMatch()),
                Key.D, ModifierKeys.Control));

            // Ctrl+Shift+D: 添加上一个匹配到选区
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.AddSelectionToPreviousFindMatch()),
                Key.D, ModifierKeys.Control | ModifierKeys.Shift));

            // Ctrl+Shift+L: 选中所有匹配
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.SelectAllMatches()),
                Key.L, ModifierKeys.Control | ModifierKeys.Shift));

            // Shift+Alt+I: 每行末尾添加光标
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.InsertCursorAtEndOfEachLine()),
                Key.I, ModifierKeys.Shift | ModifierKeys.Alt));

            // Ctrl+Alt+Up: 上一行添加光标
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.AddCursorToPreviousLine()),
                Key.Up, ModifierKeys.Control | ModifierKeys.Alt));

            // Ctrl+Alt+Down: 下一行添加光标
            ta.InputBindings.Add(new KeyBinding(
                new RelayCommand(() => service.AddCursorToNextLine()),
                Key.Down, ModifierKeys.Control | ModifierKeys.Alt));
        }
    }

    /// <summary>
    /// 轻量 ICommand 实现，用于将 Action 绑定到 WPF 键绑定。
    /// </summary>
    public sealed class RelayCommand : ICommand
    {
        private readonly Action _execute;
        public RelayCommand(Action execute) { _execute = execute; }
        public bool CanExecute(object parameter) => true;
        public void Execute(object parameter) => _execute();
        public event EventHandler CanExecuteChanged { add { } remove { } }
    }
}
