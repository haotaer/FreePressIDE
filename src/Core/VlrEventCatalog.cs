using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;

namespace FreePress.Debugger.Core
{
    /// <summary>
    /// Visual LISP 反应器事件标识（<c>:vlr-modified</c> 这类关键字）表，供补全使用。
    /// 事件名清单取自 @lisp 扩展（Gitee: atlisp/atlispext）的 data/alllispkeys.txt，
    /// 该项目以 MIT 许可发布（Copyright (c) 2022 vitalgg），
    /// 许可证全文见仓库 docs/THIRD-PARTY-NOTICES.md。
    /// </summary>
    public static class VlrEventCatalog
    {
        public const string ResourceName = "FreePress.Debugger.Core.Data.VlrEventIds.tsv";

        /// <summary>与事件同属一个命名空间、但不是事件名的关键字（vlax-import-type-library 参数等）。</summary>
        private static readonly string[] _extraKeywords =
        {
            ":prog-id", ":tlb-filename", ":methods-prefix", ":properties-prefix", ":constants-prefix"
        };

        private static readonly List<string> _events = LoadEvents();
        private static readonly HashSet<string> _eventSet =
            new HashSet<string>(_events, StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, string> _descriptions = LoadDescriptions();

        public static IList<string> Events
        {
            get { return _events.AsReadOnly(); }
        }

        public static int Count
        {
            get { return _events.Count; }
        }

        public static IList<string> ExtraKeywords
        {
            get { return Array.AsReadOnly(_extraKeywords); }
        }

        public static bool IsEventId(string name)
        {
            return !string.IsNullOrEmpty(name) && _eventSet.Contains(name);
        }

        public static string GetDescription(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return string.Empty;
            }
            string text;
            return _descriptions.TryGetValue(name, out text) ? text : string.Empty;
        }

        /// <summary>补全候选：事件名在前，其次同命名空间的其它关键字。</summary>
        public static IList<string> Completions(string prefix, int limit)
        {
            List<string> result = new List<string>();
            string p = prefix ?? string.Empty;
            for (int i = 0; i < _events.Count; i++)
            {
                if (p.Length == 0 || _events[i].StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(_events[i]);
                }
            }
            for (int i = 0; i < _extraKeywords.Length; i++)
            {
                if ((p.Length == 0 || _extraKeywords[i].StartsWith(p, StringComparison.OrdinalIgnoreCase))
                    && !result.Contains(_extraKeywords[i]))
                {
                    result.Add(_extraKeywords[i]);
                }
            }
            if (limit > 0 && result.Count > limit)
            {
                result.RemoveRange(limit, result.Count - limit);
            }
            return result;
        }

        /// <summary>拼错事件名时给候选（编辑距离 <= 3）。</summary>
        public static IList<string> Suggest(string name, int limit)
        {
            List<string> result = new List<string>();
            if (string.IsNullOrEmpty(name) || name.Length < 4)
            {
                return result;
            }
            int max = Math.Min(3, name.Length / 3);
            for (int i = 0; i < _events.Count; i++)
            {
                if (Math.Abs(_events[i].Length - name.Length) <= max &&
                    EditDistance(name, _events[i]) <= max)
                {
                    result.Add(_events[i]);
                }
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            if (limit > 0 && result.Count > limit)
            {
                result.RemoveRange(limit, result.Count - limit);
            }
            return result;
        }

        private static Dictionary<string, string> LoadDescriptions()
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string text = LoadResourceText();
            if (text == null)
            {
                return map;
            }
            string[] lines = text.Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Length == 0)
                {
                    continue;
                }
                string[] parts = line.Split('\t');
                if (parts.Length >= 2 && parts[1].Trim().Length > 0 && !map.ContainsKey(parts[0].Trim()))
                {
                    map[parts[0].Trim()] = parts[1].Trim();
                }
            }
            return map;
        }

        private static List<string> LoadEvents()
        {
            List<string> list = new List<string>();
            string text = LoadResourceText();
            if (text == null)
            {
                return list;
            }
            string[] lines = text.Split('\n');
            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                string name = line.Split('\t')[0].Trim();
                if (name.Length > 0 && !list.Contains(name))
                {
                    list.Add(name);
                }
            }
            return list;
        }

        private static string LoadResourceText()
        {
            try
            {
                Assembly assembly = typeof(VlrEventCatalog).Assembly;
                Stream stream = assembly.GetManifestResourceStream(ResourceName);
                if (stream == null)
                {
                    string[] names = assembly.GetManifestResourceNames();
                    for (int i = 0; i < names.Length; i++)
                    {
                        if (names[i] != null && names[i].EndsWith("VlrEventIds.tsv", StringComparison.OrdinalIgnoreCase))
                        {
                            stream = assembly.GetManifestResourceStream(names[i]);
                            break;
                        }
                    }
                }
                if (stream == null)
                {
                    return null;
                }
                using (stream)
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static int EditDistance(string a, string b)
        {
            if (a == null)
            {
                a = string.Empty;
            }
            if (b == null)
            {
                b = string.Empty;
            }
            int[] previous = new int[b.Length + 1];
            int[] current = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++)
            {
                previous[j] = j;
            }
            for (int i = 1; i <= a.Length; i++)
            {
                current[0] = i;
                for (int j = 1; j <= b.Length; j++)
                {
                    int cost = char.ToLowerInvariant(a[i - 1]) == char.ToLowerInvariant(b[j - 1]) ? 0 : 1;
                    int min = previous[j] + 1;
                    if (current[j - 1] + 1 < min)
                    {
                        min = current[j - 1] + 1;
                    }
                    if (previous[j - 1] + cost < min)
                    {
                        min = previous[j - 1] + cost;
                    }
                    current[j] = min;
                }
                int[] swap = previous;
                previous = current;
                current = swap;
            }
            return previous[b.Length];
        }
    }
}
