using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// DCL 属性 / 取值关键字表，供 .dcl 编辑器补全。
    /// 数据来自 @lisp 扩展（Gitee: atlisp/atlispext）的 data/alldclkeys.txt，
    /// 该项目以 MIT 许可发布（Copyright (c) 2022 vitalgg），
    /// 许可证全文见仓库 docs/THIRD-PARTY-NOTICES.md。
    /// </summary>
    public static class DclKeyCatalog
    {
        public const string ResourceName = "FreePress.Debugger.Core.Data.DclKeys.tsv";

        private static readonly List<string> _keys = LoadKeys();

        public static IList<string> Keys
        {
            get { return _keys.AsReadOnly(); }
        }

        public static int Count
        {
            get { return _keys.Count; }
        }

        /// <summary>按前缀取补全（前缀为空时返回全部，按字母序）。</summary>
        public static IList<string> Completions(string prefix, int limit)
        {
            List<string> result = new List<string>();
            string p = prefix ?? string.Empty;
            for (int i = 0; i < _keys.Count; i++)
            {
                if (p.Length == 0 || _keys[i].StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(_keys[i]);
                }
            }
            if (limit > 0 && result.Count > limit)
            {
                result.RemoveRange(limit, result.Count - limit);
            }
            return result;
        }

        private static List<string> LoadKeys()
        {
            List<string> keys = new List<string>();
            try
            {
                Assembly assembly = typeof(DclKeyCatalog).Assembly;
                Stream stream = assembly.GetManifestResourceStream(ResourceName);
                if (stream == null)
                {
                    string[] names = assembly.GetManifestResourceNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (names[i] != null && names[i].EndsWith("DclKeys.tsv", StringComparison.OrdinalIgnoreCase))
                        {
                            stream = assembly.GetManifestResourceStream(names[i]);
                            break;
                        }
                    }
                }

                if (stream == null)
                {
                    return keys;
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
                        string key = parts[0].Trim();
                        if (key.Length > 0 && !keys.Contains(key))
                        {
                            keys.Add(key);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 资源缺失时 DCL 补全退回 LspServer 里的内置小表，不影响其它功能。
            }
            return keys;
        }
    }
}
