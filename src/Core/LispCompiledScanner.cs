using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// 对 CAD 编译产物（.vlx/.fas/.arx/.dll）做启发式函数名扫描。
    /// 原理：编译产物以二进制形式保存符号名，扫描其中可打印 ASCII 标识符串，
    /// 保留形似 AutoLISP 函数名的 token（优先 c: 前缀的命令）。
    /// 结果仅为提示——.fas/.vlx 无法 100% 还原定义，.arx 的 LISP 命令多在运行期
    /// 注册（acedRegCmds），静态无法完整提取。适合给函数库补充“该编译包里有哪些
    /// 命令/函数名”的参考，而非权威函数定义。
    /// </summary>
    public static class LispCompiledScanner
    {
        private static readonly string[] CompiledExtensions = { ".vlx", ".fas", ".arx", ".dll" };
        private static readonly string[] HeavySegments =
            new string[] { ".git", ".svn", ".vs", ".hg", "bin", "obj", "packages",
                "node_modules", ".workbuddy", "backup", "confuserex", ".sessions", ".lispide" };
        private static readonly HashSet<string> Heavy =
            new HashSet<string>(HeavySegments, StringComparer.OrdinalIgnoreCase);

        private const int MaxResults = 600;
        private const int MinTokenLength = 3;

        /// <summary>是否为可扫描的编译产物扩展名。</summary>
        public static bool IsCompiledFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = Path.GetExtension(path);
            for (int i = 0; i < CompiledExtensions.Length; i++)
            {
                if (string.Equals(ext, CompiledExtensions[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// 判断一个候选名是否值得进函数库：C: 命令或长度 ≥ 5 的名字。
        /// 用于丢弃 FAS 压缩产生的 “KgX” 等 3 字节噪声 token。
        /// </summary>
        public static bool IsUsefulCandidate(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return false;
            }
            return name.StartsWith("C:", StringComparison.OrdinalIgnoreCase) || name.Length >= 5;
        }

        /// <summary>扫描单个编译产物，返回去重后的候选函数名（命令优先，最多 MaxResults 条）。</summary>
        public static List<string> ScanFile(string path)
        {
            List<string> result = new List<string>();
            if (!IsCompiledFile(path) || !File.Exists(path))
            {
                return result;
            }

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception)
            {
                return result;
            }

            List<string> tokens = ExtractAsciiTokens(bytes);
            List<string> commands = new List<string>();
            List<string> others = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < tokens.Count && (commands.Count + others.Count) < MaxResults; i++)
            {
                string token = tokens[i];
                if (seen.Contains(token))
                {
                    continue;
                }
                seen.Add(token);
                if (token.StartsWith("C:", StringComparison.OrdinalIgnoreCase))
                {
                    commands.Add(token);
                }
                else
                {
                    others.Add(token);
                }
            }

            result.AddRange(commands);
            result.AddRange(others);
            return result;
        }

        /// <summary>递归枚举目录下的编译产物，跳过重型目录并应用排除通配。</summary>
        public static List<string> EnumerateCompiled(IList<string> folders, IList<string> excludes, bool recursive)
        {
            List<string> result = new List<string>();
            if (folders == null)
            {
                return result;
            }
            for (int f = 0; f < folders.Count; f++)
            {
                EnumerateCompiledIn(folders[f], recursive, excludes, result);
            }
            result.Sort(StringComparer.OrdinalIgnoreCase);
            return result;
        }

        private static void EnumerateCompiledIn(string folder, bool recursive,
            IList<string> excludes, List<string> result)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return;
            }
            try
            {
                string[] files = Directory.GetFiles(folder);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < files.Length; i++)
                {
                    if (IsCompiledFile(files[i]) && !IsExcluded(files[i], excludes))
                    {
                        result.Add(Normalize(files[i]));
                    }
                }

                if (!recursive)
                {
                    return;
                }
                string[] dirs = Directory.GetDirectories(folder);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string name = Path.GetFileName(dirs[i]);
                    if (string.IsNullOrEmpty(name) || Heavy.Contains(name) || IsExcluded(dirs[i], excludes))
                    {
                        continue;
                    }
                    EnumerateCompiledIn(dirs[i], true, excludes, result);
                }
            }
            catch (Exception)
            {
                // 忽略权限/变化。
            }
        }

        private static string Normalize(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return path;
            }
        }

        private static bool IsExcluded(string path, IList<string> excludes)
        {
            if (excludes == null || excludes.Count == 0 || string.IsNullOrEmpty(path))
            {
                return false;
            }
            string normalized = Normalize(path);
            for (int i = 0; i < excludes.Count; i++)
            {
                string pattern = (excludes[i] ?? string.Empty).Trim();
                if (pattern.Length == 0)
                {
                    continue;
                }
                if (WildcardMatch(pattern, normalized))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>与 LispIndexUpdater 相同的通配匹配（* / ?）。</summary>
        private static bool WildcardMatch(string pattern, string path)
        {
            string p = pattern.Replace('\\', Path.DirectorySeparatorChar);
            string dir = Path.DirectorySeparatorChar.ToString();
            string escaped = Regex.Escape(p).Replace(@"\*", ".*").Replace(@"\?", ".");
            try
            {
                if (Regex.IsMatch(path, "^" + escaped + "$", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(path, "^.*" + Regex.Escape(dir) + escaped + "$", RegexOptions.IgnoreCase)
                    || Regex.IsMatch(path, "^.*" + Regex.Escape(dir) + escaped + Regex.Escape(dir), RegexOptions.IgnoreCase))
                {
                    return true;
                }
            }
            catch (ArgumentException)
            {
                return false;
            }
            return false;
        }

        /// <summary>从二进制中提取可打印 ASCII 串，并过滤形似 AutoLISP 标识符的 token。</summary>
        private static List<string> ExtractAsciiTokens(byte[] bytes)
        {
            List<string> result = new List<string>();
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i <= bytes.Length; i++)
            {
                bool printable = i < bytes.Length && bytes[i] >= 0x20 && bytes[i] <= 0x7E;
                if (printable)
                {
                    sb.Append((char)bytes[i]);
                    continue;
                }
                if (sb.Length >= MinTokenLength && IsLikelyFunctionName(sb.ToString()))
                {
                    result.Add(sb.ToString());
                }
                sb.Length = 0;
            }
            return result;
        }

        /// <summary>
        /// 形似 AutoLISP 函数名：以字母/_/* 开头，允许字母数字及 _ * : ! -。
        /// 排除纯数字、含明显非符号字符（空格、引号、括号、路径分隔）的串。
        /// </summary>
        private static bool IsLikelyFunctionName(string token)
        {
            if (token.Length < MinTokenLength || token.Length > 128)
            {
                return false;
            }
            char first = token[0];
            if (!(char.IsLetter(first) || first == '_' || first == '*' || first == ':'))
            {
                return false;
            }
            bool hasLetter = false;
            for (int i = 0; i < token.Length; i++)
            {
                char c = token[i];
                if (char.IsLetter(c))
                {
                    hasLetter = true;
                }
                else if (!(char.IsDigit(c) || c == '_' || c == '*' || c == ':' || c == '!' || c == '-'))
                {
                    return false;
                }
            }
            return hasLetter;
        }
    }
}
