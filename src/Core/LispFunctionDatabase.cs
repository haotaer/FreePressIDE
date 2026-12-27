using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;

namespace FreePress.Debugger.Core
{
    public sealed class LispBuiltinFunction
    {
        public string Name { get; set; }
        public string Signature { get; set; }
        public string ReturnType { get; set; }
        public string Category { get; set; }
        public int MinArgs { get; set; }
        public int MaxArgs { get; set; }
        public string Description { get; set; }
        public string DescriptionZh { get; set; }

        /// <summary>
        /// 各参数的类型与用法说明，格式为 "参数名: 类型 - 说明 | 参数名: 类型 - 说明"。
        /// 数据来自 Autodesk 官方函数参考。
        /// </summary>
        public string Parameters { get; set; }

        /// <summary>中文参数说明（来自 Data.db / 葵花宝典），格式同上。</summary>
        public string ParametersZh { get; set; }

        /// <summary>中文返回值说明。</summary>
        public string ReturnZh { get; set; }

        /// <summary>示例代码（可能多行）。</summary>
        public string Example { get; set; }

        /// <summary>来源标记（内置 / Data.db / 葵花宝典 / 用户自定义）。</summary>
        public string Source { get; set; }

        public LispBuiltinFunction()
        {
            Name = string.Empty;
            Signature = string.Empty;
            ReturnType = string.Empty;
            Category = string.Empty;
            Description = string.Empty;
            DescriptionZh = string.Empty;
            Parameters = string.Empty;
            ParametersZh = string.Empty;
            ReturnZh = string.Empty;
            Example = string.Empty;
            Source = string.Empty;
            MinArgs = -1;
            MaxArgs = -1;
        }

        public bool MaxArgsUnlimited
        {
            get { return MaxArgs < 0 && MinArgs >= 0; }
        }

        public string DisplayDescription
        {
            get
            {
                if (!string.IsNullOrEmpty(DescriptionZh))
                {
                    return DescriptionZh;
                }
                return Description ?? string.Empty;
            }
        }

        /// <summary>优先中文的参数说明。</summary>
        public string DisplayParameters
        {
            get
            {
                if (!string.IsNullOrEmpty(ParametersZh))
                {
                    return ParametersZh;
                }
                return Parameters ?? string.Empty;
            }
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// AutoLISP 内置函数目录。数据来自 Autodesk 公开的 AutoLISP 函数参考
    /// （名称与签名属于事实性接口信息），中文说明为本项目自行编写。
    /// </summary>
    public sealed class LispFunctionDatabase
    {
        public const string ResourceName = "FreePress.Debugger.Core.Data.AutoLispFunctions.tsv";

        /// <summary>OpenDCL 的 dcl-* 函数资料（含 dcl- 与 dcl_ 两种拼写）。</summary>
        public const string OpenDclResourceName = "FreePress.Debugger.Core.Data.OpenDclFunctions.tsv";

        /// <summary>FDCL 运行时内置的 fdcl:* / fdcl-* 扩展函数（由 tools\gen-fdcl-functions.ps1 生成）。</summary>
        public const string FdclResourceName = "FreePress.Debugger.Core.Data.FdclFunctions.tsv";

        /// <summary>
        /// AutoCAD 系统变量表。系统变量是符号不是函数，单独存放：
        /// 只参与补全和悬停说明，不进函数字典，避免把 (clayer) 当成合法调用。
        /// </summary>
        public const string SystemVariablesResourceName = "FreePress.Debugger.Core.Data.SystemVariables.tsv";

        private static readonly LispFunctionDatabase _instance = new LispFunctionDatabase();

        private readonly Dictionary<string, LispBuiltinFunction> _functions;

        /// <summary>系统变量名 → 中文说明（可能为空串）。</summary>
        private readonly Dictionary<string, string> _systemVariables;

        public static LispFunctionDatabase Instance
        {
            get { return _instance; }
        }

        public int Count
        {
            get { return _functions.Count; }
        }

        private LispFunctionDatabase()
        {
            _functions = new Dictionary<string, LispBuiltinFunction>(StringComparer.OrdinalIgnoreCase);
            _systemVariables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Reload();
        }

        /// <summary>用户自定义函数库（函数库编辑器的保存目标）。</summary>
        public static string UserLibraryPath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(Path.Combine(appData, "FreePress"), "LispFunctions.user.tsv");
            }
        }

        /// <summary>重新载入内置库与用户覆盖库。</summary>
        public void Reload()
        {
            lock (_functions)
            {
                _functions.Clear();
                LoadEmbedded(ResourceName, "AutoLispFunctions.tsv");
                LoadEmbedded(OpenDclResourceName, "OpenDclFunctions.tsv");
                LoadEmbedded(FdclResourceName, "FdclFunctions.tsv");
                LoadSystemVariables();
                LoadUserLibrary();
                AddMissingCoreForms();
                ApplyChineseDescriptions();
            }
        }

        public LispBuiltinFunction Find(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            LispBuiltinFunction value;
            return _functions.TryGetValue(name, out value) ? value : null;
        }

        public bool Contains(string name)
        {
            return !string.IsNullOrEmpty(name) && _functions.ContainsKey(name);
        }

        /// <summary>名字是否属于 OpenDCL 的 dcl-* / dcl_* 面。</summary>
        public static bool IsOpenDclName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length <= 4)
            {
                return false;
            }
            return name.StartsWith("dcl-", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("dcl_", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>名字是否属于 FDCL 扩展面（fdcl:* 或 fdcl-* 兼容拼写）。</summary>
        public static bool IsFdclName(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Length <= 5)
            {
                return false;
            }
            return name.StartsWith("fdcl:", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("fdcl-", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 给拼错的 fdcl:* 名字找几个最接近的真实函数。
        /// 用户把冒号敲成下划线（fdcl_ui-show）时按官方冒号拼写来比。
        /// </summary>
        public IList<string> SuggestFdcl(string name, int max)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(name) || max <= 0)
            {
                return result;
            }

            string probe = name;
            if (probe.StartsWith("fdcl_", StringComparison.OrdinalIgnoreCase))
            {
                probe = "fdcl:" + probe.Substring(5);
            }
            bool preferDashAlias = name.StartsWith("fdcl-", StringComparison.OrdinalIgnoreCase);

            List<KeyValuePair<int, string>> scored = new List<KeyValuePair<int, string>>();
            foreach (LispBuiltinFunction function in _functions.Values)
            {
                if (!IsFdclName(function.Name))
                {
                    continue;
                }
                bool isDashAlias = function.Name.IndexOf('-') == 4;
                if (isDashAlias != preferDashAlias)
                {
                    continue;
                }
                if (Math.Abs(function.Name.Length - probe.Length) > 4)
                {
                    continue;
                }
                int d = EditDistance(probe, function.Name, 3);
                if (d >= 0)
                {
                    scored.Add(new KeyValuePair<int, string>(d, function.Name));
                }
            }

            scored.Sort(delegate(KeyValuePair<int, string> a, KeyValuePair<int, string> b)
            {
                int c = a.Key.CompareTo(b.Key);
                return c != 0 ? c : string.Compare(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
            });

            int count = Math.Min(max, scored.Count);
            for (int i = 0; i < count; i++)
            {
                result.Add(scored[i].Value);
            }
            return result;
        }
        /// <summary>
        /// 给拼错的 dcl-* 名字找几个最接近的真实函数。
        /// 只建议官方连字符拼写，编辑距离上限 3，距离相同按字典序。
        /// </summary>
        public IList<string> SuggestOpenDcl(string name, int max)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(name) || max <= 0)
            {
                return result;
            }

            List<KeyValuePair<int, string>> scored = new List<KeyValuePair<int, string>>();
            foreach (LispBuiltinFunction function in _functions.Values)
            {
                if (!IsOpenDclName(function.Name) || function.Name.IndexOf('_', 4) >= 0)
                {
                    continue;
                }
                if (Math.Abs(function.Name.Length - name.Length) > 4)
                {
                    continue;
                }
                int d = EditDistance(name, function.Name, 3);
                if (d >= 0)
                {
                    scored.Add(new KeyValuePair<int, string>(d, function.Name));
                }
            }

            scored.Sort(delegate (KeyValuePair<int, string> a, KeyValuePair<int, string> b)
            {
                int c = a.Key.CompareTo(b.Key);
                return c != 0 ? c : string.Compare(a.Value, b.Value, StringComparison.OrdinalIgnoreCase);
            });

            int count = Math.Min(max, scored.Count);
            for (int i = 0; i < count; i++)
            {
                result.Add(scored[i].Value);
            }
            return result;
        }

        /// <summary>大小写不敏感的编辑距离；超过 limit 直接返回 -1，省掉长距离计算。</summary>
        private static int EditDistance(string left, string right, int limit)
        {
            string a = (left ?? string.Empty).ToLowerInvariant();
            string b = (right ?? string.Empty).ToLowerInvariant();
            if (a.Length == 0) return b.Length <= limit ? b.Length : -1;
            if (b.Length == 0) return a.Length <= limit ? a.Length : -1;
            if (Math.Abs(a.Length - b.Length) > limit) return -1;

            int[] prev = new int[b.Length + 1];
            int[] cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;

            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int v = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
                    cur[j] = v;
                    if (v < rowMin) rowMin = v;
                }
                if (rowMin > limit) return -1;
                int[] swap = prev; prev = cur; cur = swap;
            }
            return prev[b.Length] <= limit ? prev[b.Length] : -1;
        }

        public IEnumerable<LispBuiltinFunction> All
        {
            get { return _functions.Values; }
        }

        public IList<LispCompletionItem> GetCompletionItems(string prefix, int limit)
        {
            List<LispBuiltinFunction> matches = new List<LispBuiltinFunction>();
            string normalized = (prefix ?? string.Empty).ToLowerInvariant();

            foreach (LispBuiltinFunction function in _functions.Values)
            {
                if (normalized.Length == 0 || function.Name.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(function);
                }
            }

            matches.Sort(delegate(LispBuiltinFunction a, LispBuiltinFunction b)
            {
                int exactA = string.Equals(a.Name, prefix, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                int exactB = string.Equals(b.Name, prefix, StringComparison.OrdinalIgnoreCase) ? 0 : 1;
                int c = exactA.CompareTo(exactB);
                if (c != 0) return c;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            List<LispCompletionItem> items = new List<LispCompletionItem>();
            int max = limit > 0 ? Math.Min(limit, matches.Count) : matches.Count;
            for (int i = 0; i < max; i++)
            {
                LispBuiltinFunction function = matches[i];
                string detail = function.DisplayDescription;
                // dcl-* / fdcl:* 的补全项直接把签名排在最前，选中即可看清每个参数
                if ((IsOpenDclName(function.Name) || IsFdclName(function.Name)) && !string.IsNullOrEmpty(function.Signature))
                {
                    detail = function.Signature + "   " + detail;
                }
                LispCompletionItem item = new LispCompletionItem(function.Name, LispCompletionKind.BuiltinFunction,
                    detail);
                items.Add(item);
            }
            return items;
        }

        public string GetCallTip(string name)
        {
            LispBuiltinFunction function = Find(name);
            if (function == null)
            {
                return string.Empty;
            }

            StringBuilder sb = new StringBuilder();
            if (!string.IsNullOrEmpty(function.Signature))
            {
                sb.Append(function.Signature);
            }
            else
            {
                sb.Append('(').Append(function.Name).Append(" ...)");
            }

            if (!string.IsNullOrEmpty(function.ReturnType))
            {
                sb.Append("  →  ").Append(function.ReturnType);
            }

            if (!string.IsNullOrEmpty(function.DisplayDescription))
            {
                sb.Append("\n").Append(function.DisplayDescription);
            }

            if (!string.IsNullOrEmpty(function.DisplayParameters))
            {
                sb.Append("\n参数:");
                string[] items = function.DisplayParameters.Split(new string[] { " | " }, StringSplitOptions.None);
                for (int i = 0; i < items.Length; i++)
                {
                    string item = (items[i] ?? string.Empty).Trim();
                    if (item.Length == 0)
                    {
                        continue;
                    }
                    sb.Append("\n  ").Append(item);
                }
            }

            return sb.ToString();
        }

        /// <summary>名字是否为 AutoCAD 系统变量。</summary>
        public bool IsSystemVariable(string name)
        {
            return !string.IsNullOrEmpty(name) && _systemVariables.ContainsKey(name);
        }

        /// <summary>系统变量的说明文字；不是系统变量时返回 null。</summary>
        public string GetSystemVariableDescription(string name)
        {
            string desc;
            return !string.IsNullOrEmpty(name) && _systemVariables.TryGetValue(name, out desc) ? desc : null;
        }

        /// <summary>
        /// 系统变量补全：按前缀筛，按字母序截断。
        /// 系统变量不是函数，单独一路，不混进函数字典。
        /// </summary>
        public IList<string> GetSystemVariableCompletions(string prefix, int limit)
        {
            List<string> matches = new List<string>();
            string p = prefix ?? string.Empty;
            foreach (string name in _systemVariables.Keys)
            {
                if (p.Length == 0 || name.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(name);
                }
            }

            matches.Sort(StringComparer.OrdinalIgnoreCase);
            if (limit > 0 && matches.Count > limit)
            {
                matches.RemoveRange(limit, matches.Count - limit);
            }
            return matches;
        }

        private void LoadSystemVariables()
        {
            _systemVariables.Clear();
            try
            {
                Assembly assembly = typeof(LispFunctionDatabase).Assembly;
                Stream stream = assembly.GetManifestResourceStream(SystemVariablesResourceName);
                if (stream == null)
                {
                    string[] names = assembly.GetManifestResourceNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (names[i] != null && names[i].EndsWith("SystemVariables.tsv", StringComparison.OrdinalIgnoreCase))
                        {
                            stream = assembly.GetManifestResourceStream(names[i]);
                            break;
                        }
                    }
                }

                if (stream == null)
                {
                    return;
                }

                using (stream)
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    string line;
                    bool header = true;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (header)
                        {
                            header = false;
                            if (line.StartsWith("name\t", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                        }

                        if (line.Length == 0)
                        {
                            continue;
                        }

                        string[] parts = line.Split('\t');
                        string name = parts[0].Trim();
                        if (name.Length == 0)
                        {
                            continue;
                        }
                        _systemVariables[name] = parts.Length > 1 ? parts[1].Trim() : string.Empty;
                    }
                }
            }
            catch (Exception)
            {
                // 资源缺失时只是少了系统变量补全，不影响其它功能。
            }
        }

        private void LoadEmbedded(string resourceName, string shortName)
        {
            try
            {
                Assembly assembly = typeof(LispFunctionDatabase).Assembly;
                Stream stream = assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                {
                    string[] names = assembly.GetManifestResourceNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (names[i] != null && names[i].EndsWith(shortName, StringComparison.OrdinalIgnoreCase))
                        {
                            stream = assembly.GetManifestResourceStream(names[i]);
                            break;
                        }
                    }
                }

                if (stream == null)
                {
                    return;
                }

                using (stream)
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    string line;
                    bool header = true;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (header)
                        {
                            header = false;
                            if (line.StartsWith("name\t", StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }
                        }

                        if (line.Length == 0)
                        {
                            continue;
                        }

                        string[] parts = line.Split('\t');
                        if (parts.Length < 7)
                        {
                            continue;
                        }

                        LispBuiltinFunction function = ParseRow(parts);
                        if (function == null)
                        {
                            continue;
                        }

                        _functions[function.Name] = function;
                    }
                }
            }
            catch (Exception)
            {
                // 资源缺失或损坏时保留内置核心函数，编辑器仍可工作。
            }
        }

        private static LispBuiltinFunction ParseRow(string[] parts)
        {
            LispBuiltinFunction function = new LispBuiltinFunction
            {
                Name = parts[0].Trim(),
                Signature = parts[1].Trim(),
                ReturnType = parts[2].Trim(),
                Category = parts[3].Trim(),
                MinArgs = ParseInt(parts[4]),
                MaxArgs = ParseInt(parts[5]),
                Description = parts[6].Trim(),
                Parameters = GetPart(parts, 7),
                DescriptionZh = GetPart(parts, 8),
                ParametersZh = GetPart(parts, 9),
                Example = GetPart(parts, 10),
                ReturnZh = GetPart(parts, 11)
            };

            if (function.Name.Length == 0)
            {
                return null;
            }

            // 用签名重新推导参数个数，但只允许“放宽”（把误判的最小值调小、把受限的最大值放开），
            // 避免签名解析缺陷反而制造新的误报。
            int calcMin;
            int calcMax;
            if (TryComputeArity(function.Signature, out calcMin, out calcMax))
            {
                if (calcMin >= 0 && (function.MinArgs < 0 || function.MinArgs > calcMin))
                {
                    function.MinArgs = calcMin;
                }
                if (calcMax < 0)
                {
                    function.MaxArgs = -1;
                }
                else if (function.MaxArgs < 0 || function.MaxArgs < calcMax)
                {
                    function.MaxArgs = calcMax;
                }
            }

            return function;
        }

        private static string GetPart(string[] parts, int index)
        {
            return parts.Length > index ? (parts[index] ?? string.Empty).Trim() : string.Empty;
        }

        /// <summary>
        /// 载入用户自定义函数库（%APPDATA%\FreePress\LispFunctions.user.tsv）。
        /// 同名函数只覆盖用户填写了内容的字段，其余保留内置数据。
        /// </summary>
        private void LoadUserLibrary()
        {
            try
            {
                string path = UserLibraryPath;
                if (!File.Exists(path))
                {
                    return;
                }

                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (line.Length == 0 || line.StartsWith("name\t", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string[] parts = line.Split('\t');
                    if (parts.Length >= 2 && string.Equals(parts[1].Trim(), "#DELETED", StringComparison.OrdinalIgnoreCase))
                    {
                        // 函数库编辑器里的“删除”标记：同时移除内置与用户函数。
                        _functions.Remove(parts[0].Trim());
                        continue;
                    }

                    LispBuiltinFunction user = ParseRow(parts);
                    if (user == null)
                    {
                        continue;
                    }

                    LispBuiltinFunction existing;
                    if (!_functions.TryGetValue(user.Name, out existing))
                    {
                        user.Source = "用户";
                        _functions[user.Name] = user;
                        continue;
                    }

                    if (!string.IsNullOrEmpty(user.Signature)) existing.Signature = user.Signature;
                    if (!string.IsNullOrEmpty(user.ReturnType)) existing.ReturnType = user.ReturnType;
                    if (!string.IsNullOrEmpty(user.Category)) existing.Category = user.Category;
                    if (!string.IsNullOrEmpty(user.Description)) existing.Description = user.Description;
                    if (!string.IsNullOrEmpty(user.DescriptionZh)) existing.DescriptionZh = user.DescriptionZh;
                    if (!string.IsNullOrEmpty(user.Parameters)) existing.Parameters = user.Parameters;
                    if (!string.IsNullOrEmpty(user.ParametersZh)) existing.ParametersZh = user.ParametersZh;
                    if (!string.IsNullOrEmpty(user.ReturnZh)) existing.ReturnZh = user.ReturnZh;
                    if (!string.IsNullOrEmpty(user.Example)) existing.Example = user.Example;
                    if (user.MinArgs >= 0) existing.MinArgs = user.MinArgs;
                    if (user.MaxArgs != -1) existing.MaxArgs = user.MaxArgs;
                    existing.Source = "用户";
                }
            }
            catch (Exception)
            {
                // 用户库损坏时忽略，不影响内置数据。
            }
        }

        /// <summary>把一条函数记录序列化为 12 列 TSV 行（供函数库编辑器保存）。</summary>
        public static string ToTsvLine(LispBuiltinFunction f)
        {
            if (f == null)
            {
                return string.Empty;
            }

            string[] cells = new string[]
            {
                f.Name, f.Signature, f.ReturnType, f.Category,
                f.MinArgs.ToString(CultureInfo.InvariantCulture),
                f.MaxArgs.ToString(CultureInfo.InvariantCulture),
                f.Description, f.Parameters, f.DescriptionZh, f.ParametersZh,
                f.Example, f.ReturnZh
            };

            for (int i = 0; i < cells.Length; i++)
            {
                cells[i] = System.Text.RegularExpressions.Regex.Replace(cells[i] ?? string.Empty, "[\t\r\n]+", " ").Trim();
            }
            return string.Join("\t", cells);
        }

        /// <summary>TSV 表头（与内置资源一致）。</summary>
        public const string TsvHeader = "name\tsignature\treturnType\tcategory\tminArgs\tmaxArgs\tdescription\tparameters\tdescriptionZh\tparametersZh\texample\treturnZh";

        private static readonly object _userLibraryLock = new object();

        /// <summary>
        /// 把一条用户函数追加写入用户库（同名则覆盖、含 #DELETED 时恢复），随后立即 Reload 使分析器生效。
        /// 文件级操作线程安全。
        /// </summary>
        public static void AddUserFunctionOverride(LispBuiltinFunction function)
        {
            if (function == null || string.IsNullOrEmpty(function.Name))
            {
                return;
            }

            lock (_userLibraryLock)
            {
                string path = UserLibraryPath;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string line = ToTsvLine(function);
                string[] all = File.Exists(path) ? File.ReadAllLines(path, Encoding.UTF8) : new string[0];

                bool replaced = false;
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.IsNullOrEmpty(all[i]))
                    {
                        continue;
                    }
                    string[] parts = all[i].Split('\t');
                    if (parts.Length >= 1 &&
                        string.Equals(parts[0].Trim(), function.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        // 已存在该名称（含 #DELETED 恢复），覆盖该行为新记录。
                        all[i] = line;
                        replaced = true;
                        break;
                    }
                }

                List<string> lines = new List<string>(all);
                if (!replaced)
                {
                    if (lines.Count == 0)
                    {
                        lines.Add(TsvHeader);
                    }
                    lines.Add(line);
                }

                File.WriteAllLines(path, lines, Encoding.UTF8);
            }

            Instance.Reload();
        }

        /// <summary>把一条用户函数从用户库标记为删除（#DELETED），并立即 Reload。</summary>
        public static void DeleteUserFunctionOverride(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            lock (_userLibraryLock)
            {
                string path = UserLibraryPath;
                if (!File.Exists(path))
                {
                    return;
                }
                string[] all = File.ReadAllLines(path, Encoding.UTF8);
                bool changed = false;
                for (int i = 0; i < all.Length; i++)
                {
                    if (string.IsNullOrEmpty(all[i]))
                    {
                        continue;
                    }
                    string[] parts = all[i].Split('\t');
                    if (parts.Length >= 1 &&
                        string.Equals(parts[0].Trim(), name, StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(parts[1].Trim(), "#DELETED", StringComparison.OrdinalIgnoreCase))
                    {
                        parts[1] = "#DELETED";
                        all[i] = string.Join("\t", parts);
                        changed = true;
                        break;
                    }
                }
                if (changed)
                {
                    File.WriteAllLines(path, all, Encoding.UTF8);
                }
            }

            Instance.Reload();
        }

        private static int ParseInt(string value)
        {
            int result;
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out result))
            {
                return result;
            }
            return -1;
        }

        private void AddMissingCoreForms()
        {
            AddCore("defun", "(defun name (arg ... [/ local ...]) expr ...)", "Symbol", "特殊形式", 2, -1);
            AddCore("defun-q", "(defun-q name (arg ... [/ local ...]) expr ...)", "List", "特殊形式", 2, -1);
            AddCore("lambda", "(lambda (arg ... [/ local ...]) expr ...)", "Function", "特殊形式", 1, -1);
            AddCore("progn", "(progn expr ...)", "任意", "特殊形式", 0, -1);
            AddCore("quote", "(quote expr)", "任意", "特殊形式", 1, 1);
            AddCore("function", "(function name)", "Function", "特殊形式", 1, 1);
            AddCore("setq", "(setq sym value ...)", "任意", "特殊形式", 2, -1);
            AddCore("if", "(if test then [else])", "任意", "特殊形式", 2, 3);
            AddCore("cond", "(cond (test expr ...) ...)", "任意", "特殊形式", 0, -1);
            AddCore("while", "(while test expr ...)", "nil", "特殊形式", 1, -1);
            AddCore("repeat", "(repeat count expr ...)", "任意", "特殊形式", 1, -1);
            AddCore("foreach", "(foreach name list expr ...)", "任意", "特殊形式", 2, -1);
            AddCore("and", "(and expr ...)", "T or nil", "核心", 0, -1);
            AddCore("or", "(or expr ...)", "T or nil", "核心", 0, -1);
            AddCore("not", "(not item)", "T or nil", "核心", 1, 1);
            AddCore("command", "(command arg ...)", "nil", "核心", 0, -1);
            AddCore("command-s", "(command-s arg ...)", "nil", "核心", 0, -1);
            AddCore("vl-cmdf", "(vl-cmdf arg ...)", "T or nil", "核心", 0, -1);
            AddCore("eval", "(eval expr)", "任意", "核心", 1, 1);
            AddCore("apply", "(apply function list)", "任意", "核心", 2, 2);
            AddCore("mapcar", "(mapcar function list ...)", "List", "核心", 2, -1);
        }

        private void AddCore(string name, string signature, string returnType, string category, int min, int max)
        {
            if (_functions.ContainsKey(name))
            {
                return;
            }

            _functions[name] = new LispBuiltinFunction
            {
                Name = name,
                Signature = signature,
                ReturnType = returnType,
                Category = category,
                MinArgs = min,
                MaxArgs = max
            };
        }

        private void ApplyChineseDescriptions()
        {
            SetZh("defun", "定义命名函数：名称、参数表（/ 之后为局部变量）和函数体。");
            SetZh("defun-q", "以列表结构定义函数，便于运行期修改函数体。");
            SetZh("lambda", "创建匿名函数，常用于 mapcar、apply 或 vl-catch-all-apply。");
            SetZh("progn", "按顺序求值多个表达式，返回最后一个表达式的值。");
            SetZh("quote", "阻止表达式求值，返回表达式本身（等价于 '表达式）。");
            SetZh("function", "引用函数对象（等价于 #'函数名）。");
            SetZh("setq", "给一个或多个符号赋值：(setq 变量 值 ...)。");
            SetZh("if", "条件判断：(if 条件 真分支 [假分支])。");
            SetZh("cond", "多分支条件判断，每个分支为 (测试 表达式...)。");
            SetZh("while", "条件为真时循环执行循环体。");
            SetZh("repeat", "重复执行循环体指定次数。");
            SetZh("foreach", "遍历列表，把每个元素依次赋给变量后执行循环体。");
            SetZh("and", "逻辑与；任一参数为 nil 时返回 nil。");
            SetZh("or", "逻辑或；返回第一个非 nil 的值。");
            SetZh("not", "逻辑非；参数为 nil 返回 T，否则返回 nil。");
            SetZh("null", "判断值是否为 nil。");
            SetZh("car", "返回列表的第一个元素。");
            SetZh("cdr", "返回去掉第一个元素后的列表。");
            SetZh("cadr", "返回列表的第二个元素，等价于 (car (cdr list))。");
            SetZh("caddr", "返回列表的第三个元素。");
            SetZh("cons", "把元素加到列表头部，或构造点对。");
            SetZh("list", "把参数组成列表。");
            SetZh("append", "连接多个列表。");
            SetZh("length", "返回列表元素个数或字符串长度。");
            SetZh("nth", "返回列表中指定序号的元素（从 0 开始）。");
            SetZh("last", "返回列表的最后一个元素。");
            SetZh("member", "查找元素在列表中的首次出现，返回从该元素开始的剩余列表。");
            SetZh("assoc", "在关联列表中按键查找并返回对应点对。");
            SetZh("subst", "在列表中替换旧元素为新元素。");
            SetZh("reverse", "反转列表元素顺序。");
            SetZh("mapcar", "对列表的每个元素调用函数，返回结果列表。");
            SetZh("apply", "把参数列表展开后调用函数。");
            SetZh("eval", "求值一个表达式。");
            SetZh("atom", "判断值是否为原子（非列表）。");
            SetZh("listp", "判断值是否为列表。");
            SetZh("numberp", "判断值是否为数字。");
            SetZh("stringp", "判断值是否为字符串。");
            SetZh("symbolp", "判断值是否为符号。");
            SetZh("boundp", "判断符号是否已有绑定值。");
            SetZh("equal", "比较两个表达式是否相等（可比较列表）。");
            SetZh("eq", "比较两个表达式是否为同一对象。");
            SetZh("=", "数值相等比较。");
            SetZh("/=", "数值不等比较。");
            SetZh("<", "数值小于比较。");
            SetZh("<=", "数值小于或等于比较。");
            SetZh(">", "数值大于比较。");
            SetZh(">=", "数值大于或等于比较。");
            SetZh("+", "数值加法，也支持字符串/列表拼接。");
            SetZh("-", "数值减法。");
            SetZh("*", "数值乘法。");
            SetZh("/", "数值除法。");
            SetZh("1+", "数值加一。");
            SetZh("1-", "数值减一。");
            SetZh("abs", "返回绝对值。");
            SetZh("fix", "把实数截断为整数。");
            SetZh("float", "把整数转换为实数。");
            SetZh("itoa", "整数转字符串。");
            SetZh("atoi", "字符串转整数。");
            SetZh("rtos", "实数按指定格式和精度转换为字符串。");
            SetZh("angtos", "角度按指定格式转换为字符串。");
            SetZh("distof", "字符串转换为实数。");
            SetZh("type", "返回值的类型（如 INT、REAL、STR、LIST、SYM 等）。");
            SetZh("princ", "输出值到命令行，字符串不带引号；可用于无痕输出。");
            SetZh("prin1", "输出值到命令行，字符串带引号。");
            SetZh("print", "输出值并在前后加换行和空格。");
            SetZh("prompt", "在命令行显示提示信息。");
            SetZh("terpri", "在命令行输出换行。");
            SetZh("getstring", "暂停等待用户输入字符串。");
            SetZh("getint", "暂停等待用户输入整数。");
            SetZh("getreal", "暂停等待用户输入实数。");
            SetZh("getpoint", "暂停等待用户拾取点。");
            SetZh("getcorner", "以矩形方式等待用户拾取另一个角点。");
            SetZh("getdist", "暂停等待用户输入距离。");
            SetZh("getangle", "暂停等待用户输入角度。");
            SetZh("getkword", "暂停等待用户输入关键字（需先 initget）。");
            SetZh("initget", "为下一次 getxxx 调用设置关键字和输入限制。");
            SetZh("entget", "获取图元的 DXF 数据列表。");
            SetZh("entmod", "修改图元数据并更新图形数据库。");
            SetZh("entmake", "根据 DXF 数据列表创建新图元。");
            SetZh("entdel", "删除或恢复图元。");
            SetZh("entnext", "返回图形数据库中指定图元之后的下一个图元。");
            SetZh("entlast", "返回图形数据库中最后一个图元。");
            SetZh("entsel", "等待用户选择单个对象，返回 (图元名 . 点)。");
            SetZh("ssget", "创建选择集，可按过滤器筛选。");
            SetZh("sslength", "返回选择集中的对象数量。");
            SetZh("ssname", "返回选择集中指定序号的对象名。");
            SetZh("ssadd", "向选择集添加对象。");
            SetZh("ssdel", "从选择集删除对象。");
            SetZh("ssmember", "判断对象是否在选择集中。");
            SetZh("command", "执行 AutoCAD 命令，参数按命令行顺序传入。");
            SetZh("command-s", "执行 AutoCAD 命令并在命令结束后立即返回。");
            SetZh("vl-cmdf", "执行 AutoCAD 命令，先检查参数再执行。");
            SetZh("load", "加载 .lsp/.fas/.vlx 文件。");
            SetZh("vl-load-com", "加载 Visual LISP ActiveX 扩展函数（vlax-*、vla-*）。");
            SetZh("vl-catch-all-apply", "调用函数并捕获运行时错误，返回错误对象而不是中断程序。");
            SetZh("vl-catch-all-error-p", "判断返回值是否为 vl-catch-all-apply 捕获的错误对象。");
            SetZh("vl-catch-all-error-message", "返回捕获到的错误消息文本。");
            SetZh("vl-string-search", "在字符串中查找子串，返回起始位置（从 0 开始）或 nil。");
            SetZh("vl-string-subst", "在字符串中替换子串。");
            SetZh("vl-string-left-trim", "删除字符串左侧指定字符。");
            SetZh("vl-string-right-trim", "删除字符串右侧指定字符。");
            SetZh("vl-string-trim", "删除字符串两端的指定字符。");
            SetZh("vl-string->list", "把字符串转换为字符编码列表。");
            SetZh("vl-list->string", "把字符编码列表转换为字符串。");
            SetZh("vl-position", "返回元素在列表中的序号（从 0 开始）或 nil。");
            SetZh("vl-remove", "删除列表中所有等于指定值的元素。");
            SetZh("vl-remove-if", "删除列表中使谓词返回真的元素。");
            SetZh("vl-remove-if-not", "保留列表中使谓词返回真的元素。");
            SetZh("vl-sort", "按比较函数排序列表并删除重复元素。");
            SetZh("vl-sort-i", "按比较函数排序列表，返回原索引顺序。");
            SetZh("vl-every", "判断列表中是否所有元素都满足谓词。");
            SetZh("vl-some", "判断列表中是否存在满足谓词的元素。");
            SetZh("vl-member-if", "返回列表中第一个满足谓词的元素及其后的剩余部分。");
            SetZh("vl-princ-to-string", "把值转换为适合 princ 输出的字符串。");
            SetZh("vl-prin1-to-string", "把值转换为适合 prin1 输出的字符串。");
            SetZh("vl-symbol-value", "读取符号的当前值。");
            SetZh("vl-symbol-name", "返回符号名称字符串。");
            SetZh("vl-symbolp", "判断值是否为符号。");
        }

        private void SetZh(string name, string description)
        {
            LispBuiltinFunction function;
            if (_functions.TryGetValue(name, out function))
            {
                function.DescriptionZh = description;
            }
        }

        /// <summary>
        /// 从签名推导必选/最大参数个数。无法可靠推导时返回 false。
        /// </summary>
        public static bool TryComputeArity(string signature, out int minArgs, out int maxArgs)
        {
            minArgs = -1;
            maxArgs = -1;
            if (string.IsNullOrEmpty(signature))
            {
                return false;
            }

            string text = signature.Trim();
            int open = text.IndexOf('(');
            int close = text.LastIndexOf(')');
            if (open < 0 || close <= open)
            {
                return false;
            }

            string body = CollapseSignatureLiterals(text.Substring(open + 1, close - open - 1));
            bool optional = false;
            bool unlimited = false;
            int required = 0;
            int optionalCount = 0;
            int depth = 0;
            int i = 0;

            // 跳过签名中的函数名本身。
            while (i < body.Length && char.IsWhiteSpace(body[i]))
            {
                i++;
            }
            while (i < body.Length && !char.IsWhiteSpace(body[i]) && body[i] != '[' && body[i] != ']')
            {
                i++;
            }

            while (i < body.Length)
            {
                char c = body[i];
                if (c == '[')
                {
                    depth++;
                    optional = true;
                    i++;
                    continue;
                }
                if (c == ']')
                {
                    depth--;
                    if (depth <= 0)
                    {
                        depth = 0;
                        optional = false;
                    }
                    i++;
                    continue;
                }

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                if (c == '.')
                {
                    int dotCount = 0;
                    int j = i;
                    while (j < body.Length && body[j] == '.')
                    {
                        dotCount++;
                        j++;
                    }
                    if (dotCount >= 2)
                    {
                        unlimited = true;
                        i = j;
                        continue;
                    }
                }

                if (c == '/' || c == '|')
                {
                    // 参数表里的 / 通常只是说明分隔，不是参数。
                    i++;
                    continue;
                }

                // 读取一个参数记号
                int start = i;
                while (i < body.Length && !char.IsWhiteSpace(body[i]) && body[i] != '[' && body[i] != ']')
                {
                    i++;
                }

                string token = body.Substring(start, i - start).Trim();
                if (token.Length == 0)
                {
                    continue;
                }

                if (token.EndsWith("...", StringComparison.Ordinal))
                {
                    unlimited = true;
                    if (!optional)
                    {
                        required++;
                    }
                    else
                    {
                        optionalCount++;
                    }
                    continue;
                }

                // 形如 (mapcar function list1... listn) 里 “list1...” 之后的 listn
                // 只是重复参数的占位命名，不能再算一个必需参数。
                if (unlimited)
                {
                    continue;
                }

                if (optional)
                {
                    optionalCount++;
                }
                else
                {
                    required++;
                }
            }

            minArgs = required;
            maxArgs = unlimited ? -1 : required + optionalCount;
            return true;
        }

        /// <summary>
        /// 把签名里的示例字面量折叠成单个占位符：字符串 "a b"、带转义的 "(x)"、以及
        /// '(a b) / '((a b) (c d)) 这类带引号列表各算一个参数，避免按空格拆成多个。
        /// </summary>
        private static string CollapseSignatureLiterals(string body)
        {
            if (string.IsNullOrEmpty(body))
            {
                return body;
            }

            StringBuilder sb = new StringBuilder(body.Length);
            for (int q = 0; q < body.Length; q++)
            {
                char ch = body[q];
                if (ch == '\'' && q + 1 < body.Length && body[q + 1] == '(')
                {
                    int depth = 0;
                    int r = q + 1;
                    for (; r < body.Length; r++)
                    {
                        char rc = body[r];
                        if (rc == '"')
                        {
                            r++;
                            while (r < body.Length && body[r] != '"')
                            {
                                if (body[r] == '\\') r++;
                                r++;
                            }
                            continue;
                        }
                        if (rc == '(') depth++;
                        else if (rc == ')') { depth--; if (depth == 0) break; }
                    }
                    sb.Append("'x");
                    q = r;
                    continue;
                }
                if (ch == '"')
                {
                    int r = q + 1;
                    while (r < body.Length && body[r] != '"')
                    {
                        if (body[r] == '\\') r++;
                        r++;
                    }
                    sb.Append("\"x\"");
                    q = r;
                    continue;
                }
                sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
