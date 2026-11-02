﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/editor/common/languages.ts (LanguageFeatureRegistry)
    //  和 src/vs/editor/contrib/codelens/browser/codelens.ts
    //  src/vs/editor/contrib/hover/browser/hover.ts
    //  src/vs/editor/contrib/gotoError/browser/gotoError.ts (Problems)
    //
    //  VS Code 的 Language Feature 体系：
    //    - CodeLensProvider：在代码行上方显示可点击的提示（引用数/测试运行/重构）
    //    - HoverProvider：鼠标悬停时显示类型/文档/签名
    //    - DiagnosticCollection：收集和展示错误/警告/信息
    //    - CodeActionProvider：快速修复/重构建议（灯泡菜单）
    //
    //  本实现将这四个核心 Language Feature 移植到 WPF/AvalonEdit：
    // ════════════════════════════════════════════════════════════════════

    /// <summary>代码镜头。对应 VS Code 的 CodeLens。</summary>
    public sealed class CodeLens
    {
        public int Line { get; set; }
        public int Column { get; set; }
        public string Command { get; set; }
        public string Title { get; set; }
        public string Tooltip { get; set; }
        public Dictionary<string, object> Arguments { get; set; }
    }

    /// <summary>代码镜头提供者接口。对应 VS Code 的 CodeLensProvider。</summary>
    public interface ICodeLensProvider
    {
        /// <summary>语言 ID（如 "lisp", "csharp"）。null 表示所有语言。</summary>
        string LanguageId { get; }

        /// <summary>提供代码镜头。</summary>
        Task<List<CodeLens>> ProvideCodeLensesAsync(TextDocument document, CancellationToken token);
    }

    /// <summary>悬停内容。对应 VS Code 的 Hover。</summary>
    public sealed class HoverResult
    {
        public string Content { get; set; }
        public int StartOffset { get; set; }
        public int EndOffset { get; set; }
    }

    /// <summary>悬停提供者接口。对应 VS Code 的 HoverProvider。</summary>
    public interface IHoverProvider
    {
        string LanguageId { get; }
        Task<HoverResult> ProvideHoverAsync(TextDocument document, int offset, CancellationToken token);
    }

    /// <summary>诊断级别。对应 VS Code 的 DiagnosticSeverity。</summary>
    public enum DiagnosticSeverity { Error, Warning, Information, Hint }

    /// <summary>诊断项。对应 VS Code 的 Diagnostic。</summary>
#if false // DUPLICATE Diagnostic
    public sealed class Diagnostic
    {
        public string Message { get; set; }
        public DiagnosticSeverity Severity { get; set; }
        public int StartLine { get; set; }
        public int StartColumn { get; set; }
        public int EndLine { get; set; }
        public int EndColumn { get; set; }
        public string Code { get; set; }
        public string Source { get; set; }
        public List<CodeAction> Actions { get; set; } = new List<CodeAction>();
    }
#endif // Diagnostic

    /// <summary>诊断集合。对应 VS Code 的 DiagnosticCollection。</summary>
#if false // DUPLICATE DiagnosticCollection
    public sealed class DiagnosticCollection
    {
        private static readonly DiagnosticCollection _instance = new DiagnosticCollection();
        public static DiagnosticCollection Instance => _instance;

        private readonly Dictionary<string, List<Diagnostic>> _diagnostics =
            new Dictionary<string, List<Diagnostic>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>诊断变化事件。</summary>
        public event Action<string> OnDidChange;

        /// <summary>设置文件诊断。</summary>
        public void Set(string fileUri, List<Diagnostic> diagnostics)
        {
            _diagnostics[fileUri] = diagnostics ?? new List<Diagnostic>();
            OnDidChange?.Invoke(fileUri);
        }

        /// <summary>获取文件诊断。</summary>
        public List<Diagnostic> Get(string fileUri)
        {
            return _diagnostics.TryGetValue(fileUri, out var list) ? list : new List<Diagnostic>();
        }

        /// <summary>获取所有诊断。</summary>
        public List<Diagnostic> GetAll()
        {
            return _diagnostics.Values.SelectMany(l => l).ToList();
        }

        /// <summary>清除文件诊断。</summary>
        public void Clear(string fileUri)
        {
            _diagnostics.Remove(fileUri);
            OnDidChange?.Invoke(fileUri);
        }
    }
#endif // DiagnosticCollection

    /// <summary>代码动作。对应 VS Code 的 CodeAction。</summary>
#if false // DUPLICATE CodeAction
    public sealed class CodeAction
    {
        public string Title { get; set; }
        public string Kind { get; set; } // "quickfix", "refactor", "source"
        public Action Execute { get; set; }
        public Diagnostic Diagnostic { get; set; }
        public bool IsPreferred { get; set; }
    }
#endif // CodeAction

    /// <summary>代码动作提供者接口。对应 VS Code 的 CodeActionProvider。</summary>
#if false // DUPLICATE ICodeActionProvider
    public interface ICodeActionProvider
    {
        string LanguageId { get; }
        Task<List<CodeAction>> ProvideCodeActionsAsync(TextDocument document, int startOffset, int endOffset, CancellationToken token);
    }
#endif // ICodeActionProvider

    /// <summary>
    /// 语言功能注册表。对应 VS Code 的 LanguageFeatureRegistry。
    /// 统一管理所有 Language Provider 的注册和查询。
    /// </summary>
    public sealed class LanguageFeatureRegistry
    {
        private static readonly LanguageFeatureRegistry _instance = new LanguageFeatureRegistry();
        public static LanguageFeatureRegistry Instance => _instance;

        private readonly List<ICodeLensProvider> _codeLensProviders = new List<ICodeLensProvider>();
        private readonly List<IHoverProvider> _hoverProviders = new List<IHoverProvider>();
        private readonly List<ICodeActionProvider> _codeActionProviders = new List<ICodeActionProvider>();

        // ---- CodeLens ----

        public void RegisterCodeLensProvider(ICodeLensProvider provider)
        {
            if (provider != null) _codeLensProviders.Add(provider);
        }

        public List<ICodeLensProvider> GetCodeLensProviders(string languageId)
        {
            return _codeLensProviders.Where(p => p.LanguageId == null
                || string.Equals(p.LanguageId, languageId, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // ---- Hover ----

        public void RegisterHoverProvider(IHoverProvider provider)
        {
            if (provider != null) _hoverProviders.Add(provider);
        }

        public List<IHoverProvider> GetHoverProviders(string languageId)
        {
            return _hoverProviders.Where(p => p.LanguageId == null
                || string.Equals(p.LanguageId, languageId, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        // ---- CodeAction ----

        public void RegisterCodeActionProvider(ICodeActionProvider provider)
        {
            if (provider != null) _codeActionProviders.Add(provider);
        }

        public List<ICodeActionProvider> GetCodeActionProviders(string languageId)
        {
            return _codeActionProviders.Where(p => p.LanguageId == null
                || string.Equals(p.LanguageId, languageId, StringComparison.OrdinalIgnoreCase)).ToList();
        }
    }

    // ════════════════════════════════════════════════════════════════════
    //  CodeLens 渲染器：在 AvalonEdit 中显示 CodeLens
    //  参考: src/vs/editor/contrib/codelens/browser/codelensWidget.ts
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// CodeLens 渲染器。在编辑器左侧显示代码镜头。
    /// 对应 VS Code 的 CodeLensController。
    /// </summary>
#if false // DUPLICATE CodeLensRenderer
    public sealed class CodeLensRenderer
    {
        private readonly TextEditor _editor;
        private readonly DispatcherTimer _timer;
        private List<CodeLens> _currentLenses = new List<CodeLens>();

        /// <summary>创建 CodeLens 渲染器。</summary>
        public CodeLensRenderer(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _timer.Tick += (s, e) => { _timer.Stop(); RefreshLenses(); };

            _editor.Document.TextChanged += (s, e) => _timer.Start();
        }

        /// <summary>刷新代码镜头。</summary>
        private async void RefreshLenses()
        {
            if (_editor?.Document == null) return;

            string languageId = _editor is CodeEditor ce
                ? ce.CodeLanguage?.ToLowerInvariant()
                : null;

            var providers = LanguageFeatureRegistry.Instance.GetCodeLensProviders(languageId);
            if (providers.Count == 0) return;

            var allLenses = new List<CodeLens>();
            var token = CancellationToken.None;

            foreach (var provider in providers)
            {
                try
                {
                    var lenses = await provider.ProvideCodeLensesAsync(_editor.Document, token).ConfigureAwait(false);
                    if (lenses != null) allLenses.AddRange(lenses);
                }
                catch { /* 某个 Provider 失败不影响其他 */ }
            }

            _currentLenses = allLenses;
            // CodeLens 在 AvalonEdit 中通过 InlayHint 或自定义 BackgroundRenderer 显示
            // 这里暂存，由 UI 层决定如何渲染
        }

        /// <summary>获取当前代码镜头。</summary>
        public List<CodeLens> GetLenses() => _currentLenses;
    }
#endif // CodeLensRenderer

    // ════════════════════════════════════════════════════════════════════
    //  Hover 提供者：在 AvalonEdit 中显示悬停提示
    //  参考: src/vs/editor/contrib/hover/browser/hover.ts
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// Hover 管理器。在鼠标悬停时调用 Provider 显示提示。
    /// 对应 VS Code 的 ModesHoverController。
    /// </summary>
    public sealed class HoverManager
    {
        private readonly TextEditor _editor;
        private readonly System.Windows.Controls.ToolTip _toolTip;

        /// <summary>创建 Hover 管理器。</summary>
        public HoverManager(TextEditor editor)
        {
            _editor = editor ?? throw new ArgumentNullException(nameof(editor));
            _toolTip = new System.Windows.Controls.ToolTip
            {
                Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse,
                MaxWidth = 500
            };
            IdeTheme.Bind(_toolTip, System.Windows.Controls.Control.BackgroundProperty, IdeTheme.BackgroundKey);
            IdeTheme.Bind(_toolTip, System.Windows.Controls.Control.ForegroundProperty, IdeTheme.ForegroundKey);
        }

        /// <summary>显示悬停提示。</summary>
        public async void ShowHover(int offset)
        {
            if (_editor?.Document == null) return;

            string languageId = _editor is CodeEditor ce
                ? ce.CodeLanguage?.ToLowerInvariant()
                : null;

            var providers = LanguageFeatureRegistry.Instance.GetHoverProviders(languageId);
            if (providers.Count == 0) return;

            var token = CancellationToken.None;
            foreach (var provider in providers)
            {
                try
                {
                    var hover = await provider.ProvideHoverAsync(_editor.Document, offset, token).ConfigureAwait(false);
                    if (hover != null && !string.IsNullOrEmpty(hover.Content))
                    {
                        _editor.Dispatcher.Invoke(() =>
                        {
                            _toolTip.Content = new TextBlock
                            {
                                Text = hover.Content,
                                TextWrapping = TextWrapping.Wrap,
                                FontFamily = new FontFamily("Consolas"),
                                FontSize = 12
                            };
                            _toolTip.IsOpen = true;
                        });
                        return;
                    }
                }
                catch { }
            }
        }

        /// <summary>隐藏悬停提示。</summary>
        public void HideHover()
        {
            _toolTip.IsOpen = false;
        }
    }
}
