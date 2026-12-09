using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FreePressIde.Fdcl
{
    public sealed class FdclCompileRequest
    {
        public string SourcePath = string.Empty;
        public string OutputPath = string.Empty;
        public string Password = string.Empty;
        public bool Compress = true;
        public FdclLicense License;
    }

    public sealed class FdclCompileResult
    {
        public bool Success;
        public bool Skipped;
        public string Message = string.Empty;
        public readonly List<string> ChangedDialogs = new List<string>();
        public int BinarySize;
    }

    /// <summary>
    /// FDCL 增量编译：以“对话框”为单位做哈希缓存。
    ///
    /// 源文件没变、密码/压缩/许可证也没变 → 直接跳过，不写盘；
    /// 只改了一个窗体时，未变化的对话框复用缓存里的 JSON，不重新序列化；
    /// 变化的对话框名会返回给界面，构建日志能看出到底改了哪几个。
    /// 最终 FDB1 仍是整包（运行时格式不变），但编译过程不再全量重做。
    /// </summary>
    public static class FdclIncrementalCompiler
    {
        public static FdclCompileResult Compile(FdclCompileRequest request)
        {
            FdclCompileResult result = new FdclCompileResult();
            if (request == null || string.IsNullOrEmpty(request.SourcePath) || !File.Exists(request.SourcePath))
            {
                result.Message = "源文件不存在。";
                return result;
            }
            if (string.IsNullOrEmpty(request.OutputPath))
            {
                request.OutputPath = Path.ChangeExtension(request.SourcePath, ".fdb");
            }

            FdclDocument doc = FdclSerializer.Load(request.SourcePath);
            if (doc.Dialogs.Count == 0)
            {
                result.Message = "源文件里没有对话框。";
                return result;
            }

            string cachePath = request.OutputPath + ".cache";
            string optionsKey = OptionsKey(request);
            var cached = Cache.Load(cachePath);
            bool sourceUnchanged = cached != null && cached.OptionsKey == optionsKey;

            var parts = new List<string>();
            var newEntries = new List<Cache.Entry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (FdclControl dialog in doc.Dialogs)
            {
                string name = string.IsNullOrEmpty(dialog.Name) ? "dialog" : dialog.Name;
                var single = new FdclDocument();
                single.Dialogs.Add(dialog);
                string json = FdclSerializer.Serialize(single);
                string hash = Hash(json);
                string cachedJson = cached != null ? cached.Find(name) : null;
                string cachedHash = cached != null ? cached.FindHash(name) : null;
                bool same = sourceUnchanged && cachedJson != null && cachedHash == hash;
                if (!same && cached != null && cachedJson != null)
                {
                    // 名字相同但内容变了，才算“变化对话框”；新增的也报。
                    result.ChangedDialogs.Add(name);
                }
                else if (!same && (cached == null || cachedJson == null))
                {
                    result.ChangedDialogs.Add(name);
                }
                parts.Add(same ? cachedJson : json);
                newEntries.Add(new Cache.Entry { Name = name, Hash = hash, Json = same ? cachedJson : json });
                seen.Add(name);
            }
            if (cached != null)
            {
                foreach (string removed in cached.Names)
                {
                    if (!seen.Contains(removed)) result.ChangedDialogs.Add(removed + "（已删除）");
                }
            }

            if (!string.IsNullOrEmpty(optionsKey) && cached != null && cached.OptionsKey == optionsKey
                && result.ChangedDialogs.Count == 0 && File.Exists(request.OutputPath))
            {
                result.Success = true;
                result.Skipped = true;
                result.BinarySize = (int)new FileInfo(request.OutputPath).Length;
                result.Message = "未变化，跳过编译（" + doc.Dialogs.Count + " 个对话框）。";
                return result;
            }

            string fullJson = Assemble(doc.SourcePath, parts);
            byte[] binary = FdclBinary.Compile(fullJson, request.Password, request.Compress, request.License);
            string dir = Path.GetDirectoryName(request.OutputPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllBytes(request.OutputPath, binary);
            Cache.Save(cachePath, optionsKey, newEntries);

            result.Success = true;
            result.BinarySize = binary.Length;
            result.Message = result.ChangedDialogs.Count == 0
                ? "已编译（" + doc.Dialogs.Count + " 个对话框）。"
                : "已重编 " + result.ChangedDialogs.Count + " 个变化项：" + string.Join("、", result.ChangedDialogs);
            return result;
        }

        private static string Assemble(string sourcePath, List<string> dialogJsons)
        {
            var sb = new StringBuilder();
            sb.Append("{\"sourcePath\":\"").Append(Escape(sourcePath ?? string.Empty)).Append("\",\"dialogs\":[");
            for (int i = 0; i < dialogJsons.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(dialogJsons[i]);
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }

        private static string OptionsKey(FdclCompileRequest request)
        {
            string license = request.License == null ? string.Empty : request.License.Describe();
            return Hash((request.Password ?? string.Empty) + "|" + request.Compress + "|" + license);
        }

        private static string Hash(string text)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? string.Empty));
                var sb = new StringBuilder(64);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static class Cache
        {
            public sealed class Entry
            {
                public string Name;
                public string Hash;
                public string Json;
            }

            public sealed class Data
            {
                public string OptionsKey = string.Empty;
                public readonly List<Entry> Entries = new List<Entry>();
                public IEnumerable<string> Names
                {
                    get
                    {
                        foreach (Entry e in Entries) yield return e.Name;
                    }
                }

                public string Find(string name)
                {
                    Entry e = FindEntry(name);
                    return e != null ? e.Json : null;
                }

                public string FindHash(string name)
                {
                    Entry e = FindEntry(name);
                    return e != null ? e.Hash : null;
                }

                private Entry FindEntry(string name)
                {
                    foreach (Entry e in Entries)
                    {
                        if (string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase)) return e;
                    }
                    return null;
                }
            }

            public static Data Load(string path)
            {
                try
                {
                    if (!File.Exists(path)) return null;
                    string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                    if (lines.Length == 0 || lines[0] != "FDB-CACHE-1") return null;
                    var data = new Data();
                    data.OptionsKey = lines.Length > 1 ? lines[1] : string.Empty;
                    for (int i = 2; i < lines.Length; i++)
                    {
                        string[] parts = lines[i].Split('\t');
                        if (parts.Length < 3) continue;
                        data.Entries.Add(new Entry
                        {
                            Name = Decode(parts[0]),
                            Hash = parts[1],
                            Json = Encoding.UTF8.GetString(Convert.FromBase64String(parts[2]))
                        });
                    }
                    return data;
                }
                catch
                {
                    return null;
                }
            }

            public static void Save(string path, string optionsKey, List<Entry> entries)
            {
                var sb = new StringBuilder();
                sb.AppendLine("FDB-CACHE-1");
                sb.AppendLine(optionsKey);
                foreach (Entry e in entries)
                {
                    sb.Append(Encode(e.Name)).Append('\t').Append(e.Hash).Append('\t')
                      .Append(Convert.ToBase64String(Encoding.UTF8.GetBytes(e.Json ?? "{}"))).AppendLine();
                }
                File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            }

            private static string Encode(string s)
            {
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(s ?? string.Empty));
            }

            private static string Decode(string s)
            {
                return Encoding.UTF8.GetString(Convert.FromBase64String(s));
            }
        }
    }
}
