using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "Organize Imports" + JetBrains "Optimize Imports"
    //  参考: src/vs/workbench/contrib/codeEditor/
    //
    //  Import 组织器：排序 using、移除未使用 using、
    //  分组 System 优先、去重。
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// Import 组织服务。对应 VS Code 的 Organize Imports 命令。
    /// </summary>
    public sealed class ImportOrganizerService
    {
        private static readonly Lazy<ImportOrganizerService> _instance =
            new Lazy<ImportOrganizerService>(() => new ImportOrganizerService());
        public static ImportOrganizerService Instance => _instance.Value;

        private ImportOrganizerService() { }

        /// <summary>组织 C# 文件的 using 语句。</summary>
        /// <param name="source">源代码</param>
        /// <param name="removeUnused">是否移除未使用的 using</param>
        /// <returns>组织后的源代码</returns>
        public string OrganizeUsings(string source, bool removeUnused = true)
        {
            if (string.IsNullOrEmpty(source)) return source;

            var lines = source.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            var usingLines = new List<UsingDirective>();
            var otherLines = new List<string>();
            var firstUsingIndex = -1;
            var lastUsingIndex = -1;
            var inUsings = true;
            var leadingBlankLines = new List<string>();

            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var trimmed = line.Trim();

                if (inUsings && string.IsNullOrEmpty(trimmed))
                {
                    // 空行在 using 区域里，跳过记录
                    leadingBlankLines.Add(line);
                    continue;
                }

                var match = Regex.Match(trimmed, @"^using\s+(?:(static|alias)\s+)?(.+?)(?:\s*=\s*(.+))?\s*;\s*$");
                if (inUsings && match.Success)
                {
                    var u = new UsingDirective
                    {
                        OriginalLine = line,
                        IsStatic = match.Groups[1].Value == "static",
                        IsAlias = match.Groups[1].Value == "alias" || match.Groups[3].Success,
                        Namespace = match.Groups[2].Value.Trim(),
                        Alias = match.Groups[3].Success ? match.Groups[3].Value.Trim() : null,
                        LineIndex = i
                    };
                    usingLines.Add(u);
                    if (firstUsingIndex < 0) firstUsingIndex = i;
                    lastUsingIndex = i;
                }
                else
                {
                    inUsings = false;
                    otherLines.Add(line);
                }
            }

            if (usingLines.Count == 0) return source;

            // 去重
            var distinct = usingLines
                .GroupBy(u => u.SortKey)
                .Select(g => g.First())
                .ToList();

            // 移除未使用的 using
            if (removeUnused)
            {
                var bodyText = string.Join("\n", otherLines);
                distinct = distinct
                    .Where(u => IsUsingUsed(u, bodyText))
                    .ToList();
            }

            // 排序：System 优先 → 别名/静态 → 其他命名空间
            var sorted = distinct.OrderBy(u => u.IsSystem ? 0 : u.IsAlias ? 1 : u.IsStatic ? 2 : 3)
                                  .ThenBy(u => u.Namespace)
                                  .ToList();

            // 重建
            var result = new List<string>();

            // 分组间插入空行
            string prevGroup = null;
            foreach (var u in sorted)
            {
                var group = u.IsSystem ? "System" : u.IsAlias ? "Alias" : u.IsStatic ? "Static" : "Other";
                if (prevGroup != null && prevGroup != group)
                    result.Add("");
                result.Add(u.Rebuild());
                prevGroup = group;
            }

            // 加入剩余行
            if (otherLines.Count > 0 && otherLines[0] != "" && result.Count > 0)
                result.Add("");
            result.AddRange(otherLines);

            return string.Join("\r\n", result);
        }

        /// <summary>检查 using 是否被使用。</summary>
        private bool IsUsingUsed(UsingDirective u, string bodyText)
        {
            if (u.IsAlias && u.Alias != null)
            {
                // 别名 using，检查别名是否被使用
                return Regex.IsMatch(bodyText, @"\b" + Regex.Escape(u.Alias) + @"\b");
            }
            if (u.IsStatic)
            {
                // static using，取最后一个类型名
                var typeName = u.Namespace.Split('.').Last();
                return Regex.IsMatch(bodyText, @"\b" + Regex.Escape(typeName) + @"\b");
            }
            // 普通 namespace using，取最后一个段
            var lastSegment = u.Namespace.Split('.').Last();
            return Regex.IsMatch(bodyText, @"\b" + Regex.Escape(lastSegment) + @"\b");
        }

        /// <summary>对编辑器当前文档执行组织 using。</summary>
        public void OrganizeDocument(TextEditor editor)
        {
            if (editor == null || editor.Document == null) return;
            var original = editor.Document.Text;
            var organized = OrganizeUsings(original);
            if (organized != original)
            {
                editor.Document.Text = organized;
            }
        }

        private sealed class UsingDirective
        {
            public string OriginalLine;
            public bool IsStatic;
            public bool IsAlias;
            public string Namespace;
            public string Alias;
            public int LineIndex;

            public bool IsSystem => Namespace.StartsWith("System", StringComparison.OrdinalIgnoreCase);

            public string SortKey => $"{(IsSystem ? 0 : IsAlias ? 1 : IsStatic ? 2 : 3)}|{Namespace}";

            public string Rebuild()
            {
                if (IsAlias && Alias != null)
                    return $"using {Alias} = {Namespace};";
                if (IsStatic)
                    return $"using static {Namespace};";
                return $"using {Namespace};";
            }
        }
    }
}
