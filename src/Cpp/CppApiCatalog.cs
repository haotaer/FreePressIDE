using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Cpp
{
    /// <summary>API 来源分类。</summary>
    public enum CppApiCategory
    {
        ObjectArx,
        Uf,       // NX Open C（UF_*）
        NxOpen    // NX Open C++
    }

    /// <summary>一条 API 符号：函数 / 类方法 / 类 / 宏。</summary>
    public sealed class CppApiSymbol
    {
        public string Name;
        public string Kind;          // function / method / class / macro
        public string ReturnType;
        public string Parameters;
        public string Owner;         // 所属类
        public string Header;        // 头文件名
        public CppApiCategory Category;

        public string Signature
        {
            get
            {
                if (Kind == "macro")
                {
                    return string.IsNullOrEmpty(Parameters) ? ("#define " + Name) : Parameters;
                }
                StringBuilder sb = new StringBuilder();
                if (!string.IsNullOrEmpty(ReturnType))
                {
                    sb.Append(ReturnType).Append(' ');
                }
                if (!string.IsNullOrEmpty(Owner))
                {
                    sb.Append(Owner).Append("::");
                }
                sb.Append(Name).Append('(').Append(Parameters ?? string.Empty).Append(')');
                return sb.ToString();
            }
        }

        public string CategoryText
        {
            get
            {
                switch (Category)
                {
                    case CppApiCategory.ObjectArx: return "ObjectARX";
                    case CppApiCategory.Uf: return "NX Open C (UF)";
                    default: return "NX Open C++";
                }
            }
        }
    }

    /// <summary>索引装载状态。</summary>
    public sealed class CppApiStatus
    {
        public bool Loaded;
        public bool Scanning;
        public string Error;
        public string ObjectArxRoot;
        public string NxRoot;
        public int ArxCount;
        public int UfCount;
        public int NxOpenCount;
        public long ElapsedMs;
        public bool FromCache;

        public string ToText()
        {
            if (Scanning)
            {
                return "C++ API 索引：正在扫描 SDK …";
            }
            if (!string.IsNullOrEmpty(Error))
            {
                return "C++ API 索引失败：" + Error;
            }
            if (!Loaded)
            {
                return "C++ API 索引：未装载";
            }
            return string.Format(
                "C++ API 索引：{0} 条（ObjectARX {1} · UF {2} · NXOpen {3}）{4}，用时 {5} ms",
                ArxCount + UfCount + NxOpenCount, ArxCount, UfCount, NxOpenCount,
                FromCache ? "（缓存）" : "（新扫描）", ElapsedMs);
        }
    }

    /// <summary>
    /// ObjectARX / NX Open(UF,C++) 的头文件 API 索引。
    /// 直接从本机 SDK 头文件扫描生成，不依赖手写清单，所以函数签名、参数、所属类都是真值。
    /// 结果缓存为 TSV，SDK 路径或时间戳变化才重扫。
    /// </summary>
    public sealed class CppApiCatalog
    {
        private const string CacheVersion = "v4";

        private static readonly Lazy<CppApiCatalog> LazyInstance =
            new Lazy<CppApiCatalog>(() => new CppApiCatalog(), LazyThreadSafetyMode.ExecutionAndPublication);

        public static CppApiCatalog Instance
        {
            get { return LazyInstance.Value; }
        }

        private readonly object _gate = new object();
        private List<CppApiSymbol> _symbols;
        private Dictionary<string, List<CppApiSymbol>> _byName;
        private readonly List<string> _names = new List<string>();
        private CppApiStatus _status = new CppApiStatus();

        public string ObjectArxRoot { get; private set; }
        public string UgOpenDir { get; private set; }
        public string NxOpenDir { get; private set; }
        public string NxRoot { get; private set; }

        // ARX 里值得索引的标识符前缀：acad/aced/acut/acdb/acrx 全局函数，AcDb/AcRx/AcGe… 类
        private static readonly string[] ArxPrefixes =
        {
            "aced", "acut", "acdb", "acrx", "acad", "acDmm", "acgs", "acgsSet",
            "AcDb", "AcRx", "AcAp", "AcGe", "AcGi", "AcEd", "AcCm", "AcBr", "AcGs", "AcLy", "AcPl", "AcSt", "AcTc", "AcDb"
        };

        private static readonly Regex DeclRegex = new Regex(
            @"^\s*(?:(?:extern\s*""C""|virtual|static|inline|explicit|constexpr|friend)\s+)*" +
            @"(?<ret>[A-Za-z_][\w:<>,\*&\[\]\s]*?)\s*(?<name>[A-Za-z_]\w*)\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex ClassRegex = new Regex(
            @"^\s*class\s+(?:[A-Z0-9_]+(?:PORT|EXPORT)\s+)*(?<name>Ac\w+)\s*(?::|\{|$)",
            RegexOptions.Compiled);

        private static readonly Regex MacroRegex = new Regex(
            @"^\s*#\s*define\s+(?<name>[A-Za-z_]\w*)\b",
            RegexOptions.Compiled);

        private static readonly Regex UfDeclRegex = new Regex(
            @"^\s*extern\s+UFUNEXPORT\s+(?<ret>[\w\s\*&]+?)\s+(?<name>UF_[A-Za-z0-9_]+)\s*\(",
            RegexOptions.Compiled);

        private static readonly Regex NxClassRegex = new Regex(
            @"^\s*class\s+(?:NXOPENCPP\w*EXPORT\s+)?(?<name>[A-Za-z_]\w*)\s*(?::|$)",
            RegexOptions.Compiled);

        private static readonly HashSet<string> CppKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "if", "for", "while", "switch", "return", "sizeof", "catch", "throw", "new", "delete",
            "else", "do", "case", "default", "try", "operator", "typedef", "using", "namespace",
            "class", "struct", "union", "enum", "template", "typename", "const", "static", "virtual",
            "public", "private", "protected", "explicit", "inline", "friend", "extern", "void",
            "defined", "decltype", "noexcept", "alignas", "alignof", "static_assert"
        };

        public CppApiStatus Status
        {
            get
            {
                lock (_gate)
                {
                    _status.ObjectArxRoot = ObjectArxRoot;
                    _status.NxRoot = NxRoot;
                    return _status;
                }
            }
        }

        public bool IsLoaded
        {
            get { lock (_gate) { return _symbols != null; } }
        }

        public int Count
        {
            get { lock (_gate) { return _symbols == null ? 0 : _symbols.Count; } }
        }

        public string CacheFile
        {
            get
            {
                string dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FreePressIde", "cppapi");
                return Path.Combine(dir, "cpp-api-" + CacheVersion + ".tsv");
            }
        }

        /// <summary>同步确保已装载（首次会扫描，可能 3-10 秒）。</summary>
        public CppApiStatus EnsureLoaded(Action<string> progress = null)
        {
            lock (_gate)
            {
                if (_symbols != null)
                {
                    return _status;
                }
            }
            return Load(progress);
        }

        /// <summary>后台装载，UI 不卡。</summary>
        public Task<CppApiStatus> EnsureLoadedAsync(Action<CppApiStatus> done = null)
        {
            return Task.Run(() =>
            {
                CppApiStatus st = EnsureLoaded();
                if (done != null)
                {
                    done(st);
                }
                return st;
            });
        }

        public CppApiStatus Load(Action<string> progress = null)
        {
            lock (_gate)
            {
                if (_symbols != null)
                {
                    return _status;
                }
                _status = new CppApiStatus { Scanning = true };
            }

            DateTime started = DateTime.UtcNow;
            try
            {
                DetectSdkRoots();
                string stamp = BuildStamp();
                List<CppApiSymbol> cached = TryLoadCache(stamp);
                bool fromCache = cached != null;
                if (cached == null)
                {
                    cached = new List<CppApiSymbol>(200000);
                    ScanAll(cached, progress);
                    TrySaveCache(stamp, cached);
                }

                Dictionary<string, List<CppApiSymbol>> map =
                    new Dictionary<string, List<CppApiSymbol>>(StringComparer.OrdinalIgnoreCase);
                List<string> names = new List<string>();
                foreach (CppApiSymbol s in cached)
                {
                    List<CppApiSymbol> bucket;
                    if (!map.TryGetValue(s.Name, out bucket))
                    {
                        bucket = new List<CppApiSymbol>(1);
                        map[s.Name] = bucket;
                        names.Add(s.Name);
                    }
                    bucket.Add(s);
                }

                CppApiStatus st;
                lock (_gate)
                {
                    _symbols = cached;
                    _byName = map;
                    _names.Clear();
                    _names.AddRange(names);
                    _status = new CppApiStatus
                    {
                        Loaded = true,
                        Scanning = false,
                        ObjectArxRoot = ObjectArxRoot,
                        NxRoot = NxRoot,
                        ArxCount = cached.Count(s => s.Category == CppApiCategory.ObjectArx),
                        UfCount = cached.Count(s => s.Category == CppApiCategory.Uf),
                        NxOpenCount = cached.Count(s => s.Category == CppApiCategory.NxOpen),
                        ElapsedMs = (long)(DateTime.UtcNow - started).TotalMilliseconds,
                        FromCache = fromCache
                    };
                    st = _status;
                }
                return st;
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    _status = new CppApiStatus { Error = ex.Message, ObjectArxRoot = ObjectArxRoot, NxRoot = NxRoot };
                    return _status;
                }
            }
        }

        /// <summary>强制重扫（忽略缓存）。</summary>
        public CppApiStatus Rebuild(Action<string> progress = null)
        {
            lock (_gate)
            {
                _symbols = null;
                _byName = null;
                _names.Clear();
                _status = new CppApiStatus();
            }
            try
            {
                if (File.Exists(CacheFile))
                {
                    File.Delete(CacheFile);
                }
            }
            catch
            {
            }
            return Load(progress);
        }

        // ---------------- 查询 ----------------

        public IReadOnlyList<CppApiSymbol> Search(string name, int limit = 20)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return new List<CppApiSymbol>();
            }
            EnsureLoaded();
            List<CppApiSymbol> result = new List<CppApiSymbol>();
            lock (_gate)
            {
                if (_byName == null)
                {
                    return result;
                }
                List<CppApiSymbol> exact;
                if (_byName.TryGetValue(name.Trim(), out exact))
                {
                    result.AddRange(exact);
                }
                else
                {
                    foreach (string key in _names)
                    {
                        if (key.IndexOf(name.Trim(), StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            result.AddRange(_byName[key]);
                            if (result.Count >= limit)
                            {
                                break;
                            }
                        }
                    }
                }
            }
            return result.OrderBy(s => s.Kind == "class" ? 1 : 0).Take(limit).ToList();
        }

        public bool Contains(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            EnsureLoaded();
            lock (_gate)
            {
                return _byName != null && _byName.ContainsKey(name);
            }
        }

        /// <summary>补全候选：前缀匹配的 API 名字（去重）。</summary>
        public List<CppApiSymbol> Complete(string prefix, int limit = 300)
        {
            EnsureLoaded();
            List<CppApiSymbol> result = new List<CppApiSymbol>();
            lock (_gate)
            {
                if (_byName == null)
                {
                    return result;
                }
                if (string.IsNullOrEmpty(prefix))
                {
                    // 空前缀只给高频入口，避免一次吐十万条
                    string[] hot =
                    {
                        "acedRegCmds", "acedGetPoint", "acedGetString", "acutPrintf", "acrxEntryPoint",
                        "acdbEntGet", "UF_initialize", "UF_MODL_create_block1", "UF_MODL_create_cylinder",
                        "UF_terminate", "NXOpen_Session"
                    };
                    foreach (string h in hot)
                    {
                        List<CppApiSymbol> b;
                        if (_byName.TryGetValue(h, out b))
                        {
                            result.AddRange(b.Take(2));
                        }
                    }
                    return result;
                }
                foreach (string key in _names)
                {
                    if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        result.AddRange(_byName[key].Take(2));
                        if (result.Count >= limit)
                        {
                            break;
                        }
                    }
                }
            }
            return result.Take(limit).ToList();
        }

        /// <summary>悬停提示：签名 + 头文件 + 分类。</summary>
        public string Hover(string name)
        {
            IReadOnlyList<CppApiSymbol> list = Search(name, 6);
            if (list.Count == 0)
            {
                return null;
            }
            StringBuilder sb = new StringBuilder();
            int i = 0;
            foreach (CppApiSymbol s in list)
            {
                if (i++ > 0)
                {
                    sb.AppendLine();
                }
                sb.AppendLine(s.Signature);
                sb.Append("// ").Append(s.CategoryText);
                if (!string.IsNullOrEmpty(s.Kind))
                {
                    sb.Append(" · ").Append(s.Kind);
                }
                if (!string.IsNullOrEmpty(s.Header))
                {
                    sb.Append(" · ").Append(s.Header);
                }
            }
            return sb.ToString();
        }

        /// <summary>把源码里出现的 ARX / UF / NXOpen 标识符分成"已知/未知"。</summary>
        public void AnalyzeUsage(string source, out List<string> known, out List<string> unknown)
        {
            known = new List<string>();
            unknown = new List<string>();
            if (string.IsNullOrEmpty(source))
            {
                return;
            }
            EnsureLoaded();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(source, @"\b(?:aced|acut|acdb|acrx|UF_|NXOpen_)[A-Za-z0-9_]+\b"))
            {
                string id = m.Value;
                if (!seen.Add(id))
                {
                    continue;
                }
                if (Contains(id))
                {
                    known.Add(id);
                }
                else
                {
                    unknown.Add(id);
                }
            }
        }

        // ---------------- SDK 探测 ----------------

        private void DetectSdkRoots()
        {
            ObjectArxRoot = DetectObjectArxRoot();
            NxRoot = DetectNxRoot();
            UgOpenDir = null;
            NxOpenDir = null;
            if (!string.IsNullOrEmpty(NxRoot))
            {
                string ugopen = Path.Combine(NxRoot, "UGOPEN");
                if (Directory.Exists(ugopen))
                {
                    UgOpenDir = ugopen;
                    string nxopen = Path.Combine(ugopen, "NXOpen");
                    if (Directory.Exists(nxopen))
                    {
                        NxOpenDir = nxopen;
                    }
                }
            }
        }

        /// <summary>ObjectARX SDK 根：环境变量 → D:/C: 常见目录 → 自动挑版本号最大的。</summary>
        public static string DetectObjectArxRoot()
        {
            List<string> candidates = new List<string>();
            string env = Environment.GetEnvironmentVariable("ObjectArxRoot");
            if (!string.IsNullOrEmpty(env))
            {
                candidates.Add(env);
            }
            foreach (string drive in new[] { "D:", "C:", "E:" })
            {
                candidates.Add(Path.Combine(drive + "\\", "ObjectARX"));
            }
            foreach (string parent in candidates.Where(Directory.Exists).ToList())
            {
                // 父目录本身可能是 SDK（含 inc），否则挑子目录里版本最高的
                if (Directory.Exists(Path.Combine(parent, "inc")))
                {
                    return parent;
                }
                string best = Directory.GetDirectories(parent)
                    .Where(d => Directory.Exists(Path.Combine(d, "inc")))
                    .OrderByDescending(d => d, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();
                if (best != null)
                {
                    return best;
                }
            }
            return null;
        }

        /// <summary>NX 根：环境变量 UGII_BASE_DIR → Siemens/NX* 里版本号最大的。</summary>
        public static string DetectNxRoot()
        {
            string env = Environment.GetEnvironmentVariable("UGII_BASE_DIR");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "UGOPEN")))
            {
                return env;
            }
            List<string> found = new List<string>();
            foreach (string drive in new[] { "D:", "C:", "E:" })
            {
                foreach (string vendor in new[] { "Siemens", "UGS" })
                {
                    string root = Path.Combine(drive + "\\", "Program Files", vendor);
                    if (!Directory.Exists(root))
                    {
                        continue;
                    }
                    found.AddRange(Directory.GetDirectories(root)
                        .Where(d => Directory.Exists(Path.Combine(d, "UGOPEN"))));
                }
            }
            // 跨盘统一按版本号取最大：C 盘的 NX 8.0 不能因为盘符靠前就压过 D 盘的 NX2406
            return found
                .OrderByDescending(d => VersionKey(Path.GetFileName(d)))
                .FirstOrDefault();
        }

        private static long VersionKey(string name)
        {
            long v = 0;
            foreach (char c in (name ?? string.Empty))
            {
                if (char.IsDigit(c))
                {
                    v = v * 10 + (c - '0');
                }
            }
            return v;
        }

        // ---------------- 扫描 ----------------

        private void ScanAll(List<CppApiSymbol> list, Action<string> progress)
        {
            if (!string.IsNullOrEmpty(ObjectArxRoot))
            {
                string inc = Path.Combine(ObjectArxRoot, "inc");
                if (!Directory.Exists(inc))
                {
                    inc = Path.Combine(ObjectArxRoot, "inc-x64");
                }
                if (Directory.Exists(inc))
                {
                    if (progress != null) progress("扫描 ObjectARX 头文件…");
                    ScanObjectArx(inc, list);
                }
            }
            if (!string.IsNullOrEmpty(UgOpenDir))
            {
                if (progress != null) progress("扫描 NX Open C（UF）头文件…");
                ScanUf(UgOpenDir, list);
                if (!string.IsNullOrEmpty(NxOpenDir))
                {
                    if (progress != null) progress("扫描 NX Open C++ 头文件…");
                    ScanNxOpen(NxOpenDir, list);
                }
            }
        }

        private static bool HasArxPrefix(string name)
        {
            foreach (string p in ArxPrefixes)
            {
                if (name.StartsWith(p, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }

        private void ScanObjectArx(string incDir, List<CppApiSymbol> list)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(incDir, "*.h", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return;
            }
            foreach (string file in files)
            {
                string header = Path.GetFileName(file);
                string[] lines;
                try
                {
                    lines = File.ReadAllLines(file);
                }
                catch
                {
                    continue;
                }
                string owner = null;
                bool inBlockComment = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = StripLine(lines[i], ref inBlockComment);
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0)
                    {
                        continue;
                    }

                    if (!string.IsNullOrEmpty(owner) && (trimmed.StartsWith("};") || trimmed == "}"))
                    {
                        owner = null;
                        continue;
                    }

                    Match cls = ClassRegex.Match(trimmed);
                    if (cls.Success)
                    {
                        owner = cls.Groups["name"].Value;
                        list.Add(new CppApiSymbol
                        {
                            Name = owner,
                            Kind = "class",
                            Header = header,
                            Category = CppApiCategory.ObjectArx
                        });
                        continue;
                    }

                    Match macro = MacroRegex.Match(trimmed);
                    if (macro.Success && HasArxPrefix(macro.Groups["name"].Value))
                    {
                        // 宏常带反斜杠续行（acedRegCmds 就是），把整段拼起来才看得懂
                        string body = trimmed;
                        while (body.TrimEnd().EndsWith("\\", StringComparison.Ordinal) &&
                               i + 1 < lines.Length && body.Length < 320)
                        {
                            body = body.TrimEnd().TrimEnd('\\');
                            i++;
                            body += " " + StripLine(lines[i], ref inBlockComment).Trim();
                        }
                        list.Add(new CppApiSymbol
                        {
                            Name = macro.Groups["name"].Value,
                            Kind = "macro",
                            ReturnType = "#define",
                            Parameters = Clamp(Regex.Replace(body, @"\s+", " "), 220),
                            Owner = owner,
                            Header = header,
                            Category = CppApiCategory.ObjectArx
                        });
                        continue;
                    }

                    Match decl = DeclRegex.Match(trimmed);
                    if (!decl.Success)
                    {
                        continue;
                    }
                    string name = decl.Groups["name"].Value;
                    if (CppKeywords.Contains(name))
                    {
                        continue;
                    }
                    if (!HasArxPrefix(name))
                    {
                        continue;
                    }
                    string pars = ReadParams(lines, ref i, line, ref inBlockComment);
                    list.Add(new CppApiSymbol
                    {
                        Name = name,
                        Kind = string.IsNullOrEmpty(owner) ? "function" : "method",
                        ReturnType = Normalize(decl.Groups["ret"].Value),
                        Parameters = pars,
                        Owner = owner,
                        Header = header,
                        Category = CppApiCategory.ObjectArx
                    });
                }
            }
        }

        private void ScanUf(string ugopenDir, List<CppApiSymbol> list)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(ugopenDir, "uf*.h", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return;
            }
            foreach (string file in files)
            {
                string header = Path.GetFileName(file);
                string[] lines;
                try
                {
                    lines = File.ReadAllLines(file);
                }
                catch
                {
                    continue;
                }
                bool inBlockComment = false;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = StripLine(lines[i], ref inBlockComment);
                    Match m = UfDeclRegex.Match(line);
                    if (!m.Success)
                    {
                        continue;
                    }
                    string pars = ReadParams(lines, ref i, line, ref inBlockComment);
                    list.Add(new CppApiSymbol
                    {
                        Name = m.Groups["name"].Value,
                        Kind = "function",
                        ReturnType = Normalize(m.Groups["ret"].Value),
                        Parameters = pars,
                        Header = header,
                        Category = CppApiCategory.Uf
                    });
                }
            }
        }

        private void ScanNxOpen(string nxopenDir, List<CppApiSymbol> list)
        {
            string[] files;
            try
            {
                files = Directory.GetFiles(nxopenDir, "*.hxx", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return;
            }
            foreach (string file in files)
            {
                string header = Path.GetFileName(file);
                string owner = null;
                int methodsInFile = 0;
                IEnumerable<string> lines;
                try
                {
                    lines = File.ReadLines(file);
                }
                catch
                {
                    continue;
                }
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("//"))
                    {
                        continue;
                    }
                    if (owner == null)
                    {
                        Match cls = NxClassRegex.Match(line);
                        if (cls.Success)
                        {
                            owner = cls.Groups["name"].Value;
                            list.Add(new CppApiSymbol
                            {
                                Name = owner,
                                Kind = "class",
                                Header = header,
                                Category = CppApiCategory.NxOpen
                            });
                        }
                        continue;
                    }
                    if (methodsInFile >= 40)
                    {
                        break;
                    }
                    Match decl = DeclRegex.Match(line);
                    if (!decl.Success)
                    {
                        continue;
                    }
                    string name = decl.Groups["name"].Value;
                    if (CppKeywords.Contains(name) || name == owner)
                    {
                        continue;
                    }
                    // NXOpen 方法参数可能在下一行，行内截到第一个 ')' 或 ';'
                    string tails = line.Substring(decl.Index + decl.Length);
                    string pars = CutParams(tails);
                    list.Add(new CppApiSymbol
                    {
                        Name = name,
                        Kind = "method",
                        ReturnType = Normalize(decl.Groups["ret"].Value),
                        Parameters = pars,
                        Owner = owner,
                        Header = header,
                        Category = CppApiCategory.NxOpen
                    });
                    methodsInFile++;
                }
            }
        }

        /// <summary>从若干行里把括号内参数读完（UF / ARX 声明常跨行）。</summary>
        private static string ReadParams(string[] lines, ref int index, string firstLine, ref bool inBlockComment)
        {
            int open = firstLine.IndexOf('(');
            if (open < 0)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder();
            int depth = 0;
            string line = firstLine;
            int cursor = open;
            int guard = 0;
            while (guard++ < 60)
            {
                for (int i = cursor; i < line.Length; i++)
                {
                    char c = line[i];
                    if (c == '(')
                    {
                        depth++;
                        if (depth == 1)
                        {
                            continue;
                        }
                    }
                    else if (c == ')')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            return CleanParams(sb.ToString());
                        }
                    }
                    sb.Append(c);
                    if (sb.Length > 1200)
                    {
                        return CleanParams(sb.ToString());
                    }
                }
                index++;
                if (index >= lines.Length)
                {
                    break;
                }
                line = StripLine(lines[index], ref inBlockComment);
                cursor = 0;
            }
            return CleanParams(sb.ToString());
        }

        private static string CutParams(string tail)
        {
            int depth = 0;
            StringBuilder sb = new StringBuilder();
            foreach (char c in tail)
            {
                if (c == '(')
                {
                    depth++;
                    if (depth == 1)
                    {
                        continue;
                    }
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        break;
                    }
                }
                else if (c == ';' && depth == 0)
                {
                    break;
                }
                sb.Append(c);
                if (sb.Length > 400)
                {
                    break;
                }
            }
            return CleanParams(sb.ToString());
        }

        private static string CleanParams(string raw)
        {
            if (string.IsNullOrEmpty(raw))
            {
                return string.Empty;
            }
            string s = Regex.Replace(raw, @"/\*.*?\*/", " ", RegexOptions.Singleline);
            s = Regex.Replace(s, @"//.*", " ");
            s = Regex.Replace(s, @"\s+", " ");
            s = s.Trim().TrimEnd(',').Trim();
            return Clamp(s, 300);
        }

        private static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return s;
            }
            return Regex.Replace(s.Trim(), @"\s+", " ");
        }

        private static string Clamp(string s, int max)
        {
            if (s == null)
            {
                return string.Empty;
            }
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        private static string StripLine(string line, ref bool inBlockComment)
        {
            if (line == null)
            {
                return string.Empty;
            }
            StringBuilder sb = new StringBuilder(line.Length);
            int i = 0;
            while (i < line.Length)
            {
                if (inBlockComment)
                {
                    int end = line.IndexOf("*/", i, StringComparison.Ordinal);
                    if (end < 0)
                    {
                        return sb.ToString();
                    }
                    inBlockComment = false;
                    i = end + 2;
                    continue;
                }
                if (i + 1 < line.Length && line[i] == '/' && line[i + 1] == '/')
                {
                    break;
                }
                if (i + 1 < line.Length && line[i] == '/' && line[i + 1] == '*')
                {
                    inBlockComment = true;
                    i += 2;
                    continue;
                }
                sb.Append(line[i]);
                i++;
            }
            return sb.ToString();
        }

        // ---------------- 缓存 ----------------

        private string BuildStamp()
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(CacheVersion).Append('|');
            sb.Append(ObjectArxRoot).Append('|');
            sb.Append(NxRoot).Append('|');
            AppendDirStamp(sb, ObjectArxRoot == null ? null : Path.Combine(ObjectArxRoot, "inc"));
            AppendDirStamp(sb, UgOpenDir);
            AppendDirStamp(sb, NxOpenDir);
            return sb.ToString();
        }

        private static void AppendDirStamp(StringBuilder sb, string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                sb.Append("-|");
                return;
            }
            try
            {
                DirectoryInfo di = new DirectoryInfo(dir);
                int count = di.GetFiles("*.*", SearchOption.TopDirectoryOnly).Length;
                sb.Append(di.LastWriteTimeUtc.Ticks).Append(':').Append(count).Append('|');
            }
            catch
            {
                sb.Append("?|");
            }
        }

        private List<CppApiSymbol> TryLoadCache(string stamp)
        {
            try
            {
                string path = CacheFile;
                if (!File.Exists(path))
                {
                    return null;
                }
                List<CppApiSymbol> list = new List<CppApiSymbol>(200000);
                using (StreamReader reader = new StreamReader(path, Encoding.UTF8))
                {
                    string first = reader.ReadLine();
                    string second = reader.ReadLine();
                    if (first != "#" + CacheVersion || second != "#stamp\t" + stamp)
                    {
                        return null;
                    }
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        string[] parts = line.Split('\t');
                        if (parts.Length < 7)
                        {
                            continue;
                        }
                        CppApiSymbol s = new CppApiSymbol
                        {
                            Name = parts[0],
                            Kind = parts[1],
                            ReturnType = parts[2],
                            Parameters = parts[3],
                            Owner = parts[4],
                            Header = parts[5]
                        };
                        int cat;
                        if (!int.TryParse(parts[6], out cat))
                        {
                            continue;
                        }
                        s.Category = (CppApiCategory)cat;
                        list.Add(s);
                    }
                }
                return list;
            }
            catch
            {
                return null;
            }
        }

        private void TrySaveCache(string stamp, List<CppApiSymbol> list)
        {
            try
            {
                string path = CacheFile;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                using (StreamWriter w = new StreamWriter(path, false, new UTF8Encoding(false)))
                {
                    w.WriteLine("#" + CacheVersion);
                    w.WriteLine("#stamp\t" + stamp);
                    foreach (CppApiSymbol s in list)
                    {
                        w.Write(Escape(s.Name));
                        w.Write('\t');
                        w.Write(Escape(s.Kind));
                        w.Write('\t');
                        w.Write(Escape(s.ReturnType));
                        w.Write('\t');
                        w.Write(Escape(s.Parameters));
                        w.Write('\t');
                        w.Write(Escape(s.Owner));
                        w.Write('\t');
                        w.Write(Escape(s.Header));
                        w.Write('\t');
                        w.Write((int)s.Category);
                        w.WriteLine();
                    }
                }
            }
            catch
            {
                // 缓存失败不影响使用
            }
        }

        private static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }
            return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
        }
    }
}
