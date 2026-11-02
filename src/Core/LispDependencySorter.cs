using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePress.LispDebugger.Core
{
    /// <summary>依赖排序结果：Ordered 是“被依赖者在前”的加载/编译顺序。</summary>
    public sealed class LispDependencyPlan
    {
        public List<string> Ordered { get; private set; }
        public List<string> Warnings { get; private set; }
        public List<string> Cycles { get; private set; }

        public LispDependencyPlan()
        {
            Ordered = new List<string>();
            Warnings = new List<string>();
            Cycles = new List<string>();
        }
    }

    /// <summary>
    /// 按函数定义/引用关系给多个 .lsp 文件排序。
    ///
    /// AutoLISP 的加载顺序很关键：调用时函数还没定义就会报错，多文件项目尤其明显。
    /// 这里把所有 (defun …) / (defmacro …) / (defun c:…) 当作“定义”，把文件中出现的
    /// 其它符号当作“引用”，用文件级依赖图做拓扑排序；循环依赖按原顺序放置并给出警告。
    /// </summary>
    public static class LispDependencySorter
    {
        private static readonly Regex DefinitionPattern = new Regex(
            @"\(\s*(?i:defun-q|defun|defmacro|def)\s+(?:c:)?([^\s\(\)""';]+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex CommandDefinitionPattern = new Regex(
            @"\(\s*(?i:defun|defun-q)\s+(c:[^\s\(\)""';]+)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex SymbolPattern = new Regex(
            @"[A-Za-z_][A-Za-z0-9_*?!:$<>&\-]*",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        public static LispDependencyPlan Order(IList<string> files)
        {
            LispDependencyPlan plan = new LispDependencyPlan();
            if (files == null || files.Count == 0)
            {
                return plan;
            }

            // 去重并保留用户给的原始顺序（排序稳定性）。
            List<string> normalized = new List<string>();
            Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < files.Count; i++)
            {
                string path = Normalize(files[i]);
                if (path.Length == 0 || index.ContainsKey(path))
                {
                    continue;
                }
                index[path] = normalized.Count;
                normalized.Add(path);
            }

            int count = normalized.Count;
            List<HashSet<string>> defines = new List<HashSet<string>>(count);
            List<HashSet<string>> references = new List<HashSet<string>>(count);
            for (int i = 0; i < count; i++)
            {
                HashSet<string> defined;
                HashSet<string> referenced;
                string warning;
                if (!TryAnalyze(normalized[i], out defined, out referenced, out warning))
                {
                    plan.Warnings.Add(warning);
                    defined = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    referenced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }
                defines.Add(defined);
                references.Add(referenced);
            }

            // 边：A 依赖 B（A 用到了 B 定义的符号，且 A 自己没定义同名符号）。
            List<List<int>> dependencies = new List<List<int>>(count);
            for (int i = 0; i < count; i++)
            {
                dependencies.Add(new List<int>());
            }

            for (int a = 0; a < count; a++)
            {
                for (int b = 0; b < count; b++)
                {
                    if (a == b)
                    {
                        continue;
                    }

                    bool depends = false;
                    foreach (string symbol in references[a])
                    {
                        if (defines[a].Contains(symbol))
                        {
                            continue;
                        }
                        if (defines[b].Contains(symbol))
                        {
                            depends = true;
                            break;
                        }
                    }

                    if (depends)
                    {
                        dependencies[a].Add(b);
                    }
                }
            }

            // DFS 后序：先放被依赖的文件；灰色节点表示发现回边（循环依赖）。
            int[] state = new int[count]; // 0 未访问, 1 访问中, 2 完成
            List<string> cycleStack = new List<string>();
            for (int i = 0; i < count; i++)
            {
                Visit(i, normalized, dependencies, state, plan.Ordered, plan, cycleStack);
            }

            return plan;
        }

        private static void Visit(int node, List<string> files, List<List<int>> dependencies,
            int[] state, List<string> ordered, LispDependencyPlan plan, List<string> cycleStack)
        {
            if (state[node] == 2)
            {
                return;
            }

            if (state[node] == 1)
            {
                string name = Path.GetFileName(files[node]);
                if (!plan.Cycles.Contains(name))
                {
                    plan.Cycles.Add(name);
                    plan.Warnings.Add("检测到循环依赖（" + string.Join(" → ", cycleStack.ToArray())
                        + " → " + name + "），循环内的文件按原顺序放置。");
                }
                return;
            }

            state[node] = 1;
            cycleStack.Add(Path.GetFileName(files[node]));

            List<int> list = dependencies[node];
            for (int i = 0; i < list.Count; i++)
            {
                Visit(list[i], files, dependencies, state, ordered, plan, cycleStack);
            }

            cycleStack.RemoveAt(cycleStack.Count - 1);
            state[node] = 2;
            ordered.Add(files[node]);
        }

        private static bool TryAnalyze(string path, out HashSet<string> defines,
            out HashSet<string> references, out string warning)
        {
            defines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            warning = string.Empty;

            string text;
            try
            {
                if (!File.Exists(path))
                {
                    warning = "依赖排序：文件不存在，已跳过 " + path;
                    return false;
                }

                TextFileContent content = TextFileReader.Read(path);
                text = content.Text ?? string.Empty;
            }
            catch (Exception ex)
            {
                warning = "依赖排序：读取失败（" + Path.GetFileName(path) + "）：" + ex.Message;
                return false;
            }

            MatchCollection definitionMatches = DefinitionPattern.Matches(text);
            for (int i = 0; i < definitionMatches.Count; i++)
            {
                string name = definitionMatches[i].Groups[1].Value;
                if (name.Length > 0)
                {
                    defines.Add(name);
                }
            }

            MatchCollection commandMatches = CommandDefinitionPattern.Matches(text);
            for (int i = 0; i < commandMatches.Count; i++)
            {
                string name = commandMatches[i].Groups[1].Value;
                if (name.Length > 0)
                {
                    defines.Add(name);
                }
            }

            MatchCollection symbolMatches = SymbolPattern.Matches(text);
            for (int i = 0; i < symbolMatches.Count; i++)
            {
                references.Add(symbolMatches[i].Value);
            }

            return true;
        }

        private static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return path;
            }
        }
    }
}
