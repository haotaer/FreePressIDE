using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Cpp
{
    /// <summary>C++ 诊断（错误/警告/提示）。</summary>
    public sealed class CppDiagnostic
    {
        public string Message;
        public int Line;       // 1 起
        public int Column;     // 1 起
        public string Code;    // C1xxx/ARX 之类
        public bool IsError;

        public override string ToString()
        {
            return string.Format("{0}({1},{2}): {3} {4}: {5}",
                IsError ? "error" : "warning", Line, Column, Code ?? "", IsError ? "" : "", Message);
        }
    }

    /// <summary>大纲条目。</summary>
    public sealed class CppSymbol
    {
        public string Name;
        public string Kind;      // function / class / struct / enum / macro / typedef / namespace
        public int Line;
        public int Column;
        public string Signature;
        public string Owner;

        public string Display
        {
            get
            {
                if (string.IsNullOrEmpty(Owner))
                {
                    return Name;
                }
                return Owner + "::" + Name;
            }
        }
    }

    /// <summary>
    /// C++ 语言服务（ObjectARX / NX Open 二次开发向）：
    /// 结构识别（函数/类/宏）、API 调用识别与校验、入口点识别、工程内跳转、悬停签名。
    /// 只做"够用且准"的轻量解析，不追求完整 C++ 前端。
    /// </summary>
    public static class CppLanguageService
    {
        public static readonly string[] SourceExtensions =
        {
            ".cpp", ".cxx", ".cc", ".c", ".c++", ".h", ".hpp", ".hxx", ".inl"
        };

        private static readonly Regex FuncDefRegex = new Regex(
            @"^\s*(?:(?:extern\s*""C""|virtual|static|inline|explicit|constexpr|__declspec\s*\([^)]*\))\s+)*" +
            @"(?<ret>[A-Za-z_][\w:<>,\*&\[\]\s]*?)\s+" +
            @"(?:(?<owner>[A-Za-z_]\w*)::)?(?<name>[A-Za-z_]\w*)\s*\((?<pars>[^;{}]*)\)\s*(?:const\s*)?(?:noexcept\s*)?\{",
            RegexOptions.Compiled);

        private static readonly Regex FuncSigRegex = new Regex(
            @"^\s*(?:(?:virtual|static|inline|explicit|constexpr|__declspec\s*\([^)]*\))\s+)*" +
            @"(?<ret>[A-Za-z_][\w:<>,\*&\[\]\s]*?)\s*" +
            @"(?:(?<owner>[A-Za-z_]\w*)\s*::\s*)?(?<name>[A-Za-z_]\w*)\s*\((?<pars>[^;{}]*)\)\s*(?:const\s*)?(?:noexcept\s*)?(?<tail>[{;]?)\s*$",
            RegexOptions.Compiled);

        // 返回类型写在上一行的情况（ARX 模板常见：extern "C" AcRx::AppRetCode 换行 acrxEntryPoint(...)）
        private static readonly Regex BareSigRegex = new Regex(
            @"^\s*(?:(?<owner>[A-Za-z_]\w*)\s*::\s*)?(?<name>[A-Za-z_]\w*)\s*\((?<pars>[^;{}]*)\)\s*(?:const\s*)?(?:noexcept\s*)?(?<tail>[{;]?)\s*$",
            RegexOptions.Compiled);

        private static readonly Regex ClassRegex = new Regex(
            @"^\s*(?<kind>class|struct|union|enum(?:\s+class)?)\s+(?:(?:[A-Z0-9_]+_EXPORT|NXOPENCPP\w*EXPORT)\s+)?(?<name>[A-Za-z_]\w*)",
            RegexOptions.Compiled);

        private static readonly Regex MacroRegex = new Regex(
            @"^\s*#\s*define\s+(?<name>[A-Za-z_]\w*)", RegexOptions.Compiled);

        private static readonly Regex ApiCallRegex = new Regex(
            @"\b(?<name>(?:aced|acut|acdb|acrx|acad)[A-Za-z0-9_]+|UF_[A-Za-z0-9_]+)\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex NxOpenCallRegex = new Regex(
            @"\bNXOpen::(?<cls>[A-Za-z_]\w*)(?:::|\s*\.|\s*->)", RegexOptions.Compiled);

        private static readonly HashSet<string> Keywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "for", "while", "switch", "return", "sizeof", "catch", "throw", "new", "delete",
            "else", "do", "case", "default", "try", "operator", "typedef", "using", "namespace",
            "class", "struct", "union", "enum", "template", "typename", "const", "static", "virtual",
            "public", "private", "protected", "explicit", "inline", "friend", "extern", "void",
            "defined", "decltype", "noexcept", "static_assert", "alignas", "alignof"
        };

        /// <summary>去掉注释与字符串字面量（保持字符位置不变，用空格填充）。</summary>
        public static string MaskCode(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            char[] buf = text.ToCharArray();
            int i = 0;
            int n = buf.Length;
            while (i < n)
            {
                char c = buf[i];
                if (c == '/' && i + 1 < n && buf[i + 1] == '/')
                {
                    while (i < n && buf[i] != '\n')
                    {
                        buf[i] = ' ';
                        i++;
                    }
                    continue;
                }
                if (c == '/' && i + 1 < n && buf[i + 1] == '*')
                {
                    buf[i] = ' ';
                    buf[i + 1] = ' ';
                    i += 2;
                    while (i + 1 < n && !(buf[i] == '*' && buf[i + 1] == '/'))
                    {
                        if (buf[i] != '\n')
                        {
                            buf[i] = ' ';
                        }
                        i++;
                    }
                    if (i + 1 < n)
                    {
                        buf[i] = ' ';
                        buf[i + 1] = ' ';
                        i += 2;
                    }
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    char quote = c;
                    buf[i] = ' ';
                    i++;
                    while (i < n && buf[i] != quote)
                    {
                        if (buf[i] == '\\' && i + 1 < n)
                        {
                            buf[i] = ' ';
                            i++;
                        }
                        if (i < n && buf[i] != '\n')
                        {
                            buf[i] = ' ';
                        }
                        i++;
                    }
                    if (i < n)
                    {
                        buf[i] = ' ';
                        i++;
                    }
                    continue;
                }
                i++;
            }
            return new string(buf);
        }

        /// <summary>当前偏移所在行号（1 起）。</summary>
        public static int LineOf(string text, int offset)
        {
            if (string.IsNullOrEmpty(text) || offset <= 0)
            {
                return 1;
            }
            int line = 1;
            int max = Math.Min(offset, text.Length);
            for (int i = 0; i < max; i++)
            {
                if (text[i] == '\n')
                {
                    line++;
                }
            }
            return line;
        }

        private static int ColumnOf(string text, int offset)
        {
            if (string.IsNullOrEmpty(text) || offset <= 0)
            {
                return 1;
            }
            int last = text.LastIndexOf('\n', Math.Min(offset, text.Length) - 1);
            return offset - last;
        }

        /// <summary>识别文件里的函数/类/宏，用于大纲。</summary>
        public static List<CppSymbol> GetSymbols(string text)
        {
            List<CppSymbol> list = new List<CppSymbol>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }
            string masked = MaskCode(text);
            string[] lines = masked.Split('\n');
            string owner = null;
            int depth = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                Match cls = ClassRegex.Match(line);
                if (cls.Success)
                {
                    string name = cls.Groups["name"].Value;
                    list.Add(new CppSymbol
                    {
                        Name = name,
                        Kind = cls.Groups["kind"].Value.StartsWith("enum") ? "enum" : cls.Groups["kind"].Value,
                        Line = i + 1,
                        Column = Math.Max(1, line.IndexOf(name, StringComparison.Ordinal) + 1),
                        Signature = line.Trim()
                    });
                    owner = name;
                }

                Match macro = MacroRegex.Match(line);
                if (macro.Success)
                {
                    list.Add(new CppSymbol
                    {
                        Name = macro.Groups["name"].Value,
                        Kind = "macro",
                        Line = i + 1,
                        Column = Math.Max(1, line.IndexOf('#') + 1),
                        Signature = line.Trim()
                    });
                }

                Match fn = FuncDefRegex.Match(line);
                if (fn.Success)
                {
                    string name = fn.Groups["name"].Value;
                    if (!Keywords.Contains(name))
                    {
                        list.Add(new CppSymbol
                        {
                            Name = name,
                            Kind = "function",
                            Owner = fn.Groups["owner"].Success ? fn.Groups["owner"].Value : null,
                            Line = i + 1,
                            Column = Math.Max(1, line.IndexOf(name, StringComparison.Ordinal) + 1),
                            Signature = line.Trim()
                        });
                    }
                }
                else
                {
                    Match sig = FuncSigRegex.Match(line);
                    if (!sig.Success)
                    {
                        sig = BareSigRegex.Match(line);
                    }
                    if (sig.Success && sig.Groups["name"].Success)
                    {
                        string name = sig.Groups["name"].Value;
                        string tail = sig.Groups["tail"].Value;
                        bool isDefinition = tail == "{" || (tail.Length == 0 && NextCodeLineIsBrace(lines, i));
                        if (isDefinition && !Keywords.Contains(name))
                        {
                            list.Add(new CppSymbol
                            {
                                Name = name,
                                Kind = "function",
                                Owner = sig.Groups["owner"].Success ? sig.Groups["owner"].Value : null,
                                Line = i + 1,
                                Column = Math.Max(1, line.IndexOf(name, StringComparison.Ordinal) + 1),
                                Signature = line.Trim()
                            });
                        }
                    }
                }

                foreach (char c in line)
                {
                    if (c == '{')
                    {
                        depth++;
                    }
                    else if (c == '}')
                    {
                        depth--;
                        if (depth <= 0)
                        {
                            depth = 0;
                            owner = null;
                        }
                    }
                }
            }
            return list;
        }

        /// <summary>下一行非空内容是不是以 '{' 开头（跨行定义的函数）。</summary>
        private static bool NextCodeLineIsBrace(string[] lines, int index)
        {
            for (int i = index + 1; i < lines.Length && i <= index + 4; i++)
            {
                string next = lines[i].Trim();
                if (next.Length == 0)
                {
                    continue;
                }
                return next.StartsWith("{", StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>识别入口点：ObjectARX / NX Open 应用的启动入口。</summary>
        public static string DetectEntryKind(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            if (Regex.IsMatch(text, @"\bacrxEntryPoint\s*\("))
            {
                return "ObjectARX (acrxEntryPoint)";
            }
            if (Regex.IsMatch(text, @"\bufusr\s*\(|\bUF_USR\b|extern\s+""C""\s+\w+\s+ufusr", RegexOptions.IgnoreCase))
            {
                return "NX Open (ufusr)";
            }
            if (Regex.IsMatch(text, @"\bufsta\s*\(", RegexOptions.IgnoreCase))
            {
                return "NX Open (ufsta)";
            }
            if (Regex.IsMatch(text, @"NXOpen::Session|NXOpen::Part\b"))
            {
                return "NX Open C++ (Session/Part)";
            }
            return null;
        }

        /// <summary>诊断：括号、注释、未知 API、缺 include。</summary>
        public static List<CppDiagnostic> GetDiagnostics(string text, string filePath = null)
        {
            List<CppDiagnostic> list = new List<CppDiagnostic>();
            if (string.IsNullOrEmpty(text))
            {
                return list;
            }

            // 注释是否闭合
            bool inBlock = false;
            int openLine = 0;
            string[] rawLines = text.Split('\n');
            for (int i = 0; i < rawLines.Length; i++)
            {
                string line = rawLines[i];
                int idx = 0;
                while (true)
                {
                    if (!inBlock)
                    {
                        int s = line.IndexOf("/*", idx, StringComparison.Ordinal);
                        int l = line.IndexOf("//", idx, StringComparison.Ordinal);
                        if (s >= 0 && (l < 0 || s < l))
                        {
                            inBlock = true;
                            openLine = i + 1;
                            idx = s + 2;
                            continue;
                        }
                        break;
                    }
                    int e = line.IndexOf("*/", idx, StringComparison.Ordinal);
                    if (e < 0)
                    {
                        break;
                    }
                    inBlock = false;
                    idx = e + 2;
                }
            }
            if (inBlock)
            {
                list.Add(new CppDiagnostic
                {
                    Message = "块注释没有闭合（缺少 */）",
                    Line = openLine,
                    Column = 1,
                    Code = "C1001",
                    IsError = true
                });
            }

            string masked = MaskCode(text);
            // 括号配对（忽略预处理行里的 <>）
            Stack<KeyValuePair<char, int>> stack = new Stack<KeyValuePair<char, int>>();
            for (int i = 0; i < masked.Length; i++)
            {
                char c = masked[i];
                if (c == '(' || c == '{' || c == '[')
                {
                    stack.Push(new KeyValuePair<char, int>(c, i));
                }
                else if (c == ')' || c == '}' || c == ']')
                {
                    char want = c == ')' ? '(' : c == '}' ? '{' : '[';
                    if (stack.Count == 0)
                    {
                        list.Add(new CppDiagnostic
                        {
                            Message = "多余的右括号 '" + c + "'",
                            Line = LineOf(masked, i),
                            Column = ColumnOf(masked, i),
                            Code = "C1002",
                            IsError = true
                        });
                    }
                    else
                    {
                        KeyValuePair<char, int> top = stack.Pop();
                        if (top.Key != want)
                        {
                            list.Add(new CppDiagnostic
                            {
                                Message = "括号不匹配：'" + top.Key + "' 与 '" + c + "'",
                                Line = LineOf(masked, i),
                                Column = ColumnOf(masked, i),
                                Code = "C1003",
                                IsError = true
                            });
                        }
                    }
                }
            }
            while (stack.Count > 0)
            {
                KeyValuePair<char, int> top = stack.Pop();
                list.Add(new CppDiagnostic
                {
                    Message = "括号 '" + top.Key + "' 没有闭合",
                    Line = LineOf(masked, top.Value),
                    Column = ColumnOf(masked, top.Value),
                    Code = "C1004",
                    IsError = true
                });
                if (list.Count > 40)
                {
                    break;
                }
            }

            // API 校验：库里有 = 已知；库里没有且不是本文件定义的函数 = 拼错或没包含头文件
            HashSet<string> localDefs = new HashSet<string>(
                GetSymbols(text).Where(s => s.Kind == "function").Select(s => s.Name),
                StringComparer.OrdinalIgnoreCase);
            HashSet<string> reported = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CppApiCatalog catalog = CppApiCatalog.Instance;
            bool catalogReady = catalog.IsLoaded;
            if (catalogReady)
            {
                foreach (Match m in ApiCallRegex.Matches(masked))
                {
                    string name = m.Groups["name"].Value;
                    if (localDefs.Contains(name) || !reported.Add(name))
                    {
                        continue;
                    }
                    if (!catalog.Contains(name))
                    {
                        list.Add(new CppDiagnostic
                        {
                            Message = "未知 API '" + name + "'：SDK 索引里没有这个名字，检查拼写或对应的 include",
                            Line = LineOf(masked, m.Index),
                            Column = ColumnOf(masked, m.Index),
                            Code = "C2001",
                            IsError = false
                        });
                    }
                }
            }

            // 缺 include 提示
            bool hasInclude = Regex.IsMatch(masked, @"#\s*include");
            if (hasInclude)
            {
                bool usesArx = Regex.IsMatch(masked, @"\b(aced|acut|acdb|acrx|acad)[A-Za-z0-9_]+\s*\(") ||
                               Regex.IsMatch(masked, @"\bAcDb[A-Za-z0-9_]+");
                bool usesUf = Regex.IsMatch(masked, @"\bUF_[A-Za-z0-9_]+\s*\(");
                bool usesNxOpen = masked.IndexOf("NXOpen::", StringComparison.Ordinal) >= 0;
                if (usesArx && !Regex.IsMatch(masked, @"#\s*include\s*[<""][^>""]*(aced|acdb|acrx|rxregsvc|rxapi|adslib)"))
                {
                    list.Add(new CppDiagnostic
                    {
                        Message = "用到了 ObjectARX 全局函数/类，但没有包含 ARX 头文件（如 <aced.h>、<acdb.h>、<rxregsvc.h>）",
                        Line = 1,
                        Column = 1,
                        Code = "ARX1001",
                        IsError = false
                    });
                }
                if (usesUf && !Regex.IsMatch(masked, @"#\s*include\s*[<""]uf"))
                {
                    list.Add(new CppDiagnostic
                    {
                        Message = "用到了 UF_* 函数，但没有 #include <uf.h>（配套 uf_*.h）",
                        Line = 1,
                        Column = 1,
                        Code = "NX1001",
                        IsError = false
                    });
                }
                if (usesNxOpen && !Regex.IsMatch(masked, @"#\s*include\s*[<""]NXOpen"))
                {
                    list.Add(new CppDiagnostic
                    {
                        Message = "用到了 NXOpen:: 命名空间，但没有包含 NXOpen 头文件",
                        Line = 1,
                        Column = 1,
                        Code = "NX1002",
                        IsError = false
                    });
                }
            }
            return list;
        }

        /// <summary>当前文件用到的 ARX / UF / NXOpen API 清单（给"API 使用报告"）。</summary>
        public static string ApiUsageReport(string text, string filePath = null)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("C++ / CAD 二次开发 API 使用报告");
            sb.AppendLine("文件：" + (filePath ?? "(未保存)"));
            string entry = DetectEntryKind(text);
            sb.AppendLine("入口点：" + (entry ?? "未识别（普通源文件）"));
            sb.AppendLine();

            CppApiCatalog catalog = CppApiCatalog.Instance;
            CppApiStatus st = catalog.Status;
            sb.AppendLine(st.ToText());
            sb.AppendLine();

            List<string> known;
            List<string> unknown;
            catalog.AnalyzeUsage(text, out known, out unknown);

            sb.AppendLine("用到 API：" + (known.Count + unknown.Count) + " 个（已知 " + known.Count + "，未知 " + unknown.Count + "）");
            if (known.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[已知]");
                foreach (string name in known.OrderBy(x => x))
                {
                    IReadOnlyList<CppApiSymbol> hit = catalog.Search(name, 1);
                    CppApiSymbol s = hit.Count > 0 ? hit[0] : null;
                    sb.AppendLine("  " + name + (s != null ? "   ← " + s.CategoryText + " · " + s.Header : ""));
                }
            }
            if (unknown.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[未知]（拼写错误、或 SDK 版本差异）");
                foreach (string name in unknown.OrderBy(x => x))
                {
                    sb.AppendLine("  " + name);
                }
            }

            List<CppSymbol> syms = GetSymbols(text);
            if (syms.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("[本文件结构] " + syms.Count + " 项");
                foreach (CppSymbol s in syms.Take(60))
                {
                    sb.AppendLine("  " + s.Kind.PadRight(9) + " " + s.Display + "   (行 " + s.Line + ")");
                }
            }
            return sb.ToString();
        }

        /// <summary>取偏移处标识符。</summary>
        public static string SymbolAt(string text, int offset)
        {
            if (string.IsNullOrEmpty(text) || offset < 0 || offset > text.Length)
            {
                return null;
            }
            int start = offset;
            if (start == text.Length)
            {
                start--;
            }
            while (start > 0 && IsIdentChar(text[start - 1]))
            {
                start--;
            }
            int end = offset;
            while (end < text.Length && IsIdentChar(text[end]))
            {
                end++;
            }
            if (end <= start)
            {
                return null;
            }
            string word = text.Substring(start, end - start);
            // 支持 acedXxx / AcDbXxx / NXOpen::Xxx 中段
            return word;
        }

        private static bool IsIdentChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_' || c == ':';
        }

        /// <summary>悬停文本：SDK API 优先，其次本文件定义。</summary>
        public static string HoverAt(string text, int offset, string filePath = null)
        {
            string word = SymbolAt(text, offset);
            if (string.IsNullOrEmpty(word))
            {
                return null;
            }
            word = word.Trim(':');
            string sdk = CppApiCatalog.Instance.Hover(word);
            if (!string.IsNullOrEmpty(sdk))
            {
                return sdk;
            }
            CppSymbol local = GetSymbols(text).FirstOrDefault(s =>
                string.Equals(s.Name, word, StringComparison.OrdinalIgnoreCase));
            if (local != null)
            {
                return local.Kind + " " + local.Display + "\n// 本文件第 " + local.Line + " 行";
            }
            return null;
        }

        /// <summary>在工程目录里找符号定义（函数/类/宏）。返回 (文件, 行)。</summary>
        public static Tuple<string, int> FindDefinition(string directory, string symbol)
        {
            if (string.IsNullOrEmpty(directory) || string.IsNullOrEmpty(symbol) || !Directory.Exists(directory))
            {
                return null;
            }
            string pattern = @"\b" + Regex.Escape(symbol) + @"\s*\(";
            int scanned = 0;
            foreach (string file in EnumerateSources(directory))
            {
                if (scanned++ > 800)
                {
                    break;
                }
                try
                {
                    string[] lines = File.ReadAllLines(file);
                    for (int i = 0; i < lines.Length; i++)
                    {
                        if (Regex.IsMatch(lines[i], pattern))
                        {
                            // 只认带 { 或声明末尾分号且像定义的
                            if (lines[i].TrimEnd().EndsWith("{", StringComparison.Ordinal) || i + 1 < lines.Length)
                            {
                                return Tuple.Create(file, i + 1);
                            }
                        }
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        public static IEnumerable<string> EnumerateSources(string directory)
        {
            HashSet<string> exts = new HashSet<string>(SourceExtensions, StringComparer.OrdinalIgnoreCase);
            Stack<string> stack = new Stack<string>();
            stack.Push(directory);
            int guard = 0;
            while (stack.Count > 0 && guard++ < 5000)
            {
                string dir = stack.Pop();
                string[] files;
                string[] dirs;
                try
                {
                    files = Directory.GetFiles(dir);
                    dirs = Directory.GetDirectories(dir);
                }
                catch
                {
                    continue;
                }
                foreach (string f in files)
                {
                    if (exts.Contains(Path.GetExtension(f)))
                    {
                        yield return f;
                    }
                }
                foreach (string d in dirs)
                {
                    string name = Path.GetFileName(d);
                    if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("obj", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals(".vs", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    stack.Push(d);
                }
            }
        }

        public static bool IsCppFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path);
            return SourceExtensions.Any(e => string.Equals(e, ext, StringComparison.OrdinalIgnoreCase));
        }
    }
}
