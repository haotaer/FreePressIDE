using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using FreePress.LispDebugger.Core;
using FreePressIde.Dcl;

namespace FreePressIde.Editing
{
    /// <summary>CAD / UG 二次开发平台。</summary>
    public enum CadVendor
    {
        AutoCAD = 0,
        ZwCAD = 1,
        GstarCAD = 2,
        NX = 3
    }

    /// <summary>二次开发语言 / SDK 形态。</summary>
    public enum CadApiLanguage
    {
        AutoLisp = 0,
        CSharp = 1,
        Cpp = 2,
        Dcl = 3,
        OpenDcl = 4,
        Fdcl = 5,
        Xaml = 6,
        Grip = 7
    }

    /// <summary>某个 API 在当前目标平台 / 版本下的可用性。</summary>
    public enum CadApiAvailability
    {
        Unknown = 0,
        Available = 1,
        IntroducedLater = 2,
        Removed = 3,
        Deprecated = 4,
        OtherProduct = 5
    }

    public enum CadApiDiagnosticSeverity
    {
        Info = 0,
        Warning = 1,
        Error = 2
    }

    /// <summary>版本比较：每个厂商的版本序列并不都是数字，需要按发布顺序比较。</summary>
    public static class CadVersionOrder
    {
        private static readonly Dictionary<CadVendor, string[]> Versions = new Dictionary<CadVendor, string[]>
        {
            {
                CadVendor.AutoCAD, new[]
                {
                    "2000", "2002", "2004", "2005", "2006", "2007", "2008", "2009", "2010", "2011",
                    "2012", "2013", "2014", "2015", "2016", "2017", "2018", "2019", "2020", "2021",
                    "2022", "2023", "2024", "2025", "2026"
                }
            },
            {
                CadVendor.ZwCAD, new[]
                {
                    "2018", "2019", "2020", "2021", "2022", "2023", "2024", "2025"
                }
            },
            {
                CadVendor.GstarCAD, new[]
                {
                    "2019", "2020", "2021", "2022", "2023", "2024", "2025"
                }
            },
            {
                CadVendor.NX, new[]
                {
                    "6.0", "7.0", "7.5", "8.0", "8.5", "9.0", "10.0", "11.0", "12.0",
                    "1847", "1872", "1899", "1926", "1980", "2007", "2206", "2306", "2406", "2506"
                }
            }
        };

        public static IList<string> For(CadVendor vendor)
        {
            string[] versions;
            return Versions.TryGetValue(vendor, out versions) ? versions : new string[0];
        }

        public static string Normalize(string version)
        {
            if (string.IsNullOrEmpty(version)) return string.Empty;
            string text = version.Trim();
            string[] prefixes = { "AUTOCAD", "ZWCAD", "GSTARCAD", "GSTAR", "NXOPEN", "NX", "UG", "R" };
            string upper = text.ToUpperInvariant();
            foreach (string prefix in prefixes)
            {
                if (upper.StartsWith(prefix, StringComparison.Ordinal))
                {
                    text = text.Substring(prefix.Length).Trim();
                    break;
                }
            }
            return text;
        }

        public static int Compare(CadVendor vendor, string left, string right)
        {
            string a = Normalize(left);
            string b = Normalize(right);
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return 0;

            IList<string> versions = For(vendor);
            int ia = IndexOf(versions, a);
            int ib = IndexOf(versions, b);
            if (ia >= 0 && ib >= 0) return ia.CompareTo(ib);

            double na;
            double nb;
            if (TryNumber(a, out na) && TryNumber(b, out nb)) return na.CompareTo(nb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsOlder(CadVendor vendor, string version, string than)
        {
            return Compare(vendor, version, than) < 0;
        }

        private static int IndexOf(IList<string> versions, string version)
        {
            for (int i = 0; i < versions.Count; i++)
            {
                if (string.Equals(versions[i], version, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static bool TryNumber(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(text)) return false;
            var builder = new StringBuilder();
            foreach (char c in text)
            {
                if (char.IsDigit(c) || c == '.') builder.Append(c);
                else if (builder.Length > 0) break;
            }
            return builder.Length > 0 &&
                   double.TryParse(builder.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }

    /// <summary>
    /// 当前编辑 / 调试所使用的 CAD 产品与版本。
    ///
    /// 默认读取环境变量 FREEPRESS_CAD_PRODUCT / FREEPRESS_CAD_VERSION，
    /// 也允许 IDE 工程或插件通过 <see cref="Set"/> 动态切换。所有智能提示、
    /// 版本诊断、调试配置都以这个 profile 为准。
    /// </summary>
    public sealed class CadApiProfile
    {
        private static readonly object Sync = new object();
        private static CadApiProfile _current;

        public CadVendor Vendor { get; set; }
        public string Version { get; set; }
        public string Framework { get; set; }

        public string ProductName
        {
            get { return VendorName(Vendor); }
        }

        public string DisplayName
        {
            get { return ProductName + " " + Version; }
        }

        public CadApiProfile()
        {
            Vendor = CadVendor.AutoCAD;
            Version = "2024";
            Framework = "net48";
        }

        public CadApiProfile(CadVendor vendor, string version)
        {
            Vendor = vendor;
            Version = CadVersionOrder.Normalize(version);
            Framework = DefaultFramework(vendor);
        }

        public static CadApiProfile Current
        {
            get
            {
                lock (Sync)
                {
                    if (_current == null) _current = LoadDefault();
                    return _current;
                }
            }
            set
            {
                lock (Sync)
                {
                    _current = value ?? LoadDefault();
                }
            }
        }

        public static void Set(CadVendor vendor, string version)
        {
            Current = new CadApiProfile(vendor, version);
        }

        public static string VendorName(CadVendor vendor)
        {
            switch (vendor)
            {
                case CadVendor.ZwCAD: return "ZWCAD";
                case CadVendor.GstarCAD: return "GstarCAD";
                case CadVendor.NX: return "Siemens NX";
                default: return "AutoCAD";
            }
        }

        public static CadVendor ParseVendor(string text)
        {
            if (string.IsNullOrEmpty(text)) return CadVendor.AutoCAD;
            string value = text.Trim().ToUpperInvariant();
            if (value.Contains("ZW") || value.Contains("中望")) return CadVendor.ZwCAD;
            if (value.Contains("GSTAR") || value.Contains("浩辰")) return CadVendor.GstarCAD;
            if (value.Contains("NX") || value.Contains("UG") || value.Contains("SIEMENS")) return CadVendor.NX;
            return CadVendor.AutoCAD;
        }

        public static bool IsAutoCadFamily(CadVendor vendor)
        {
            return vendor == CadVendor.AutoCAD || vendor == CadVendor.ZwCAD || vendor == CadVendor.GstarCAD;
        }

        private static string DefaultFramework(CadVendor vendor)
        {
            if (vendor == CadVendor.NX) return "net48";
            return "net48";
        }

        private static CadApiProfile LoadDefault()
        {
            string product = Environment.GetEnvironmentVariable("FREEPRESS_CAD_PRODUCT");
            string version = Environment.GetEnvironmentVariable("FREEPRESS_CAD_VERSION");
            CadVendor vendor = ParseVendor(product);
            if (string.IsNullOrEmpty(version))
            {
                switch (vendor)
                {
                    case CadVendor.NX: version = "2306"; break;
                    case CadVendor.ZwCAD: version = "2024"; break;
                    case CadVendor.GstarCAD: version = "2024"; break;
                    default: version = "2024"; break;
                }
            }
            return new CadApiProfile(vendor, version);
        }
    }

    /// <summary>一条二次开发 API / 关键字 / DCL 属性 / GRIP 语句的元数据。</summary>
    public sealed class CadApiDefinition
    {
        public string Name = string.Empty;
        public string FullName = string.Empty;
        public string Owner = string.Empty;
        public CadVendor Vendor;
        public CadApiLanguage Language;

        public string Signature = string.Empty;
        public string ReturnType = string.Empty;
        public string Parameters = string.Empty;
        public string Description = string.Empty;
        public string HeaderOrModule = string.Empty;
        public string DocumentationUrl = string.Empty;
        public string Kind = "Function";
        public bool IsCommand;

        public int MinArgs = -1;
        public int MaxArgs = -1;

        public string IntroducedVersion;
        public string RemovedVersion;
        public string DeprecatedVersion;
        public string VersionNote;

        public string DisplayName
        {
            get { return string.IsNullOrEmpty(Signature) ? Name : Signature; }
        }

        public string VersionBadge
        {
            get
            {
                var parts = new List<string>();
                if (!string.IsNullOrEmpty(IntroducedVersion)) parts.Add(IntroducedVersion + "+");
                if (!string.IsNullOrEmpty(DeprecatedVersion)) parts.Add(DeprecatedVersion + " 弃用");
                if (!string.IsNullOrEmpty(RemovedVersion)) parts.Add(RemovedVersion + " 移除");
                return parts.Count == 0 ? string.Empty : string.Join(" / ", parts.ToArray());
            }
        }

        public CadApiAvailability GetAvailability(CadApiProfile profile)
        {
            if (profile == null || string.IsNullOrEmpty(Name)) return CadApiAvailability.Unknown;

            bool sameVendor = profile.Vendor == Vendor;
            bool universal = Language == CadApiLanguage.AutoLisp || Language == CadApiLanguage.Dcl ||
                             Language == CadApiLanguage.OpenDcl || Language == CadApiLanguage.Fdcl;
            if (!sameVendor && !(universal && CadApiProfile.IsAutoCadFamily(profile.Vendor)))
            {
                return CadApiAvailability.OtherProduct;
            }

            if (!string.IsNullOrEmpty(IntroducedVersion) &&
                CadVersionOrder.IsOlder(profile.Vendor, profile.Version, IntroducedVersion))
            {
                return CadApiAvailability.IntroducedLater;
            }
            if (!string.IsNullOrEmpty(RemovedVersion) &&
                !CadVersionOrder.IsOlder(profile.Vendor, profile.Version, RemovedVersion))
            {
                return CadApiAvailability.Removed;
            }
            if (!string.IsNullOrEmpty(DeprecatedVersion) &&
                !CadVersionOrder.IsOlder(profile.Vendor, profile.Version, DeprecatedVersion))
            {
                return CadApiAvailability.Deprecated;
            }
            return CadApiAvailability.Available;
        }

        public string BuildDetail(CadApiProfile profile)
        {
            var builder = new StringBuilder();
            string product = CadApiProfile.VendorName(Vendor);
            if (profile == null || profile.Vendor != Vendor) builder.Append("[").Append(product).Append("] ");
            if (!string.IsNullOrEmpty(VersionBadge)) builder.Append("[").Append(VersionBadge).Append("] ");
            if (!string.IsNullOrEmpty(Description)) builder.Append(Description);
            else builder.Append(DisplayName);

            CadApiAvailability availability = GetAvailability(profile);
            switch (availability)
            {
                case CadApiAvailability.IntroducedLater:
                    builder.Append("  ⚠ 需 ").Append(IntroducedVersion).Append("+，当前 ").Append(profile.DisplayName);
                    break;
                case CadApiAvailability.Removed:
                    builder.Append("  ✖ 已在 ").Append(RemovedVersion).Append(" 移除");
                    break;
                case CadApiAvailability.Deprecated:
                    builder.Append("  △ ").Append(DeprecatedVersion).Append(" 起弃用");
                    break;
            }
            return builder.ToString();
        }
    }

    /// <summary>版本变更记录（用于悬停 / 变更列表展示）。</summary>
    public sealed class CadApiVersionChange
    {
        public string ApiName = string.Empty;
        public CadVendor Vendor;
        public string Version = string.Empty;
        public string ChangeKind = "新增";
        public string Note = string.Empty;

        public override string ToString()
        {
            string text = Version + " " + ChangeKind + " " + ApiName;
            return string.IsNullOrEmpty(Note) ? text : text + " — " + Note;
        }
    }

    /// <summary>版本检查产生的一条诊断。</summary>
    public sealed class CadApiDiagnostic
    {
        public int Line;
        public int Column;
        public int Length;
        public CadApiDiagnosticSeverity Severity;
        public string Code = string.Empty;
        public string Message = string.Empty;
        public CadApiDefinition Api;
    }

    /// <summary>
    /// 统一的 CAD / UG 二次开发智能目录。
    ///
    /// 数据来源：
    ///  · AutoLISP 内置函数库（LispFunctionDatabase）
    ///  · ARX C++ 类库（ArxApiIntelliSense）
    ///  · NX Open C# 类库（NxOpenApiBinding）
    ///  · ZRX / GRX / NXOpen C++ / GRIP / DCL / OpenDCL / FDCL 精选条目
    ///
    /// 在原有条目之上补充了版本字段，因此补全、悬停、签名帮助和诊断
    /// 都能回答“这个 API 在当前版本存在吗 / 哪个版本开始有 / 哪个版本移除”。
    /// </summary>
    public sealed class CadApiCatalog
    {
        private static readonly Lazy<CadApiCatalog> LazyInstance =
            new Lazy<CadApiCatalog>(() => new CadApiCatalog(), true);

        private readonly List<CadApiDefinition> _definitions = new List<CadApiDefinition>();
        private readonly Dictionary<string, List<CadApiDefinition>> _byLanguage =
            new Dictionary<string, List<CadApiDefinition>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<CadApiDefinition>> _byName =
            new Dictionary<string, List<CadApiDefinition>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<CadApiVersionChange> _changes = new List<CadApiVersionChange>();

        private static readonly Regex LispCallRegex = new Regex(
            @"\(\s*([A-Za-z_][A-Za-z0-9_\-\.\*\+\/<>=\?!:]+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex IdentifierRegex = new Regex(
            @"\b([A-Za-z_][A-Za-z0-9_]*)\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DclTileRegex = new Regex(
            @":\s*([a-z_][a-z0-9_]*)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static readonly Regex DclPropertyRegex = new Regex(
            @"\b([a-z_][a-z0-9_]*)\s*=",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static readonly Regex GripRegex = new Regex(
            @"\b([A-Z][A-Z0-9_]{1,})\b",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static CadApiCatalog Instance
        {
            get { return LazyInstance.Value; }
        }

        public IList<CadApiDefinition> Definitions
        {
            get { return _definitions; }
        }

        public IList<CadApiVersionChange> VersionChanges
        {
            get { return _changes; }
        }

        private CadApiCatalog()
        {
            LoadAutoLisp();
            LoadAutoCadDotNet();
            LoadArx();
            LoadZrx();
            LoadGrx();
            LoadNxOpenCSharp();
            LoadNxOpenCpp();
            LoadGrip();
            LoadDcl();
            LoadOpenDcl();
            LoadFdcl();
            ApplyVersionMetadata();
        }

        // ───────────────────────────── 查询 ─────────────────────────────

        public CadApiDefinition Find(CadApiLanguage language, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string bare = BareName(name);
            List<CadApiDefinition> list;
            if (_byName.TryGetValue(Key(language, bare), out list) && list.Count > 0)
            {
                return list[0];
            }
            return null;
        }

        public IList<CadApiDefinition> FindAll(string name)
        {
            string bare = BareName(name);
            var result = new List<CadApiDefinition>();
            foreach (CadApiLanguage language in Enum.GetValues(typeof(CadApiLanguage)))
            {
                CadApiDefinition definition = Find(language, bare);
                if (definition != null) result.Add(definition);
            }
            return result;
        }

        /// <summary>
        /// 取补全候选。beforeCaret 用于识别 AcDbLine::、Part. 、DCL 属性/瓦片上下文。
        /// </summary>
        public List<CadApiDefinition> GetCompletions(CadApiLanguage language, string prefix,
            CadApiProfile profile, string beforeCaret, int limit)
        {
            List<CadApiDefinition> source;
            if (!_byLanguage.TryGetValue(language.ToString(), out source)) return new List<CadApiDefinition>();

            IEnumerable<CadApiDefinition> scoped = source;

            if (language == CadApiLanguage.Dcl && beforeCaret != null)
            {
                bool propertyContext = IsInsideDclBlock(beforeCaret);
                scoped = scoped.Where(d => string.Equals(d.Kind, propertyContext ? "Property" : "Tile",
                    StringComparison.OrdinalIgnoreCase));
            }
            else if (language == CadApiLanguage.Cpp || language == CadApiLanguage.CSharp)
            {
                string owner = DetectOwner(beforeCaret);
                if (!string.IsNullOrEmpty(owner))
                {
                    var owned = scoped.Where(d => OwnerMatches(d, owner)).ToList();
                    if (owned.Count > 0) scoped = owned;
                }
            }

            string normalized = prefix ?? string.Empty;
            List<CadApiDefinition> matches;
            if (normalized.Length == 0)
            {
                matches = scoped.ToList();
            }
            else
            {
                matches = scoped.Where(d =>
                    d.Name.StartsWith(normalized, StringComparison.OrdinalIgnoreCase) ||
                    d.FullName.IndexOf(normalized, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
                if (matches.Count == 0)
                {
                    matches = scoped.Where(d => d.Name.IndexOf(normalized, StringComparison.OrdinalIgnoreCase) >= 0)
                        .ToList();
                }
            }

            matches.Sort((a, b) =>
            {
                int rank = AvailabilityRank(a.GetAvailability(profile))
                    .CompareTo(AvailabilityRank(b.GetAvailability(profile)));
                if (rank != 0) return rank;
                int length = a.Name.Length.CompareTo(b.Name.Length);
                if (length != 0) return length;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            int max = limit <= 0 ? 300 : limit;
            if (matches.Count > max) matches = matches.Take(max).ToList();
            return matches;
        }

        public List<CadApiDefinition> GetCompletions(CadApiLanguage language, string prefix,
            CadApiProfile profile, string beforeCaret)
        {
            return GetCompletions(language, prefix, profile, beforeCaret, 300);
        }

        public CadApiDefinition GetSignature(CadApiLanguage language, string owner, string name)
        {
            CadApiDefinition definition = Find(language, name);
            if (definition == null) return null;
            if (!string.IsNullOrEmpty(owner) && !OwnerMatches(definition, owner))
            {
                string bare = BareName(name);
                List<CadApiDefinition> candidates;
                if (_byName.TryGetValue(Key(language, bare), out candidates))
                {
                    CadApiDefinition scoped = candidates.FirstOrDefault(d => OwnerMatches(d, owner));
                    if (scoped != null) return scoped;
                }
            }
            return definition;
        }

        public List<CadApiVersionChange> GetVersionChanges(string name)
        {
            string bare = BareName(name);
            var result = new List<CadApiVersionChange>();
            foreach (CadApiDefinition definition in _definitions)
            {
                if (!string.Equals(definition.Name, bare, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(definition.IntroducedVersion))
                {
                    result.Add(new CadApiVersionChange
                    {
                        ApiName = definition.Name,
                        Vendor = definition.Vendor,
                        Version = definition.IntroducedVersion,
                        ChangeKind = "新增",
                        Note = definition.VersionNote ?? string.Empty
                    });
                }
                if (!string.IsNullOrEmpty(definition.DeprecatedVersion))
                {
                    result.Add(new CadApiVersionChange
                    {
                        ApiName = definition.Name,
                        Vendor = definition.Vendor,
                        Version = definition.DeprecatedVersion,
                        ChangeKind = "弃用",
                        Note = definition.VersionNote ?? string.Empty
                    });
                }
                if (!string.IsNullOrEmpty(definition.RemovedVersion))
                {
                    result.Add(new CadApiVersionChange
                    {
                        ApiName = definition.Name,
                        Vendor = definition.Vendor,
                        Version = definition.RemovedVersion,
                        ChangeKind = "移除",
                        Note = definition.VersionNote ?? string.Empty
                    });
                }
            }
            result.AddRange(_changes.Where(c => string.Equals(c.ApiName, bare, StringComparison.OrdinalIgnoreCase)));

            return result
                .GroupBy(c => c.Version + "|" + c.ChangeKind + "|" + c.ApiName)
                .Select(g => g.First())
                .OrderBy(c => c.Version, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>生成悬停提示；无匹配返回 null。</summary>
        public string BuildHover(CadApiLanguage language, string name, CadApiProfile profile)
        {
            CadApiDefinition definition = Find(language, name);
            if (definition == null && (language == CadApiLanguage.AutoLisp ||
                                       language == CadApiLanguage.OpenDcl ||
                                       language == CadApiLanguage.Fdcl))
            {
                definition = Find(CadApiLanguage.AutoLisp, name)
                             ?? Find(CadApiLanguage.OpenDcl, name)
                             ?? Find(CadApiLanguage.Fdcl, name);
            }
            if (definition == null) return null;

            var builder = new StringBuilder();
            builder.Append("**").Append(definition.DisplayName).Append("**");
            if (!string.IsNullOrEmpty(definition.VersionBadge))
            {
                builder.Append("  `").Append(definition.VersionBadge).Append("`");
            }
            builder.AppendLine().AppendLine();

            if (!string.IsNullOrEmpty(definition.Description))
            {
                builder.AppendLine(definition.Description);
            }
            if (!string.IsNullOrEmpty(definition.Parameters))
            {
                builder.AppendLine().Append("参数：").Append(definition.Parameters);
            }
            if (!string.IsNullOrEmpty(definition.ReturnType))
            {
                builder.AppendLine().Append("返回：").Append(definition.ReturnType);
            }
            if (!string.IsNullOrEmpty(definition.HeaderOrModule))
            {
                builder.AppendLine().Append("头文件 / 模块：").Append(definition.HeaderOrModule);
            }

            builder.AppendLine().AppendLine();
            builder.Append("平台：").Append(CadApiProfile.VendorName(definition.Vendor));
            if (profile != null) builder.Append("　目标：").Append(profile.DisplayName);

            CadApiAvailability availability = definition.GetAvailability(profile);
            switch (availability)
            {
                case CadApiAvailability.IntroducedLater:
                    builder.AppendLine().Append("⚠ 该 API 从 ").Append(definition.IntroducedVersion)
                        .Append(" 开始提供，当前目标不支持。");
                    break;
                case CadApiAvailability.Removed:
                    builder.AppendLine().Append("✖ 该 API 已在 ").Append(definition.RemovedVersion)
                        .Append(" 中移除。");
                    break;
                case CadApiAvailability.Deprecated:
                    builder.AppendLine().Append("△ 自 ").Append(definition.DeprecatedVersion).Append(" 起弃用。");
                    break;
                case CadApiAvailability.OtherProduct:
                    builder.AppendLine().Append("ℹ 属于 ").Append(CadApiProfile.VendorName(definition.Vendor))
                        .Append("，当前目标为 ").Append(profile == null ? "未知" : profile.DisplayName).Append("。");
                    break;
            }

            List<CadApiVersionChange> changes = GetVersionChanges(name);
            if (changes.Count > 0)
            {
                builder.AppendLine().AppendLine().Append("版本变更：");
                foreach (CadApiVersionChange change in changes)
                {
                    builder.AppendLine().Append("- ").Append(change.ToString());
                }
            }
            if (!string.IsNullOrEmpty(definition.DocumentationUrl))
            {
                builder.AppendLine().Append("文档：").Append(definition.DocumentationUrl);
            }
            return builder.ToString();
        }

        // ───────────────────────────── 版本诊断 ─────────────────────────────

        /// <summary>扫描源码中引用的已知 API，报告当前目标版本下缺失 / 已移除 / 已弃用的条目。</summary>
        public List<CadApiDiagnostic> Analyze(string text, CadApiLanguage language, CadApiProfile profile)
        {
            var result = new List<CadApiDiagnostic>();
            if (string.IsNullOrEmpty(text) || profile == null) return result;
            if (language == CadApiLanguage.Xaml || language == CadApiLanguage.Fdcl) return result;

            string clean = StripCommentsAndStrings(text, language);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int[] lineStarts = BuildLineStarts(clean);
            int length = clean.Length;

            MatchCollection matches;
            switch (language)
            {
                case CadApiLanguage.AutoLisp:
                case CadApiLanguage.OpenDcl:
                    matches = LispCallRegex.Matches(clean);
                    break;
                case CadApiLanguage.Dcl:
                    matches = DclTileRegex.Matches(clean);
                    foreach (Match property in DclPropertyRegex.Matches(clean))
                    {
                        AddDiagnosticIfNeeded(result, seen, property, language, profile, lineStarts);
                    }
                    break;
                case CadApiLanguage.Grip:
                    matches = GripRegex.Matches(clean);
                    break;
                default:
                    matches = IdentifierRegex.Matches(clean);
                    break;
            }

            foreach (Match match in matches)
            {
                if (match.Length > 120 || match.Index > 200000) continue;
                AddDiagnosticIfNeeded(result, seen, match, language, profile, lineStarts);
            }

            result.Sort((a, b) =>
            {
                int line = a.Line.CompareTo(b.Line);
                return line != 0 ? line : a.Column.CompareTo(b.Column);
            });
            return result;
        }

        /// <summary>调试暂停时，对当前断点所在行做一次版本检查。</summary>
        public List<CadApiDiagnostic> AnalyzeLine(string lineText, int lineNumber, CadApiLanguage language,
            CadApiProfile profile)
        {
            List<CadApiDiagnostic> diagnostics = Analyze(lineText ?? string.Empty, language, profile);
            foreach (CadApiDiagnostic diagnostic in diagnostics)
            {
                diagnostic.Line = lineNumber;
            }
            return diagnostics;
        }

        // ───────────────────────────── 数据装载 ─────────────────────────────

        private void LoadAutoLisp()
        {
            foreach (LispBuiltinFunction function in LispFunctionDatabase.Instance.All)
            {
                Add(new CadApiDefinition
                {
                    Vendor = CadVendor.AutoCAD,
                    Language = CadApiLanguage.AutoLisp,
                    Owner = "AutoLISP",
                    Name = function.Name,
                    Signature = function.Signature,
                    ReturnType = function.ReturnType,
                    Description = function.DisplayDescription,
                    Parameters = function.DisplayParameters,
                    Kind = string.IsNullOrEmpty(function.Category) ? "Function" : function.Category,
                    MinArgs = function.MinArgs,
                    MaxArgs = function.MaxArgs
                });
            }

            // DCL 在 AutoLISP 侧的配套函数（部分版本库未必收录）。
            AddLisp("new_dialog", "(new_dialog dlgname dcl_id [action [screen-pt]])", "T / nil",
                "打开 DCL 对话框并返回状态", "2000", "dcl");
            AddLisp("start_dialog", "(start_dialog)", "Integer", "进入对话框事件循环", "2000", "dcl");
            AddLisp("done_dialog", "(done_dialog [status])", "T", "关闭当前对话框", "2000", "dcl");
            AddLisp("load_dialog", "(load_dialog dclfile)", "Integer", "加载 DCL 文件并返回句柄", "2000", "dcl");
            AddLisp("unload_dialog", "(unload_dialog dcl_id)", "T", "卸载 DCL 文件", "2000", "dcl");
            AddLisp("action_tile", "(action_tile key action-expression)", "T", "绑定瓦片回调", "2000", "dcl");
            AddLisp("set_tile", "(set_tile key value)", "T", "设置瓦片值", "2000", "dcl");
            AddLisp("get_tile", "(get_tile key)", "String", "读取瓦片值", "2000", "dcl");
            AddLisp("mode_tile", "(mode_tile key mode)", "T", "切换瓦片状态", "2000", "dcl");
            AddLisp("dimx_tile", "(dimx_tile key)", "Integer", "瓦片宽度（像素）", "2000", "dcl");
            AddLisp("dimy_tile", "(dimy_tile key)", "Integer", "瓦片高度（像素）", "2000", "dcl");
            AddLisp("start_list", "(start_list key [operation [index]])", "T", "开始编辑列表框", "2000", "dcl");
            AddLisp("add_list", "(add_list string)", "T", "向列表框追加项", "2000", "dcl");
            AddLisp("end_list", "(end_list)", "T", "结束列表框编辑", "2000", "dcl");
            AddLisp("start_image", "(start_image key)", "T", "开始绘制图像瓦片", "2000", "dcl");
            AddLisp("end_image", "(end_image)", "T", "结束图像绘制", "2000", "dcl");
            AddLisp("fill_image", "(fill_image x1 y1 x2 y2 color)", "T", "填充图像矩形", "2000", "dcl");
            AddLisp("vector_image", "(vector_image x1 y1 x2 y2 color)", "T", "绘制图像线段", "2000", "dcl");
            AddLisp("slide_image", "(slide_image x1 y1 x2 y2 slide-name)", "T", "在图像瓦片中显示幻灯片", "2000", "dcl");
            AddLisp("command-s", "(command-s [arguments ...])", "T / nil",
                "同步执行命令并立即返回（不会等待命令结束）", "2015", "command");
        }

        private void LoadAutoCadDotNet()
        {
            AddDotNet("Application.DocumentManager", "Application.DocumentManager", "DocumentCollection",
                "当前 AutoCAD 进程的文档集合", "2006", "AcCoreMgd / AcMgd");
            AddDotNet("Document.Editor", "Document.Editor", "Editor",
                "当前文档编辑器，用于命令交互与选择集", "2006", "AcMgd");
            AddDotNet("Document.LockDocument", "Document.LockDocument()", "DocumentLock",
                "锁定文档以安全修改数据库", "2006", "AcMgd");
            AddDotNet("Document.TransactionManager", "Document.TransactionManager", "TransactionManager",
                "事务管理器", "2006", "AcMgd");
            AddDotNet("Transaction", "new Transaction()", "Transaction",
                "数据库事务，提交 / 回滚对象修改", "2006", "AcDbMgd");
            AddDotNet("Editor.GetString", "Editor.GetString(PromptStringOptions)", "PromptResult",
                "提示用户输入字符串", "2006", "AcMgd");
            AddDotNet("Editor.GetPoint", "Editor.GetPoint(PromptPointOptions)", "PromptPointResult",
                "提示用户拾取点", "2006", "AcMgd");
            AddDotNet("Editor.GetSelection", "Editor.GetSelection(SelectionFilter)", "PromptSelectionResult",
                "按过滤条件选择实体", "2006", "AcMgd");
            AddDotNet("Editor.Command", "Editor.Command(params object[] args)", "void",
                "在 .NET 中执行 AutoCAD 命令", "2006", "AcMgd");
            AddDotNet("BlockTable", "BlockTable", "BlockTable",
                "块表，用于读取 / 创建块定义", "2006", "AcDbMgd");
            AddDotNet("BlockTableRecord.AppendEntity", "BlockTableRecord.AppendEntity(Entity)", "ObjectId",
                "向块表记录追加实体", "2006", "AcDbMgd");
            AddDotNet("Entity", "Entity", "Entity",
                "所有数据库实体的基类", "2006", "AcDbMgd");
            AddDotNet("Database.ResolveXrefs", "Database.ResolveXrefs(bool, bool)", "void",
                "解析外部参照", "2006", "AcDbMgd");
            AddDotNet("Application.SetSystemVariable", "Application.SetSystemVariable(string, object)", "void",
                "设置系统变量（部分变量需要文档上下文）", "2011", "AcMgd");
            AddDotNet("ResultBuffer", "new ResultBuffer(params TypedValue[])", "ResultBuffer",
                "LISP 与 .NET 之间传递类型化数据", "2006", "AcDbMgd");
            AddDotNet("TypedValue", "new TypedValue(short, object)", "TypedValue",
                "ResultBuffer 中的类型化值", "2006", "AcDbMgd");
        }

        private void LoadArx()
        {
            AddCpp(CadVendor.AutoCAD, "acrxEntryPoint", "acrxEntryPoint(AppMsgCode, void*)",
                "AcRx::AppRetCode", "ARX 模块入口，处理加载 / 卸载消息", "2000", "arxEntryPoint.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acrxDynamicLinker", "acrxDynamicLinker", "AcRxDynamicLinker*",
                "ARX 动态链接器，用于加载 / 卸载模块", "2000", "rxregsvc.h", "Global");
            AddCpp(CadVendor.AutoCAD, "acedRegCmds", "acedRegCmds->addCommand(...)", "void",
                "注册 AutoCAD 命令", "2000", "acedads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acutPrintf", "acutPrintf(const ACHAR*, ...)", "void",
                "向命令行输出格式化文本", "2000", "acutads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acdbOpenObject", "acdbOpenObject(T*, AcDbObjectId, AcDb::OpenMode, bool)",
                "Acad::ErrorStatus", "按对象 ID 打开数据库对象", "2000", "dbobjptr.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acdbOpenAcDbEntity", "acdbOpenAcDbEntity(AcDbEntity*&, AcDbObjectId, AcDb::OpenMode)",
                "Acad::ErrorStatus", "打开实体对象", "2000", "dbents.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acdbEntGet", "acdbEntGet(const AcDbObject* pEnt)", "struct resbuf*",
                "读取实体 DXF 组码（旧式 API）", "2000", "dbads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acdbEntMake", "acdbEntMake(struct resbuf* ent)", "Acad::ErrorStatus",
                "用 DXF 组码创建实体", "2000", "dbads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acdbEntMod", "acdbEntMod(struct resbuf* ent)", "Acad::ErrorStatus",
                "修改实体 DXF 组码", "2000", "dbads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acedGetPoint", "acedGetPoint(const ads_point pt, const ACHAR* prompt, ads_point result)",
                "int", "提示用户拾取点（旧式 API）", "2000", "acedads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acedSSGet", "acedSSGet(const ACHAR* mode, ...)", "int",
                "构造选择集（旧式 API）", "2000", "acedads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "acedCommand", "acedCommand(int cmd, ...)", "int",
                "同步调用命令（旧式可变参数版本）", "2000", "acedads.h", "Function",
                null, "2015", "改用 acedCommandS / acedCmd，acedCommand 已不再推荐");
            AddCpp(CadVendor.AutoCAD, "acedCommandS", "acedCommandS(int cmd, ...)", "int",
                "同步调用命令的安全可变参数版本", "2015", "acedads.h", "Function");
            AddCpp(CadVendor.AutoCAD, "appendAcDbEntity",
                "AcDbBlockTableRecord::appendAcDbEntity(AcDbObjectId&, AcDbEntity*)", "Acad::ErrorStatus",
                "向块表记录追加实体", "2000", "dbobjs.h", "Method", "AcDbBlockTableRecord");
            AddCpp(CadVendor.AutoCAD, "getSymbolTable",
                "AcDbDatabase::getSymbolTable(AcDbBlockTable*&, AcDb::OpenMode)", "Acad::ErrorStatus",
                "获取块表", "2000", "dbmain.h", "Method", "AcDbDatabase");
            AddCpp(CadVendor.AutoCAD, "getGeomExtents",
                "AcDbEntity::getGeomExtents(AcDbExtents&)", "Acad::ErrorStatus",
                "获取实体几何范围", "2000", "dbents.h", "Method", "AcDbEntity");
            AddCpp(CadVendor.AutoCAD, "AcDbAssocAction", "AcDbAssocAction", "class",
                "关联对象动作，构建参数化 / 关联几何", "2011", "dbassocaction.h", "Class");
            AddCpp(CadVendor.AutoCAD, "AcDbSubDMesh", "AcDbSubDMesh", "class",
                "细分网格实体", "2010", "dbsubdmesh.h", "Class");
            AddCpp(CadVendor.AutoCAD, "AcDbPointCloudEx", "AcDbPointCloudEx", "class",
                "扩展点云对象（ReCap / 点云附着）", "2016", "dbpointcloud.h", "Class");
            AddCpp(CadVendor.AutoCAD, "AcBrBrep", "AcBrBrep", "class",
                "边界表示（Brep）遍历，用于实体拓扑查询", "2007", "brbrep.h", "Class");
            AddCpp(CadVendor.AutoCAD, "AcGePoint3d", "AcGePoint3d", "class",
                "三维点 / 向量", "2000", "gepnt3d.h", "Class");
            AddCpp(CadVendor.AutoCAD, "createFromCurves",
                "AcDbRegion::createFromCurves(AcDbVoidPtrArray&, AcDbVoidPtrArray&)", "Acad::ErrorStatus",
                "由曲线创建面域", "2000", "dbregion.h", "Method", "AcDbRegion");
            AddCpp(CadVendor.AutoCAD, "acrxUnlockApplication", "acrxUnlockApplication(HINSTANCE)",
                "bool", "解锁 ARX 应用，允许卸载", "2000", "rxregsvc.h", "Function");
        }

        private void LoadZrx()
        {
            AddCpp(CadVendor.ZwCAD, "zcdbOpenObject", "zcdbOpenObject(T*, ZcDbObjectId, ZcDb::OpenMode, bool)",
                "Zcad::ErrorStatus", "ZWCAD 数据库对象打开", "2020", "zcdbobjptr.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbCurDwg", "zcdbCurDwg()", "ZcDbDatabase*",
                "当前 ZWCAD 图形数据库", "2020", "zcdbmain.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbEntGet", "zcdbEntGet(const ZcDbObject*)", "struct resbuf*",
                "读取 ZWCAD 实体 DXF 组码", "2020", "zcdbads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbEntMake", "zcdbEntMake(struct resbuf*)", "Zcad::ErrorStatus",
                "创建 ZWCAD 实体", "2020", "zcdbads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbEntMod", "zcdbEntMod(struct resbuf*)", "Zcad::ErrorStatus",
                "修改 ZWCAD 实体", "2020", "zcdbads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcedGetPoint", "zcedGetPoint(const ads_point, const ACHAR*, ads_point)",
                "int", "ZWCAD 点拾取", "2020", "zcedads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcedSSGet", "zcedSSGet(const ACHAR*, ...)", "int",
                "ZWCAD 选择集构造", "2020", "zcedads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcedRegCmds", "zcedRegCmds->addCommand(...)", "void",
                "注册 ZWCAD 命令", "2020", "zcedads.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zwmfcGetMainWnd", "zwmfcGetMainWnd()", "HWND",
                "ZWCAD 主窗口句柄", "2020", "zwmfc.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbGetObjectId", "zcdbGetObjectId(const ACHAR*, ZcDbObjectId&)",
                "Zcad::ErrorStatus", "按句柄 / 名称查找对象 ID", "2020", "zcdbmain.h", "Function");
            AddCpp(CadVendor.ZwCAD, "zcdbLayerTable", "zcdbLayerTable(ZcDbLayerTable*&, ZcDb::OpenMode)",
                "Zcad::ErrorStatus", "打开图层表", "2020", "zcdblayer.h", "Function");
        }

        private void LoadGrx()
        {
            AddCpp(CadVendor.GstarCAD, "gcdbOpenObject", "gcdbOpenObject(T*, GcDbObjectId, GcDb::OpenMode, bool)",
                "Gcad::ErrorStatus", "GstarCAD 数据库对象打开", "2020", "gcdbobjptr.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbCurDwg", "gcdbCurDwg()", "GcDbDatabase*",
                "当前 GstarCAD 图形数据库", "2020", "gcdbmain.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbEntGet", "gcdbEntGet(const GcDbObject*)", "struct resbuf*",
                "读取 GstarCAD 实体 DXF 组码", "2020", "gcdbads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbEntMake", "gcdbEntMake(struct resbuf*)", "Gcad::ErrorStatus",
                "创建 GstarCAD 实体", "2020", "gcdbads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbEntMod", "gcdbEntMod(struct resbuf*)", "Gcad::ErrorStatus",
                "修改 GstarCAD 实体", "2020", "gcdbads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcedGetPoint", "gcedGetPoint(const ads_point, const ACHAR*, ads_point)",
                "int", "GstarCAD 点拾取", "2020", "gcedads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcedSSGet", "gcedSSGet(const ACHAR*, ...)", "int",
                "GstarCAD 选择集构造", "2020", "gcedads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcedRegCmds", "gcedRegCmds->addCommand(...)", "void",
                "注册 GstarCAD 命令", "2020", "gcedads.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcadEntryPoint", "gcadEntryPoint(AppMsgCode, void*)",
                "Gcad::AppRetCode", "GRX 模块入口", "2020", "gcadEntryPoint.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbGetObjectId", "gcdbGetObjectId(const ACHAR*, GcDbObjectId&)",
                "Gcad::ErrorStatus", "按名称查找对象 ID", "2021", "gcdbmain.h", "Function");
            AddCpp(CadVendor.GstarCAD, "gcdbTransientManager", "gcdbTransientManager()", "GcDbTransientManager*",
                "瞬态图形管理器", "2021", "gcdbtransient.h", "Function");
        }

        private void LoadNxOpenCSharp()
        {
            foreach (string className in NxOpenApiBinding.Instance.GetAllClasses())
            {
                Add(new CadApiDefinition
                {
                    Vendor = CadVendor.NX,
                    Language = CadApiLanguage.CSharp,
                    Owner = "NXOpen",
                    Name = className,
                    FullName = "NXOpen." + className,
                    Signature = "NXOpen." + className,
                    Description = "NX Open 类 " + className,
                    HeaderOrModule = "NXOpen.dll",
                    Kind = "Class",
                    IntroducedVersion = "7.5"
                });

                foreach (NxOpenApiInfo api in NxOpenApiBinding.Instance.Search(className))
                {
                    Add(new CadApiDefinition
                    {
                        Vendor = CadVendor.NX,
                        Language = CadApiLanguage.CSharp,
                        Owner = className,
                        Name = api.MethodName,
                        FullName = className + "." + api.MethodName,
                        Signature = NxOpenApiBinding.Instance.FormatSignature(api),
                        ReturnType = api.ReturnType,
                        Description = api.Description,
                        Parameters = api.Parameters == null ? string.Empty : string.Join(", ", api.Parameters.ToArray()),
                        HeaderOrModule = api.Module,
                        Kind = "Method",
                        IntroducedVersion = "7.5"
                    });
                }
            }

            Add(new CadApiDefinition
            {
                Vendor = CadVendor.NX,
                Language = CadApiLanguage.CSharp,
                Owner = "NXOpen",
                Name = "BlockStyler",
                FullName = "NXOpen.BlockStyler",
                Signature = "NXOpen.BlockStyler",
                Description = "Block UI Styler 对话框命名空间",
                HeaderOrModule = "NXOpen.dll",
                Kind = "Class",
                IntroducedVersion = "7.5"
            });
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.NX,
                Language = CadApiLanguage.CSharp,
                Owner = "NXOpen",
                Name = "CAMSetup",
                FullName = "NXOpen.CAM.CAMSetup",
                Signature = "NXOpen.CAM.CAMSetup",
                Description = "CAM 加工设置",
                HeaderOrModule = "NXOpen.dll",
                Kind = "Class",
                IntroducedVersion = "8.0"
            });
        }

        private void LoadNxOpenCpp()
        {
            AddNx("Session.GetSession", "NXOpen::Session::GetSession()", "NXOpen::Session*",
                "获取 NX 会话单例", "7.5", "NXOpen/Session.hxx", "Method", "Session");
            AddNx("Session.Parts", "NXOpen::Session::Parts()", "NXOpen::PartCollection*",
                "访问当前会话中的部件集合", "7.5", "NXOpen/Session.hxx", "Method", "Session");
            AddNx("Part.Save", "NXOpen::Part::Save()", "void",
                "保存当前部件", "7.5", "NXOpen/Part.hxx", "Method", "Part");
            AddNx("Part.NewDisplay", "NXOpen::Part::NewDisplay()", "NXOpen::Part*",
                "新建显示部件", "7.5", "NXOpen/Part.hxx", "Method", "Part");
            AddNx("Features.ExtrudeBuilder", "NXOpen::Features::ExtrudeBuilder", "class",
                "拉伸特征构建器", "7.5", "NXOpen/Features_ExtrudeBuilder.hxx", "Class");
            AddNx("BlockStyler.BlockDialog", "NXOpen::BlockStyler::BlockDialog", "class",
                "Block UI Styler 对话框基类", "7.5", "NXOpen/BlockStyler_BlockDialog.hxx", "Class");
            AddNx("UI.GetUI", "NXOpen::UI::GetUI()", "NXOpen::UI*",
                "获取 UI 单例，用于选择 / 提示", "7.5", "NXOpen/UI.hxx", "Method", "UI");
            AddNx("CAM.CAMSetup", "NXOpen::CAM::CAMSetup", "class",
                "CAM 设置，用于刀轨 / 工序操作", "8.0", "NXOpen/CAM_CAMSetup.hxx", "Class");
            AddNx("UF_initialize", "UF_initialize()", "int",
                "初始化 Open API（UFUNC）", "12.0", "uf.h", "Function");
            AddNx("UF_terminate", "UF_terminate()", "void",
                "结束 Open API 会话", "12.0", "uf.h", "Function");
            AddNx("UF_CURVE_create_line", "UF_CURVE_create_line(UF_CURVE_line_t*, tag_t*)", "int",
                "创建直线曲线", "12.0", "uf_curve.h", "Function");
            AddNx("UF_MODL_create_extruded", "UF_MODL_create_extruded(UF_MODL_extruded_t*, tag_t*)", "int",
                "创建拉伸体", "12.0", "uf_modl.h", "Function");
            AddNx("UF_MODL_create_block1", "UF_MODL_create_block1(int, double*, double*, tag_t*)", "int",
                "创建长方体", "12.0", "uf_modl.h", "Function");
            AddNx("UF_SO_create_object", "UF_SO_create_object(tag_t, int, int, tag_t*, tag_t*)", "int",
                "创建智能对象", "12.0", "uf_so.h", "Function");
            AddNx("UF_UI_select_with_single_dialog", "UF_UI_select_with_single_dialog(...)", "int",
                "单选对话框", "12.0", "uf_ui.h", "Function");
            AddNx("UF_CSYS_ask_wcs", "UF_CSYS_ask_wcs(tag_t*)", "int",
                "获取工作坐标系", "12.0", "uf_csys.h", "Function");
            AddNx("UF_PART_ask_display_part", "UF_PART_ask_display_part()", "tag_t",
                "获取当前显示部件", "12.0", "uf_part.h", "Function");
            AddNx("UF_DISP_refresh", "UF_DISP_refresh()", "void",
                "刷新图形显示", "12.0", "uf_disp.h", "Function");
            AddNx("UF_OBJ_set_color", "UF_OBJ_set_color(tag_t, int)", "int",
                "设置对象颜色", "12.0", "uf_obj.h", "Function");
            AddNx("UF_LAYER_set_status", "UF_LAYER_set_status(int, int)", "int",
                "设置图层状态", "12.0", "uf_layer.h", "Function");
            AddNx("UF_ATTR_set_string", "UF_ATTR_set_string(tag_t, char*, char*)", "int",
                "写入字符串属性", "12.0", "uf_attr.h", "Function");
            AddNx("UF_UI_write_listing_window", "UF_UI_write_listing_window(const char*)", "void",
                "向信息窗口输出文本", "12.0", "uf_ui.h", "Function");
        }

        private void LoadGrip()
        {
            AddGrip("ENTITY", "ENTITY/obj", "声明实体变量", "12.0");
            AddGrip("CIRCLE", "CIRCLE/x,y,z,r", "创建圆", "12.0");
            AddGrip("LINE", "LINE/x1,y1,x2,y2", "创建直线", "12.0");
            AddGrip("POINT", "POINT/x,y,z", "创建点", "12.0");
            AddGrip("MASK", "MASK/obj1,obj2", "按遮罩选择对象", "12.0");
            AddGrip("DELETE", "DELETE/obj", "删除对象", "12.0");
            AddGrip("BLANK", "BLANK/obj", "隐藏对象", "12.0");
            AddGrip("UNBLANK", "UNBLANK/obj", "显示对象", "12.0");
            AddGrip("JUMP", "JUMP/label", "跳转到标签", "12.0");
            AddGrip("IF", "IF/condition", "条件分支开始", "12.0");
            AddGrip("ELSE", "ELSE", "条件分支否则", "12.0");
            AddGrip("ENDIF", "ENDIF", "条件分支结束", "12.0");
            AddGrip("LOOP", "LOOP", "循环开始", "12.0");
            AddGrip("ENDLOOP", "ENDLOOP", "循环结束", "12.0");
            AddGrip("DO", "DO/...", "执行块开始", "12.0");
            AddGrip("ENDDO", "ENDDO", "执行块结束", "12.0");
            AddGrip("PARAM", "PARAM/name,value", "声明参数", "12.0");
            AddGrip("NUMBER", "NUMBER/var", "声明数值变量", "12.0");
            AddGrip("STRING", "STRING/var", "声明字符串变量", "12.0");
            AddGrip("DATA", "DATA/var", "读取外部数据", "12.0");
            AddGrip("OPEN", "OPEN/filename", "打开文件", "12.0");
            AddGrip("CLOSE", "CLOSE", "关闭文件", "12.0");
            AddGrip("WRITE", "WRITE/var", "写文件", "12.0");
            AddGrip("READ", "READ/var", "读文件", "12.0");
            AddGrip("PRINT", "PRINT/expr", "输出到信息窗口", "12.0");
            AddGrip("HALT", "HALT", "结束 GRIP 程序", "12.0");
        }

        private void LoadDcl()
        {
            foreach (DclTileKind tile in DclTileTypes.All)
            {
                Add(new CadApiDefinition
                {
                    Vendor = CadVendor.AutoCAD,
                    Language = CadApiLanguage.Dcl,
                    Owner = "DCL",
                    Name = tile.Type,
                    Signature = ": " + tile.Type,
                    Description = tile.Display + " — " + tile.Hint,
                    Kind = "Tile",
                    HeaderOrModule = ".dcl",
                    IntroducedVersion = "2000"
                });
            }

            AddDclProperty("key", "控件唯一标识，action_tile / get_tile 使用");
            AddDclProperty("label", "显示文本");
            AddDclProperty("value", "初始值，字符串需转义");
            AddDclProperty("action", "默认回调表达式");
            AddDclProperty("width", "固定宽度（字符列）");
            AddDclProperty("height", "固定高度（字符行）");
            AddDclProperty("fixed_width", "是否固定宽度");
            AddDclProperty("fixed_height", "是否固定高度");
            AddDclProperty("is_enabled", "是否可用");
            AddDclProperty("is_tab_stop", "是否参与 Tab 切换");
            AddDclProperty("mnemonic", "键盘助记符");
            AddDclProperty("alignment", "文本对齐方式");
            AddDclProperty("edit_limit", "编辑框最大字符数");
            AddDclProperty("multiple_select", "列表框是否允许多选");
            AddDclProperty("use_border", "是否显示边框");
            AddDclProperty("tabs", "控件内的分页标签");
            AddDclProperty("list", "下拉 / 列表初始内容");
            AddDclProperty("allow_accept", "编辑框回车是否触发默认按钮");
            AddDclProperty("default_button", "回车默认按钮 key");
            AddDclProperty("cancel_button", "Esc 取消按钮 key");
            AddDclProperty("help_button", "F1 帮助按钮 key");
            AddDclProperty("image", "图像文件名");
            AddDclProperty("color", "颜色值");
            AddDclProperty("aspect_ratio", "图像宽高比");
            AddDclProperty("layout", "容器布局方式");
            AddDclProperty("children_alignment", "子控件对齐方式");
            AddDclProperty("children_fixed_width", "子控件固定宽度");
            AddDclProperty("children_fixed_height", "子控件固定高度");
            AddDclProperty("row", "行号（表格类瓦片）");
            AddDclProperty("column", "列号（表格类瓦片）");
        }

        private void LoadOpenDcl()
        {
            AddOpenDcl("dcl_Project_Load", "(dcl_Project_Load project [asynchronous])", "加载 OpenDCL 工程",
                "6.0");
            AddOpenDcl("dcl_Project_Import", "(dcl_Project_Import project)", "导入 OpenDCL 工程", "6.0");
            AddOpenDcl("dcl_Form_Show", "(dcl_Form_Show project/form [mode])", "显示窗体", "6.0");
            AddOpenDcl("dcl_Form_Close", "(dcl_Form_Close project/form)", "关闭窗体", "6.0");
            AddOpenDcl("dcl_Control_SetValue", "(dcl_Control_SetValue project/form/control value)",
                "设置控件值", "6.0");
            AddOpenDcl("dcl_Control_GetValue", "(dcl_Control_GetValue project/form/control)",
                "读取控件值", "6.0");
            AddOpenDcl("dcl_Control_SetText", "(dcl_Control_SetText project/form/control text)",
                "设置控件显示文本", "6.0");
            AddOpenDcl("dcl_Control_GetText", "(dcl_Control_GetText project/form/control)",
                "读取控件显示文本", "6.0");
            AddOpenDcl("dcl_Control_SetVisible", "(dcl_Control_SetVisible project/form/control flag)",
                "显示 / 隐藏控件", "6.0");
            AddOpenDcl("dcl_Control_SetEnabled", "(dcl_Control_SetEnabled project/form/control flag)",
                "启用 / 禁用控件", "6.0");
            AddOpenDcl("dcl_Control_SetPicture", "(dcl_Control_SetPicture project/form/control image)",
                "设置控件图片", "6.0");
            AddOpenDcl("dcl_ListBox_AddString", "(dcl_ListBox_AddString project/form/control text)",
                "向列表框追加文本", "6.0");
            AddOpenDcl("dcl_ListBox_GetCurSel", "(dcl_ListBox_GetCurSel project/form/control)",
                "获取列表当前选择", "6.0");
            AddOpenDcl("dcl_ComboBox_AddString", "(dcl_ComboBox_AddString project/form/control text)",
                "向下拉框追加项", "6.0");
            AddOpenDcl("dcl_ComboBox_GetCurSel", "(dcl_ComboBox_GetCurSel project/form/control)",
                "获取下拉框当前选择", "6.0");
            AddOpenDcl("dcl_Grid_AddString", "(dcl_Grid_AddString project/form/control row col text)",
                "向表格单元写入文本", "7.0");
            AddOpenDcl("dcl_Grid_SetCellStyle", "(dcl_Grid_SetCellStyle project/form/control row col style)",
                "设置表格单元样式", "7.0");
            AddOpenDcl("dcl_ListView_AddItem", "(dcl_ListView_AddItem project/form/control text)",
                "向 ListView 追加项", "8.0");
            AddOpenDcl("dcl_ListView_SetItemImage", "(dcl_ListView_SetItemImage project/form/control item image)",
                "设置 ListView 项图标", "8.0");
            AddOpenDcl("dcl_Tree_AddItem", "(dcl_Tree_AddItem project/form/control parent text)",
                "向树控件追加节点", "8.0");
            AddOpenDcl("dcl_MessageBox", "(dcl_MessageBox text [title] [icon])", "显示消息框", "6.0");
        }

        private void LoadFdcl()
        {
            AddFdcl("fdcl:load", "(fdcl:load file)", "加载 .fdcl / .odcl / .dcl 文档", "1.0");
            AddFdcl("fdcl:show", "(fdcl:show dialog [mode])", "显示 Fdcl 对话框", "1.0");
            AddFdcl("fdcl:close", "(fdcl:close dialog)", "关闭 Fdcl 对话框", "1.0");
            AddFdcl("fdcl:set-value", "(fdcl:set-value dialog control value)", "设置控件值", "1.0");
            AddFdcl("fdcl:get-value", "(fdcl:get-value dialog control)", "读取控件值", "1.0");
            AddFdcl("fdcl:add-item", "(fdcl:add-item dialog control text)", "追加列表项", "1.0");
            AddFdcl("fdcl:set-visible", "(fdcl:set-visible dialog control flag)", "显示 / 隐藏控件", "1.0");
            AddFdcl("fdcl:set-enabled", "(fdcl:set-enabled dialog control flag)", "启用 / 禁用控件", "1.0");
            AddFdcl("fdcl:alert", "(fdcl:alert text [title])", "显示兼容 DCL 风格警告框", "1.0");
            AddFdcl("fdcl:open-file", "(fdcl:open-file filter)", "打开文件选择对话框", "1.0");
            AddFdcl("fdcl:on-click", "(fdcl:on-click dialog control callback)", "绑定点击回调", "1.0");
            AddFdcl("fdcl:on-change", "(fdcl:on-change dialog control callback)", "绑定值变更回调", "1.0");
            AddFdcl("fdcl:render", "(fdcl:render dialog)", "渲染 / 重绘对话框", "1.0");
            AddFdcl("fdcl:convert-from-odcl", "(fdcl:convert-from-odcl file)", "将 OpenDCL 转换为 Fdcl", "1.0");
            AddFdcl("fdcl:convert-to-odcl", "(fdcl:convert-to-odcl dialog file)", "将 Fdcl 导出为 OpenDCL", "1.0");
        }

        private void ApplyVersionMetadata()
        {
            Mark(CadApiLanguage.AutoLisp, "command-s", "2015", null, null,
                "替代 command，命令结束后立即返回");
            Mark(CadApiLanguage.AutoLisp, "vl-cmdf", "2000");
            Mark(CadApiLanguage.AutoLisp, "vl-load-com", "2000");
            Mark(CadApiLanguage.AutoLisp, "vl-catch-all-apply", "2000");
            Mark(CadApiLanguage.AutoLisp, "vlax-ldata-get", "2000");
            Mark(CadApiLanguage.AutoLisp, "vla-get-ActiveDocument", "2000");
            Mark(CadApiLanguage.AutoLisp, "vl-string-search", "2000");
            Mark(CadApiLanguage.AutoLisp, "ssget", "2000");
            Mark(CadApiLanguage.AutoLisp, "entmake", "2000");
            Mark(CadApiLanguage.AutoLisp, "entget", "2000");
            Mark(CadApiLanguage.AutoLisp, "dictsearch", "2000");
            Mark(CadApiLanguage.AutoLisp, "vl-sort", "2000");
            Mark(CadApiLanguage.AutoLisp, "vl-remove-if", "2000");

            Mark(CadApiLanguage.Cpp, "acedCommand", "2000", null, "2015",
                "改用 acedCommandS / acedCmd");
            Mark(CadApiLanguage.Cpp, "AcDbAssocAction", "2011");
            Mark(CadApiLanguage.Cpp, "AcDbSubDMesh", "2010");
            Mark(CadApiLanguage.Cpp, "AcDbPointCloudEx", "2016");
            Mark(CadApiLanguage.Cpp, "AcBrBrep", "2007");
            Mark(CadApiLanguage.Cpp, "AcDbRegion.createFromCurves", "2000");
            Mark(CadApiLanguage.Cpp, "gcdbGetObjectId", "2021");
            Mark(CadApiLanguage.Cpp, "zcdbGetObjectId", "2020");
            Mark(CadApiLanguage.Cpp, "NXOpen::BlockStyler", "7.5");
            Mark(CadApiLanguage.Cpp, "NXOpen::CAM", "8.0");

            Mark(CadApiLanguage.CSharp, "BlockStyler", "7.5");
            Mark(CadApiLanguage.CSharp, "CAMSetup", "8.0");
            Mark(CadApiLanguage.CSharp, "Transaction", "2006");
            Mark(CadApiLanguage.CSharp, "BlockTable", "2006");
            Mark(CadApiLanguage.CSharp, "ResultBuffer", "2006");

            Mark(CadApiLanguage.Dcl, "image_button", "2000");
            Mark(CadApiLanguage.Dcl, "slider", "2000");
            Mark(CadApiLanguage.Dcl, "list_box", "2000");

            Mark(CadApiLanguage.OpenDcl, "dcl_Grid_AddString", "7.0");
            Mark(CadApiLanguage.OpenDcl, "dcl_ListView_AddItem", "8.0");
            Mark(CadApiLanguage.OpenDcl, "dcl_Tree_AddItem", "8.0");

            _changes.Add(new CadApiVersionChange
            {
                ApiName = "command-s", Vendor = CadVendor.AutoCAD, Version = "2015",
                ChangeKind = "新增", Note = "同步命令执行，命令结束后立即返回"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "acedCommand", Vendor = CadVendor.AutoCAD, Version = "2015",
                ChangeKind = "弃用", Note = "改用 acedCommandS / acedCmd"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "AcDbAssocAction", Vendor = CadVendor.AutoCAD, Version = "2011",
                ChangeKind = "新增", Note = "关联几何 / 参数化对象"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "AcDbPointCloudEx", Vendor = CadVendor.AutoCAD, Version = "2016",
                ChangeKind = "新增", Note = "扩展点云对象"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "zcdbGetObjectId", Vendor = CadVendor.ZwCAD, Version = "2020",
                ChangeKind = "新增", Note = "按名称查找对象 ID"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "gcdbGetObjectId", Vendor = CadVendor.GstarCAD, Version = "2021",
                ChangeKind = "新增", Note = "按名称查找对象 ID"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "BlockStyler", Vendor = CadVendor.NX, Version = "7.5",
                ChangeKind = "新增", Note = "Block UI Styler 对话框"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "CAMSetup", Vendor = CadVendor.NX, Version = "8.0",
                ChangeKind = "新增", Note = "CAM 加工设置"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "dcl_Grid_AddString", Vendor = CadVendor.AutoCAD, Version = "7.0",
                ChangeKind = "新增", Note = "OpenDCL 表格控件"
            });
            _changes.Add(new CadApiVersionChange
            {
                ApiName = "dcl_ListView_AddItem", Vendor = CadVendor.AutoCAD, Version = "8.0",
                ChangeKind = "新增", Note = "OpenDCL ListView 控件"
            });
        }

        // ───────────────────────────── 辅助 ─────────────────────────────

        public static CadApiLanguage DetectLanguage(string fileNameOrCodeLanguage)
        {
            if (string.IsNullOrEmpty(fileNameOrCodeLanguage)) return CadApiLanguage.AutoLisp;
            string text = fileNameOrCodeLanguage.Trim();
            string lower = text.ToLowerInvariant();

            if (lower.EndsWith(".lsp") || lower.EndsWith(".lisp") || lower.EndsWith(".mnl") ||
                lower == "lisp" || lower == "autolisp") return CadApiLanguage.AutoLisp;
            if (lower.EndsWith(".cs") || lower == "csharp" || lower == "c#") return CadApiLanguage.CSharp;
            if (lower.EndsWith(".cpp") || lower.EndsWith(".cxx") || lower.EndsWith(".cc") ||
                lower.EndsWith(".h") || lower.EndsWith(".hpp") || lower == "cpp" || lower == "c++")
                return CadApiLanguage.Cpp;
            if (lower.EndsWith(".dcl")) return CadApiLanguage.Dcl;
            if (lower.EndsWith(".odcl")) return CadApiLanguage.OpenDcl;
            if (lower.EndsWith(".fdcl") || lower.EndsWith(".fdc")) return CadApiLanguage.Fdcl;
            if (lower.EndsWith(".xaml")) return CadApiLanguage.Xaml;
            if (lower.EndsWith(".grip") || lower.EndsWith(".grs") || lower == "grip") return CadApiLanguage.Grip;
            return CadApiLanguage.AutoLisp;
        }

        private void Add(CadApiDefinition definition)
        {
            if (definition == null || string.IsNullOrEmpty(definition.Name)) return;
            if (string.IsNullOrEmpty(definition.FullName))
            {
                definition.FullName = string.IsNullOrEmpty(definition.Owner)
                    ? definition.Name
                    : definition.Owner + "." + definition.Name;
            }
            if (string.IsNullOrEmpty(definition.Signature)) definition.Signature = definition.Name;
            _definitions.Add(definition);

            string languageKey = definition.Language.ToString();
            List<CadApiDefinition> list;
            if (!_byLanguage.TryGetValue(languageKey, out list))
            {
                list = new List<CadApiDefinition>();
                _byLanguage[languageKey] = list;
            }
            list.Add(definition);

            IndexName(definition.Language, definition.Name, definition);
            string bare = BareName(definition.Name);
            if (!string.Equals(bare, definition.Name, StringComparison.OrdinalIgnoreCase))
            {
                IndexName(definition.Language, bare, definition);
            }
        }

        private void IndexName(CadApiLanguage language, string name, CadApiDefinition definition)
        {
            string nameKey = Key(language, name);
            List<CadApiDefinition> named;
            if (!_byName.TryGetValue(nameKey, out named))
            {
                named = new List<CadApiDefinition>();
                _byName[nameKey] = named;
            }
            named.Add(definition);
        }

        private void AddLisp(string name, string signature, string returnType, string description,
            string introduced, string kind)
        {
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.AutoCAD,
                Language = CadApiLanguage.AutoLisp,
                Owner = "AutoLISP",
                Name = name,
                Signature = signature,
                ReturnType = returnType,
                Description = description,
                Kind = kind,
                IntroducedVersion = introduced
            });
        }

        private void AddDotNet(string fullName, string signature, string returnType, string description,
            string introduced, string module)
        {
            int dot = fullName.LastIndexOf('.');
            string owner = dot > 0 ? fullName.Substring(0, dot) : "AutoCAD .NET";
            string name = dot > 0 ? fullName.Substring(dot + 1) : fullName;
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.AutoCAD,
                Language = CadApiLanguage.CSharp,
                Owner = owner,
                Name = name,
                FullName = fullName,
                Signature = signature,
                ReturnType = returnType,
                Description = description,
                HeaderOrModule = module,
                Kind = "API",
                IntroducedVersion = introduced
            });
        }

        private void AddCpp(CadVendor vendor, string name, string signature, string returnType,
            string description, string introduced, string header, string kind, string owner = null,
            string deprecated = null, string versionNote = null)
        {
            Add(new CadApiDefinition
            {
                Vendor = vendor,
                Language = CadApiLanguage.Cpp,
                Owner = owner ?? "ARX / SDK",
                Name = name,
                Signature = signature,
                ReturnType = returnType,
                Description = description,
                HeaderOrModule = header,
                Kind = kind,
                IntroducedVersion = introduced,
                DeprecatedVersion = deprecated,
                VersionNote = versionNote
            });
        }

        private void AddNx(string fullName, string signature, string returnType, string description,
            string introduced, string header, string kind, string owner)
        {
            int dot = fullName.LastIndexOf('.');
            string resolvedOwner = owner;
            string name = fullName;
            if (dot > 0)
            {
                if (string.IsNullOrEmpty(resolvedOwner)) resolvedOwner = fullName.Substring(0, dot);
                name = fullName.Substring(dot + 1);
            }
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.NX,
                Language = CadApiLanguage.Cpp,
                Owner = resolvedOwner,
                Name = name,
                FullName = fullName,
                Signature = signature,
                ReturnType = returnType,
                Description = description,
                HeaderOrModule = header,
                Kind = kind,
                IntroducedVersion = introduced
            });
        }

        private void AddGrip(string name, string signature, string description, string introduced)
        {
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.NX,
                Language = CadApiLanguage.Grip,
                Owner = "GRIP",
                Name = name,
                Signature = signature,
                Description = description,
                Kind = "Statement",
                IntroducedVersion = introduced
            });
        }

        private void AddDclProperty(string name, string description)
        {
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.AutoCAD,
                Language = CadApiLanguage.Dcl,
                Owner = "DCL",
                Name = name,
                Signature = name + " = ...",
                Description = description,
                Kind = "Property",
                HeaderOrModule = ".dcl",
                IntroducedVersion = "2000"
            });
        }

        private void AddOpenDcl(string name, string signature, string description, string introduced)
        {
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.AutoCAD,
                Language = CadApiLanguage.OpenDcl,
                Owner = "OpenDCL",
                Name = name,
                Signature = signature,
                Description = description,
                Kind = "Function",
                HeaderOrModule = "OpenDCL",
                IntroducedVersion = introduced
            });
        }

        private void AddFdcl(string name, string signature, string description, string introduced)
        {
            Add(new CadApiDefinition
            {
                Vendor = CadVendor.AutoCAD,
                Language = CadApiLanguage.Fdcl,
                Owner = "Fdcl",
                Name = name,
                Signature = signature,
                Description = description,
                Kind = "Function",
                HeaderOrModule = "Fdcl 兼容层",
                IntroducedVersion = introduced
            });
        }

        private void Mark(CadApiLanguage language, string name, string introduced,
            string removed = null, string deprecated = null, string note = null)
        {
            // 同一个函数可能同时来自内置库与补充数据，版本字段要同步到所有同名条目。
            foreach (CadApiDefinition definition in _definitions)
            {
                if (definition.Language != language) continue;
                if (!string.Equals(definition.Name, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(introduced)) definition.IntroducedVersion = introduced;
                if (!string.IsNullOrEmpty(removed)) definition.RemovedVersion = removed;
                if (!string.IsNullOrEmpty(deprecated)) definition.DeprecatedVersion = deprecated;
                if (!string.IsNullOrEmpty(note)) definition.VersionNote = note;
            }
        }

        private void AddDiagnosticIfNeeded(List<CadApiDiagnostic> result, HashSet<string> seen, Match match,
            CadApiLanguage language, CadApiProfile profile, int[] lineStarts)
        {
            string token = match.Groups[1].Value;
            CadApiDefinition definition = Find(language, token);
            if (definition == null && (language == CadApiLanguage.AutoLisp ||
                                       language == CadApiLanguage.OpenDcl ||
                                       language == CadApiLanguage.Fdcl))
            {
                definition = Find(CadApiLanguage.AutoLisp, token)
                             ?? Find(CadApiLanguage.OpenDcl, token)
                             ?? Find(CadApiLanguage.Fdcl, token);
            }
            if (definition == null) return;

            CadApiAvailability availability = definition.GetAvailability(profile);
            if (availability != CadApiAvailability.IntroducedLater &&
                availability != CadApiAvailability.Removed &&
                availability != CadApiAvailability.Deprecated)
            {
                return;
            }

            int lineIndex;
            int column;
            GetLocation(lineStarts, match.Groups[1].Index, out lineIndex, out column);
            string dedup = lineIndex + "|" + column + "|" + definition.Name;
            if (!seen.Add(dedup)) return;

            string message;
            CadApiDiagnosticSeverity severity;
            string code;
            if (availability == CadApiAvailability.IntroducedLater)
            {
                message = definition.Name + " 从 " + definition.IntroducedVersion +
                          " 起才可用，当前目标 " + profile.DisplayName + " 不支持。";
                severity = CadApiDiagnosticSeverity.Warning;
                code = "CADVER002";
            }
            else if (availability == CadApiAvailability.Removed)
            {
                message = definition.Name + " 已在 " + definition.RemovedVersion +
                          " 中移除，当前目标 " + profile.DisplayName + " 不可用。";
                severity = CadApiDiagnosticSeverity.Error;
                code = "CADVER003";
            }
            else
            {
                message = definition.Name + " 自 " + definition.DeprecatedVersion +
                          " 起已弃用" + (string.IsNullOrEmpty(definition.VersionNote)
                              ? "。" : "：" + definition.VersionNote + "。");
                severity = CadApiDiagnosticSeverity.Warning;
                code = "CADVER004";
            }

            result.Add(new CadApiDiagnostic
            {
                Line = lineIndex + 1,
                Column = column,
                Length = definition.Name.Length,
                Severity = severity,
                Code = code,
                Message = message,
                Api = definition
            });
        }

        private static int AvailabilityRank(CadApiAvailability availability)
        {
            switch (availability)
            {
                case CadApiAvailability.Available: return 0;
                case CadApiAvailability.Deprecated: return 1;
                case CadApiAvailability.Unknown: return 2;
                case CadApiAvailability.OtherProduct: return 3;
                case CadApiAvailability.IntroducedLater: return 4;
                default: return 5;
            }
        }

        private static string Key(CadApiLanguage language, string name)
        {
            return language.ToString() + "|" + (name ?? string.Empty).ToLowerInvariant();
        }

        private static string BareName(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            string text = name.Trim();
            // C++ / NX Open 用 :: 限定；AutoLISP 的 fdcl:load 是符号本身的一部分，不能拆。
            int scope = text.LastIndexOf("::", StringComparison.Ordinal);
            if (scope >= 0 && scope < text.Length - 2)
            {
                text = text.Substring(scope + 2);
            }
            else
            {
                int index = text.LastIndexOfAny(new[] { '.', '/', '>' });
                if (index >= 0 && index < text.Length - 1) text = text.Substring(index + 1);
            }
            return text.Trim();
        }

        private static bool OwnerMatches(CadApiDefinition definition, string owner)
        {
            if (definition == null || string.IsNullOrEmpty(owner)) return false;
            string expected = owner.Trim();
            if (string.Equals(definition.Owner, expected, StringComparison.OrdinalIgnoreCase)) return true;
            if (definition.FullName.StartsWith(expected + ".", StringComparison.OrdinalIgnoreCase)) return true;
            if (definition.FullName.StartsWith(expected + "::", StringComparison.OrdinalIgnoreCase)) return true;
            if (definition.FullName.StartsWith(expected + "->", StringComparison.OrdinalIgnoreCase)) return true;
            string bare = BareName(definition.FullName);
            return string.Equals(bare, expected, StringComparison.OrdinalIgnoreCase);
        }

        private static string DetectOwner(string beforeCaret)
        {
            if (string.IsNullOrEmpty(beforeCaret)) return null;
            Match match = Regex.Match(beforeCaret,
                @"([A-Za-z_][A-Za-z0-9_]*)\s*(?:::|\.|->)\s*[A-Za-z0-9_]*$",
                RegexOptions.CultureInvariant);
            return match.Success ? match.Groups[1].Value : null;
        }

        private static bool IsInsideDclBlock(string beforeCaret)
        {
            int open = beforeCaret.LastIndexOf('{');
            int close = beforeCaret.LastIndexOf('}');
            return open > close;
        }

        private static int[] BuildLineStarts(string text)
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] == '\n') starts.Add(i + 1);
            }
            return starts.ToArray();
        }

        private static void GetLocation(int[] lineStarts, int offset, out int lineIndex, out int column)
        {
            int index = Array.BinarySearch(lineStarts, offset);
            if (index < 0) index = ~index - 1;
            if (index < 0) index = 0;
            lineIndex = index;
            column = offset - lineStarts[index];
        }

        private static string StripCommentsAndStrings(string text, CadApiLanguage language)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var builder = new StringBuilder(text.Length);
            bool lisp = language == CadApiLanguage.AutoLisp || language == CadApiLanguage.OpenDcl ||
                        language == CadApiLanguage.Fdcl;
            bool lineCommentSlash = !lisp;

            bool inString = false;
            bool inLineComment = false;
            bool inBlockComment = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                char next = i + 1 < text.Length ? text[i + 1] : '\0';

                if (inLineComment)
                {
                    if (c == '\n')
                    {
                        inLineComment = false;
                        builder.Append(c);
                    }
                    else
                    {
                        builder.Append(' ');
                    }
                    continue;
                }
                if (inBlockComment)
                {
                    if (c == '*' && next == '/')
                    {
                        inBlockComment = false;
                        builder.Append("  ");
                        i++;
                    }
                    else
                    {
                        builder.Append(c == '\n' ? '\n' : ' ');
                    }
                    continue;
                }
                if (inString)
                {
                    if (c == '\\' && i + 1 < text.Length)
                    {
                        builder.Append("  ");
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                        builder.Append(' ');
                    }
                    else
                    {
                        builder.Append(c == '\n' ? '\n' : ' ');
                    }
                    continue;
                }

                if (c == '"')
                {
                    inString = true;
                    builder.Append(' ');
                    continue;
                }
                if (lisp && c == ';')
                {
                    inLineComment = true;
                    builder.Append(' ');
                    continue;
                }
                if (lineCommentSlash && c == '/' && next == '/')
                {
                    inLineComment = true;
                    builder.Append("  ");
                    i++;
                    continue;
                }
                if (c == '/' && next == '*')
                {
                    inBlockComment = true;
                    builder.Append("  ");
                    i++;
                    continue;
                }
                builder.Append(c);
            }
            return builder.ToString();
        }
    }
}
