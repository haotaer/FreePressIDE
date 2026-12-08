using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code IntelliSense Snippets + Column Selection (box selection)
    //  参考: src/vs/editor/contrib/
    //
    //  增强功能：
    //  1. 代码片段补全：根据输入前缀匹配代码段，Tab 展开
    //  2. 列选择模式：Alt+Shift+方向键 矩形选择
    //  3. 平滑滚动增强
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// 代码片段补全增强服务。
    /// 对应 VS Code 的 snippet suggestions。
    /// </summary>
    public sealed class SnippetCompletionEnhancedService
    {
        private static readonly Lazy<SnippetCompletionEnhancedService> _instance =
            new Lazy<SnippetCompletionEnhancedService>(() => new SnippetCompletionEnhancedService());
        public static SnippetCompletionEnhancedService Instance => _instance.Value;

        private readonly List<SnippetDef> _snippets;

        private SnippetCompletionEnhancedService()
        {
            _snippets = new List<SnippetDef>
            {
                new SnippetDef { Prefix = "cw", Name = "Console.WriteLine", Language = "C#",
                    Body = "Console.WriteLine($0);" },
                new SnippetDef { Prefix = "cr", Name = "Console.ReadLine", Language = "C#",
                    Body = "Console.ReadLine();" },
                new SnippetDef { Prefix = "prop", Name = "属性", Language = "C#",
                    Body = "public ${1:type} ${2:Name} { get; set; }" },
                new SnippetDef { Prefix = "propg", Name = "只读属性", Language = "C#",
                    Body = "public ${1:type} ${2:Name} { get; private set; }" },
                new SnippetDef { Prefix = "ctor", Name = "构造函数", Language = "C#",
                    Body = "public ${1:ClassName}()\n{\n    $0\n}" },
                new SnippetDef { Prefix = "method", Name = "方法", Language = "C#",
                    Body = "${1:public} ${2:void} ${3:MethodName}()\n{\n    $0\n}" },
                new SnippetDef { Prefix = "class", Name = "类", Language = "C#",
                    Body = "public class ${1:ClassName}\n{\n    $0\n}" },
                new SnippetDef { Prefix = "interface", Name = "接口", Language = "C#",
                    Body = "public interface ${1:IName}\n{\n    $0\n}" },
                new SnippetDef { Prefix = "enum", Name = "枚举", Language = "C#",
                    Body = "public enum ${1:EnumName}\n{\n    $0\n}" },
                new SnippetDef { Prefix = "switch", Name = "switch 语句", Language = "C#",
                    Body = "switch (${1:value})\n{\n    case ${2:case1}:\n        $0\n        break;\n    default:\n        break;\n}" },
                new SnippetDef { Prefix = "try", Name = "try-catch", Language = "C#",
                    Body = "try\n{\n    $0\n}\ncatch (Exception ex)\n{\n    \n}" },
                new SnippetDef { Prefix = "tryf", Name = "try-finally", Language = "C#",
                    Body = "try\n{\n    $0\n}\nfinally\n{\n    \n}" },
                new SnippetDef { Prefix = "async", Name = "async 方法", Language = "C#",
                    Body = "public async Task ${1:MethodName}Async()\n{\n    $0\n}" },
                new SnippetDef { Prefix = "lambda", Name = "Lambda", Language = "C#",
                    Body = "(${1:args}) => ${2:body}" },
                // LISP 片段
                new SnippetDef { Prefix = "defun", Name = "defun 函数定义", Language = "LISP",
                    Body = "(defun ${1:name} (${2:args})\n  $0\n)" },
                new SnippetDef { Prefix = "defc", Name = "defun c: 命令", Language = "LISP",
                    Body = "(defun c:${1:cmd} ()\n  $0\n  (princ)\n)" },
                new SnippetDef { Prefix = "setq", Name = "setq 赋值", Language = "LISP",
                    Body = "(setq ${1:var} ${2:value})" },
                new SnippetDef { Prefix = "princ", Name = "princ 输出", Language = "LISP",
                    Body = "(princ \"\\n$0\")" },
                new SnippetDef { Prefix = "foreach", Name = "foreach 遍历", Language = "LISP",
                    Body = "(foreach ${1:item} ${2:list}\n  $0\n)" },
                new SnippetDef { Prefix = "while", Name = "while 循环", Language = "LISP",
                    Body = "(while ${1:condition}\n  $0\n)" },
                new SnippetDef { Prefix = "if", Name = "if 条件", Language = "LISP",
                    Body = "(if ${1:condition}\n  $0\n  nil)" },
                new SnippetDef { Prefix = "cond", Name = "cond 多分支", Language = "LISP",
                    Body = "(cond\n  (${1:condition1}\n    $0)\n  (t nil)\n)" },
            };
        }

        public IReadOnlyList<SnippetDef> Snippets => _snippets;

        /// <summary>根据前缀和语言过滤匹配的代码段。</summary>
        public List<SnippetDef> Match(string prefix, string language)
        {
            if (string.IsNullOrEmpty(prefix)) return new List<SnippetDef>();

            return _snippets
                .Where(s => (string.IsNullOrEmpty(language) || s.Language == language)
                    && s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .OrderBy(s => s.Prefix.Length)
                .ToList();
        }

        /// <summary>展开代码段到编辑器。</summary>
        public void ExpandSnippet(TextEditor editor, SnippetDef snippet)
        {
            if (editor?.Document == null || snippet == null) return;

            var area = editor.TextArea;
            var offset = area.Caret.Offset;

            // 获取当前单词前缀
            var line = editor.Document.GetLineByOffset(offset);
            var lineText = editor.Document.GetText(line);
            var prefixMatch = Regex.Match(lineText, @"(\w+)$");
            if (!prefixMatch.Success) return;

            // 删除前缀
            var prefixStart = line.Offset + prefixMatch.Index;
            editor.Document.Remove(prefixStart, prefixMatch.Value.Length);

            // 插入展开的代码段
            var expanded = ExpandBody(snippet.Body, editor.Document.GetText(line));
            editor.Document.Insert(prefixStart, expanded);

            // 定位到第一个 tab stop ($0)
            var cursorPos = expanded.IndexOf("$0");
            if (cursorPos >= 0)
            {
                // 移除 $0 标记
                editor.Document.Remove(prefixStart + cursorPos, 2);
                area.Caret.Offset = prefixStart + cursorPos;
            }

            // 处理 ${1:placeholder} 占位符
            ProcessPlaceholders(editor, prefixStart);
        }

        private string ExpandBody(string body, string lineText)
        {
            // 移除 ${n:default} 中的默认值标记但保留文本
            return Regex.Replace(body, @"\$\{(\d+):([^}]*)\}", "$2");
        }

        private void ProcessPlaceholders(TextEditor editor, int baseOffset)
        {
            // 简化版：直接移除所有 $N 标记
            var doc = editor.Document;
            var text = doc.Text;

            // 查找并移除 $N 标记
            var matches = Regex.Matches(text, @"\$\d+");
            for (int i = matches.Count - 1; i >= 0; i--)
            {
                var m = matches[i];
                doc.Remove(m.Index, m.Value.Length);
            }
        }
    }

    /// <summary>代码段定义。</summary>
    public sealed class SnippetDef
    {
        public string Prefix { get; set; }
        public string Name { get; set; }
        public string Language { get; set; }
        public string Body { get; set; }
        public string Description { get; set; }

        public string DisplayLabel => $"{Prefix} — {Name}";
    }

    // ───────────────────────────────────────────────────────────────
    //  列选择模式增强
    // ───────────────────────────────────────────────────────────────

    /// <summary>
    /// 列选择/矩形选择控制器。
    /// 对应 VS Code 的 column selection / box selection。
    /// </summary>
    public sealed class ColumnSelectionEnhancedService
    {
        private static readonly Lazy<ColumnSelectionEnhancedService> _instance =
            new Lazy<ColumnSelectionEnhancedService>(() => new ColumnSelectionEnhancedService());
        public static ColumnSelectionEnhancedService Instance => _instance.Value;

        private bool _enabled;
        public bool IsEnabled
        {
            get => _enabled;
            set
            {
                _enabled = value;
                OnModeChanged?.Invoke(value);
            }
        }

        public event Action<bool> OnModeChanged;

        private ColumnSelectionEnhancedService() { }

        /// <summary>切换列选择模式。</summary>
        public void Toggle()
        {
            IsEnabled = !IsEnabled;
        }

        /// <summary>处理 Alt+Shift+方向键的矩形选择。</summary>
        public void HandleColumnSelect(TextArea area, Key key, bool shift, bool alt)
        {
            if (!alt || !shift) return;

            var caret = area.Caret;
            var selection = area.Selection;

            switch (key)
            {
                case Key.Up:
                    MoveColumn(area, caret, 0, -1);
                    break;
                case Key.Down:
                    MoveColumn(area, caret, 0, 1);
                    break;
                case Key.Left:
                    MoveColumn(area, caret, -1, 0);
                    break;
                case Key.Right:
                    MoveColumn(area, caret, 1, 0);
                    break;
            }
        }

        private void MoveColumn(TextArea area, Caret caret, int dx, int dy)
        {
            // AvalonEdit 支持 TextArea.Selection 的多光标选择
            // 简化版：移动光标到指定位置，创建矩形选择
            var line = Math.Max(1, Math.Min(area.Document.LineCount, caret.Line + dy));
            var col = Math.Max(1, caret.Column + dx);
            caret.Position = new TextViewPosition(line, col);
        }
    }

    // ───────────────────────────────────────────────────────────────
    //  平滑滚动增强
    // ───────────────────────────────────────────────────────────────

    /// <summary>
    /// 平滑滚动服务。增强编辑器滚动体验。
    /// 对应 VS Code 的 smooth scrolling。
    /// </summary>
    public sealed class SmoothScrollEnhancedService
    {
        private static readonly Lazy<SmoothScrollEnhancedService> _instance =
            new Lazy<SmoothScrollEnhancedService>(() => new SmoothScrollEnhancedService());
        public static SmoothScrollEnhancedService Instance => _instance.Value;

        private bool _enabled = true;
        private int _animationDurationMs = 150;

        public bool IsEnabled
        {
            get => _enabled;
            set => _enabled = value;
        }

        private SmoothScrollEnhancedService() { }

        /// <summary>滚动到指定行（带动画）。</summary>
        public void ScrollToLine(TextEditor editor, int line, bool center = true)
        {
            if (editor == null || line < 1) return;

            if (!_enabled)
            {
                editor.ScrollToLine(line);
                return;
            }

            // AvalonEdit 原生支持，这里只做增强
            var visualLine = editor.TextArea.TextView.GetVisualTopByDocumentLine(line);
            if (center)
            {
                var viewportHeight = editor.TextArea.TextView.ActualHeight;
                var scrollOffset = visualLine - viewportHeight / 2;
                editor.ScrollToVerticalOffset(Math.Max(0, scrollOffset));
            }
            else
            {
                editor.ScrollToLine(line);
            }
        }

        /// <summary>滚动到光标位置。</summary>
        public void ScrollToCaret(TextEditor editor)
        {
            if (editor == null) return;
            ScrollToLine(editor, editor.TextArea.Caret.Line, true);
        }

        /// <summary>向下滚动一页。</summary>
        public void ScrollPageDown(TextEditor editor)
        {
            if (editor == null) return;
            var viewport = editor.TextArea.TextView.ActualHeight;
            editor.ScrollToVerticalOffset(editor.VerticalOffset + viewport * 0.9);
        }

        /// <summary>向上滚动一页。</summary>
        public void ScrollPageUp(TextEditor editor)
        {
            if (editor == null) return;
            var viewport = editor.TextArea.TextView.ActualHeight;
            editor.ScrollToVerticalOffset(Math.Max(0, editor.VerticalOffset - viewport * 0.9));
        }
    }
}
