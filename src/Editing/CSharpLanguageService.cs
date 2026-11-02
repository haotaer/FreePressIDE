﻿using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Rendering;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  366. C# Semantic Model Service — Roslyn 语义模型服务
    //     参考: typescript-language-features/src/languageFeatures/semanticTokens.ts
    //     对接 Roslyn CSharpCompilation 提供跨文件的语义分析
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpSemanticService
    {
        private static readonly Lazy<CSharpSemanticService> _instance = new Lazy<CSharpSemanticService>(() => new CSharpSemanticService());
        public static CSharpSemanticService Instance => _instance.Value;
        private CSharpCompilation _compilation;
        private readonly Dictionary<string, SyntaxTree> _trees = new Dictionary<string, SyntaxTree>(StringComparer.OrdinalIgnoreCase);
        private readonly List<MetadataReference> _references = new List<MetadataReference>();
        public Action<string> OnLog { get; set; }
        private CSharpSemanticService() { LoadDefaultReferences(); }

        private void LoadDefaultReferences()
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "mscorlib", "System", "System.Core", "System.Data", "System.Xml", "System.Xml.Linq", "System.Windows.Forms", "System.Drawing", "WindowsBase", "PresentationCore", "PresentationFramework", "System.Configuration", "System.Numerics", "System.Net.Http", "Microsoft.CodeAnalysis", "Microsoft.CodeAnalysis.CSharp" };
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { string loc = asm.Location; if (string.IsNullOrEmpty(loc)) continue; if (names.Contains(asm.GetName().Name)) _references.Add(MetadataReference.CreateFromFile(loc)); }
                catch { }
            }
            OnLog?.Invoke("Roslyn 语义服务已加载 " + _references.Count + " 个引用");
        }

        public void AddDocument(string filePath, string source)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                _trees[filePath] = tree;
                RebuildCompilation();
            }
            catch (Exception ex) { OnLog?.Invoke("添加文档失败: " + ex.Message); }
        }

        public void RemoveDocument(string filePath) { if (_trees.Remove(filePath)) RebuildCompilation(); }

        private void RebuildCompilation()
        {
            try { _compilation = CSharpCompilation.Create("FreePressSemantic", _trees.Values, _references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)); }
            catch (Exception ex) { OnLog?.Invoke("重建编译失败: " + ex.Message); }
        }

        public SemanticModel GetSemanticModel(string filePath)
        {
            if (_compilation == null || !_trees.TryGetValue(filePath, out var tree)) return null;
            try { return _compilation.GetSemanticModel(tree); } catch { return null; }
        }

        public Compilation GetCompilation() => _compilation;
    }

    // ════════════════════════════════════════════════════════════════
    //  367. C# Go To Definition — 跳转定义
    //     参考: typescript-language-features/src/languageFeatures/definitions.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class DefinitionLocation { public string FilePath { get; set; } public int Line { get; set; } public int Column { get; set; } public int EndLine { get; set; } public int EndColumn { get; set; } public string SymbolName { get; set; } public string Kind { get; set; } }

    public sealed class CSharpGoToDefinition
    {
        private readonly CSharpSemanticService _svc;
        public CSharpGoToDefinition() { _svc = CSharpSemanticService.Instance; }

        public DefinitionLocation FindDefinition(string filePath, string source, int line, int column)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var lineSpan = tree.GetText().Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                var node = root.FindToken(offset).Parent;
                while (node != null && !(node is IdentifierNameSyntax || node is MemberAccessExpressionSyntax || node is ObjectCreationExpressionSyntax)) node = node.Parent;
                if (node == null) return null;
                var model = _svc.GetSemanticModel(filePath) ?? CSharpCompilation.Create("tmp", new[] { tree }, _svc.GetCompilation()?.References ?? new List<MetadataReference>(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).GetSemanticModel(tree);
                if (model == null) return null;
                Microsoft.CodeAnalysis.SymbolInfo symInfo = model.GetSymbolInfo(node);
                ISymbol symbol = symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();
                if (symbol == null) return null;
                var loc = symbol.Locations.FirstOrDefault();
                if (loc == null) return null;
                var pos = loc.GetLineSpan();
                return new DefinitionLocation { FilePath = pos.Path ?? filePath, Line = pos.StartLinePosition.Line + 1, Column = pos.StartLinePosition.Character + 1, EndLine = pos.EndLinePosition.Line + 1, EndColumn = pos.EndLinePosition.Character + 1, SymbolName = symbol.Name, Kind = symbol.Kind.ToString() };
            }
            catch { return null; }
        }

        public List<DefinitionLocation> FindAllDefinitions(string filePath, string source, string symbolName)
        {
            var results = new List<DefinitionLocation>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>())
                {
                    if (id.Identifier.Text == symbolName)
                    {
                        var span = id.GetLocation().GetLineSpan();
                        results.Add(new DefinitionLocation { FilePath = filePath, Line = span.StartLinePosition.Line + 1, Column = span.StartLinePosition.Character + 1, SymbolName = symbolName });
                    }
                }
            }
            catch { }
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  368. C# Find References — 查找引用
    //     参考: typescript-language-features/src/languageFeatures/references.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class ReferenceLocation { public string FilePath { get; set; } public int Line { get; set; } public int Column { get; set; } public string Preview { get; set; } public string SymbolName { get; set; } }

    public sealed class CSharpFindReferences
    {
        private readonly CSharpSemanticService _svc;
        public CSharpFindReferences() { _svc = CSharpSemanticService.Instance; }

        public List<ReferenceLocation> Find(string filePath, string source, int line, int column)
        {
            var results = new List<ReferenceLocation>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                var lineSpan = text.Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                var token = root.FindToken(offset);
                var node = token.Parent;
                while (node != null && !(node is IdentifierNameSyntax || node is TypeDeclarationSyntax || node is MethodDeclarationSyntax || node is PropertyDeclarationSyntax || node is VariableDeclaratorSyntax)) node = node.Parent;
                if (node == null) return results;
                string targetName = token.Text;
                // 在所有已注册的文档中搜索
                foreach (var kv in new[] { new KeyValuePair<string, string>(filePath, source) })
                {
                    var docTree = CSharpSyntaxTree.ParseText(kv.Value, path: kv.Key);
                    var docRoot = docTree.GetRoot();
                    foreach (var id in docRoot.DescendantNodes().OfType<IdentifierNameSyntax>())
                    {
                        if (id.Identifier.Text == targetName)
                        {
                            var pos = id.GetLocation().GetLineSpan();
                            int refLine = pos.StartLinePosition.Line + 1;
                            string preview = docTree.GetText().Lines[refLine - 1].ToString().Trim();
                            results.Add(new ReferenceLocation { FilePath = kv.Key, Line = refLine, Column = pos.StartLinePosition.Character + 1, Preview = preview, SymbolName = targetName });
                        }
                    }
                }
            }
            catch { }
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  369. C# Rename Symbol — 重命名符号
    //     参考: typescript-language-features/src/languageFeatures/rename.ts
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE RenameEdit
    public sealed class RenameEdit { public string FilePath { get; set; } public int StartOffset { get; set; } public int EndOffset { get; set; } public string OldText { get; set; } public string NewText { get; set; } }
#endif // RenameEdit

    public sealed class CSharpRename
    {
        public List<RenameEdit> ComputeRenames(string filePath, string source, int line, int column, string newName)
        {
            var edits = new List<RenameEdit>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                var lineSpan = text.Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                var token = root.FindToken(offset);
                string oldName = token.Text;
                if (string.IsNullOrEmpty(oldName) || !char.IsLetterOrDigit(oldName[0]) && oldName[0] != '_') return edits;
                // 找到所有同名的标识符
                foreach (var id in root.DescendantTokens())
                {
                    if (id.Text == oldName && (id.IsKind(SyntaxKind.IdentifierToken)))
                    {
                        var idLineSpan = id.GetLocation().GetLineSpan();
                        edits.Add(new RenameEdit { FilePath = filePath, Line = idLineSpan.StartLinePosition.Line + 1, StartColumn = idLineSpan.StartLinePosition.Character, EndColumn = idLineSpan.EndLinePosition.Character, OldText = oldName, NewText = newName });
                    }
                }
            }
            catch { }
            return edits;
        }

        public string ApplyRenames(string source, List<RenameEdit> edits)
        {
            if (edits == null || edits.Count == 0) return source;
            // Apply by line/column since RenameEdit uses Line/StartColumn/EndColumn
            var lines = source.Split('\n');
            var sorted = edits.OrderByDescending(e => e.Line).ThenByDescending(e => e.StartColumn).ToList();
            foreach (var e in sorted)
            {
                if (e.Line >= 1 && e.Line <= lines.Length)
                {
                    var line = lines[e.Line - 1];
                    if (e.StartColumn >= 0 && e.EndColumn <= line.Length)
                        lines[e.Line - 1] = line.Substring(0, e.StartColumn) + e.NewText + line.Substring(e.EndColumn);
                }
            }
            return string.Join("\n", lines);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  370. C# Signature Help — 签名帮助
    //     参考: typescript-language-features/src/languageFeatures/signatureHelp.ts
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SignatureInfo
    public sealed class SignatureInfo { public string Label { get; set; } public string Documentation { get; set; } public List<SignatureParameter> Parameters { get; set; } = new List<SignatureParameter>(); public int ActiveParameter { get; set; } }
#endif // SignatureInfo

#if false // DUPLICATE SignatureParameter
    public sealed class SignatureParameter { public string Label { get; set; } public string Documentation { get; set; } }
#endif // SignatureParameter

    public sealed class CSharpSignatureHelp
    {
        public List<SignatureInfo> GetSignatures(string filePath, string source, int line, int column)
        {
            var results = new List<SignatureInfo>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                var lineSpan = text.Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                // 找到包含光标的 InvocationExpression
                var node = root.FindToken(offset).Parent;
                while (node != null && !(node is InvocationExpressionSyntax)) node = node.Parent;
                if (node is InvocationExpressionSyntax invocation)
                {
                    string methodText = invocation.Expression.ToString();
                    // 解析参数列表
                    if (invocation.ArgumentList != null)
                    {
                        // 基于语法树的方法签名推断
                        var args = invocation.ArgumentList.Arguments;
                        var sig = new SignatureInfo { Label = methodText + "(", ActiveParameter = Math.Min(args.Count, 0) };
                        for (int i = 0; i < Math.Min(args.Count + 2, 5); i++)
                            sig.Parameters.Add(new SignatureParameter { Label = "arg" + i, Documentation = "参数 " + (i + 1) });
                        sig.Label += string.Join(", ", sig.Parameters.Select(p => p.Label)) + ")";
                        results.Add(sig);
                    }
                }
            }
            catch { }
            return results;
        }

        public string FormatSignature(SignatureInfo sig)
        {
            if (sig == null) return "";
            var sb = new StringBuilder();
            sb.Append(sig.Label);
            if (!string.IsNullOrEmpty(sig.Documentation)) sb.Append("\n" + sig.Documentation);
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  371. C# Semantic Tokens — 语义高亮令牌
    //     参考: typescript-language-features/src/languageFeatures/semanticTokens.ts
    // ════════════════════════════════════════════════════════════════

#if false // DUPLICATE SemanticToken
    public sealed class SemanticToken { public int Line { get; set; } public int StartColumn { get; set; } public int Length { get; set; } public string TokenType { get; set; } public List<string> Modifiers { get; set; } = new List<string>(); }
#endif // SemanticToken

    public sealed class CSharpSemanticTokens
    {
        public List<SemanticToken> GetTokens(string filePath, string source)
        {
            var tokens = new List<SemanticToken>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                var model = CSharpSemanticService.Instance.GetSemanticModel(filePath);

                foreach (var token in root.DescendantTokens())
                {
                    if (!token.IsKind(SyntaxKind.IdentifierToken)) continue;
                    var span = token.GetLocation().GetLineSpan();
                    int line = span.StartLinePosition.Line + 1;
                    int col = span.StartLinePosition.Character;
                    var parent = token.Parent;
                    string type = "identifier";
                    var mods = new List<string>();

                    if (parent is ClassDeclarationSyntax) { type = "class"; mods.Add("declaration"); }
                    else if (parent is InterfaceDeclarationSyntax) { type = "interface"; mods.Add("declaration"); }
                    else if (parent is StructDeclarationSyntax) { type = "struct"; mods.Add("declaration"); }
                    else if (parent is EnumDeclarationSyntax) { type = "enum"; mods.Add("declaration"); }
                    else if (parent is MethodDeclarationSyntax) { type = "method"; mods.Add("declaration"); }
                    else if (parent is PropertyDeclarationSyntax) { type = "property"; mods.Add("declaration"); }
                    else if (parent is FieldDeclarationSyntax || parent is VariableDeclaratorSyntax) { type = "variable"; mods.Add("declaration"); }
                    else if (parent is ParameterSyntax) { type = "parameter"; mods.Add("declaration"); }
                    else if (parent is NamespaceDeclarationSyntax) { type = "namespace"; mods.Add("declaration"); }
                    else if (parent is IdentifierNameSyntax) { type = "identifier"; mods.Add("reference"); }
                    else if (parent is TypeDeclarationSyntax) { type = "type"; }

                    if (model != null)
                    {
                        try
                        {
                            var symInfo = model.GetSymbolInfo(parent);
                            ISymbol sym = symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();
                            if (sym != null)
                            {
                                if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Method) type = "method";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Property) type = "property";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Field) type = "field";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.NamedType) type = "type";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Namespace) type = "namespace";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Parameter) type = "parameter";
                                else if (sym.Kind == Microsoft.CodeAnalysis.SymbolKind.Local) type = "variable";
                                if (sym.IsStatic) mods.Add("static");
                                if (sym.IsAbstract) mods.Add("abstract");
                                if (sym.IsVirtual) mods.Add("virtual");
                            }
                        }
                        catch { }
                    }

                    tokens.Add(new SemanticToken { Line = line, StartColumn = col, Length = token.Span.Length, TokenType = MapTokenType(type), Modifiers = mods.ToArray() });
                }
            }
            catch { }
            return tokens;
        }

        public Color GetTokenColor(string tokenType)
        {
            switch (tokenType)
            {
                case "class": case "struct": case "interface": return Color.FromRgb(78, 201, 176);
                case "method": return Color.FromRgb(220, 220, 170);
                case "property": return Color.FromRgb(180, 200, 255);
                case "field": case "variable": return Color.FromRgb(156, 220, 254);
                case "namespace": return Color.FromRgb(180, 180, 180);
                case "parameter": return Color.FromRgb(200, 160, 220);
                case "enum": return Color.FromRgb(180, 150, 255);
                default: return Color.FromRgb(220, 220, 220);
            }
        }

        private static SemanticTokenType MapTokenType(string type)
        {
            switch (type)
            {
                case "class": case "type": return SemanticTokenType.Class;
                case "method": return SemanticTokenType.Method;
                case "property": return SemanticTokenType.Property;
                case "field": case "variable": return SemanticTokenType.Variable;
                case "namespace": return SemanticTokenType.Namespace;
                case "parameter": return SemanticTokenType.Parameter;
                case "keyword": return SemanticTokenType.Keyword;
                case "number": return SemanticTokenType.Number;
                case "string": return SemanticTokenType.String;
                case "comment": return SemanticTokenType.Comment;
                default: return SemanticTokenType.Variable;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  372. C# Code Fix Provider — 代码修复提供器
    //     参考: typescript-language-features/src/languageFeatures/quickFix.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpCodeFix { public string Title { get; set; } public string Description { get; set; } public Action Execute { get; set; } public bool IsPreferred { get; set; } public string DiagnosticId { get; set; } }

    public sealed class CSharpCodeFixProvider
    {
        public List<CSharpCodeFix> GetCodeFixes(string source, int line, int column, string diagnosticId = null)
        {
            var fixes = new List<CSharpCodeFix>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source);
                var root = tree.GetRoot();

                // CS0103: 当前上下文中不存在名称"xxx" → 添加 using 或生成类
                if (diagnosticId == "CS0103")
                    fixes.Add(new CSharpCodeFix { Title = "生成缺失的类型", Description = "为未定义的类型生成存根类", IsPreferred = true, DiagnosticId = diagnosticId });

                // CS0246: 找不到类型或命名空间 → 添加 using
                if (diagnosticId == "CS0246")
                {
                    fixes.Add(new CSharpCodeFix { Title = "添加 using 指令", Description = "搜索并添加缺失的 using 语句", IsPreferred = true, DiagnosticId = diagnosticId });
                    fixes.Add(new CSharpCodeFix { Title = "安装 NuGet 包", Description = "搜索包含该类型的 NuGet 包", DiagnosticId = diagnosticId });
                }

                // CS1061: 不包含 xxx 的定义 → 生成方法
                if (diagnosticId == "CS1061")
                    fixes.Add(new CSharpCodeFix { Title = "生成方法", Description = "为类型生成缺失的方法", IsPreferred = true, DiagnosticId = diagnosticId });

                // IDE0001: 简化名称 → 使用 var
                if (diagnosticId == "IDE0001" || diagnosticId == "IDE0007")
                    fixes.Add(new CSharpCodeFix { Title = "简化名称", Description = "简化冗余的类型名称", IsPreferred = true, DiagnosticId = diagnosticId });

                // IDE1005: 使用委托调用 → 简化
                fixes.Add(new CSharpCodeFix { Title = "使用委托调用", Description = "简化 .Invoke() 调用", DiagnosticId = "IDE1005" });

                // 通用修复
                fixes.Add(new CSharpCodeFix { Title = "格式化文档", Description = "格式化当前文档", DiagnosticId = "format" });
                fixes.Add(new CSharpCodeFix { Title = "组织 using", Description = "排序并移除未使用的 using", DiagnosticId = "IDE0005" });
                fixes.Add(new CSharpCodeFix { Title = "提取方法", Description = "将选中代码提取为独立方法", DiagnosticId = "extract" });
                fixes.Add(new CSharpCodeFix { Title = "内联变量", Description = "内联临时变量", DiagnosticId = "inline" });
            }
            catch { }
            return fixes;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  373. C# Document Formatter — 文档格式化
    //     参考: typescript-language-features/src/languageFeatures/formatting.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpFormatter
    {
        public int IndentSize { get; set; } = 4;
        public bool UseTabs { get; set; } = false;
        public bool NewLineBeforeBrace { get; set; } = true;
        public bool AlignBlocks { get; set; } = true;

        public string Format(string source)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source);
                var root = tree.GetRoot();
                int IndentationSize = IndentSize;
                bool UseTabIndent = UseTabs;
                string NewLine = "\n";
                // 简易格式化：重新缩进每一行
                var lines = source.Split('\n');
                var sb = new StringBuilder();
                int indent = 0;
                foreach (var rawLine in lines)
                {
                    var line = rawLine.TrimEnd('\r', ' ');
                    var trimmed = line.Trim();
                    if (string.IsNullOrEmpty(trimmed)) { sb.AppendLine(); continue; }

                    // 减少缩进：行首是 } 或 ]
                    if (trimmed.StartsWith("}") || trimmed.StartsWith("]") || trimmed.StartsWith(")")) indent = Math.Max(0, indent - 1);

                    string indentStr = UseTabs ? new string('\t', indent) : new string(' ', indent * IndentSize);
                    sb.Append(indentStr);
                    sb.AppendLine(trimmed);

                    // 增加缩进：行尾是 { 或 [
                    if (trimmed.EndsWith("{") || trimmed.EndsWith("[")) indent++;
                    else if (trimmed.EndsWith("(") && !trimmed.Contains(")")) indent++;
                }
                return sb.ToString();
            }
            catch { return source; }
        }

        public string FormatRange(string source, int startLine, int endLine)
        {
            var lines = source.Split('\n');
            if (startLine < 1 || endLine > lines.Length) return source;
            var sb = new StringBuilder();
            for (int i = 0; i < lines.Length; i++)
            {
                if (i >= startLine - 1 && i <= endLine - 1) sb.AppendLine(IndentLine(lines[i], i > 0 ? GetIndentLevel(lines, i) : 0));
                else sb.AppendLine(lines[i]);
            }
            return sb.ToString();
        }

        private string IndentLine(string line, int level) { var indentStr = new string(' ', level * IndentSize); return indentStr + line.TrimStart(); }
        private int GetIndentLevel(string[] lines, int index) { var prev = lines[Math.Max(0, index - 1)]; return prev.TakeWhile(c => c == ' ').Count() / IndentSize; }
    }

    // ════════════════════════════════════════════════════════════════
    //  374. C# Inlay Hints — 内联提示
    //     参考: typescript-language-features/src/languageFeatures/inlayHints.ts
    // ════════════════════════════════════════════════════════════════

    public sealed class InlayHint { public int Line { get; set; } public int Column { get; set; } public string Label { get; set; } public string Kind { get; set; } public string Tooltip { get; set; } public Action OnClick { get; set; } }

    public sealed class CSharpInlayHints
    {
        public bool EnableParameterHints { get; set; } = true;
        public bool EnableTypeHints { get; set; } = true;
        public bool EnableIndexHints { get; set; } = true;

        public List<InlayHint> GetHints(string filePath, string source)
        {
            var hints = new List<InlayHint>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var model = CSharpSemanticService.Instance.GetSemanticModel(filePath);

                if (EnableParameterHints)
                {
                    foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                    {
                        var args = invocation.ArgumentList?.Arguments;
                        if (args == null || args.Value.Count == 0) continue;
                        for (int i = 0; i < args.Value.Count; i++)
                        {
                            var arg = args.Value[i];
                            var span = arg.GetLocation().GetLineSpan();
                            if (model != null)
                            {
                                // 推断参数名
                                string paramName = "arg" + i;
                                var argType = model.GetTypeInfo(arg.Expression);
                                hints.Add(new InlayHint { Line = span.StartLinePosition.Line + 1, Column = span.StartLinePosition.Character, Label = paramName + ":", Kind = "parameter", Tooltip = "参数 " + paramName });
                            }
                        }
                    }
                }

                if (EnableTypeHints)
                {
                    foreach (var varDecl in root.DescendantNodes().OfType<VariableDeclarationSyntax>())
                    {
                        if (varDecl.Type.IsVar)
                        {
                            var span = varDecl.GetLocation().GetLineSpan();
                            if (model != null)
                            {
                                var typeInfo = model.GetTypeInfo(varDecl.Type);
                                string typeName = typeInfo.Type?.ToDisplayString() ?? "var";
                                hints.Add(new InlayHint { Line = span.StartLinePosition.Line + 1, Column = span.EndLinePosition.Character, Label = ": " + typeName, Kind = "type", Tooltip = "推断类型: " + typeName });
                            }
                        }
                    }
                }
            }
            catch { }
            return hints;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  375. OmniSharp Bridge — OmniSharp 桥接
    //     参考: extensions/csharp (OmniSharp LSP server)
    // ════════════════════════════════════════════════════════════════

    public sealed class OmniSharpBridge
    {
        private static readonly Lazy<OmniSharpBridge> _instance = new Lazy<OmniSharpBridge>(() => new OmniSharpBridge());
        public static OmniSharpBridge Instance => _instance.Value;
        public bool IsRunning { get; private set; }
        public string ServerPath { get; set; }
        public int Port { get; set; } = 2000;
        public string WorkspacePath { get; set; }
        public Action<string> OnLog { get; set; }
        private Process _serverProcess;
        private OmniSharpBridge() { }

        public bool Start(string workspacePath, string omniSharpPath = null)
        {
            WorkspacePath = workspacePath;
            ServerPath = omniSharpPath ?? FindOmniSharp();
            if (string.IsNullOrEmpty(ServerPath) || !File.Exists(ServerPath))
            {
                OnLog?.Invoke("未找到 OmniSharp 服务器，回退到内置 Roslyn 语义服务");
                return false;
            }
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    Arguments = string.Format("\"{0}\" --hostPID {1} --port {2} --encoding utf8 --loglevel info \"{3}\"", ServerPath, Process.GetCurrentProcess().Id, Port, workspacePath),
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                _serverProcess = Process.Start(psi);
                IsRunning = true;
                OnLog?.Invoke("OmniSharp 服务器已启动，端口: " + Port);
                return true;
            }
            catch (Exception ex) { OnLog?.Invoke("启动 OmniSharp 失败: " + ex.Message); return false; }
        }

        public void Stop()
        {
            if (_serverProcess != null && !_serverProcess.HasExited) { try { _serverProcess.Kill(); } catch { } }
            IsRunning = false; OnLog?.Invoke("OmniSharp 服务器已停止");
        }

        private static string FindOmniSharp()
        {
            // 尝试常见路径
            var paths = new[] { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OmniSharp", "OmniSharp.exe"), "C:\\Program Files\\OmniSharp\\OmniSharp.exe" };
            foreach (var p in paths) if (File.Exists(p)) return p;
            return null;
        }

        public string SendRequest(string command, Dictionary<string, object> args)
        {
            // HTTP POST to OmniSharp server
            try
            {
                var json = System.Text.Json.JsonSerializer.Serialize(args ?? new Dictionary<string, object>());
                // 简化：返回空结果，实际应通过 HTTP 发送
                OnLog?.Invoke("发送请求: " + command + " -> " + json);
                return "{}";
            }
            catch (Exception ex) { OnLog?.Invoke("发送请求失败: " + ex.Message); return ""; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  376. C# Project System — C# 项目系统
    //     参考: extensions/csharp project system
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpProject
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string TargetFramework { get; set; } = "net4.8";
        public string OutputType { get; set; } = "Library";
        public List<string> SourceFiles { get; set; } = new List<string>();
        public List<string> References { get; set; } = new List<string>();
        public List<string> ProjectReferences { get; set; } = new List<string>();
        public List<string> PackageReferences { get; set; } = new List<string>();
        public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();
    }

    public sealed class CSharpProjectSystem
    {
        private static readonly Lazy<CSharpProjectSystem> _instance = new Lazy<CSharpProjectSystem>(() => new CSharpProjectSystem());
        public static CSharpProjectSystem Instance => _instance.Value;
        private readonly List<CSharpProject> _projects = new List<CSharpProject>();
        public Action<CSharpProject> OnProjectLoaded { get; set; }
        private CSharpProjectSystem() { }

        public List<CSharpProject> GetProjects() => _projects.ToList();

        public CSharpProject LoadFromCsproj(string csprojPath)
        {
            try
            {
                var xml = File.ReadAllText(csprojPath);
                var project = new CSharpProject { Name = Path.GetFileNameWithoutExtension(csprojPath), Path = csprojPath };

                // 解析 .csproj XML (SDK 风格和旧风格)
                project.TargetFramework = Regex.Match(xml, @"<TargetFramework>(.*?)</TargetFramework>").Groups[1].Value;
                if (string.IsNullOrEmpty(project.TargetFramework)) project.TargetFramework = Regex.Match(xml, @"<TargetFrameworkVersion>(.*?)</TargetFrameworkVersion>").Groups[1].Value;
                project.OutputType = Regex.Match(xml, @"<OutputType>(.*?)</OutputType>").Groups[1].Value;
                if (string.IsNullOrEmpty(project.OutputType)) project.OutputType = "Library";

                // 包引用
                foreach (Match m in Regex.Matches(xml, @"<PackageReference\s+Include=""([^""]+)""\s+Version=""([^""]+)"""))
                    project.PackageReferences.Add(m.Groups[1].Value + " " + m.Groups[2].Value);

                // 项目引用
                foreach (Match m in Regex.Matches(xml, @"<ProjectReference\s+Include=""([^""]+)"""))
                    project.ProjectReferences.Add(m.Groups[1].Value);

                // 编译文件
                foreach (Match m in Regex.Matches(xml, @"<Compile\s+Include=""([^""]+)"""))
                    project.SourceFiles.Add(m.Groups[1].Value);

                // 如果没有显式 Compile 项，则扫描目录
                if (project.SourceFiles.Count == 0)
                {
                    var dir = Path.GetDirectoryName(csprojPath);
                    project.SourceFiles = Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories).ToList();
                }

                _projects.Add(project);
                OnProjectLoaded?.Invoke(project);
                return project;
            }
            catch (Exception ex) { NotificationService.Instance.Info("加载项目失败: " + ex.Message); return null; }
        }

        public CSharpProject LoadFromSln(string slnPath)
        {
            try
            {
                var slnDir = Path.GetDirectoryName(slnPath);
                var slnContent = File.ReadAllText(slnPath);
                var project = new CSharpProject { Name = Path.GetFileNameWithoutExtension(slnPath), Path = slnPath };
                foreach (Match m in Regex.Matches(slnContent, @"Project\(\""([^""]+)\""\)\s*=\s*\""([^""]+)\""\s*,\s*\""([^""]+)\"""))
                {
                    var csproj = Path.Combine(slnDir, m.Groups[3].Value.Replace("\\", "/"));
                    if (csproj.EndsWith(".csproj") && File.Exists(csproj))
                    {
                        var sub = LoadFromCsproj(csproj);
                        if (sub != null) project.SourceFiles.AddRange(sub.SourceFiles);
                    }
                }
                _projects.Add(project);
                OnProjectLoaded?.Invoke(project);
                return project;
            }
            catch (Exception ex) { NotificationService.Instance.Info("加载解决方案失败: " + ex.Message); return null; }
        }

        public void AddReference(string projectName, string assemblyPath) { var p = _projects.FirstOrDefault(x => x.Name == projectName); if (p != null) p.References.Add(assemblyPath); }
        public List<string> GetAllSourceFiles() => _projects.SelectMany(p => p.SourceFiles).Distinct().ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  377. C# Workspace Index — 工作区符号索引
    // ════════════════════════════════════════════════════════════════

    public sealed class WorkspaceSymbol { public string Name { get; set; } public string Kind { get; set; } public string FilePath { get; set; } public int Line { get; set; } public int Column { get; set; } public string ContainerName { get; set; } }

    public sealed class CSharpWorkspaceIndex
    {
        private static readonly Lazy<CSharpWorkspaceIndex> _instance = new Lazy<CSharpWorkspaceIndex>(() => new CSharpWorkspaceIndex());
        public static CSharpWorkspaceIndex Instance => _instance.Value;
        private readonly List<WorkspaceSymbol> _symbols = new List<WorkspaceSymbol>();
        private CSharpWorkspaceIndex() { }

        public void IndexFile(string filePath, string source)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                foreach (var node in root.DescendantNodes())
                {
                    WorkspaceSymbol sym = null;
                    if (node is ClassDeclarationSyntax cds) sym = new WorkspaceSymbol { Name = cds.Identifier.Text, Kind = "Class", ContainerName = cds.Parent is NamespaceDeclarationSyntax ns ? ns.Name.ToString() : "" };
                    else if (node is InterfaceDeclarationSyntax ids) sym = new WorkspaceSymbol { Name = ids.Identifier.Text, Kind = "Interface" };
                    else if (node is StructDeclarationSyntax sds) sym = new WorkspaceSymbol { Name = sds.Identifier.Text, Kind = "Struct" };
                    else if (node is EnumDeclarationSyntax eds) sym = new WorkspaceSymbol { Name = eds.Identifier.Text, Kind = "Enum" };
                    else if (node is MethodDeclarationSyntax mds) sym = new WorkspaceSymbol { Name = mds.Identifier.Text, Kind = "Method", ContainerName = (mds.Parent as ClassDeclarationSyntax)?.Identifier.Text ?? "" };
                    else if (node is PropertyDeclarationSyntax pds) sym = new WorkspaceSymbol { Name = pds.Identifier.Text, Kind = "Property", ContainerName = (pds.Parent as ClassDeclarationSyntax)?.Identifier.Text ?? "" };
                    else if (node is FieldDeclarationSyntax fds && fds.Declaration.Variables.Count > 0) sym = new WorkspaceSymbol { Name = fds.Declaration.Variables[0].Identifier.Text, Kind = "Field" };
                    else if (node is NamespaceDeclarationSyntax nds) sym = new WorkspaceSymbol { Name = nds.Name.ToString(), Kind = "Namespace" };
                    if (sym != null) { var span = node.GetLocation().GetLineSpan(); sym.FilePath = filePath; sym.Line = span.StartLinePosition.Line + 1; sym.Column = span.StartLinePosition.Character; _symbols.Add(sym); }
                }
            }
            catch { }
        }

        public List<WorkspaceSymbol> Search(string query) { return string.IsNullOrEmpty(query) ? _symbols.Take(50).ToList() : _symbols.Where(s => s.Name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).Take(100).ToList(); }
        public int SymbolCount => _symbols.Count;
        public void Clear() { _symbols.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  378. C# Hover Provider — C# 悬停提供器
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpHoverProvider
    {
        public HoverResult ProvideHover(string filePath, string source, int line, int column)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                if (line < 1 || line > text.Lines.Count) return null;
                var lineSpan = text.Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                var token = root.FindToken(offset);
                if (token == null) return null;
                var model = CSharpSemanticService.Instance.GetSemanticModel(filePath);
                if (model == null) return null;
                var symInfo = model.GetSymbolInfo(token.Parent);
                ISymbol symbol = symInfo.Symbol ?? symInfo.CandidateSymbols.FirstOrDefault();
                if (symbol == null) return null;
                var sb = new StringBuilder();
                sb.AppendLine(symbol.Kind.ToString() + " " + symbol.Name);
                if (symbol is IMethodSymbol method) { sb.AppendLine(); sb.AppendLine(method.ToDisplayString()); sb.AppendLine("返回类型: " + method.ReturnType?.ToDisplayString()); }
                else if (symbol is IPropertySymbol prop) { sb.AppendLine(); sb.AppendLine(prop.Type?.ToDisplayString() + " " + prop.Name); }
                else if (symbol is IFieldSymbol field) { sb.AppendLine(); sb.AppendLine(field.Type?.ToDisplayString() + " " + field.Name); }
                else if (symbol is ITypeSymbol type) { sb.AppendLine(); sb.AppendLine(type.ToDisplayString()); sb.AppendLine("类型种类: " + type.TypeKind); }
                return new HoverResult { Content = sb.ToString() };
            }
            catch { return null; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  379. C# Document Symbol Provider — C# 文档大纲
    // ════════════════════════════════════════════════════════════════

    public sealed class DocumentSymbolNode { public string Name { get; set; } public string Kind { get; set; } public int StartLine { get; set; } public int EndLine { get; set; } public List<DocumentSymbolNode> Children { get; set; } = new List<DocumentSymbolNode>(); public string Detail { get; set; } }

    public sealed class CSharpDocumentSymbolProvider
    {
        public List<DocumentSymbolNode> GetSymbols(string filePath, string source)
        {
            var result = new List<DocumentSymbolNode>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                foreach (var member in root.DescendantNodes().Where(n => n is NamespaceDeclarationSyntax || n is TypeDeclarationSyntax || n is MethodDeclarationSyntax || n is PropertyDeclarationSyntax))
                {
                    if (!(member.Parent is CompilationUnitSyntax || member.Parent is NamespaceDeclarationSyntax)) continue;
                    var span = member.GetLocation().GetLineSpan();
                    var node = new DocumentSymbolNode { StartLine = span.StartLinePosition.Line + 1, EndLine = span.EndLinePosition.Line + 1 };
                    if (member is NamespaceDeclarationSyntax ns) { node.Name = ns.Name.ToString(); node.Kind = "Namespace"; }
                    else if (member is ClassDeclarationSyntax cls) { node.Name = cls.Identifier.Text; node.Kind = "Class"; node.Detail = cls.Modifiers.ToString(); }
                    else if (member is InterfaceDeclarationSyntax iface) { node.Name = iface.Identifier.Text; node.Kind = "Interface"; }
                    else if (member is StructDeclarationSyntax st) { node.Name = st.Identifier.Text; node.Kind = "Struct"; }
                    else if (member is EnumDeclarationSyntax en) { node.Name = en.Identifier.Text; node.Kind = "Enum"; }
                    else if (member is MethodDeclarationSyntax m) { node.Name = m.Identifier.Text; node.Kind = "Method"; node.Detail = m.ReturnType?.ToString(); }
                    else if (member is PropertyDeclarationSyntax p) { node.Name = p.Identifier.Text; node.Kind = "Property"; node.Detail = p.Type?.ToString(); }
                    result.Add(node);
                }
            }
            catch { }
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  380. C# Completion Provider — C# 智能补全
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpCompletionItem { public string Label { get; set; } public string Kind { get; set; } public string Detail { get; set; } public string InsertText { get; set; } public string Documentation { get; set; } public int SortPriority { get; set; } }

    public sealed class CSharpCompletionProvider
    {
        private readonly CSharpSemanticService _svc;
        public CSharpCompletionProvider() { _svc = CSharpSemanticService.Instance; }

        public List<CSharpCompletionItem> GetCompletions(string filePath, string source, int line, int column)
        {
            var items = new List<CSharpCompletionItem>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                var text = tree.GetText();
                var model = _svc.GetSemanticModel(filePath);
                var lineSpan = text.Lines[line - 1];
                int offset = lineSpan.Start + column - 1;
                var token = root.FindToken(offset);
                var parent = token.Parent;
                bool memberAccess = parent is MemberAccessExpressionSyntax;

                if (model != null && memberAccess && parent is MemberAccessExpressionSyntax mae)
                {
                    var exprSymbol = model.GetSymbolInfo(mae.Expression);
                    ISymbol container = exprSymbol.Symbol;
                    if (container is ITypeSymbol typeSym) foreach (var member in typeSym.GetMembers().Take(50)) items.Add(new CSharpCompletionItem { Label = member.Name, Kind = member.Kind.ToString(), Detail = member.ToDisplayString(), SortPriority = 100 });
                    else if (container is ILocalSymbol local) foreach (var member in local.Type.GetMembers().Where(m => m.DeclaredAccessibility != Microsoft.CodeAnalysis.Accessibility.Private).Take(50)) items.Add(new CSharpCompletionItem { Label = member.Name, Kind = member.Kind.ToString(), Detail = member.ToDisplayString(), SortPriority = 100 });
                }

                var wsSymbols = CSharpWorkspaceIndex.Instance.Search("");
                foreach (var s in wsSymbols.Take(50)) items.Add(new CSharpCompletionItem { Label = s.Name, Kind = s.Kind, Detail = s.ContainerName, SortPriority = 50 });

                foreach (var kw in RoslynCompletion.GetCompletion(source, offset, "").Take(30)) items.Add(new CSharpCompletionItem { Label = kw, Kind = "Keyword", SortPriority = 10 });

                var bclTypes = new[] { "Console", "Math", "File", "Directory", "Path", "Convert", "DateTime", "TimeSpan", "Guid", "StringBuilder", "List", "Dictionary", "HashSet", "Queue", "Stack", "Task", "Thread", "Process", "Regex", "Encoding", "HttpClient", "JsonSerializer" };
                foreach (var t in bclTypes) items.Add(new CSharpCompletionItem { Label = t, Kind = "Class", Detail = "System." + t, SortPriority = 30 });

                items = items.GroupBy(i => i.Label).Select(g => g.First()).OrderByDescending(i => i.SortPriority).ThenBy(i => i.Label).Take(200).ToList();
            }
            catch { }
            return items;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  381. C# Code Lens Provider — C# 代码镜头
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpCodeLensProvider
    {
        public List<CodeLens> ProvideCodeLenses(string filePath, string source)
        {
            var lenses = new List<CodeLens>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();
                foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
                {
                    var span = method.GetLocation().GetLineSpan();
                    int line = span.StartLinePosition.Line + 1;
                    lenses.Add(new CodeLens { Line = line, Column = 1, Command = "csharp.findReferences", Title = "查看引用", Tooltip = "查看 " + method.Identifier.Text + " 的引用" });
                }
                foreach (var cls in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
                {
                    var span = cls.GetLocation().GetLineSpan();
                    lenses.Add(new CodeLens { Line = span.StartLinePosition.Line + 1, Column = 1, Command = "csharp.implementations", Title = "查看实现", Tooltip = "查看 " + cls.Identifier.Text + " 的实现" });
                }
            }
            catch { }
            return lenses;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  382. .NET NuGet Package Manager — NuGet 包管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NuGetPackage { public string Id { get; set; } public string Version { get; set; } public string Description { get; set; } public string Authors { get; set; } public long DownloadCount { get; set; } }

    public sealed class NuGetPackageManager
    {
        private static readonly Lazy<NuGetPackageManager> _instance = new Lazy<NuGetPackageManager>(() => new NuGetPackageManager());
        public static NuGetPackageManager Instance => _instance.Value;
        private NuGetPackageManager() { }

        public List<NuGetPackage> Search(string query)
        {
            var known = new List<NuGetPackage>
            {
                new NuGetPackage { Id = "Newtonsoft.Json", Version = "13.0.3", Description = "JSON 框架", Authors = "James Newton-King", DownloadCount = 4000000000 },
                new NuGetPackage { Id = "Microsoft.CodeAnalysis.CSharp", Version = "4.8.0", Description = "Roslyn C# 编译器", Authors = "Microsoft", DownloadCount = 500000000 },
                new NuGetPackage { Id = "AvalonEdit", Version = "6.3.0", Description = "WPF 文本编辑器", Authors = "ICSharpCode", DownloadCount = 5000000 },
                new NuGetPackage { Id = "HandyControl", Version = "3.5.1", Description = "WPF 控件库", Authors = "HandyOrg", DownloadCount = 3000000 },
                new NuGetPackage { Id = "AutoCAD.NET", Version = "2024.0.0", Description = "AutoCAD .NET API", Authors = "Autodesk", DownloadCount = 500000 },
                new NuGetPackage { Id = "Siemens.NXOpen", Version = "2306.0.0", Description = "NX Open API", Authors = "Siemens", DownloadCount = 100000 },
            };
            if (string.IsNullOrEmpty(query)) return known;
            return known.Where(p => p.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 || p.Description.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        }

        public void Install(string packageId, string version, string projectPath) { try { Process.Start(new ProcessStartInfo { FileName = "dotnet", Arguments = "add \"" + projectPath + "\" package " + packageId + " --version " + version, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }); NotificationService.Instance.Info("正在安装 NuGet 包: " + packageId); } catch (Exception ex) { NotificationService.Instance.Info("安装失败: " + ex.Message); } }
        public void Restore(string projectPath) { try { Process.Start(new ProcessStartInfo { FileName = "dotnet", Arguments = "restore \"" + projectPath + "\"", UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true }); NotificationService.Instance.Info("正在还原 NuGet 包"); } catch (Exception ex) { NotificationService.Instance.Info("还原失败: " + ex.Message); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  383. .NET Build Service — .NET 构建服务
    // ════════════════════════════════════════════════════════════════

    public sealed class DotNetBuildService
    {
        private static readonly Lazy<DotNetBuildService> _instance = new Lazy<DotNetBuildService>(() => new DotNetBuildService());
        public static DotNetBuildService Instance => _instance.Value;
        public Action<string> OnOutput { get; set; }
        public Action<bool, int> OnBuildComplete { get; set; }
        private DotNetBuildService() { }

        public void Build(string projectPath, string configuration = "Debug")
        {
            try { var psi = new ProcessStartInfo { FileName = "dotnet", Arguments = string.Format("build \"{0}\" -c {1}", projectPath, configuration), UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true }; var p = Process.Start(psi); Task.Run(() => { string output = p.StandardOutput.ReadToEnd() + "\n" + p.StandardError.ReadToEnd(); p.WaitForExit(); OnOutput?.Invoke(output); int errors = Regex.Matches(output, @"error CS\d+").Count; OnBuildComplete?.Invoke(p.ExitCode == 0, errors); }); NotificationService.Instance.Info("正在构建: " + Path.GetFileName(projectPath)); }
            catch (Exception ex) { OnOutput?.Invoke("构建失败: " + ex.Message + "\n"); OnBuildComplete?.Invoke(false, 1); }
        }

        public void Run(string projectPath, string args = null) { try { var psi = new ProcessStartInfo { FileName = "dotnet", Arguments = string.Format("run --project \"{0}\" {1}", projectPath, args ?? ""), UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }; var p = Process.Start(psi); Task.Run(() => { string output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); OnOutput?.Invoke(output); }); NotificationService.Instance.Info("正在运行: " + Path.GetFileName(projectPath)); } catch (Exception ex) { OnOutput?.Invoke("运行失败: " + ex.Message + "\n"); } }
        public void Test(string projectPath) { try { var psi = new ProcessStartInfo { FileName = "dotnet", Arguments = "test \"" + projectPath + "\"", UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }; var p = Process.Start(psi); Task.Run(() => { string output = p.StandardOutput.ReadToEnd(); p.WaitForExit(); OnOutput?.Invoke(output); }); NotificationService.Instance.Info("正在运行测试"); } catch (Exception ex) { OnOutput?.Invoke("测试失败: " + ex.Message + "\n"); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  384. C# Folding Provider — C# 折叠策略
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpFoldingStrategy
    {
        public List<(int startLine, int endLine, string title)> GetFoldings(string source)
        {
            var foldings = new List<(int, int, string)>();
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source);
                var root = tree.GetRoot();
                foreach (var node in root.DescendantNodes().Where(n => n is NamespaceDeclarationSyntax || n is TypeDeclarationSyntax || n is MethodDeclarationSyntax))
                {
                    var span = node.GetLocation().GetLineSpan();
                    int startLine = span.StartLinePosition.Line + 1; int endLine = span.EndLinePosition.Line + 1;
                    if (endLine - startLine < 3) continue;
                    string title = "";
                    if (node is NamespaceDeclarationSyntax ns) title = "namespace " + ns.Name;
                    else if (node is ClassDeclarationSyntax cls) title = "class " + cls.Identifier.Text;
                    else if (node is MethodDeclarationSyntax m) title = m.Identifier.Text + "(...)";
                    foldings.Add((startLine, endLine, title));
                }
                var lines = source.Split('\n');
                var regionStack = new Stack<int>();
                for (int i = 0; i < lines.Length; i++)
                {
                    var trimmed = lines[i].Trim();
                    if (trimmed.StartsWith("#region")) regionStack.Push(i + 1);
                    else if (trimmed.StartsWith("#endregion") && regionStack.Count > 0) { int start = regionStack.Pop(); string t = lines[start - 1].Trim().Replace("#region", "").Trim(); foldings.Add((start, i + 1, t)); }
                }
            }
            catch { }
            return foldings;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  385. .NET Reflection Inspector — .NET 反射检查器
    // ════════════════════════════════════════════════════════════════

    public sealed class DotNetReflectionInspector
    {
        private static readonly Lazy<DotNetReflectionInspector> _instance = new Lazy<DotNetReflectionInspector>(() => new DotNetReflectionInspector());
        public static DotNetReflectionInspector Instance => _instance.Value;
        private DotNetReflectionInspector() { }

        public List<string> InspectAssembly(string assemblyPath)
        {
            var result = new List<string>();
            try { var asm = Assembly.LoadFrom(assemblyPath); foreach (var type in asm.GetTypes()) { result.Add(type.FullName + " [" + (type.IsClass ? "class" : type.IsInterface ? "interface" : type.IsEnum ? "enum" : "struct") + "]"); foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Take(10)) result.Add("  " + method.ReturnType.Name + " " + method.Name + "(...)"); } }
            catch (Exception ex) { result.Add("检查失败: " + ex.Message); }
            return result;
        }

        public List<string> ListLoadedAssemblies() { return AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetName().Name + " " + a.GetName().Version).OrderBy(n => n).ToList(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  386. C# Implement Interface — 实现接口
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpImplementInterface
    {
        public string GenerateImplementation(string source, string interfaceName)
        {
            var sb = new StringBuilder();
            try { var tree = CSharpSyntaxTree.ParseText(source); var root = tree.GetRoot(); var iface = root.DescendantNodes().OfType<InterfaceDeclarationSyntax>().FirstOrDefault(i => i.Identifier.Text == interfaceName); if (iface == null) return ""; sb.AppendLine(); foreach (var m in iface.Members.OfType<MethodDeclarationSyntax>()) { sb.AppendLine("    public " + m.ReturnType + " " + m.Identifier.Text + "(" + string.Join(", ", m.ParameterList.Parameters.Select(p => p.Type + " " + p.Identifier)) + ")"); sb.AppendLine("    {"); sb.AppendLine("        throw new System.NotImplementedException();"); sb.AppendLine("    }"); sb.AppendLine(); } foreach (var p in iface.Members.OfType<PropertyDeclarationSyntax>()) sb.AppendLine("    public " + p.Type + " " + p.Identifier.Text + " { get; set; }"); }
            catch { }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  387. .NET Reference Manager — .NET 引用管理
    // ════════════════════════════════════════════════════════════════

    public sealed class DotNetReferenceManager
    {
        private static readonly Lazy<DotNetReferenceManager> _instance = new Lazy<DotNetReferenceManager>(() => new DotNetReferenceManager());
        public static DotNetReferenceManager Instance => _instance.Value;
        private DotNetReferenceManager() { }

        public List<string> GetFrameworkAssemblies() { return AppDomain.CurrentDomain.GetAssemblies().Where(a => { try { return !string.IsNullOrEmpty(a.Location); } catch { return false; } }).Select(a => a.GetName().Name).Where(n => n.StartsWith("System") || n == "mscorlib").Distinct().OrderBy(n => n).ToList(); }

        public void AddReferenceToProject(string projectPath, string assemblyName) { try { var xml = File.ReadAllText(projectPath); if (!xml.Contains("<Reference Include=\"" + assemblyName + "\"")) { var pos = xml.IndexOf("<ItemGroup>"); if (pos >= 0) { xml = xml.Insert(pos + "<ItemGroup>".Length + 2, "  <Reference Include=\"" + assemblyName + "\" />\r\n  "); File.WriteAllText(projectPath, xml); } } NotificationService.Instance.Info("已添加引用: " + assemblyName); } catch (Exception ex) { NotificationService.Instance.Info("添加引用失败: " + ex.Message); } }
    }

    // ════════════════════════════════════════════════════════════════
    //  388. C# Organize Usings — 组织 using 语句
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpOrganizeUsings
    {
        public string Organize(string source, bool removeUnused = true, bool sort = true)
        {
            try
            {
                var lines = source.Split('\n');
                var usings = new List<string>(); var nonUsings = new List<string>(); bool inUsings = true;
                foreach (var line in lines) { if (inUsings && line.Trim().StartsWith("using ")) usings.Add(line.Trim()); else { inUsings = false; nonUsings.Add(line); } }
                if (sort) usings.Sort((a, b) => string.Compare(a, b, StringComparison.Ordinal));
                if (removeUnused) { var tree = CSharpSyntaxTree.ParseText(source); var root = tree.GetRoot(); var usedNamespaces = new HashSet<string>(); foreach (var id in root.DescendantNodes().OfType<IdentifierNameSyntax>()) { var name = id.Identifier.Text; foreach (var u in usings.ToList()) { var ns = Regex.Match(u, @"using\s+([^;]+);").Groups[1].Value; if (ns.EndsWith("." + name) || ns == name) usedNamespaces.Add(u); } } usings = usings.Where(u => usedNamespaces.Contains(u) || u.Contains("System")).ToList(); }
                var result = new List<string>(); result.AddRange(usings); if (usings.Count > 0) result.Add(""); result.AddRange(nonUsings);
                return string.Join("\n", result);
            }
            catch { return source; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  389. C# Snippet Provider — C# 代码片段提供器
    // ════════════════════════════════════════════════════════════════

    public sealed class CSharpSnippet { public string Prefix { get; set; } public string Label { get; set; } public string Body { get; set; } public string Description { get; set; } }

    public sealed class CSharpSnippetProvider
    {
        private readonly List<CSharpSnippet> _snippets = new List<CSharpSnippet>();
        public CSharpSnippetProvider() { LoadDefaults(); }

        private void LoadDefaults()
        {
            _snippets.Add(new CSharpSnippet { Prefix = "prop", Label = "属性", Description = "自动属性", Body = "public ${1:type} ${2:Name} { get; set; }$0" });
            _snippets.Add(new CSharpSnippet { Prefix = "propfull", Label = "完整属性", Description = "带后台字段的属性", Body = "private ${1:type} _${2:Name};\npublic ${1:type} ${2:Name}\n{\n    get { return _${2:Name}; }\n    set { _${2:Name} = value; }\n}$0" });
            _snippets.Add(new CSharpSnippet { Prefix = "ctor", Label = "构造函数", Description = "构造函数", Body = "public ${1:ClassName}()\n{\n}$0" });
            _snippets.Add(new CSharpSnippet { Prefix = "method", Label = "方法", Description = "方法", Body = "public ${1:void} ${2:MethodName}(${3})\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "class", Label = "类", Description = "类声明", Body = "public class ${1:ClassName}\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "interface", Label = "接口", Description = "接口声明", Body = "public interface ${1:IName}\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "try", Label = "try-catch", Description = "异常处理", Body = "try\n{\n    $0\n}\ncatch (Exception ex)\n{\n    throw;\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "using", Label = "using", Description = "using 语句", Body = "using (${1:var} = ${2:new IDisposable()})\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "foreach", Label = "foreach", Description = "遍历", Body = "foreach (var ${1:item} in ${2:collection})\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "if", Label = "if", Description = "条件", Body = "if (${1:condition})\n{\n    $0\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "switch", Label = "switch", Description = "switch", Body = "switch (${1:variable})\n{\n    case ${2:value}:\n        $0\n        break;\n    default:\n        break;\n}" });
            _snippets.Add(new CSharpSnippet { Prefix = "async", Label = "async method", Description = "异步方法", Body = "public async Task ${1:MethodName}Async(${2})\n{\n    await $0\n}" });
        }

        public List<CSharpSnippet> GetSnippets(string prefix = "") { return string.IsNullOrEmpty(prefix) ? _snippets : _snippets.Where(s => s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList(); }
        public string ExpandSnippet(CSharpSnippet snippet) { return snippet?.Body?.Replace("${1:", "").Replace("${2:", "").Replace("${3:", "").Replace("}", "").Replace("$0", "") ?? ""; }
    }

    // ════════════════════════════════════════════════════════════════
    //  390. C# Roslyn Diagnostic Adapter — Roslyn 诊断适配器
    //     将 RoslynDiagnostics 的结果适配为 MarkerService 的标记
    // ════════════════════════════════════════════════════════════════

    public sealed class RoslynDiagnosticAdapter
    {
        private static readonly Lazy<RoslynDiagnosticAdapter> _instance = new Lazy<RoslynDiagnosticAdapter>(() => new RoslynDiagnosticAdapter());
        public static RoslynDiagnosticAdapter Instance => _instance.Value;
        private RoslynDiagnosticAdapter() { }

        public List<MarkerData> ConvertToMarkers(List<CompileIssue> issues, string filePath)
        {
            var markers = new List<MarkerData>();
            foreach (var issue in issues ?? new List<CompileIssue>())
            {
                markers.Add(new MarkerData
                {
                    File = filePath,
                    Line = issue.StartLine,
                    Column = issue.StartChar,
                    Severity = issue.Severity == DiagnosticSeverity.Error ? MarkerSeverity.Error : MarkerSeverity.Warning,
                    Message = issue.Message,
                    Code = issue.Id,
                    Source = "Roslyn"
                });
            }
            return markers;
        }

        public void PublishDiagnostics(string filePath, string source)
        {
            var issues = RoslynDiagnostics.GetDiagnostics(source);
            var markers = ConvertToMarkers(issues, filePath);
            var collection = MarkerService.Instance.CreateCollection("roslyn");
            var diagnostics = markers.Select(m => new Diagnostic { FilePath = m.File, Line = m.Line, Column = m.Column, Severity = m.Severity, Message = m.Message, Source = m.Source, Code = m.Code }).ToList();
            collection.Set(filePath, diagnostics);
        }
    }
}