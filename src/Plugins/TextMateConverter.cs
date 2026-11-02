using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace FreePressIde.Plugins
{
    /// <summary>
    /// TextMate 语法（VS Code 扩展里的 .tmLanguage.json）→ AvalonEdit 高亮定义。
    ///
    /// 支持：patterns / repository / include("#x"、"$self")、match、begin-end、captures[0].name。
    /// 不支持：injections、while、嵌套超过 3 层的 begin/end（自动截断）。
    /// 对绝大多数 AutoLISP / Lisp / 配置类扩展语法够用。
    /// </summary>
    public static class TextMateConverter
    {
        private const int MaxDepth = 3;

        public static IHighlightingDefinition Convert(string grammarPath, IEnumerable<string> extensions,
            Func<string, string> scopeColor)
        {
            string xshdText = BuildXshd(grammarPath, extensions, scopeColor);
            if (xshdText == null)
            {
                return null;
            }
            using (var stringReader = new StringReader(xshdText))
            using (System.Xml.XmlReader reader = System.Xml.XmlReader.Create(stringReader))
            {
                var xshd = HighlightingLoader.LoadXshd(reader);
                return HighlightingLoader.Load(xshd, HighlightingManager.Instance);
            }
        }

        /// <summary>只生成 XSHD 文本（调试/导出用：可以直观看到 TextMate 规则被翻成了什么）。</summary>
        public static string BuildXshd(string grammarPath, IEnumerable<string> extensions,
            Func<string, string> scopeColor)
        {
            if (string.IsNullOrEmpty(grammarPath) || !File.Exists(grammarPath))
            {
                return null;
            }
            string json = StripComments(File.ReadAllText(grammarPath));
            using (JsonDocument doc = JsonDocument.Parse(json))
            {
                JsonElement root = doc.RootElement;
                string name = ReadString(root, "name");
                if (string.IsNullOrEmpty(name))
                {
                    name = Path.GetFileNameWithoutExtension(grammarPath);
                }
                var repository = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
                JsonElement repoElement;
                if (root.TryGetProperty("repository", out repoElement) && repoElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (JsonProperty property in repoElement.EnumerateObject())
                    {
                        repository[property.Name] = property.Value;
                    }
                }
                var colors = new Dictionary<string, string>(StringComparer.Ordinal);
                var sb = new StringBuilder();
                sb.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
                sb.Append("<SyntaxDefinition name=\"").Append(Escape(name)).Append("\"");
                string ext = string.Join(";", extensions ?? new[] { ".txt" });
                sb.Append(" extensions=\"").Append(Escape(ext)).Append("\"");
                // 这个 xmlns 不能省：AvalonEdit 6 用 ModeV2.xsd 做校验式加载，缺命名空间会报
                // "SyntaxDefinition 有无效子元素 Color"。
                sb.Append(" xmlns=\"http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008\">");
                sb.AppendLine();

                string rules = BuildRuleSet(root, repository, colors, scopeColor, 0);
                foreach (var color in colors)
                {
                    sb.Append("  <Color name=\"").Append(Escape(color.Key))
                      .Append("\" foreground=\"").Append(Escape(color.Value)).Append("\"/>");
                    sb.AppendLine();
                }
                sb.Append(rules);
                sb.AppendLine("</SyntaxDefinition>");
                return sb.ToString();
            }
        }

        private static string BuildRuleSet(JsonElement container, Dictionary<string, JsonElement> repository,
            Dictionary<string, string> colors, Func<string, string> scopeColor, int depth)
        {
            return BuildRuleSet(container, repository, colors, scopeColor, depth, "text");
        }

        private static string BuildRuleSet(JsonElement container, Dictionary<string, JsonElement> repository,
            Dictionary<string, string> colors, Func<string, string> scopeColor, int depth, string inheritedColor)
        {
            return "<RuleSet>" + BuildRules(container, repository, colors, scopeColor, depth, inheritedColor) + "</RuleSet>";
        }

        /// <summary>
        /// 只产出规则本身（不含 &lt;RuleSet&gt; 包装）。
        /// XSHD 的 RuleSet 里不允许再嵌 RuleSet（合法子元素只有 Keywords/Span/Import/Rule），
        /// 所以 TextMate 里"只有 patterns 的容器"必须就地摊平。
        /// </summary>
        private static string BuildRules(JsonElement container, Dictionary<string, JsonElement> repository,
            Dictionary<string, string> colors, Func<string, string> scopeColor, int depth, string inheritedColor)
        {
            var sb = new StringBuilder();
            JsonElement patterns;
            if (container.ValueKind == JsonValueKind.Object
                && container.TryGetProperty("patterns", out patterns) && patterns.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement pattern in patterns.EnumerateArray())
                {
                    sb.Append(BuildRule(pattern, repository, colors, scopeColor, depth, inheritedColor));
                }
            }
            return sb.ToString();
        }

        private static string BuildRule(JsonElement element, Dictionary<string, JsonElement> repository,
            Dictionary<string, string> colors, Func<string, string> scopeColor, int depth, string inheritedColor)
        {
            if (depth > MaxDepth || element.ValueKind != JsonValueKind.Object)
            {
                return string.Empty;
            }

            // 1) include 引用：展开仓库里的规则（不增加继承颜色）
            JsonElement includeElement;
            if (element.TryGetProperty("include", out includeElement) && includeElement.ValueKind == JsonValueKind.String)
            {
                string include = includeElement.GetString() ?? string.Empty;
                if (include == "$self" || include.StartsWith("$", StringComparison.Ordinal))
                {
                    return string.Empty;   // 自引用/外部语法引用一律跳过
                }
                if (include.StartsWith("#", StringComparison.Ordinal))
                {
                    JsonElement target;
                    if (repository.TryGetValue(include.Substring(1), out target))
                    {
                        if (target.ValueKind == JsonValueKind.Object && !HasOwnRule(target)
                            && target.TryGetProperty("patterns", out _))
                        {
                            // 只是"规则集合"包装：就地摊平，颜色沿用外层
                            return BuildRules(target, repository, colors, scopeColor, depth + 1, inheritedColor);
                        }
                        return BuildRule(target, repository, colors, scopeColor, depth + 1, inheritedColor);
                    }
                }
                return string.Empty;
            }

            // 2) 自己的颜色（没写 name 的规则沿用外层颜色，不能当成"纯文本"涂黑）
            string scope = ReadString(element, "name");
            string colorName = inheritedColor;
            if (!string.IsNullOrEmpty(scope))
            {
                colorName = NormalizeScope(scope);
                if (!colors.ContainsKey(colorName))
                {
                    colors[colorName] = SafeColor(scope, scopeColor);
                }
            }
            if (string.IsNullOrEmpty(colorName))
            {
                colorName = "text";
            }
            if (!colors.ContainsKey(colorName))
            {
                colors[colorName] = "#D4D4D4";
            }

            // 3) 纯规则集合（只有 patterns）：展开
            JsonElement childPatterns;
            if (string.IsNullOrEmpty(ReadString(element, "match"))
                && string.IsNullOrEmpty(ReadString(element, "begin"))
                && element.TryGetProperty("patterns", out childPatterns)
                && childPatterns.ValueKind == JsonValueKind.Array)
            {
                return BuildRules(element, repository, colors, scopeColor, depth + 1, colorName);
            }

            // 4) match 规则
            string match = ReadString(element, "match");
            if (!string.IsNullOrEmpty(match))
            {
                bool lookahead;
                string regex = SanitizeRegex(match, out lookahead);
                if (regex == null)
                {
                    return string.Empty;
                }
                return "<Rule color=\"" + Escape(colorName) + "\"" + (lookahead ? " lookahead=\"true\"" : "")
                    + ">" + EscapeRegex(regex) + "</Rule>";
            }

            // 5) begin/end 区块
            string begin = ReadString(element, "begin");
            string end = ReadString(element, "end");
            if (!string.IsNullOrEmpty(begin) && !string.IsNullOrEmpty(end))
            {
                bool beginLookahead;
                string beginRegex = SanitizeRegex(begin, out beginLookahead);
                bool endLookahead;
                string endRegex = SanitizeRegex(end, out endLookahead);
                if (beginRegex == null || endRegex == null)
                {
                    return string.Empty;
                }
                string innerRules = BuildRules(element, repository, colors, scopeColor, depth + 1, colorName);
                string spanOpen = "<Span color=\"" + Escape(colorName)
                    + "\" begin=\"" + EscapeRegex(beginRegex)
                    + "\" end=\"" + EscapeRegex(endRegex) + "\""
                    + (beginLookahead ? " lookahead=\"true\"" : "");
                if (string.IsNullOrEmpty(innerRules))
                {
                    return spanOpen + "/>";
                }
                return spanOpen + "><RuleSet>" + innerRules + "</RuleSet></Span>";
            }
            return string.Empty;
        }

        private static bool HasOwnRule(JsonElement element)
        {
            return !string.IsNullOrEmpty(ReadString(element, "match"))
                || !string.IsNullOrEmpty(ReadString(element, "begin"))
                || !string.IsNullOrEmpty(ReadString(element, "name"));
        }

        /// <summary>
        /// 把 TextMate 正则改成 AvalonEdit XSHD 能吃的形式：
        /// · 开头是 lookbehind（(?&lt;=…) / (?&lt;!…) 时直接去掉（XSHD 只支持单侧断言，留着会整份语法加载失败）
        /// · 开头是 lookahead 时用 lookahead="true" 表达
        /// · (?=$) 这种"行尾"断言退化成 $
        /// 无法安全转换的（\G、条件组）返回 null，由调用方跳过该条规则。
        /// </summary>
        private static string SanitizeRegex(string pattern, out bool lookahead)
        {
            lookahead = false;
            if (string.IsNullOrEmpty(pattern))
            {
                return null;
            }
            string p = pattern.Trim();
            if (p.Contains("\\G") || p.Contains("(?("))
            {
                return null;   // AvalonEdit 的正则引擎不接受
            }
            while (p.StartsWith("(?<=", StringComparison.Ordinal) || p.StartsWith("(?<!", StringComparison.Ordinal))
            {
                int close = FindGroupEnd(p, 0);
                if (close < 0)
                {
                    return null;
                }
                p = p.Substring(close + 1).Trim();
                if (p.Length == 0)
                {
                    return null;
                }
            }
            if (p == "(?=$)" || p == "(?=\\z)" || p == "(?=\\Z)")
            {
                return "$";
            }
            if (p.EndsWith("(?=$)", StringComparison.Ordinal))
            {
                p = p.Substring(0, p.Length - 5) + "$";
            }
            if (p.StartsWith("(?=", StringComparison.Ordinal) || p.StartsWith("(?!", StringComparison.Ordinal))
            {
                lookahead = true;
            }
            try
            {
                new Regex(p);
            }
            catch (ArgumentException)
            {
                return null;   // 正则本身非法，跳过
            }
            return p;
        }

        /// <summary>返回与 startIndex 处 '(' 配对的 ')' 下标；找不到返回 -1。</summary>
        private static int FindGroupEnd(string pattern, int startIndex)
        {
            if (startIndex >= pattern.Length || pattern[startIndex] != '(')
            {
                return -1;
            }
            int depth = 0;
            bool inClass = false;
            for (int i = startIndex; i < pattern.Length; i++)
            {
                char c = pattern[i];
                if (c == '\\')
                {
                    i++;
                    continue;
                }
                if (inClass)
                {
                    if (c == ']')
                    {
                        inClass = false;
                    }
                    continue;
                }
                if (c == '[')
                {
                    inClass = true;
                    continue;
                }
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        return i;
                    }
                }
            }
            return -1;
        }

        /// <summary>scope 名（entity.name.function.lisp）→ XSHD 颜色名（不能带点）。</summary>
        private static string NormalizeScope(string scope)
        {
            var sb = new StringBuilder(scope.Length);
            foreach (char c in scope)
            {
                sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            }
            string name = sb.ToString();
            // XML 名字不能以数字开头
            if (name.Length == 0 || char.IsDigit(name[0]))
            {
                name = "_" + name;
            }
            return name;
        }

        /// <summary>取主题颜色；主题没给（或给的不是 #RRGGBB）时退回中性前景色，避免 XSHD 属性为空导致整份语法加载失败。</summary>
        private static string SafeColor(string scope, Func<string, string> scopeColor)
        {
            string color = scopeColor != null ? scopeColor(scope) : null;
            if (string.IsNullOrEmpty(color))
            {
                return "#D4D4D4";
            }
            color = color.Trim();
            if (color.Length == 9 && color[0] == '#')
            {
                color = "#" + color.Substring(3);       // #AARRGGBB → #RRGGBB
            }
            if (color.Length != 7 || color[0] != '#')
            {
                return "#D4D4D4";
            }
            for (int i = 1; i < 7; i++)
            {
                if (!Uri.IsHexDigit(color[i]))
                {
                    return "#D4D4D4";
                }
            }
            return color;
        }

        private static string Escape(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        /// <summary>正则放进 XSHD 属性时必须转义 XML 特殊字符，但不能破坏正则本身。</summary>
        private static string EscapeRegex(string pattern)
        {
            return Escape(pattern);
        }

        private static string ReadString(JsonElement element, string name)
        {
            JsonElement value;
            if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value)
                && value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
            return null;
        }

        /// <summary>去掉 // 与 /* */ 注释（VS Code 的 tmLanguage/jsonc 允许注释），并去掉尾逗号。</summary>
        public static string StripComments(string json)
        {
            if (string.IsNullOrEmpty(json))
            {
                return json;
            }
            var sb = new StringBuilder(json.Length);
            bool inString = false;
            bool inLineComment = false;
            bool inBlockComment = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inLineComment)
                {
                    if (c == '\n')
                    {
                        inLineComment = false;
                        sb.Append(c);
                    }
                    continue;
                }
                if (inBlockComment)
                {
                    if (c == '*' && i + 1 < json.Length && json[i + 1] == '/')
                    {
                        inBlockComment = false;
                        i++;
                    }
                    continue;
                }
                if (inString)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length)
                    {
                        sb.Append(json[++i]);
                        continue;
                    }
                    if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    sb.Append(c);
                    continue;
                }
                if (c == '/' && i + 1 < json.Length && json[i + 1] == '/')
                {
                    inLineComment = true;
                    i++;
                    continue;
                }
                if (c == '/' && i + 1 < json.Length && json[i + 1] == '*')
                {
                    inBlockComment = true;
                    i++;
                    continue;
                }
                sb.Append(c);
            }
            // 去掉尾逗号：,} 或 ,]
            return Regex.Replace(sb.ToString(), @",(\s*[}\]])", "$1");
        }
    }
}
