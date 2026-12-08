using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace DeadCodeScan
{
    /// <summary>
    /// 孤立代码扫描：找出"声明了但没有任何调用/引用"的类型与成员。
    /// 两遍扫描：第一遍收集全部声明及其名字 token 位置，第二遍把"不是声明名"的标识符算作引用，
    /// 所以不会因为同名声明跨文件重复而算错引用数。
    /// 用法：DeadCodeScan &lt;仓库根&gt; [--out 报告.md]
    /// </summary>
    internal static class Program
    {
        private static readonly string[] Roots = { "src", "FreeDebugger", "FreeFdclRuntime" };

        private static readonly HashSet<string> SkipNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Main", "InitializeComponent", "ToString", "GetHashCode", "Equals",
            "GetEnumerator", "Dispose", "OnApplyTemplate", "Finalize",
            "OnPropertyChanged", "OnPropertyChanging", "OnInitialized",
            "GetType", "MemberwiseClone", "CompareTo", "Clone"
        };

        private static readonly HashSet<string> ReflectionAttrs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "DllImport", "LibraryImport", "UsedImplicitly", "JsonProperty", "JsonInclude",
            "XmlAttribute", "XmlElement", "XmlArray", "DataMember", "Import", "Export",
            "Fact", "Theory", "TestMethod", "SetUp", "TearDown", "OneTimeSetUp",
            "ModuleInitializer", "OnDeserialized", "OnDeserializing", "OnSerializing", "STAThread",
            "Conditional", "RelayCommand", "Command", "CommandMethod", "LispFunction",
            "ValueConversion", "JsonConstructor", "XmlIgnore"
        };

        // 这类名字在框架里到处都是，按名字判断没有意义
        private static readonly HashSet<string> AmbiguousNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "Text", "Name", "Value", "Count", "Length", "Item", "Items", "Index", "Id",
            "Key", "Data", "Tag", "Title", "Path", "File", "Line", "Column", "Content",
            "Width", "Height", "Left", "Top", "Right", "Bottom", "IsEnabled", "IsChecked",
            "Message", "Result", "Error", "Errors", "Source", "Target", "Type", "Kind",
            "State", "Status", "Start", "End", "Next", "Prev", "Parent", "Children",
            "Enabled", "Visible", "Color", "Font", "Size", "Mode", "Level", "Order",
            "Run", "Stop", "Open", "Close", "Save", "Load", "Init", "Reset", "Clear",
            "Update", "Refresh", "Apply", "Add", "Remove", "Create", "Build", "Execute"
        };

        private static int Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;
            string repo = args.Length > 0 && !args[0].StartsWith("--", StringComparison.Ordinal)
                ? Path.GetFullPath(args[0])
                : Directory.GetCurrentDirectory();
            string outPath = null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "--out")
                {
                    outPath = Path.GetFullPath(args[i + 1]);
                }
            }

            if (!Directory.Exists(Path.Combine(repo, "src")))
            {
                Console.WriteLine("找不到 src 目录，仓库根应指向 C#.netFreePressIDE");
                return 2;
            }

            var files = CollectSources(repo);
            Console.WriteLine("源文件 " + files.Count + " 个");

            var parseOptions = new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.None);
            var trees = new List<Entry>(files.Count);
            foreach (var f in files)
            {
                try
                {
                    string text = File.ReadAllText(f.Abs);
                    var tree = CSharpSyntaxTree.ParseText(SourceText.From(text, Encoding.UTF8), parseOptions, f.Rel);
                    trees.Add(new Entry
                    {
                        Rel = f.Rel,
                        Root = f.Root,
                        Tree = tree,
                        ConditionalLines = BuildConditionalLines(text)
                    });
                }
                catch (Exception ex)
                {
                    Console.WriteLine("解析失败 " + f.Rel + " : " + ex.Message);
                }
            }

            // ---- 第一遍：声明 + 声明名位置 ----
            var decls = new List<Decl>();
            var namePositions = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in trees)
            {
                var set = new HashSet<int>();
                namePositions[t.Rel] = set;
                CollectDecls(t, set, decls);
            }

            // ---- 第二遍：非声明名的标识符 = 引用 ----
            var refGlobal = new Dictionary<string, int>(StringComparer.Ordinal);
            var refFile = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            var refRoot = new Dictionary<string, Dictionary<string, int>>(StringComparer.Ordinal);
            var stringWords = new HashSet<string>(StringComparer.Ordinal);

            foreach (var t in trees)
            {
                var fileMap = new Dictionary<string, int>(StringComparer.Ordinal);
                refFile[t.Rel] = fileMap;
                if (!refRoot.TryGetValue(t.Root, out var rootMap))
                {
                    rootMap = new Dictionary<string, int>(StringComparer.Ordinal);
                    refRoot[t.Root] = rootMap;
                }
                HashSet<int> declPos = namePositions.TryGetValue(t.Rel, out var s) ? s : null;

                foreach (SyntaxToken token in t.Tree.GetRoot().DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken))
                    {
                        if (declPos != null && declPos.Contains(token.SpanStart))
                        {
                            continue;   // 这是某个声明的名字本身
                        }
                        string name = token.Text;
                        Bump(refGlobal, name);
                        Bump(fileMap, name);
                        Bump(rootMap, name);
                    }
                    else if (token.IsKind(SyntaxKind.StringLiteralToken))
                    {
                        foreach (Match m in Regex.Matches(token.ValueText, @"[A-Za-z_][A-Za-z0-9_]{2,}"))
                        {
                            stringWords.Add(m.Value);
                        }
                    }
                }
            }

            var xamlWords = LoadWordSet(repo, "*.xaml");
            var resourceWords = LoadWordSet(repo, "*.tsv", "*.json", "*.xml", "*.lsp", "*.dcl", "*.ps1", "*.bat", "*.cmd");

            // tools 下的独立工程不算产品代码，但它们会调主工程的公开 API，引用要算上
            foreach (var t in LoadReferenceOnlyTrees(repo, parseOptions))
            {
                foreach (SyntaxToken token in t.GetRoot().DescendantTokens())
                {
                    if (token.IsKind(SyntaxKind.IdentifierToken))
                    {
                        Bump(refGlobal, token.Text);
                    }
                    else if (token.IsKind(SyntaxKind.StringLiteralToken))
                    {
                        foreach (Match m in Regex.Matches(token.ValueText, @"[A-Za-z_][A-Za-z0-9_]{2,}"))
                        {
                            stringWords.Add(m.Value);
                        }
                    }
                }
            }

            // 带 [LispFunction]/[CommandMethod]/[DllImport] 之类按名入口的类型，本身也算"活着"
            var typeByFileAndName = decls.Where(x => x.Kind == "类型")
                .GroupBy(x => x.File + "|" + x.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            foreach (var d in decls)
            {
                if (!d.HasReflectionAttr || d.Kind == "类型")
                {
                    continue;
                }
                if (typeByFileAndName.TryGetValue(d.File + "|" + d.Container, out var host))
                {
                    host.AliveByReflection = true;
                }
            }

            // 接口成员名：按名字命中的成员一律视为"可能经接口调用"
            var ifaceMembers = new HashSet<string>(
                decls.Where(x => x.InInterface && !string.IsNullOrEmpty(x.Name)).Select(x => x.Name),
                StringComparer.Ordinal);

            var orphans = new List<Finding>();
            var softRefs = new List<Finding>();

            // partial 类会拆到多个文件，private 成员的引用要跨这些文件一起算
            var typeFiles = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var d in decls)
            {
                if (d.Kind != "类型" || string.IsNullOrEmpty(d.Name))
                {
                    continue;
                }
                string key = d.Root + "|" + d.Name;
                if (!typeFiles.TryGetValue(key, out var list))
                {
                    list = new List<string>();
                    typeFiles[key] = list;
                }
                if (!list.Contains(d.File))
                {
                    list.Add(d.File);
                }
            }

            foreach (var d in decls)
            {
                if (ShouldSkip(d, ifaceMembers))
                {
                    continue;
                }

                int used;
                string scope;
                if (d.Kind == "类型")
                {
                    used = Get(refGlobal, d.Name);
                    scope = "全仓库";
                }
                else if (d.Vis == "private")
                {
                    used = Get(refFile, d.File, d.Name);
                    if (used == 0 && !string.IsNullOrEmpty(d.Container)
                        && typeFiles.TryGetValue(d.Root + "|" + d.Container, out var siblings))
                    {
                        // partial 类的另一半文件
                        foreach (string sibling in siblings)
                        {
                            if (!string.Equals(sibling, d.File, StringComparison.OrdinalIgnoreCase))
                            {
                                used += Get(refFile, sibling, d.Name);
                            }
                        }
                    }
                    scope = "所属类型（含 partial 分文件）";
                }
                else if (d.Vis == "internal" || d.Vis == "protected internal" || d.Vis == "internal protected")
                {
                    used = Get(refRoot, d.Root, d.Name);
                    scope = "本工程";
                }
                else
                {
                    used = Get(refGlobal, d.Name);
                    scope = "全仓库";
                }

                if (used > 0)
                {
                    continue;
                }

                var f = new Finding
                {
                    Decl = d,
                    Scope = scope,
                    ByXaml = xamlWords.Contains(d.Name),
                    ByString = stringWords.Contains(d.Name),
                    ByResource = resourceWords.Contains(d.Name)
                };

                if (d.Kind == "类型" && d.AliveByReflection)
                {
                    f.Reason = "类型内有 [LispFunction]/[CommandMethod] 等按名入口";
                    softRefs.Add(f);
                    continue;
                }

                if (f.ByXaml || f.ByString || f.ByResource)
                {
                    softRefs.Add(f);
                }
                else
                {
                    orphans.Add(f);
                }
            }

            var compiled = CollectCompiledFiles(repo);
            var unbuilt = files.Where(f => !compiled.Contains(f.Rel)).Select(f => f.Rel).OrderBy(x => x).ToList();

            string report = BuildReport(repo, files, decls, orphans, softRefs, unbuilt);
            if (!string.IsNullOrEmpty(outPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(outPath));
                File.WriteAllText(outPath, report, new UTF8Encoding(false));
                Console.WriteLine("报告已写入 " + outPath);
            }
            else
            {
                Console.WriteLine(report);
            }

            Console.WriteLine("声明 " + decls.Count + " 个；孤立候选 " + orphans.Count + " 条；软引用 " + softRefs.Count
                + " 条；未参与编译 " + unbuilt.Count + " 个文件");
            return 0;
        }

        // ------------------------------------------------------------------ 数据结构

        private sealed class Entry
        {
            public string Rel;
            public string Root;
            public SyntaxTree Tree;
            public bool[] ConditionalLines;   // 行号（0 基）→ 是否处在 #if 区内
        }

        private sealed class SourceFile
        {
            public string Abs;
            public string Rel;
            public string Root;
        }

        private sealed class Decl
        {
            public string Kind;          // 类型 / 方法 / 属性 / 字段 / 事件
            public string TypeKind;      // class / struct / interface / enum / record / delegate
            public string Name;
            public string File;
            public string Root;
            public int Line;
            public int Col;
            public string Vis = "private";
            public bool Virtual;
            public bool Override;
            public bool Abstract;
            public bool Partial;
            public bool Extern;
            public bool InInterface;
            public bool ExplicitIface;
            public bool HasReflectionAttr;
            public bool AliveByReflection;   // 类型里挂着 [LispFunction]/[CommandMethod] 之类的按名入口
            public bool Conditional;
            public string Container;
        }

        private sealed class Finding
        {
            public Decl Decl;
            public string Scope;
            public bool ByXaml;
            public bool ByString;
            public bool ByResource;
            public string Reason;
        }

        // ------------------------------------------------------------------ 收集

        private static List<SourceFile> CollectSources(string repo)
        {
            var list = new List<SourceFile>();
            foreach (string root in Roots)
            {
                string dir = Path.Combine(repo, root);
                if (!Directory.Exists(dir))
                {
                    continue;
                }
                foreach (string abs in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
                {
                    string rel = Rel(repo, abs);
                    if (rel.Contains("\\bin\\") || rel.Contains("\\obj\\") || rel.Contains("\\packages\\"))
                    {
                        continue;
                    }
                    list.Add(new SourceFile { Abs = abs, Rel = rel, Root = root });
                }
            }
            return list.OrderBy(x => x.Rel, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static string Rel(string repo, string abs)
        {
            return Path.GetRelativePath(repo, abs).Replace('/', '\\');
        }

        /// <summary>只用来补引用、不参与声明的源码（tools 下的独立工程）。</summary>
        private static List<SyntaxTree> LoadReferenceOnlyTrees(string repo, CSharpParseOptions options)
        {
            var list = new List<SyntaxTree>();
            string dir = Path.Combine(repo, "tools");
            if (!Directory.Exists(dir))
            {
                return list;
            }
            foreach (string abs in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Rel(repo, abs);
                if (rel.Contains("\\bin\\") || rel.Contains("\\obj\\") || rel.Contains("deadcode-scan\\"))
                {
                    continue;
                }
                try
                {
                    list.Add(CSharpSyntaxTree.ParseText(File.ReadAllText(abs), options, rel));
                }
                catch
                {
                    // 解析不了就算了
                }
            }
            return list;
        }

        private static bool[] BuildConditionalLines(string text)
        {
            var lines = text.Replace("\r\n", "\n").Split('\n');
            var map = new bool[lines.Length];
            int depth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].TrimStart();
                if (trimmed.StartsWith("#endif", StringComparison.Ordinal))
                {
                    depth = Math.Max(0, depth - 1);
                }
                map[i] = depth > 0;
                if (trimmed.StartsWith("#if", StringComparison.Ordinal))
                {
                    depth++;
                    map[i] = true;
                }
            }
            return map;
        }

        private static void Bump(Dictionary<string, int> map, string key)
        {
            map.TryGetValue(key, out int v);
            map[key] = v + 1;
        }

        private static int Get(Dictionary<string, int> map, string key)
        {
            if (map == null)
            {
                return 0;
            }
            return map.TryGetValue(key, out int v) ? v : 0;
        }

        private static int Get(Dictionary<string, Dictionary<string, int>> map, string outer, string key)
        {
            if (!map.TryGetValue(outer, out var inner))
            {
                return 0;
            }
            return Get(inner, key);
        }

        private static HashSet<string> LoadWordSet(string repo, params string[] patterns)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            var skip = new[] { "\\bin\\", "\\obj\\", "\\packages\\", "\\.git\\", "\\node_modules\\" };
            foreach (string pat in patterns)
            {
                foreach (string abs in Directory.EnumerateFiles(repo, pat, SearchOption.AllDirectories))
                {
                    string rel = Rel(repo, abs);
                    if (skip.Any(s => rel.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        continue;
                    }
                    try
                    {
                        var info = new FileInfo(abs);
                        if (info.Length > 4 * 1024 * 1024)
                        {
                            continue;
                        }
                        string text = File.ReadAllText(abs);
                        foreach (Match m in Regex.Matches(text, @"[A-Za-z_][A-Za-z0-9_]{2,}"))
                        {
                            set.Add(m.Value);
                        }
                    }
                    catch
                    {
                        // 读不了就跳过
                    }
                }
            }
            return set;
        }

        private static void CollectDecls(Entry t, HashSet<int> namePositions, List<Decl> output)
        {
            CompilationUnitSyntax cu = t.Tree.GetCompilationUnitRoot();
            foreach (SyntaxNode node in cu.DescendantNodes())
            {
                switch (node)
                {
                    case BaseTypeDeclarationSyntax type:
                        namePositions.Add(type.Identifier.SpanStart);
                        var td = NewDecl(t, type.Identifier, "类型", type, null);
                        td.TypeKind = type is EnumDeclarationSyntax ? "enum"
                            : type is InterfaceDeclarationSyntax ? "interface"
                            : type is RecordDeclarationSyntax ? "record"
                            : type is StructDeclarationSyntax ? "struct"
                            : "class";
                        td.InInterface = type is InterfaceDeclarationSyntax;
                        output.Add(td);
                        break;

                    case DelegateDeclarationSyntax dg:
                        namePositions.Add(dg.Identifier.SpanStart);
                        var dd = NewDecl(t, dg.Identifier, "类型", dg, dg.Modifiers);
                        dd.TypeKind = "delegate";
                        output.Add(dd);
                        break;

                    case ConstructorDeclarationSyntax ctor:
                        namePositions.Add(ctor.Identifier.SpanStart);   // 构造函数名等于类型名，只登记位置，不作为引用
                        break;

                    case MethodDeclarationSyntax m:
                        namePositions.Add(m.Identifier.SpanStart);
                        if (m.ExplicitInterfaceSpecifier != null || m.Identifier.Text == "Finalize")
                        {
                            break;
                        }
                        var md = NewDecl(t, m.Identifier, "方法", m, m.Modifiers);
                        md.ExplicitIface = m.ExplicitInterfaceSpecifier != null;
                        FillFlags(md, m.Modifiers, m.AttributeLists);
                        md.InInterface = IsInInterface(m);
                        output.Add(md);
                        break;

                    case PropertyDeclarationSyntax p:
                        namePositions.Add(p.Identifier.SpanStart);
                        if (p.ExplicitInterfaceSpecifier != null)
                        {
                            break;
                        }
                        var pd = NewDecl(t, p.Identifier, "属性", p, p.Modifiers);
                        FillFlags(pd, p.Modifiers, p.AttributeLists);
                        pd.InInterface = IsInInterface(p);
                        output.Add(pd);
                        break;

                    case IndexerDeclarationSyntax ix:
                        // 索引器名字是 this，跳过
                        break;

                    case EventDeclarationSyntax ev:
                        namePositions.Add(ev.Identifier.SpanStart);
                        if (ev.ExplicitInterfaceSpecifier != null)
                        {
                            break;
                        }
                        var ed = NewDecl(t, ev.Identifier, "事件", ev, ev.Modifiers);
                        FillFlags(ed, ev.Modifiers, ev.AttributeLists);
                        ed.InInterface = IsInInterface(ev);
                        output.Add(ed);
                        break;

                    case EventFieldDeclarationSyntax ef:
                        foreach (VariableDeclaratorSyntax v in ef.Declaration.Variables)
                        {
                            namePositions.Add(v.Identifier.SpanStart);
                            var efd = NewDecl(t, v.Identifier, "事件", ef, ef.Modifiers);
                            FillFlags(efd, ef.Modifiers, ef.AttributeLists);
                            if (IsInInterface(ef))
                            {
                                efd.InInterface = true;
                            }
                            output.Add(efd);
                        }
                        break;

                    case FieldDeclarationSyntax fd:
                        foreach (VariableDeclaratorSyntax v in fd.Declaration.Variables)
                        {
                            namePositions.Add(v.Identifier.SpanStart);
                            var fdd = NewDecl(t, v.Identifier, "字段", fd, fd.Modifiers);
                            FillFlags(fdd, fd.Modifiers, fd.AttributeLists);
                            output.Add(fdd);
                        }
                        break;
                }
            }
        }

        private static Decl NewDecl(Entry t, SyntaxToken name, string kind, SyntaxNode node, SyntaxTokenList? mods)
        {
            FileLinePositionSpan span = node.GetLocation().GetLineSpan();
            var d = new Decl
            {
                Kind = kind,
                Name = name.Text,
                File = t.Rel,
                Root = t.Root,
                Line = span.StartLinePosition.Line + 1,
                Col = span.StartLinePosition.Character + 1,
                Container = ContainerOf(node),
                Conditional = t.ConditionalLines != null
                    && span.StartLinePosition.Line < t.ConditionalLines.Length
                    && t.ConditionalLines[span.StartLinePosition.Line]
            };
            if (mods.HasValue)
            {
                ApplyModifiers(d, mods.Value);
            }
            return d;
        }

        private static void ApplyModifiers(Decl d, SyntaxTokenList mods)
        {
            foreach (SyntaxToken m in mods)
            {
                switch (m.Kind())
                {
                    case SyntaxKind.PublicKeyword: d.Vis = "public"; break;
                    case SyntaxKind.PrivateKeyword: d.Vis = "private"; break;
                    case SyntaxKind.InternalKeyword: d.Vis = d.Vis == "protected" ? "protected internal" : "internal"; break;
                    case SyntaxKind.ProtectedKeyword: d.Vis = d.Vis == "internal" ? "protected internal" : "protected"; break;
                    case SyntaxKind.VirtualKeyword: d.Virtual = true; break;
                    case SyntaxKind.OverrideKeyword: d.Override = true; break;
                    case SyntaxKind.AbstractKeyword: d.Abstract = true; break;
                    case SyntaxKind.PartialKeyword: d.Partial = true; break;
                    case SyntaxKind.ExternKeyword: d.Extern = true; break;
                }
            }
        }

        private static void FillFlags(Decl d, SyntaxTokenList mods, SyntaxList<AttributeListSyntax> attrs)
        {
            ApplyModifiers(d, mods);
            foreach (AttributeListSyntax list in attrs)
            {
                foreach (AttributeSyntax a in list.Attributes)
                {
                    string n = a.Name.ToString();
                    int dot = n.LastIndexOf('.');
                    if (dot >= 0)
                    {
                        n = n.Substring(dot + 1);
                    }
                    if (n.EndsWith("Attribute", StringComparison.Ordinal))
                    {
                        n = n.Substring(0, n.Length - 9);
                    }
                    if (ReflectionAttrs.Contains(n))
                    {
                        d.HasReflectionAttr = true;
                    }
                }
            }
        }

        private static bool IsInInterface(SyntaxNode member)
        {
            for (SyntaxNode p = member.Parent; p != null; p = p.Parent)
            {
                if (p is InterfaceDeclarationSyntax)
                {
                    return true;
                }
                if (p is TypeDeclarationSyntax)
                {
                    return false;
                }
            }
            return false;
        }

        private static string ContainerOf(SyntaxNode node)
        {
            for (SyntaxNode p = node.Parent; p != null; p = p.Parent)
            {
                switch (p)
                {
                    case TypeDeclarationSyntax t: return t.Identifier.Text;
                    case DelegateDeclarationSyntax d: return d.Identifier.Text;
                    case EnumDeclarationSyntax e: return e.Identifier.Text;
                }
            }
            return "";
        }

        private static bool ShouldSkip(Decl d, HashSet<string> ifaceMembers)
        {
            if (string.IsNullOrEmpty(d.Name) || d.Name == "this")
            {
                return true;
            }
            if (SkipNames.Contains(d.Name) || AmbiguousNames.Contains(d.Name))
            {
                return true;
            }
            if (d.Override || d.Abstract || d.Partial || d.Extern || d.ExplicitIface || d.HasReflectionAttr)
            {
                return true;
            }
            if (d.InInterface)
            {
                return true;
            }
            if (d.Kind != "类型" && d.Virtual)
            {
                return true;   // 虚成员是扩展点
            }
            if (d.Kind != "类型" && ifaceMembers.Contains(d.Name))
            {
                return true;   // 可能是接口实现，调用方走接口
            }
            if (d.TypeKind == "interface" || d.TypeKind == "delegate" || d.TypeKind == "enum")
            {
                return true;   // 枚举名很少被显式引用，噪声大
            }
            return false;
        }

        // ------------------------------------------------------------------ 未被编译的文件

        private static HashSet<string> CollectCompiledFiles(string repo)
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var projects = Directory.EnumerateFiles(repo, "*.csproj", SearchOption.AllDirectories)
                .Where(p => !p.Contains("\\bin\\") && !p.Contains("\\obj\\") && !p.Contains("\\packages\\"))
                .ToList();

            foreach (string proj in projects)
            {
                string projDir = Path.GetDirectoryName(proj);
                string relDir = Path.GetRelativePath(repo, projDir);
                if (relDir == ".")
                {
                    relDir = "";
                }
                string text;
                try
                {
                    text = File.ReadAllText(proj);
                }
                catch
                {
                    continue;
                }

                bool defaultItems = !Regex.IsMatch(text,
                    @"<EnableDefaultCompileItems>\s*false\s*</EnableDefaultCompileItems>", RegexOptions.IgnoreCase);
                if (defaultItems)
                {
                    foreach (string abs in Directory.EnumerateFiles(projDir, "*.cs", SearchOption.AllDirectories))
                    {
                        string rel = Rel(repo, abs);
                        if (rel.Contains("\\bin\\") || rel.Contains("\\obj\\"))
                        {
                            continue;
                        }
                        result.Add(rel);
                    }
                }

                foreach (Match m in Regex.Matches(text, @"<Compile\s+Include=""([^""]+)""", RegexOptions.IgnoreCase))
                {
                    foreach (string rel in ExpandGlob(repo, relDir, m.Groups[1].Value))
                    {
                        result.Add(rel);
                    }
                }
                foreach (Match m in Regex.Matches(text, @"<Compile\s+Remove=""([^""]+)""", RegexOptions.IgnoreCase))
                {
                    foreach (string rel in ExpandGlob(repo, relDir, m.Groups[1].Value))
                    {
                        result.Remove(rel);
                    }
                }
            }
            return result;
        }

        private static IEnumerable<string> ExpandGlob(string repo, string relDir, string pattern)
        {
            string combined = string.IsNullOrEmpty(relDir)
                ? pattern
                : relDir.Replace('/', '\\') + "\\" + pattern.Replace('/', '\\');
            string regex = "^" + Regex.Escape(combined)
                .Replace(@"\*\*\\", @"(?:.*\\)?")
                .Replace(@"\*\*", ".*")
                .Replace(@"\*", "[^\\\\]*")
                .Replace(@"\?", ".") + "$";
            var re = new Regex(regex, RegexOptions.IgnoreCase);
            foreach (string abs in Directory.EnumerateFiles(repo, "*.cs", SearchOption.AllDirectories))
            {
                string rel = Rel(repo, abs);
                if (rel.Contains("\\bin\\") || rel.Contains("\\obj\\"))
                {
                    continue;
                }
                if (re.IsMatch(rel))
                {
                    yield return rel;
                }
            }
        }

        // ------------------------------------------------------------------ 报告

        private static string BuildReport(string repo, List<SourceFile> files, List<Decl> decls,
            List<Finding> orphans, List<Finding> softRefs, List<string> unbuilt)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# 孤立代码扫描报告");
            sb.AppendLine();
            sb.AppendLine("仓库：" + repo + "  ");
            sb.AppendLine("扫描时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm") + "  ");
            sb.AppendLine("范围：" + string.Join(" / ", Roots) + "，共 " + files.Count + " 个 .cs，声明 " + decls.Count + " 个");
            sb.AppendLine();
            sb.AppendLine("判定口径：Roslyn 语法树 + 两遍扫描。第一遍登记所有声明的名字位置，"
                + "第二遍把「不是声明名」的标识符算作引用，所以同名声明跨文件重复不会算错。");
            sb.AppendLine("按可见性分作用域：private 只查本文件，internal 查本工程，public/protected 查全仓库。");
            sb.AppendLine("已排除：接口成员、override/abstract/partial/extern、虚成员、显式接口实现、"
                + "带反射/序列化特性的成员、枚举/委托/接口类型、常见同名词（Text/Name/Value 等 60 余个）、构造函数与索引器。");
            sb.AppendLine("残留风险：反射、DI 容器、脚本（AutoLISP/UG DLX）按字符串调用不会体现在 C# 引用数里，"
                + "这类命中会落到「六、只有字符串/XAML/资源引用」，请对照确认。");
            sb.AppendLine();

            int typeCount = orphans.Count(x => x.Decl.Kind == "类型");
            int hardCount = orphans.Count(x => x.Decl.Kind != "类型" && x.Decl.Vis != "public" && x.Decl.Vis != "protected");
            int pubCount = orphans.Count(x => x.Decl.Kind != "类型" && (x.Decl.Vis == "public" || x.Decl.Vis == "protected"));

            sb.AppendLine("## 总览");
            sb.AppendLine();
            sb.AppendLine("| 分类 | 数量 |");
            sb.AppendLine("| --- | --- |");
            sb.AppendLine("| 未被任何工程编译的文件 | " + unbuilt.Count + " |");
            sb.AppendLine("| 零引用类型 | " + typeCount + " |");
            sb.AppendLine("| 零引用私有/内部成员 | " + hardCount + " |");
            sb.AppendLine("| 零引用公开成员 | " + pubCount + " |");
            sb.AppendLine("| 仅被字符串/XAML/资源引用 | " + softRefs.Count + " |");
            sb.AppendLine();

            if (unbuilt.Count > 0)
            {
                sb.AppendLine("## 一、没被任何 csproj 编译的源文件（" + unbuilt.Count + "）");
                sb.AppendLine();
                foreach (string f in unbuilt)
                {
                    sb.AppendLine("- `" + f + "`");
                }
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine("## 一、没被任何 csproj 编译的源文件");
                sb.AppendLine();
                sb.AppendLine("无：三个工程的 Compile 包含项覆盖了全部 " + files.Count + " 个文件。");
                sb.AppendLine();
            }

            var typeOrphans = orphans.Where(x => x.Decl.Kind == "类型")
                .OrderBy(x => x.Decl.File, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Decl.Line).ToList();

            var allTypesByFile = decls.Where(x => x.Kind == "类型")
                .GroupBy(x => x.File, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Name).ToList(), StringComparer.OrdinalIgnoreCase);
            var orphanTypeNames = new HashSet<string>(typeOrphans.Select(x => x.Decl.Name), StringComparer.Ordinal);
            var deadFiles = allTypesByFile
                .Where(kv => kv.Value.Count > 0 && kv.Value.All(orphanTypeNames.Contains))
                .Select(kv => kv.Key)
                .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .ToList();

            sb.AppendLine("## 二、完全孤立文件（" + deadFiles.Count + "，文件里所有类型都没人引用）");
            sb.AppendLine();
            if (deadFiles.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                foreach (string f in deadFiles)
                {
                    sb.AppendLine("- `" + f + "`  →  " + string.Join(", ", allTypesByFile[f].Distinct()));
                }
            }
            sb.AppendLine();

            sb.AppendLine("## 三、零引用类型（" + typeOrphans.Count + "，含外壳/占位实现）");
            sb.AppendLine();
            if (typeOrphans.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                sb.AppendLine("| 类型 | 种类 | 声明位置 | 备注 |");
                sb.AppendLine("| --- | --- | --- | --- |");
                foreach (var f in typeOrphans)
                {
                    sb.AppendLine("| `" + f.Decl.Name + "` | " + f.Decl.TypeKind + " | `" + f.Decl.File + ":" + f.Decl.Line
                        + "` | " + (f.Decl.Conditional ? "声明在 #if 区，低置信" : "") + " |");
                }
            }
            sb.AppendLine();

            var hardOrphans = orphans.Where(x => x.Decl.Kind != "类型" && x.Decl.Vis != "public" && x.Decl.Vis != "protected")
                .OrderBy(x => x.Decl.File, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Decl.Line).ToList();
            sb.AppendLine("## 四、零引用私有/内部成员（" + hardOrphans.Count + "，可直接删）");
            sb.AppendLine();
            if (hardOrphans.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                sb.AppendLine("| 成员 | 种类 | 可见性 | 所属 | 位置 | 备注 |");
                sb.AppendLine("| --- | --- | --- | --- | --- | --- |");
                foreach (var f in hardOrphans)
                {
                    sb.AppendLine("| `" + f.Decl.Name + "` | " + f.Decl.Kind + " | " + f.Decl.Vis + " | " + f.Decl.Container
                        + " | `" + f.Decl.File + ":" + f.Decl.Line + "` | "
                        + (f.Decl.Conditional ? "声明在 #if 区，低置信" : f.Scope + "内无出现") + " |");
                }
            }
            sb.AppendLine();

            var publicOrphans = orphans.Where(x => x.Decl.Kind != "类型" && (x.Decl.Vis == "public" || x.Decl.Vis == "protected"))
                .OrderBy(x => x.Decl.File, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Decl.Line).ToList();
            sb.AppendLine("## 五、零引用公开成员（" + publicOrphans.Count + "，需人工确认是否对外 API）");
            sb.AppendLine();
            if (publicOrphans.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                sb.AppendLine("「按名调用风险」= 所在程序集是 CAD 侧插件（AutoLISP/命令/反射按字符串调用），"
                    + "或名字/所属类带 Command、Lisp、Dcl 字样；标「高」的先别动。");
                sb.AppendLine();
                sb.AppendLine("| 成员 | 种类 | 所属 | 位置 | 按名调用风险 |");
                sb.AppendLine("| --- | --- | --- | --- | --- |");
                foreach (var f in publicOrphans)
                {
                    bool risky = f.Decl.Root != "src"
                        || f.Decl.Name.IndexOf("Command", StringComparison.OrdinalIgnoreCase) >= 0
                        || f.Decl.Container.IndexOf("Command", StringComparison.OrdinalIgnoreCase) >= 0
                        || f.Decl.Name.IndexOf("Lisp", StringComparison.OrdinalIgnoreCase) >= 0
                        || f.Decl.Name.IndexOf("Dcl", StringComparison.OrdinalIgnoreCase) >= 0
                        || f.Decl.Name.StartsWith("c:", StringComparison.Ordinal);
                    sb.AppendLine("| `" + f.Decl.Name + "` | " + f.Decl.Kind + " | " + f.Decl.Container
                        + " | `" + f.Decl.File + ":" + f.Decl.Line + "` | " + (risky ? "高" : "低") + " |");
                }
            }
            sb.AppendLine();

            sb.AppendLine("## 六、只有字符串/XAML/资源引用（" + softRefs.Count + "，删除前先确认不是按名反射）");
            sb.AppendLine();
            if (softRefs.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                sb.AppendLine("| 成员 | 种类 | 位置 | 命中来源 |");
                sb.AppendLine("| --- | --- | --- | --- |");
                foreach (var f in softRefs.OrderBy(x => x.Decl.File, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Decl.Line))
                {
                    var src = new List<string>();
                    if (f.ByXaml) src.Add("XAML");
                    if (f.ByString) src.Add("字符串");
                    if (f.ByResource) src.Add("资源/脚本");
                    if (!string.IsNullOrEmpty(f.Reason)) src.Add(f.Reason);
                    sb.AppendLine("| `" + f.Decl.Name + "` | " + f.Decl.Kind + " | `" + f.Decl.File + ":" + f.Decl.Line
                        + "` | " + string.Join(" + ", src) + " |");
                }
            }
            sb.AppendLine();

            sb.AppendLine("## 七、死代码热点文件（前 20，按孤立条目数排序）");
            sb.AppendLine();
            var hot = orphans.GroupBy(x => x.Decl.File, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    File = g.Key,
                    Total = g.Count(),
                    Types = g.Count(x => x.Decl.Kind == "类型"),
                    Members = g.Count(x => x.Decl.Kind != "类型")
                })
                .OrderByDescending(x => x.Total)
                .ThenBy(x => x.File, StringComparer.OrdinalIgnoreCase)
                .Take(20)
                .ToList();
            if (hot.Count == 0)
            {
                sb.AppendLine("无。");
            }
            else
            {
                sb.AppendLine("| 文件 | 孤立合计 | 孤立类型 | 孤立成员 | 文件行数 |");
                sb.AppendLine("| --- | --- | --- | --- | --- |");
                foreach (var h in hot)
                {
                    int lines = 0;
                    try
                    {
                        lines = File.ReadLines(Path.Combine(repo, h.File)).Count();
                    }
                    catch
                    {
                    }
                    sb.AppendLine("| `" + h.File + "` | " + h.Total + " | " + h.Types + " | " + h.Members + " | " + lines + " |");
                }
            }
            sb.AppendLine();

            sb.AppendLine("## 八、复跑");
            sb.AppendLine();
            sb.AppendLine("```");
            sb.AppendLine("dotnet build tools\\deadcode-scan\\DeadCodeScan.csproj -c Release");
            sb.AppendLine(".\\tools\\deadcode-scan\\bin\\Release\\net10.0\\DeadCodeScan.exe . --out docs\\DEADCODE-YYYY-MM-DD.md");
            sb.AppendLine("```");
            sb.AppendLine();
            sb.AppendLine("扫描器只读源码，不改任何文件；结论要落到\"删\"之前，建议对可疑项先跑一次 "
                + "`--selftest` / `--uiaudit` 确认没有按名字调用的地方。");
            sb.AppendLine();

            return sb.ToString();
        }
    }
}
