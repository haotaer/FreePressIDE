using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  1. Inlay Hints — 参考: src/vs/editor/contrib/inlayHints/browser/inlayHints.ts
    //  VS Code 在代码行内显示类型/参数名提示（灰色半透明文字），
    //  如 `var x = foo(42)` → `var x = foo(/* count: */ 42)` 或 `(int)x`
    // ════════════════════════════════════════════════════════════════════

    /// <summary>Inlay Hint 数据。</summary>

    /// <summary>Inlay Hint Provider 接口。</summary>
    public interface IInlayHintsProvider
    {
        string LanguageId { get; }
        Task<List<InlayHint>> ProvideInlayHintsAsync(TextDocument document, int startOffset, int endOffset, CancellationToken token);
    }

    /// <summary>Inlay Hint 渲染器。在编辑器中渲染行内提示。</summary>

    // ════════════════════════════════════════════════════════════════════
    //  2. Smart Selection — 参考: src/vs/editor/contrib/smartSelect/browser/smartSelect.ts
    //  VS Code 的 Shift+Alt+→ / Shift+Alt+← 逐步扩展/收缩选区：
    //    词 → 表达式 → 行 → 块 → 函数 → 文件
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 智能选区控制器。对应 VS Code 的 SmartSelectController。
    /// Shift+Alt+→ 扩展选区，Shift+Alt+← 收缩选区。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  3. Breadcrumb — 参考: src/vs/editor/contrib/documentSymbols/browser/documentSymbols.ts
    //  VS Code 在编辑器顶部显示当前文件路径和符号层级面包屑：
    //    src › editor › CodeEditor.cs › CodeEditor › ToggleBreakpoint
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 面包屑项。</summary>

    /// <summary>
    /// 面包屑导航控件。对应 VS Code 的 BreadcrumbsController。
    /// 在编辑器顶部显示文件路径 + 当前光标所在符号层级。
    /// </summary>
    public sealed class BreadcrumbBar : UserControl
    {
        private readonly ItemsControl _items;
        private readonly TextEditor _editor;

        public BreadcrumbBar(TextEditor editor)
        {
            _editor = editor;
            var border = new Border
            {
                Padding = new Thickness(6, 2, 6, 2),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            IdeTheme.Bind(border, Border.BackgroundProperty, IdeTheme.SectionKey);
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);

            _items = new ItemsControl();
            var factory = new FrameworkElementFactory(typeof(StackPanel));
            factory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            _items.ItemsPanel = new ItemsPanelTemplate(factory);
            border.Child = _items;
            Content = border;

            editor.TextArea.Caret.PositionChanged += (s, e) => Refresh();
        }

        /// <summary>刷新面包屑。</summary>
        public void Refresh()
        {
            _items.Items.Clear();

            if (_editor is CodeEditor ce && !string.IsNullOrEmpty(ce.FilePath))
            {
                // 文件路径面包屑
                var parts = ce.FilePath.Replace('\\', '/').Split('/');
                for (int i = 0; i < parts.Length; i++)
                {
                    if (i > 0)
                        _items.Items.Add(CreateSeparator());

                    var item = new TextBlock
                    {
                        Text = parts[i],
                        FontSize = 11,
                        Padding = new Thickness(2, 0, 2, 0),
                        Opacity = i == parts.Length - 1 ? 1.0 : 0.7,
                        Cursor = Cursors.Hand
                    };
                    IdeTheme.ForeDim(item);
                    _items.Items.Add(item);
                }
            }

            // 当前符号面包屑（如果是 LISP，显示当前 defun 名）
            if (_editor is CodeEditor codeEd && codeEd.CodeLanguage?.ToLowerInvariant() == "lisp")
            {
                var funcName = GetCurrentLispFunction(_editor);
                if (!string.IsNullOrEmpty(funcName))
                {
                    _items.Items.Add(CreateSeparator());
                    var symbolItem = new TextBlock
                    {
                        Text = funcName,
                        FontSize = 11,
                        FontWeight = FontWeights.SemiBold,
                        Padding = new Thickness(2, 0, 2, 0),
                        Opacity = 0.9
                    };
                    IdeTheme.Fore(symbolItem);
                    _items.Items.Add(symbolItem);
                }
            }
        }

        private TextBlock CreateSeparator()
        {
            return new TextBlock { Text = " › ", FontSize = 11, Opacity = 0.4 };
        }

        private string GetCurrentLispFunction(TextEditor editor)
        {
            var doc = editor.Document;
            int pos = editor.TextArea.Caret.Offset;
            var text = doc.Text;

            for (int i = pos; i >= 6; i--)
            {
                if (text[i] == '(' &&
                    i + 6 <= text.Length &&
                    string.Equals(text.Substring(i, 6), "(defun", StringComparison.OrdinalIgnoreCase))
                {
                    int nameStart = i + 7;
                    while (nameStart < text.Length && char.IsWhiteSpace(text[nameStart])) nameStart++;
                    int nameEnd = nameStart;
                    while (nameEnd < text.Length && !char.IsWhiteSpace(text[nameEnd])) nameEnd++;
                    return text.Substring(nameStart, nameEnd - nameStart);
                }
            }
            return null;
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  4. Sticky Scroll — 参考: src/vs/editor/contrib/stickyScroll/browser/stickyScrollController.ts
    //  VS Code 滚动时在编辑器顶部固定显示当前所在的函数/类定义行，
    //  让用户始终知道自己在哪个上下文中。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 粘性滚动控制器。对应 VS Code 的 StickyScrollController。
    /// 在编辑器顶部固定显示当前所在的作用域头（函数/类定义行）。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  5. Merge Editor — 参考: src/vs/workbench/contrib/mergeEditor/browser/view/mergeEditor.ts
    //  VS Code 的三向合并编辑器：左 (incoming) | 中 (result) | 右 (base)
    //  本实现做一个轻量版：双列 Diff + 合并按钮
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 合并编辑器窗口。对应 VS Code 的 MergeEditor。
    /// 左侧显示 incoming 变更，右侧显示 base 内容，中间合并。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  6. Multi-Diff Editor — 参考: src/vs/workbench/contrib/multiDiffEditor/
    //  VS Code 的多文件差异编辑器：一次查看多个文件的变更（如 Git commit diff）。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>多文件差异项。</summary>
    public sealed class DiffEntry
    {
        public string FilePath { get; set; }
        public string OldContent { get; set; }
        public string NewContent { get; set; }
        public string Status { get; set; } // "modified" | "added" | "deleted"
    }

    /// <summary>
    /// 多文件差异编辑器窗口。对应 VS Code 的 MultiDiffEditor。
    /// 在一个窗口中展示多个文件的 diff。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  7. Settings UI — 参考: src/vs/workbench/contrib/preferences/browser/settingsEditor2.ts
    //  VS Code 的图形化设置编辑器：左侧目录树 + 右侧设置项列表 + 搜索。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>设置项定义。</summary>
    public sealed class SettingSchema
    {
        public string Key { get; set; }
        public string Description { get; set; }
        public string Category { get; set; }
        public string Type { get; set; } // "bool" | "string" | "int" | "enum"
        public object Default { get; set; }
        public string[] EnumValues { get; set; }
    }

    /// <summary>
    /// 设置编辑器窗口。对应 VS Code 的 SettingsEditor2。
    /// 搜索 + 分组列表展示所有注册的设置项。
    /// </summary>

    // ════════════════════════════════════════════════════════════════════
    //  8. Keybindings Editor — 参考: src/vs/workbench/contrib/preferences/browser/keybindingsEditor.ts
    //  VS Code 的快捷键编辑器：搜索、修改、重置、添加快捷键绑定。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>快捷键项定义。</summary>
    public sealed class KeybindingEntry
    {
        public string Command { get; set; }
        public string Description { get; set; }
        public string Keybinding { get; set; }
        public string When { get; set; } // 条件表达式
        public string Source { get; set; } // "default" | "user"
    }

    /// <summary>
    /// 快捷键编辑器窗口。对应 VS Code 的 KeybindingsEditor。
    /// 搜索 + 列表展示所有快捷键绑定，支持修改和重置。
    /// </summary>
}
