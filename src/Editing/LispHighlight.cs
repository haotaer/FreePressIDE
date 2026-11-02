using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace FreePressIde.Editing
{
    /// <summary>
    /// AutoLISP 高亮（注释 / 字符串 / 数字 / 特殊形式 / 常用函数 / c: 命令名 / *全局变量*）。
    ///
    /// 用的是 **XSHD 2008**（带 xmlns）语法，几个容易踩的坑：
    ///   · &lt;Color name=".."/&gt; 只能在 2008 版里用，旧版会报 "invalid child element 'Color'"；
    ///   · &lt;Rule&gt; 的正则写在**元素文本**里，写成 regex 属性会报 "The 'regex' attribute is not allowed"；
    ///   · &lt;Keywords&gt; 用 &lt;Word&gt; 子元素，写成 words 属性同样不被接受。
    /// 写错任何一处都会让 HighlightingLoader.Load 抛异常 —— 现象就是"一打开 .lsp 就报错、编辑器打不开"。
    /// </summary>
    public static class LispHighlight
    {
        private static IHighlightingDefinition _definition;

        /// <summary>
        /// 主题覆盖：颜色名 → #RRGGBB。切换 VS Code 主题时由 ThemeManager 写入，
        /// 之后重新 Load() 就会用新颜色（AutoLISP 定义是每次新建的，所以必须走这里）。
        /// </summary>
        private static readonly Dictionary<string, string> _themeColors =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void SetThemeColors(IDictionary<string, string> colors)
        {
            _themeColors.Clear();
            if (colors != null)
            {
                foreach (var kv in colors)
                {
                    _themeColors[kv.Key] = kv.Value;
                }
            }
            _definition = null;   // 下次 Load 重建
        }

        private static string ColorOf(string name, string fallback)
        {
            string value;
            return _themeColors.TryGetValue(name, out value) && !string.IsNullOrEmpty(value) ? value : fallback;
        }

        public static IHighlightingDefinition Load()
        {
            if (_definition != null)
            {
                return _definition;
            }
            _definition = Build();
            return _definition;
        }

        private static IHighlightingDefinition Build()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(@"<SyntaxDefinition name=""AutoLISP"" extensions="".lsp;.lisp;.mnl""");
            sb.AppendLine(@"                  xmlns=""http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008"">");
            sb.AppendLine(@"  <Color name=""Comment"" foreground=""" + ColorOf("Comment", "#008000") + @""" fontStyle=""italic""/>");
            sb.AppendLine(@"  <Color name=""String""  foreground=""" + ColorOf("String", "#A31515") + @"""/>");
            sb.AppendLine(@"  <Color name=""Number""  foreground=""" + ColorOf("Number", "#098658") + @"""/>");
            sb.AppendLine(@"  <Color name=""Keyword"" foreground=""" + ColorOf("Keyword", "#0000CC") + @""" fontWeight=""bold""/>");
            sb.AppendLine(@"  <Color name=""Builtin"" foreground=""" + ColorOf("Builtin", "#795E26") + @"""/>");
            sb.AppendLine(@"  <Color name=""Command"" foreground=""" + ColorOf("Command", "#AF00DB") + @""" fontWeight=""bold""/>");
            sb.AppendLine(@"  <Color name=""Global""  foreground=""" + ColorOf("Global", "#0070C0") + @"""/>");
            sb.AppendLine(@"  <RuleSet>");
            // 注释 ; 到行尾
            sb.AppendLine(@"    <Span color=""Comment"" begin=""[;]"" end=""$""/>");
            // 字符串（支持 \" 与 \\ 转义）
            sb.AppendLine(@"    <Span color=""String"" begin=""&quot;"" end=""&quot;"">");
            sb.AppendLine(@"      <RuleSet>");
            sb.AppendLine(@"        <Span begin=""\\"" end=""."" />");
            sb.AppendLine(@"      </RuleSet>");
            sb.AppendLine(@"    </Span>");
            // 数字
            sb.AppendLine(@"    <Rule color=""Number"">[+\-]?\b\d+(\.\d+)?([eE][+\-]?\d+)?\b</Rule>");
            // c: 命令名
            sb.AppendLine(@"    <Rule color=""Command"">\bc:[A-Za-z0-9_\-*+?&lt;&gt;/:=.$]+</Rule>");
            // *全局变量*
            sb.AppendLine(@"    <Rule color=""Global"">\*[A-Za-z0-9_\-]+\*</Rule>");
            sb.Append(Keywords("Keyword",
                "defun defun-q lambda setq set quote function if cond progn prog1 prog2 while repeat foreach " +
                "and or not nil t vl-load-com eval apply mapcar let catch throw exit"));
            sb.Append(Keywords("Builtin",
                "princ prin1 print prompt getstring getint getreal getpoint getdist getangle getkword getcorner " +
                "ssget sslength ssname ssadd ssdel entget entmod entmake entdel entnext entlast " +
                "car cdr cadr caddr cddr cons list append reverse nth length assoc member subst strcat substr strlen strcase " +
                "atom listp numberp stringp null boundp equal fix float abs angle atan cos sin sqrt expt " +
                "open close read-line write-line read write command vl-cmdf getvar setvar getenv getfiled findfile " +
                "tblobjname tblsearch tblnext dictsearch dictadd dictremove namedobjdict textbox grtext grread grdraw redraw " +
                "trans polar distance osnap vla-get-property vla-put-property vlax-get-property vlax-put-property " +
                "vlax-invoke-method vlax-create-object vlax-get-acad-object"));
            sb.AppendLine(@"  </RuleSet>");
            sb.AppendLine(@"</SyntaxDefinition>");

            using (XmlReader reader = XmlReader.Create(new StringReader(sb.ToString())))
            {
                return HighlightingLoader.Load(reader, null);
            }
        }

        /// <summary>生成 &lt;Keywords&gt;&lt;Word&gt;…&lt;/Word&gt;&lt;/Keywords&gt;（2008 版要求子元素，不用 words 属性）。</summary>
        private static string Keywords(string colorName, string words)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(@"    <Keywords color=""").Append(colorName).Append(@""">").AppendLine();
            foreach (string word in words.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                sb.Append(@"      <Word>").Append(System.Security.SecurityElement.Escape(word)).AppendLine("</Word>");
            }
            sb.AppendLine(@"    </Keywords>");
            return sb.ToString();
        }
    }
}
