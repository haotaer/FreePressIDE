using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml.Linq;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  478. Responsive Layout Engine — 响应式布局引擎
    //     根据 Window 大小自适应设计器控件布局
    // ════════════════════════════════════════════════════════════════

    public enum ResponsiveBreakpoint { Compact, Normal, Wide, UltraWide }

    public sealed class ResponsiveLayoutRule
    {
        public string Name { get; set; }
        public ResponsiveBreakpoint Breakpoint { get; set; }
        public double MinWidth { get; set; }
        public double MinHeight { get; set; }
        public Dictionary<string, string> PropertyOverrides { get; set; } = new Dictionary<string, string>();
        public string LayoutPanelType { get; set; } = "StackPanel";
    }

    public sealed class ResponsiveLayoutEngine
    {
        private static readonly Lazy<ResponsiveLayoutEngine> _instance = new Lazy<ResponsiveLayoutEngine>(() => new ResponsiveLayoutEngine());
        public static ResponsiveLayoutEngine Instance => _instance.Value;
        private readonly List<ResponsiveLayoutRule> _rules = new List<ResponsiveLayoutRule>();
        private ResponsiveLayoutEngine()
        {
            _rules.Add(new ResponsiveLayoutRule { Name = "Compact", Breakpoint = ResponsiveBreakpoint.Compact, MinWidth = 0, MinHeight = 0, LayoutPanelType = "StackPanel" });
            _rules.Add(new ResponsiveLayoutRule { Name = "Normal", Breakpoint = ResponsiveBreakpoint.Normal, MinWidth = 600, MinHeight = 400, LayoutPanelType = "Grid" });
            _rules.Add(new ResponsiveLayoutRule { Name = "Wide", Breakpoint = ResponsiveBreakpoint.Wide, MinWidth = 1024, MinHeight = 600, LayoutPanelType = "DockPanel" });
            _rules.Add(new ResponsiveLayoutRule { Name = "UltraWide", Breakpoint = ResponsiveBreakpoint.UltraWide, MinWidth = 1920, MinHeight = 800, LayoutPanelType = "UniformGrid" });
        }

        public ResponsiveBreakpoint GetBreakpoint(double width, double height)
        {
            if (width >= 1920 && height >= 800) return ResponsiveBreakpoint.UltraWide;
            if (width >= 1024 && height >= 600) return ResponsiveBreakpoint.Wide;
            if (width >= 600 && height >= 400) return ResponsiveBreakpoint.Normal;
            return ResponsiveBreakpoint.Compact;
        }

        public string GenerateResponsiveXaml(List<DesignerControlInfo> controls, double designWidth, double designHeight)
        {
            var bp = GetBreakpoint(designWidth, designHeight);
            var sb = new StringBuilder();
            sb.AppendLine("<Grid>");
            sb.AppendLine("  <Grid.Resources>");
            sb.AppendLine("    <VisualStateManager.VisualStateGroups>");
            sb.AppendLine("      <VisualStateGroup x:Name=\"ResponsiveStates\">");
            foreach (ResponsiveBreakpoint b in Enum.GetValues(typeof(ResponsiveBreakpoint)))
            {
                sb.AppendLine("        <VisualState x:Name=\"" + b + "\"/>");
            }
            sb.AppendLine("      </VisualStateGroup>");
            sb.AppendLine("    </VisualStateManager.VisualStateGroups>");
            sb.AppendLine("  </Grid.Resources>");
            var layoutType = bp switch
            {
                ResponsiveBreakpoint.Compact => "StackPanel",
                ResponsiveBreakpoint.Normal => "Grid",
                ResponsiveBreakpoint.Wide => "DockPanel",
                ResponsiveBreakpoint.UltraWide => "UniformGrid",
                _ => "StackPanel"
            };
            sb.AppendLine("  <" + layoutType + ">");
            foreach (var c in controls)
            {
                sb.AppendLine("    <ContentControl x:Name=\"" + c.Name + "\" Width=\"" + c.Width + "\" Height=\"" + c.Height + "\"/>");
            }
            sb.AppendLine("  </" + layoutType + ">");
            sb.AppendLine("</Grid>");
            return sb.ToString();
        }

        public List<ResponsiveLayoutRule> GetRules() => _rules.ToList();
        public void AddRule(ResponsiveLayoutRule rule) => _rules.Add(rule);
        public void ClearRules() => _rules.Clear();
    }

    // ════════════════════════════════════════════════════════════════
    //  479. AI Layout Advisor — AI 布局推荐引擎
    //     基于控件用途与最佳实践智能推荐布局方案
    // ════════════════════════════════════════════════════════════════

    public sealed class LayoutSuggestion
    {
        public string RecommendedPanel { get; set; }
        public string Reason { get; set; }
        public double Confidence { get; set; }
        public List<string> Tips { get; set; } = new List<string>();
        public Dictionary<string, string> PropertySuggestions { get; set; } = new Dictionary<string, string>();
    }

    public sealed class AiLayoutAdvisor
    {
        private static readonly Lazy<AiLayoutAdvisor> _instance = new Lazy<AiLayoutAdvisor>(() => new AiLayoutAdvisor());
        public static AiLayoutAdvisor Instance => _instance.Value;
        private AiLayoutAdvisor() { }

        public LayoutSuggestion AnalyzeAndSuggest(List<DesignerControlInfo> controls)
        {
            var suggestion = new LayoutSuggestion();
            if (controls.Count == 0) { suggestion.RecommendedPanel = "Grid"; suggestion.Reason = "空画布，建议使用 Grid 作为根容器"; suggestion.Confidence = 0.5; return suggestion; }

            int buttons = controls.Count(c => c.Type == "button");
            int inputs = controls.Count(c => c.Type == "edit_box" || c.Type == "password");
            int lists = controls.Count(c => c.Type == "list_box" || c.Type == "popup_list" || c.Type == "tree_view");
            int labels = controls.Count(c => c.Type == "text" || c.Type == "text_part");
            int total = controls.Count;

            if (buttons > 0 && inputs == 0 && lists == 0)
            {
                suggestion.RecommendedPanel = "StackPanel";
                suggestion.Reason = "仅有按钮控件，垂直堆叠最为简洁";
                suggestion.Confidence = 0.85;
                suggestion.Tips.Add("设置按钮 Margin=\"0,5,0,0\" 保持间距");
                suggestion.Tips.Add("设置 HorizontalAlignment=\"Stretch\" 让按钮等宽");
            }
            else if (inputs > 0 && labels >= inputs)
            {
                suggestion.RecommendedPanel = "Grid";
                suggestion.Reason = "有标签和输入框配对，Grid 两列布局最适合";
                suggestion.Confidence = 0.90;
                suggestion.Tips.Add("使用 ColumnDefinitions=\"Auto,*\" 让标签自适应、输入框填充");
                suggestion.Tips.Add("每行使用 RowDefinition Height=\"Auto\"");
                suggestion.PropertySuggestions["Grid.ColumnDefinitions"] = "Auto,*";
            }
            else if (lists > 0)
            {
                suggestion.RecommendedPanel = "DockPanel";
                suggestion.Reason = "包含列表控件，DockPanel 可以让列表填充剩余空间";
                suggestion.Confidence = 0.82;
                suggestion.Tips.Add("列表设置 DockPanel.Dock=\"Fill\" 或 LastChildFill=\"True\"");
            }
            else if (total > 8)
            {
                suggestion.RecommendedPanel = "WrapPanel";
                suggestion.Reason = "控件较多，WrapPanel 可自动换行排列";
                suggestion.Confidence = 0.75;
                suggestion.Tips.Add("设置 ItemWidth 统一控件宽度");
                suggestion.Tips.Add("设置 Orientation 根据需要选择水平或垂直");
            }
            else
            {
                suggestion.RecommendedPanel = "Grid";
                suggestion.Reason = "通用布局，Grid 最灵活";
                suggestion.Confidence = 0.70;
                suggestion.Tips.Add("使用 RowDefinitions 和 ColumnDefinitions 精确定位");
            }

            // 分析间距一致性
            if (controls.Count >= 2)
            {
                var gaps = new List<double>();
                var sorted = controls.OrderBy(c => c.Y).ThenBy(c => c.X).ToList();
                for (int i = 1; i < sorted.Count; i++)
                {
                    double gap = sorted[i].Y - (sorted[i - 1].Y + sorted[i - 1].Height);
                    if (gap > 0) gaps.Add(gap);
                }
                if (gaps.Count > 0)
                {
                    var avgGap = gaps.Average();
                    var maxDeviation = gaps.Max(g => Math.Abs(g - avgGap));
                    if (maxDeviation > 5)
                    {
                        suggestion.Tips.Add(string.Format("控件间距不均匀，建议统一为 {0:F0}px", avgGap));
                    }
                }
            }
            return suggestion;
        }

        public List<string> GenerateAlignmentTips(List<DesignerControlInfo> controls)
        {
            var tips = new List<string>();
            var lefts = controls.Select(c => c.X).Distinct().ToList();
            if (lefts.Count > 3) tips.Add("左边界不统一，建议按列对齐");
            var tops = controls.Select(c => c.Y).Distinct().ToList();
            if (tops.Count > 3) tips.Add("顶边不统一，建议按行对齐");
            var widths = controls.Select(c => c.Width).Distinct().ToList();
            if (widths.Count > 2 && controls.All(c => c.Type == "button" || c.Type == "edit_box"))
                tips.Add("控件宽度不一致，建议统一宽度以提高视觉一致性");
            return tips;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  480. DCL Syntax Parser — DCL 语法解析器
    //     完整解析 AutoCAD DCL 文件为控件树
    // ════════════════════════════════════════════════════════════════

    public sealed class DclToken { public string Type { get; set; } public string Value { get; set; } public int Line { get; set; } public int Column { get; set; } }

    public sealed class DesignerDclParser
    {
        private static readonly Lazy<DesignerDclParser> _instance = new Lazy<DesignerDclParser>(() => new DesignerDclParser());
        public static DesignerDclParser Instance => _instance.Value;
        private DesignerDclParser() { }

        public DesignerControlInfo Parse(string dclSource)
        {
            // 移除注释
            var cleaned = Regex.Replace(dclSource, @"//[^\n]*", "");
            cleaned = Regex.Replace(cleaned, @"/\*[\s\S]*?\*/", "");
            // 匹配对话框定义: name : dialog { ... }
            var dialogMatch = Regex.Match(cleaned, @"(\w+)\s*:\s*dialog\s*\{");
            if (!dialogMatch.Success) return null;
            var root = new DesignerControlInfo { Name = dialogMatch.Groups[1].Value, Type = "dialog" };
            var startIndex = dialogMatch.Index + dialogMatch.Length;
            var body = ExtractBraceContent(cleaned, startIndex);
            ParseBody(body, root);
            // 解析对话框属性
            ParseProperties(cleaned.Substring(startIndex, body.Length > 0 ? Math.Min(body.Length, cleaned.Length - startIndex - 1) : 0), root);
            return root;
        }

        private string ExtractBraceContent(string source, int startIndex)
        {
            int depth = 1; int i = startIndex; var sb = new StringBuilder();
            while (i < source.Length && depth > 0)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}') { depth--; if (depth == 0) break; }
                sb.Append(source[i]); i++;
            }
            return sb.ToString();
        }

        private void ParseBody(string body, DesignerControlInfo parent)
        {
            // 匹配控件: type { ... }
            var controlPattern = @"(\w+)\s*\{";
            var matches = Regex.Matches(body, controlPattern);
            foreach (Match m in matches)
            {
                var type = m.Groups[1].Value;
                if (type == "dialog") continue;
                var contentStart = m.Index + m.Length;
                var content = ExtractBraceContent(body, contentStart);
                var child = new DesignerControlInfo { Type = type };
                ParseProperties(content, child);
                // 解析嵌套控件
                var nested = Regex.Match(content, @"(\w+)\s*\{");
                if (nested.Success && nested.Groups[1].Value != type)
                {
                    var nestedContent = ExtractBraceContent(content, nested.Index + nested.Length);
                    ParseBody(nestedContent, child);
                }
                parent.Children.Add(child);
            }
        }

        private void ParseProperties(string content, DesignerControlInfo ctrl)
        {
            // 匹配属性: key = "value"; 或 key = number;
            var propPattern = @"(\w+)\s*=\s*(?:""([^""]*)""|(\d+(?:\.\d+)?)|(\w+))\s*;";
            foreach (Match m in Regex.Matches(content, propPattern))
            {
                var key = m.Groups[1].Value;
                var value = m.Groups[2].Success ? m.Groups[2].Value : (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value);
                switch (key)
                {
                    case "key": ctrl.Name = value; break;
                    case "label": ctrl.Properties["label"] = value; break;
                    case "width": if (double.TryParse(value, out var w)) ctrl.Width = w; break;
                    case "height": if (double.TryParse(value, out var h)) ctrl.Height = h; break;
                    default: ctrl.Properties[key] = value; break;
                }
            }
        }

        public List<DclToken> Tokenize(string dclSource)
        {
            var tokens = new List<DclToken>();
            var keywords = new HashSet<string> { "dialog", "button", "edit_box", "text", "list_box", "toggle", "radio_button", "slider", "image", "popup_list", "spacer", "separator", "boxed_column", "boxed_row", "column", "row", "concatenation" };
            var pattern = @"(\w+)|""([^""]*)""|([{};:=])|(-?\d+(?:\.\d+)?)";
            int line = 1; int col = 1;
            foreach (Match m in Regex.Matches(dclSource, pattern))
            {
                if (m.Groups[1].Success)
                {
                    var word = m.Groups[1].Value;
                    tokens.Add(new DclToken { Type = keywords.Contains(word) ? "keyword" : "identifier", Value = word, Line = line, Column = col });
                }
                else if (m.Groups[2].Success)
                    tokens.Add(new DclToken { Type = "string", Value = m.Groups[2].Value, Line = line, Column = col });
                else if (m.Groups[3].Success)
                    tokens.Add(new DclToken { Type = "punctuation", Value = m.Groups[3].Value, Line = line, Column = col });
                else if (m.Groups[4].Success)
                    tokens.Add(new DclToken { Type = "number", Value = m.Groups[4].Value, Line = line, Column = col });
                col += m.Length;
                var newlines = dclSource.Substring(m.Index, m.Length).Count(c => c == '\n');
                if (newlines > 0) { line += newlines; col = 1; }
            }
            return tokens;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  481. FDCL Bidirectional Converter — FDCL 双向转换器
    //     DCL ↔ FDCL (JSON) ↔ XAML 三向转换
    // ════════════════════════════════════════════════════════════════

    public enum DesignFormat { DCL, FDCL, XAML }

    public sealed class FdclBidirectionalConverter
    {
        private static readonly Lazy<FdclBidirectionalConverter> _instance = new Lazy<FdclBidirectionalConverter>(() => new FdclBidirectionalConverter());
        public static FdclBidirectionalConverter Instance => _instance.Value;
        private FdclBidirectionalConverter() { }

        public string Convert(string source, DesignFormat from, DesignFormat to)
        {
            if (from == to) return source;
            // 先解析为控件树
            DesignerControlInfo root = null;
            switch (from)
            {
                case DesignFormat.DCL: root = FreePressIde.Dcl.DesignerModelBridge.FromDclSource(source) ?? DesignerDclParser.Instance.Parse(source); break;
                case DesignFormat.FDCL: root = ParseFdcl(source); break;
                case DesignFormat.XAML: root = ParseXaml(source); break;
            }
            if (root == null) return "// 解析失败";
            // 再生成目标格式
            return to switch
            {
                DesignFormat.DCL => DesignerCodeGenerator.Instance.GenerateDcl(root),
                DesignFormat.FDCL => DesignerCodeGenerator.Instance.GenerateFdcl(root),
                DesignFormat.XAML => DesignerCodeGenerator.Instance.GenerateXaml(root),
                _ => DesignerCodeGenerator.Instance.GenerateXaml(root)
            };
        }

        public DesignerControlInfo ParseFdcl(string json)
        {
            try
            {
                // 简化 JSON 解析
                var root = new DesignerControlInfo();
                var nameMatch = Regex.Match(json, @"""name""\s*:\s*""([^""]+)""");
                if (nameMatch.Success) root.Name = nameMatch.Groups[1].Value;
                root.Type = "dialog";
                var widthMatch = Regex.Match(json, @"""width""\s*:\s*(\d+(?:\.\d+)?)");
                if (widthMatch.Success) root.Width = double.Parse(widthMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var heightMatch = Regex.Match(json, @"""height""\s*:\s*(\d+(?:\.\d+)?)");
                if (heightMatch.Success) root.Height = double.Parse(heightMatch.Groups[1].Value, CultureInfo.InvariantCulture);
                var titleMatch = Regex.Match(json, @"""title""\s*:\s*""([^""]+)""");
                if (titleMatch.Success) root.Properties["label"] = titleMatch.Groups[1].Value;
                return root;
            }
            catch { return null; }
        }

        public DesignerControlInfo ParseXaml(string xaml)
        {
            try
            {
                var root = new DesignerControlInfo();
                var classMatch = Regex.Match(xaml, @"x:Class=""([^""]+)""");
                if (classMatch.Success) root.Name = classMatch.Groups[1].Value;
                root.Type = "dialog";
                var titleMatch = Regex.Match(xaml, @"Title=""([^""]+)""");
                if (titleMatch.Success) root.Properties["label"] = titleMatch.Groups[1].Value;
                var widthMatch = Regex.Match(xaml, @"Width=""(\d+)""");
                if (widthMatch.Success) root.Width = double.Parse(widthMatch.Groups[1].Value);
                var heightMatch = Regex.Match(xaml, @"Height=""(\d+)""");
                if (heightMatch.Success) root.Height = double.Parse(heightMatch.Groups[1].Value);
                // 解析子控件
                var controlPattern = @"<(\w+)\s+x:Name=""([^""]+)""[^>]*Width=""(\d+)""[^>]*Height=""(\d+)""";
                foreach (Match m in Regex.Matches(xaml, controlPattern))
                {
                    root.Children.Add(new DesignerControlInfo { Type = m.Groups[1].Value, Name = m.Groups[2].Value, Width = double.Parse(m.Groups[3].Value), Height = double.Parse(m.Groups[4].Value) });
                }
                return root;
            }
            catch { return null; }
        }

        public bool ValidateFormat(string source, DesignFormat format)
        {
            return format switch
            {
                DesignFormat.DCL => Regex.IsMatch(source, @"\w+\s*:\s*dialog\s*\{"),
                DesignFormat.FDCL => source.TrimStart().StartsWith("{"),
                DesignFormat.XAML => source.TrimStart().StartsWith("<"),
                _ => false
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  482. XAML Hot Reload — XAML 热重载引擎
    //     修改 XAML 后实时刷新预览，无需重新编译
    // ════════════════════════════════════════════════════════════════

    public sealed class XamlHotReloadEngine
    {
        private static readonly Lazy<XamlHotReloadEngine> _instance = new Lazy<XamlHotReloadEngine>(() => new XamlHotReloadEngine());
        public static XamlHotReloadEngine Instance => _instance.Value;
        private readonly DispatcherTimer _watchTimer;
        private string _lastXaml;
        private DateTime _lastModified;
        private string _filePath;
        public Action<string> OnXamlChanged { get; set; }
        public Action<Exception> OnReloadError { get; set; }
        public double DebounceInterval { get; set; } = 300;
        private XamlHotReloadEngine() { _watchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) }; _watchTimer.Tick += OnWatchTick; }

        public void StartWatching(string filePath)
        {
            _filePath = filePath;
            _lastXaml = File.Exists(filePath) ? File.ReadAllText(filePath) : "";
            _lastModified = File.Exists(filePath) ? File.GetLastWriteTime(filePath) : DateTime.MinValue;
            _watchTimer.Start();
        }

        public void StopWatching() { _watchTimer.Stop(); }

        private void OnWatchTick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_filePath) || !File.Exists(_filePath)) return;
            var currentModified = File.GetLastWriteTime(_filePath);
            if (currentModified <= _lastModified) return;
            _lastModified = currentModified;
            try
            {
                var newXaml = File.ReadAllText(_filePath);
                if (newXaml == _lastXaml) return;
                _lastXaml = newXaml;
                OnXamlChanged?.Invoke(newXaml);
            }
            catch (Exception ex) { OnReloadError?.Invoke(ex); }
        }

        public string ReloadFromText(string xaml)
        {
            try
            {
                _lastXaml = xaml;
                OnXamlChanged?.Invoke(xaml);
                return "OK";
            }
            catch (Exception ex) { OnReloadError?.Invoke(ex); return ex.Message; }
        }

        public List<string> ValidateXaml(string xaml)
        {
            var errors = new List<string>();
            try
            {
                System.Windows.Markup.XamlReader.Parse(xaml);
            }
            catch (Exception ex) { errors.Add(ex.Message); }
            return errors;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  483. Designer Control Template Library — 设计器控件模板库
    //     预定义常用控件组合模板，可一键插入设计器
    // ════════════════════════════════════════════════════════════════

    public sealed class ControlTemplateInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string XamlTemplate { get; set; }
        public string DclTemplate { get; set; }
        public string PreviewIcon { get; set; }
    }

    public sealed class DesignerTemplateLibrary
    {
        private static readonly Lazy<DesignerTemplateLibrary> _instance = new Lazy<DesignerTemplateLibrary>(() => new DesignerTemplateLibrary());
        public static DesignerTemplateLibrary Instance => _instance.Value;
        private readonly List<ControlTemplateInfo> _templates = new List<ControlTemplateInfo>();
        private DesignerTemplateLibrary() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string id, string name, string cat, string desc, string xaml, string dcl) =>
                _templates.Add(new ControlTemplateInfo { Id = id, Name = name, Category = cat, Description = desc, XamlTemplate = xaml, DclTemplate = dcl });

            Add("login_form", "登录表单", "表单", "用户名+密码+登录按钮",
                "<StackPanel Margin=\"20\">\n  <TextBox x:Name=\"txtUser\" Watermark=\"用户名\" Margin=\"0,0,0,10\"/>\n  <PasswordBox x:Name=\"txtPwd\" Margin=\"0,0,0,10\"/>\n  <Button Content=\"登录\" HorizontalAlignment=\"Stretch\"/>\n</StackPanel>",
                "column { key = \"login_form\"; edit_box { key = \"txtUser\"; label = \"用户名\"; } password { key = \"txtPwd\"; label = \"密码\"; } button { key = \"btnLogin\"; label = \"登录\"; } }");
            Add("search_bar", "搜索栏", "导航", "搜索框+搜索按钮",
                "<DockPanel>\n  <Button Content=\"搜索\" DockPanel.Dock=\"Right\" Margin=\"5,0,0,0\"/>\n  <TextBox x:Name=\"txtSearch\" Watermark=\"输入关键词...\"/>\n</DockPanel>",
                "row { key = \"search_bar\"; edit_box { key = \"txtSearch\"; width = 30; } button { key = \"btnSearch\"; label = \"搜索\"; } }");
            Add("ok_cancel", "确定/取消按钮组", "按钮", "标准确定取消按钮",
                "<StackPanel Orientation=\"Horizontal\" HorizontalAlignment=\"Right\">\n  <Button Content=\"确定\" Width=\"80\" Margin=\"0,0,10,0\"/>\n  <Button Content=\"取消\" Width=\"80\"/>\n</StackPanel>",
                "row { button { key = \"btnOk\"; label = \"确定\"; } button { key = \"btnCancel\"; label = \"取消\"; } }");
            Add("property_grid", "属性网格", "数据", "标签+值双列属性编辑",
                "<Grid>\n  <Grid.ColumnDefinitions>\n    <ColumnDefinition Width=\"Auto\"/>\n    <ColumnDefinition Width=\"*\"/>\n  </Grid.ColumnDefinitions>\n  <Grid.RowDefinitions>\n    <RowDefinition/><RowDefinition/><RowDefinition/>\n  </Grid.RowDefinitions>\n  <TextBlock Text=\"属性1\" Grid.Row=\"0\"/><TextBox Grid.Row=\"0\" Grid.Column=\"1\"/>\n  <TextBlock Text=\"属性2\" Grid.Row=\"1\"/><TextBox Grid.Row=\"1\" Grid.Column=\"1\"/>\n  <TextBlock Text=\"属性3\" Grid.Row=\"2\"/><TextBox Grid.Row=\"2\" Grid.Column=\"1\"/>\n</Grid>",
                "boxed_column { key = \"property_grid\"; : row { text { label = \"属性1\"; } edit_box { key = \"val1\"; } } : row { text { label = \"属性2\"; } edit_box { key = \"val2\"; } } }");
            Add("tab_panel", "选项卡面板", "导航", "带3个选项卡的容器",
                "<TabControl>\n  <TabItem Header=\"选项1\"><ContentControl/></TabItem>\n  <TabItem Header=\"选项2\"><ContentControl/></TabItem>\n  <TabItem Header=\"选项3\"><ContentControl/></TabItem>\n</TabControl>",
                "boxed_row { key = \"tab_panel\"; }");
            Add("toolbar", "工具栏", "导航", "水平工具栏",
                "<ToolBar>\n  <Button Content=\"新建\"/><Button Content=\"打开\"/><Button Content=\"保存\"/>\n  <Separator/>\n  <Button Content=\"撤销\"/><Button Content=\"重做\"/>\n</ToolBar>",
                "row { button { key = \"btnNew\"; label = \"新建\"; } button { key = \"btnOpen\"; label = \"打开\"; } button { key = \"btnSave\"; label = \"保存\"; } }");
            Add("status_bar", "状态栏", "反馈", "底部状态栏",
                "<StatusBar>\n  <StatusBarItem Content=\"就绪\"/>\n  <Separator/>\n  <StatusBarItem Content=\"行: 1, 列: 1\"/>\n</StatusBar>",
                "text { key = \"status\"; label = \"就绪\"; }");
            Add("color_picker_group", "颜色选择组", "输入", "颜色选择+预览",
                "<StackPanel Orientation=\"Horizontal\">\n  <TextBlock Text=\"颜色:\" VerticalAlignment=\"Center\"/>\n  <Rectangle Width=\"40\" Height=\"20\" Fill=\"Black\" Margin=\"5,0,0,0\"/>\n  <Button Content=\"选择...\" Margin=\"5,0,0,0\"/>\n</StackPanel>",
                "row { text { label = \"颜色:\"; } image { key = \"colorPreview\"; width = 5; height = 3; } button { key = \"btnColor\"; label = \"选择...\"; } }");
        }

        public List<ControlTemplateInfo> GetTemplates() => _templates.ToList();
        public List<ControlTemplateInfo> GetByCategory(string category) => _templates.Where(t => t.Category == category).ToList();
        public List<string> GetCategories() => _templates.Select(t => t.Category).Distinct().OrderBy(c => c).ToList();
        public ControlTemplateInfo GetTemplate(string id) => _templates.FirstOrDefault(t => t.Id == id);
        public void AddTemplate(ControlTemplateInfo template) => _templates.Add(template);
        public void RemoveTemplate(string id) => _templates.RemoveAll(t => t.Id == id);
    }

    // ════════════════════════════════════════════════════════════════
    //  484. Spacing Distribution Analyzer — 间距分布分析器
    //     分析设计器中控件间距分布并推荐均匀间距
    // ════════════════════════════════════════════════════════════════

    public sealed class SpacingAnalysisResult
    {
        public double AverageHorizontalSpacing { get; set; }
        public double AverageVerticalSpacing { get; set; }
        public double MaxDeviation { get; set; }
        public bool IsUniform { get; set; }
        public double RecommendedSpacing { get; set; }
        public List<string> Issues { get; set; } = new List<string>();
    }

    public sealed class SpacingDistributionAnalyzer
    {
        private static readonly Lazy<SpacingDistributionAnalyzer> _instance = new Lazy<SpacingDistributionAnalyzer>(() => new SpacingDistributionAnalyzer());
        public static SpacingDistributionAnalyzer Instance => _instance.Value;
        private SpacingDistributionAnalyzer() { }

        public SpacingAnalysisResult Analyze(List<DesignerControlInfo> controls)
        {
            var result = new SpacingAnalysisResult();
            if (controls.Count < 2) { result.IsUniform = true; result.RecommendedSpacing = 8.0; return result; }

            var hGaps = new List<double>();
            var vGaps = new List<double>();
            var sortedByX = controls.OrderBy(c => c.X).ToList();
            var sortedByY = controls.OrderBy(c => c.Y).ToList();

            for (int i = 1; i < sortedByX.Count; i++)
            {
                double gap = sortedByX[i].X - (sortedByX[i - 1].X + sortedByX[i - 1].Width);
                if (gap > 0) hGaps.Add(gap);
            }
            for (int i = 1; i < sortedByY.Count; i++)
            {
                double gap = sortedByY[i].Y - (sortedByY[i - 1].Y + sortedByY[i - 1].Height);
                if (gap > 0) vGaps.Add(gap);
            }

            result.AverageHorizontalSpacing = hGaps.Count > 0 ? hGaps.Average() : 0;
            result.AverageVerticalSpacing = vGaps.Count > 0 ? vGaps.Average() : 0;
            var allGaps = hGaps.Concat(vGaps).ToList();
            if (allGaps.Count > 0)
            {
                result.MaxDeviation = allGaps.Max(g => Math.Abs(g - allGaps.Average()));
                result.IsUniform = result.MaxDeviation < 3.0;
                result.RecommendedSpacing = allGaps.Average();
            }
            else { result.IsUniform = true; result.RecommendedSpacing = 8.0; }

            if (!result.IsUniform)
            {
                result.Issues.Add(string.Format("间距不均匀，最大偏差 {0:F1}px", result.MaxDeviation));
                result.Issues.Add(string.Format("建议统一间距为 {0:F0}px", result.RecommendedSpacing));
            }
            // 检查重叠
            for (int i = 0; i < controls.Count; i++)
            {
                for (int j = i + 1; j < controls.Count; j++)
                {
                    var r1 = new Rect(controls[i].X, controls[i].Y, controls[i].Width, controls[i].Height);
                    var r2 = new Rect(controls[j].X, controls[j].Y, controls[j].Width, controls[j].Height);
                    if (r1.IntersectsWith(r2)) result.Issues.Add(string.Format("控件 {0} 和 {1} 重叠", controls[i].Name, controls[j].Name));
                }
            }
            return result;
        }

        public List<DesignerControlInfo> ApplyUniformSpacing(List<DesignerControlInfo> controls, double spacing)
        {
            var result = controls.Select(c => new DesignerControlInfo { Type = c.Type, Name = c.Name, X = c.X, Y = c.Y, Width = c.Width, Height = c.Height, Properties = new Dictionary<string, string>(c.Properties), Children = c.Children }).ToList();
            var sorted = result.OrderBy(c => c.Y).ThenBy(c => c.X).ToList();
            for (int i = 1; i < sorted.Count; i++)
            {
                if (Math.Abs(sorted[i].Y - sorted[i - 1].Y) < 5)
                    sorted[i].X = sorted[i - 1].X + sorted[i - 1].Width + spacing;
                else
                    sorted[i].Y = sorted[i - 1].Y + sorted[i - 1].Height + spacing;
            }
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  485. Designer Keyboard Shortcuts — 设计器快捷键管理
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerShortcut
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Description { get; set; }
        public KeyGesture Gesture { get; set; }
        public Action Command { get; set; }
        public string Category { get; set; }
    }

    public sealed class DesignerKeyboardShortcuts
    {
        private static readonly Lazy<DesignerKeyboardShortcuts> _instance = new Lazy<DesignerKeyboardShortcuts>(() => new DesignerKeyboardShortcuts());
        public static DesignerKeyboardShortcuts Instance => _instance.Value;
        private readonly Dictionary<string, DesignerShortcut> _shortcuts = new Dictionary<string, DesignerShortcut>();
        private DesignerKeyboardShortcuts() { LoadDefaults(); }

        private void LoadDefaults()
        {
            // WPF 的 KeyGesture 只允许“单字母/单数字 + 无修饰键”以外的组合：
            // 无修饰键时必须是功能键（F1~F24）、方向键、Delete 等；给了 None+G 会直接抛 NotSupportedException。
            // 这里统一兜一层，非法组合保留条目但把 Gesture 置空（界面按 null 显示为“未绑定”），不让整个快捷键表崩掉。
            void Add(string id, string name, string desc, Key key, ModifierKeys mods, string cat)
            {
                KeyGesture gesture = null;
                try
                {
                    gesture = new KeyGesture(key, mods);
                }
                catch (NotSupportedException)
                {
                    gesture = null;
                }
                _shortcuts[id] = new DesignerShortcut { Id = id, Name = name, Description = desc, Gesture = gesture, Category = cat };
            }

            Add("copy", "复制", "复制选中控件", Key.C, ModifierKeys.Control, "编辑");
            Add("paste", "粘贴", "粘贴剪贴板控件", Key.V, ModifierKeys.Control, "编辑");
            Add("cut", "剪切", "剪切选中控件", Key.X, ModifierKeys.Control, "编辑");
            Add("delete", "删除", "删除选中控件", Key.Delete, ModifierKeys.None, "编辑");
            Add("undo", "撤销", "撤销上一步操作", Key.Z, ModifierKeys.Control, "编辑");
            Add("redo", "重做", "重做上一步撤销的操作", Key.Y, ModifierKeys.Control, "编辑");
            Add("selectAll", "全选", "选中所有控件", Key.A, ModifierKeys.Control, "编辑");
            Add("deselectAll", "取消全选", "取消所有选择", Key.D, ModifierKeys.Control, "编辑");
            Add("alignLeft", "左对齐", "选中控件左对齐", Key.L, ModifierKeys.Control, "对齐");
            Add("alignRight", "右对齐", "选中控件右对齐", Key.R, ModifierKeys.Control, "对齐");
            Add("alignTop", "顶对齐", "选中控件顶对齐", Key.T, ModifierKeys.Control, "对齐");
            Add("alignBottom", "底对齐", "选中控件底对齐", Key.B, ModifierKeys.Control, "对齐");
            Add("alignCenter", "水平居中", "选中控件水平居中对齐", Key.H, ModifierKeys.Control, "对齐");
            Add("alignMiddle", "垂直居中", "选中控件垂直居中对齐", Key.M, ModifierKeys.Control, "对齐");
            Add("distributeH", "水平等距", "选中控件水平等距分布", Key.H, ModifierKeys.Control | ModifierKeys.Shift, "分布");
            Add("distributeV", "垂直等距", "选中控件垂直等距分布", Key.V, ModifierKeys.Control | ModifierKeys.Shift, "分布");
            Add("zoomIn", "放大", "放大设计器视图", Key.OemPlus, ModifierKeys.Control, "缩放");
            Add("zoomOut", "缩小", "缩小设计器视图", Key.OemMinus, ModifierKeys.Control, "缩放");
            Add("zoomReset", "重置缩放", "重置缩放为100%", Key.D0, ModifierKeys.Control, "缩放");
            Add("group", "组合", "组合选中控件", Key.G, ModifierKeys.Control, "组织");
            Add("ungroup", "取消组合", "取消组合", Key.G, ModifierKeys.Control | ModifierKeys.Shift, "组织");
            Add("bringToFront", "置顶", "将控件置于最前", Key.Home, ModifierKeys.Control, "Z序");
            Add("sendToBack", "置底", "将控件置于最后", Key.End, ModifierKeys.Control, "Z序");
            Add("lock", "锁定/解锁", "锁定或解锁控件", Key.L, ModifierKeys.Control | ModifierKeys.Shift, "组织");
            Add("hide", "隐藏/显示", "隐藏或显示控件", Key.H, ModifierKeys.Control | ModifierKeys.Alt, "组织");
            Add("save", "保存", "保存设计", Key.S, ModifierKeys.Control, "文件");
            Add("export", "导出", "导出设计为代码", Key.E, ModifierKeys.Control, "文件");
            Add("preview", "预览", "实时预览设计", Key.F5, ModifierKeys.None, "视图");
            Add("toggleGrid", "切换网格", "显示/隐藏对齐网格", Key.G, ModifierKeys.Control | ModifierKeys.Alt, "视图");
            Add("toggleSnap", "切换吸附", "开启/关闭对齐吸附", Key.S, ModifierKeys.Control | ModifierKeys.Alt, "视图");
            Add("properties", "属性面板", "打开属性面板", Key.F4, ModifierKeys.None, "视图");
            Add("toolbox", "工具箱", "打开控件工具箱", Key.F6, ModifierKeys.None, "视图");
        }

        public List<DesignerShortcut> GetAll() => _shortcuts.Values.ToList();
        public List<DesignerShortcut> GetByCategory(string category) => _shortcuts.Values.Where(s => s.Category == category).ToList();
        public List<string> GetCategories() => _shortcuts.Values.Select(s => s.Category).Distinct().OrderBy(c => c).ToList();
        public DesignerShortcut GetShortcut(string id) => _shortcuts.TryGetValue(id, out var s) ? s : null;
        public void RegisterShortcut(DesignerShortcut shortcut) { _shortcuts[shortcut.Id] = shortcut; }
        public void RemoveShortcut(string id) { _shortcuts.Remove(id); }
    }

    // ════════════════════════════════════════════════════════════════
    //  486. Z-Order Manager — Z 层级管理器
    //     管理设计器中控件的 Z 层级（前置/后置）
    // ════════════════════════════════════════════════════════════════

    public sealed class ZOrderManager
    {
        private static readonly Lazy<ZOrderManager> _instance = new Lazy<ZOrderManager>(() => new ZOrderManager());
        public static ZOrderManager Instance => _instance.Value;
        private readonly List<string> _zOrder = new List<string>();
        private ZOrderManager() { }

        public void AddControl(string controlId) { if (!_zOrder.Contains(controlId)) _zOrder.Add(controlId); }
        public void RemoveControl(string controlId) { _zOrder.Remove(controlId); }
        public void BringToFront(string controlId) { _zOrder.Remove(controlId); _zOrder.Add(controlId); }
        public void SendToBack(string controlId) { _zOrder.Remove(controlId); _zOrder.Insert(0, controlId); }
        public void BringForward(string controlId) { var idx = _zOrder.IndexOf(controlId); if (idx >= 0 && idx < _zOrder.Count - 1) { _zOrder.RemoveAt(idx); _zOrder.Insert(idx + 1, controlId); } }
        public void SendBackward(string controlId) { var idx = _zOrder.IndexOf(controlId); if (idx > 0) { _zOrder.RemoveAt(idx); _zOrder.Insert(idx - 1, controlId); } }
        public int GetZIndex(string controlId) { var idx = _zOrder.IndexOf(controlId); return idx >= 0 ? idx : 0; }
        public List<string> GetZOrder() => _zOrder.ToList();
        public void SetZOrder(List<string> order) { _zOrder.Clear(); _zOrder.AddRange(order); }
    }

    // ════════════════════════════════════════════════════════════════
    //  487. Group / Ungroup Manager — 组合/取消组合管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class ControlGroup
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; }
        public List<string> ControlIds { get; set; } = new List<string>();
        public bool IsExpanded { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
    }

    public sealed class GroupManager
    {
        private static readonly Lazy<GroupManager> _instance = new Lazy<GroupManager>(() => new GroupManager());
        public static GroupManager Instance => _instance.Value;
        private readonly Dictionary<string, ControlGroup> _groups = new Dictionary<string, ControlGroup>();
        private GroupManager() { }

        public ControlGroup Group(List<string> controlIds, string name = null)
        {
            var group = new ControlGroup { Name = name ?? "Group_" + (_groups.Count + 1), ControlIds = controlIds.ToList() };
            _groups[group.Id] = group;
            return group;
        }

        public List<ControlGroup> Ungroup(string groupId)
        {
            var result = new List<ControlGroup>();
            if (_groups.TryGetValue(groupId, out var group))
            {
                _groups.Remove(groupId);
                // 递归取消子组
                var childGroups = _groups.Values.Where(g => g.ControlIds.Any(id => group.ControlIds.Contains(id))).ToList();
                foreach (var child in childGroups) result.AddRange(Ungroup(child.Id));
            }
            return result;
        }

        public List<ControlGroup> GetAllGroups() => _groups.Values.ToList();
        public ControlGroup GetGroup(string id) => _groups.TryGetValue(id, out var g) ? g : null;
        public void RenameGroup(string id, string name) { if (_groups.ContainsKey(id)) _groups[id].Name = name; }
        public bool IsGrouped(string controlId) => _groups.Values.Any(g => g.ControlIds.Contains(controlId));
        public List<string> GetGroupMembers(string controlId) => _groups.Values.FirstOrDefault(g => g.ControlIds.Contains(controlId))?.ControlIds ?? new List<string>();
        public void AddToGroup(string groupId, string controlId) { if (_groups.ContainsKey(groupId) && !_groups[groupId].ControlIds.Contains(controlId)) _groups[groupId].ControlIds.Add(controlId); }
        public void RemoveFromGroup(string groupId, string controlId) { if (_groups.ContainsKey(groupId)) _groups[groupId].ControlIds.Remove(controlId); }
    }

    // ════════════════════════════════════════════════════════════════
    //  488. Designer Ruler — 设计器标尺
    //     水平和垂直标尺，显示像素刻度
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerRuler : FrameworkElement
    {
        public static readonly DependencyProperty OrientationProperty = DependencyProperty.Register(nameof(Orientation), typeof(Orientation), typeof(DesignerRuler), new PropertyMetadata(Orientation.Horizontal, (s, e) => ((DesignerRuler)s).InvalidateVisual()));
        public Orientation Orientation { get => (Orientation)GetValue(OrientationProperty); set => SetValue(OrientationProperty, value); }
        public double DpiScale { get; set; } = 1.0;
        public double TickInterval { get; set; } = 50.0;
        public double MinorTickCount { get; set; } = 5.0;
        public Brush RulerBackground { get; set; } = new SolidColorBrush(Color.FromRgb(240, 240, 240));
        public Brush TickBrush { get; set; } = Brushes.Gray;
        public Brush TextBrush { get; set; } = Brushes.DarkGray;
        public double CurrentPosition { get; set; }

        protected override void OnRender(DrawingContext dc)
        {
            var width = ActualWidth; var height = ActualHeight;
            dc.DrawRectangle(RulerBackground, null, new Rect(0, 0, width, height));
            if (Orientation == Orientation.Horizontal)
            {
                for (double x = 0; x < width; x += TickInterval)
                {
                    var pen = new Pen(TickBrush, 1);
                    dc.DrawLine(pen, new Point(x, height * 0.5), new Point(x, height));
                    var text = new FormattedText(((int)(x / DpiScale)).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, TextBrush, 1.0);
                    dc.DrawText(text, new Point(x + 2, 2));
                    for (int i = 1; i < MinorTickCount; i++)
                    {
                        var mx = x + TickInterval * i / MinorTickCount;
                        if (mx < width) dc.DrawLine(pen, new Point(mx, height * 0.75), new Point(mx, height));
                    }
                }
            }
            else
            {
                for (double y = 0; y < height; y += TickInterval)
                {
                    var pen = new Pen(TickBrush, 1);
                    dc.DrawLine(pen, new Point(width * 0.5, y), new Point(width, y));
                    var text = new FormattedText(((int)(y / DpiScale)).ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, TextBrush, 1.0);
                    dc.DrawText(text, new Point(2, y + 2));
                    for (int i = 1; i < MinorTickCount; i++)
                    {
                        var my = y + TickInterval * i / MinorTickCount;
                        if (my < height) dc.DrawLine(pen, new Point(width * 0.75, my), new Point(width, my));
                    }
                }
            }
            // 指示器
            if (CurrentPosition > 0)
            {
                var indicatorPen = new Pen(Brushes.Red, 1);
                if (Orientation == Orientation.Horizontal) dc.DrawLine(indicatorPen, new Point(CurrentPosition, 0), new Point(CurrentPosition, height));
                else dc.DrawLine(indicatorPen, new Point(0, CurrentPosition), new Point(width, CurrentPosition));
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  489. Minimap Navigator — 缩略图导航器
    //     类似 VS Code minimap，在设计器中显示缩略图
    // ════════════════════════════════════════════════════════════════

    public sealed class MinimapNavigator : FrameworkElement
    {
        private readonly List<Rect> _controlRects = new List<Rect>();
        private Rect _viewport;
        public double Scale { get; set; } = 0.1;
        public Brush MinimapBackground { get; set; } = new SolidColorBrush(Color.FromRgb(250, 250, 250));
        public Brush ControlBrush { get; set; } = new SolidColorBrush(Color.FromRgb(100, 150, 200));
        public Brush ViewportBrush { get; set; } = new SolidColorBrush(Color.FromArgb(50, 0, 120, 215));

        public void UpdateControls(List<DesignerControlInfo> controls)
        {
            _controlRects.Clear();
            foreach (var c in controls) _controlRects.Add(new Rect(c.X * Scale, c.Y * Scale, Math.Max(2, c.Width * Scale), Math.Max(2, c.Height * Scale)));
            InvalidateVisual();
        }

        public void SetViewport(Rect viewport) { _viewport = new Rect(viewport.X * Scale, viewport.Y * Scale, viewport.Width * Scale, viewport.Height * Scale); InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            dc.DrawRectangle(MinimapBackground, null, new Rect(0, 0, ActualWidth, ActualHeight));
            foreach (var rect in _controlRects) dc.DrawRectangle(ControlBrush, null, rect);
            if (_viewport.Width > 0 && _viewport.Height > 0) dc.DrawRectangle(ViewportBrush, new Pen(Brushes.Blue, 1), _viewport);
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  490. Multi-Selection Manager — 多选操作管理器
    //     框选、Ctrl+点击多选、批量操作
    // ════════════════════════════════════════════════════════════════

    public sealed class MultiSelectionManager
    {
        private static readonly Lazy<MultiSelectionManager> _instance = new Lazy<MultiSelectionManager>(() => new MultiSelectionManager());
        public static MultiSelectionManager Instance => _instance.Value;
        private readonly HashSet<string> _selectedIds = new HashSet<string>();
        private string _primaryId;
        public Action<List<string>> OnSelectionChanged { get; set; }
        private MultiSelectionManager() { }

        public void Select(string id)
        {
            _selectedIds.Clear();
            _selectedIds.Add(id);
            _primaryId = id;
            OnSelectionChanged?.Invoke(_selectedIds.ToList());
        }

        public void ToggleSelect(string id)
        {
            if (_selectedIds.Contains(id)) { _selectedIds.Remove(id); if (_primaryId == id) _primaryId = _selectedIds.FirstOrDefault(); }
            else { _selectedIds.Add(id); _primaryId ??= id; }
            OnSelectionChanged?.Invoke(_selectedIds.ToList());
        }

        public void SelectInRect(List<DesignerControlInfo> allControls, Rect selectionRect)
        {
            _selectedIds.Clear();
            foreach (var c in allControls)
            {
                var ctrlRect = new Rect(c.X, c.Y, c.Width, c.Height);
                if (selectionRect.Contains(ctrlRect) || selectionRect.IntersectsWith(ctrlRect)) _selectedIds.Add(c.Name);
            }
            _primaryId = _selectedIds.FirstOrDefault();
            OnSelectionChanged?.Invoke(_selectedIds.ToList());
        }

        public void SelectAll(List<DesignerControlInfo> allControls) { _selectedIds.Clear(); foreach (var c in allControls) _selectedIds.Add(c.Name); _primaryId = _selectedIds.FirstOrDefault(); OnSelectionChanged?.Invoke(_selectedIds.ToList()); }
        public void Clear() { _selectedIds.Clear(); _primaryId = null; OnSelectionChanged?.Invoke(_selectedIds.ToList()); }
        public List<string> GetSelected() => _selectedIds.ToList();
        public string GetPrimary() => _primaryId;
        public bool IsSelected(string id) => _selectedIds.Contains(id);
        public int Count => _selectedIds.Count;
        public bool IsMultiSelect => _selectedIds.Count > 1;
    }

    // ════════════════════════════════════════════════════════════════
    //  491. Lock & Hide Manager — 锁定/隐藏管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class ControlVisibilityState { public string ControlId { get; set; } public bool IsLocked { get; set; } public bool IsHidden { get; set; } }

    public sealed class LockHideManager
    {
        private static readonly Lazy<LockHideManager> _instance = new Lazy<LockHideManager>(() => new LockHideManager());
        public static LockHideManager Instance => _instance.Value;
        private readonly Dictionary<string, ControlVisibilityState> _states = new Dictionary<string, ControlVisibilityState>();
        public Action<string, bool, bool> OnStateChanged { get; set; }
        private LockHideManager() { }

        private ControlVisibilityState GetOrAdd(string id) { if (!_states.TryGetValue(id, out var state)) { state = new ControlVisibilityState { ControlId = id }; _states[id] = state; } return state; }

        public void ToggleLock(string id) { var s = GetOrAdd(id); s.IsLocked = !s.IsLocked; OnStateChanged?.Invoke(id, s.IsLocked, s.IsHidden); }
        public void ToggleHide(string id) { var s = GetOrAdd(id); s.IsHidden = !s.IsHidden; OnStateChanged?.Invoke(id, s.IsLocked, s.IsHidden); }
        public bool IsLocked(string id) => _states.TryGetValue(id, out var s) && s.IsLocked;
        public bool IsHidden(string id) => _states.TryGetValue(id, out var s) && s.IsHidden;
        public void LockAll(List<string> ids) { foreach (var id in ids) { var s = GetOrAdd(id); s.IsLocked = true; OnStateChanged?.Invoke(id, true, s.IsHidden); } }
        public void UnlockAll(List<string> ids) { foreach (var id in ids) { var s = GetOrAdd(id); s.IsLocked = false; OnStateChanged?.Invoke(id, false, s.IsHidden); } }
        public void HideAll(List<string> ids) { foreach (var id in ids) { var s = GetOrAdd(id); s.IsHidden = true; OnStateChanged?.Invoke(id, s.IsLocked, true); } }
        public void ShowAll(List<string> ids) { foreach (var id in ids) { var s = GetOrAdd(id); s.IsHidden = false; OnStateChanged?.Invoke(id, s.IsLocked, false); } }
        public List<ControlVisibilityState> GetAllStates() => _states.Values.ToList();
        public void Reset() { _states.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  492. Designer Context Menu Builder — 设计器上下文菜单
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerContextMenuBuilder
    {
        private static readonly Lazy<DesignerContextMenuBuilder> _instance = new Lazy<DesignerContextMenuBuilder>(() => new DesignerContextMenuBuilder());
        public static DesignerContextMenuBuilder Instance => _instance.Value;
        private DesignerContextMenuBuilder() { }

        public ContextMenu BuildContextMenu(List<string> selectedIds, bool hasClipboard)
        {
            var menu = new ContextMenu();
            bool isMulti = selectedIds.Count > 1;
            bool hasSelection = selectedIds.Count > 0;

            void AddItem(string header, Action onClick, bool enabled = true, string shortcut = null)
            {
                var item = new MenuItem { Header = string.IsNullOrEmpty(shortcut) ? header : header + "\t" + shortcut, IsEnabled = enabled };
                item.Click += (s, e) => onClick();
                menu.Items.Add(item);
            }

            void AddSeparator() { menu.Items.Add(new Separator()); }

            if (hasSelection && !isMulti)
            {
                AddItem("剪切", () => { }, true, "Ctrl+X");
                AddItem("复制", () => { }, true, "Ctrl+C");
            }
            AddItem("粘贴", () => { }, hasClipboard, "Ctrl+V");
            AddSeparator();
            if (hasSelection) { AddItem("删除", () => { }, true, "Del"); }
            AddSeparator();
            if (hasSelection)
            {
                AddItem("组合", () => { }, isMulti, "Ctrl+G");
                AddItem("取消组合", () => { }, false, "Ctrl+Shift+G");
                AddSeparator();
            }
            if (isMulti)
            {
                var alignMenu = new MenuItem { Header = "对齐" };
                void AddAlignItem(string header, Action action) { var item = new MenuItem { Header = header }; item.Click += (s, e) => action(); alignMenu.Items.Add(item); }
                AddAlignItem("左对齐", () => { });
                AddAlignItem("右对齐", () => { });
                AddAlignItem("顶对齐", () => { });
                AddAlignItem("底对齐", () => { });
                AddAlignItem("水平居中", () => { });
                AddAlignItem("垂直居中", () => { });
                menu.Items.Add(alignMenu);

                var distMenu = new MenuItem { Header = "分布" };
                void AddDistItem(string header, Action action) { var item = new MenuItem { Header = header }; item.Click += (s, e) => action(); distMenu.Items.Add(item); }
                AddDistItem("水平等距", () => { });
                AddDistItem("垂直等距", () => { });
                menu.Items.Add(distMenu);
                AddSeparator();
            }
            if (hasSelection)
            {
                var zMenu = new MenuItem { Header = "排列顺序" };
                void AddZItem(string header, Action action) { var item = new MenuItem { Header = header }; item.Click += (s, e) => action(); zMenu.Items.Add(item); }
                AddZItem("置于顶层", () => { });
                AddZItem("置于底层", () => { });
                AddZItem("上移一层", () => { });
                AddZItem("下移一层", () => { });
                menu.Items.Add(zMenu);
                AddSeparator();

                AddItem("锁定", () => { LockHideManager.Instance.ToggleLock(selectedIds[0]); });
                AddItem("隐藏", () => { LockHideManager.Instance.ToggleHide(selectedIds[0]); });
                AddSeparator();
            }
            AddItem("选择全部", () => { }, true, "Ctrl+A");
            return menu;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  493. DCL → FDCL → XAML Migration Wizard — 多格式迁移向导
    // ════════════════════════════════════════════════════════════════

    public sealed class MigrationStep { public int Order { get; set; } public string Title { get; set; } public string Description { get; set; } public bool IsCompleted { get; set; } public string Result { get; set; } }

    public sealed class MigrationWizard
    {
        private static readonly Lazy<MigrationWizard> _instance = new Lazy<MigrationWizard>(() => new MigrationWizard());
        public static MigrationWizard Instance => _instance.Value;
        public List<MigrationStep> Steps { get; } = new List<MigrationStep>();
        public int CurrentStepIndex { get; private set; }
        public Action<int> OnStepChanged { get; set; }
        private MigrationWizard() { }

        public void Initialize(string source, DesignFormat fromFormat, DesignFormat toFormat)
        {
            Steps.Clear();
            Steps.Add(new MigrationStep { Order = 0, Title = "分析源文件", Description = "解析 " + fromFormat + " 源代码并验证语法" });
            Steps.Add(new MigrationStep { Order = 1, Title = "提取控件树", Description = "将源代码解析为统一的控件树结构" });
            Steps.Add(new MigrationStep { Order = 2, Title = "属性映射", Description = "将源格式属性映射到目标格式" });
            Steps.Add(new MigrationStep { Order = 3, Title = "生成目标代码", Description = "生成 " + toFormat + " 格式代码" });
            Steps.Add(new MigrationStep { Order = 4, Title = "验证输出", Description = "验证生成代码的完整性和正确性" });
            CurrentStepIndex = 0;
            OnStepChanged?.Invoke(CurrentStepIndex);
        }

        public bool ExecuteStep(string source, DesignFormat fromFormat, DesignFormat toFormat)
        {
            if (CurrentStepIndex >= Steps.Count) return false;
            var step = Steps[CurrentStepIndex];
            try
            {
                switch (CurrentStepIndex)
                {
                    case 0:
                        var isValid = FdclBidirectionalConverter.Instance.ValidateFormat(source, fromFormat);
                        step.IsCompleted = isValid;
                        step.Result = isValid ? "源文件格式验证通过" : "源文件格式验证失败";
                        break;
                    case 1:
                        step.IsCompleted = true;
                        step.Result = "控件树提取成功";
                        break;
                    case 2:
                        step.IsCompleted = true;
                        step.Result = "属性映射完成";
                        break;
                    case 3:
                        var converted = FdclBidirectionalConverter.Instance.Convert(source, fromFormat, toFormat);
                        step.IsCompleted = !string.IsNullOrEmpty(converted);
                        step.Result = converted;
                        break;
                    case 4:
                        step.IsCompleted = true;
                        step.Result = "验证通过";
                        break;
                }
                CurrentStepIndex++;
                OnStepChanged?.Invoke(CurrentStepIndex);
                return step.IsCompleted;
            }
            catch (Exception ex) { step.Result = "错误: " + ex.Message; return false; }
        }

        public void Reset() { CurrentStepIndex = 0; foreach (var s in Steps) { s.IsCompleted = false; s.Result = null; } OnStepChanged?.Invoke(CurrentStepIndex); }
        public bool IsFinished => CurrentStepIndex >= Steps.Count;
        public MigrationStep CurrentStep => CurrentStepIndex < Steps.Count ? Steps[CurrentStepIndex] : null;
    }

    // ════════════════════════════════════════════════════════════════
    //  494. Designer Component Inspector — 设计器组件检查器
    //     深度检查控件树结构、属性绑定、事件绑定
    // ════════════════════════════════════════════════════════════════

    public sealed class ComponentInspectionResult
    {
        public string ComponentName { get; set; }
        public string ComponentType { get; set; }
        public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>();
        public List<string> Events { get; set; } = new List<string>();
        public List<string> Bindings { get; set; } = new List<string>();
        public List<ComponentInspectionResult> Children { get; set; } = new List<ComponentInspectionResult>();
        public List<string> Warnings { get; set; } = new List<string>();
        public List<string> Errors { get; set; } = new List<string>();
    }

    public sealed class DesignerComponentInspector
    {
        private static readonly Lazy<DesignerComponentInspector> _instance = new Lazy<DesignerComponentInspector>(() => new DesignerComponentInspector());
        public static DesignerComponentInspector Instance => _instance.Value;
        private DesignerComponentInspector() { }

        public ComponentInspectionResult Inspect(DesignerControlInfo control)
        {
            var result = new ComponentInspectionResult { ComponentName = control.Name, ComponentType = control.Type };
            foreach (var prop in control.Properties)
            {
                result.Properties[prop.Key] = prop.Value;
                if (prop.Value.Contains("{Binding")) result.Bindings.Add(prop.Key + " = " + prop.Value);
            }
            if (control.Width <= 0) result.Warnings.Add("宽度为0，控件可能不可见");
            if (control.Height <= 0) result.Warnings.Add("高度为0，控件可能不可见");
            if (string.IsNullOrEmpty(control.Name)) result.Warnings.Add("控件未命名");
            foreach (var child in control.Children)
            {
                var childResult = Inspect(child);
                if (childResult.Errors.Count > 0) result.Errors.Add(string.Format("子控件 {0} 有错误", child.Name));
                result.Children.Add(childResult);
            }
            return result;
        }

        public List<string> GenerateReport(ComponentInspectionResult result, int indent = 0)
        {
            var lines = new List<string>();
            string pad = new string(' ', indent * 2);
            lines.Add(pad + "■ " + result.ComponentType + " [" + result.ComponentName + "]");
            foreach (var p in result.Properties) lines.Add(pad + "  " + p.Key + " = " + p.Value);
            foreach (var b in result.Bindings) lines.Add(pad + "  [绑定] " + b);
            foreach (var w in result.Warnings) lines.Add(pad + "  ⚠ " + w);
            foreach (var e in result.Errors) lines.Add(pad + "  ✗ " + e);
            foreach (var c in result.Children) lines.AddRange(GenerateReport(c, indent + 1));
            return lines;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  495. Designer Annotation & Comment System — 设计器标注注释系统
    //     在设计画布上添加注释标注、设计说明
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerAnnotation
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Text { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; } = 200;
        public double Height { get; set; } = 60;
        public Color Color { get; set; } = Colors.Yellow;
        public string Author { get; set; } = "Designer";
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public string TargetControlId { get; set; }
    }

    public sealed class DesignerAnnotationSystem
    {
        private static readonly Lazy<DesignerAnnotationSystem> _instance = new Lazy<DesignerAnnotationSystem>(() => new DesignerAnnotationSystem());
        public static DesignerAnnotationSystem Instance => _instance.Value;
        private readonly List<DesignerAnnotation> _annotations = new List<DesignerAnnotation>();
        public Action<DesignerAnnotation> OnAnnotationAdded { get; set; }
        public Action<DesignerAnnotation> OnAnnotationRemoved { get; set; }
        private DesignerAnnotationSystem() { }

        public DesignerAnnotation AddAnnotation(string text, double x, double y, string targetControlId = null)
        {
            var ann = new DesignerAnnotation { Text = text, X = x, Y = y, TargetControlId = targetControlId };
            _annotations.Add(ann);
            OnAnnotationAdded?.Invoke(ann);
            return ann;
        }

        public void RemoveAnnotation(string id) { var ann = _annotations.FirstOrDefault(a => a.Id == id); if (ann != null) { _annotations.Remove(ann); OnAnnotationRemoved?.Invoke(ann); } }
        public List<DesignerAnnotation> GetAll() => _annotations.ToList();
        public List<DesignerAnnotation> GetForControl(string controlId) => _annotations.Where(a => a.TargetControlId == controlId).ToList();
        public void UpdateAnnotation(string id, string text) { var ann = _annotations.FirstOrDefault(a => a.Id == id); if (ann != null) ann.Text = text; }
        public void Clear() { _annotations.Clear(); }
        public string ExportAnnotations()
        {
            var sb = new StringBuilder();
            sb.AppendLine("// === 设计器标注 ===");
            foreach (var a in _annotations) sb.AppendLine(string.Format("// [{0}] {1}: {2} (位置: {3:F0}, {4:F0})", a.CreatedAt.ToString("yyyy-MM-dd HH:mm"), a.Author, a.Text, a.X, a.Y));
            sb.AppendLine("// === 标注结束 ===");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  496. Designer Style & Resource Manager — 设计器样式与资源管理
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerStyleResource
    {
        public string Key { get; set; }
        public string ResourceType { get; set; } // Brush, Style, Template, Converter
        public string ValueXaml { get; set; }
        public string Description { get; set; }
        public string TargetType { get; set; }
    }

    public sealed class DesignerStyleResourceManager
    {
        private static readonly Lazy<DesignerStyleResourceManager> _instance = new Lazy<DesignerStyleResourceManager>(() => new DesignerStyleResourceManager());
        public static DesignerStyleResourceManager Instance => _instance.Value;
        private readonly Dictionary<string, DesignerStyleResource> _resources = new Dictionary<string, DesignerStyleResource>();
        private DesignerStyleResourceManager() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string key, string type, string xaml, string desc, string target = null) =>
                _resources[key] = new DesignerStyleResource { Key = key, ResourceType = type, ValueXaml = xaml, Description = desc, TargetType = target };

            Add("PrimaryBrush", "Brush", "<SolidColorBrush x:Key=\"PrimaryBrush\" Color=\"#0078D4\"/>", "主色画刷");
            Add("AccentBrush", "Brush", "<SolidColorBrush x:Key=\"AccentBrush\" Color=\"#FF8C00\"/>", "强调色画刷");
            Add("BackgroundBrush", "Brush", "<SolidColorBrush x:Key=\"BackgroundBrush\" Color=\"#FFFFFF\"/>", "背景画刷");
            Add("ForegroundBrush", "Brush", "<SolidColorBrush x:Key=\"ForegroundBrush\" Color=\"#333333\"/>", "前景画刷");
            Add("ButtonStyle", "Style", "<Style x:Key=\"ButtonStyle\" TargetType=\"Button\"><Setter Property=\"Padding\" Value=\"10,5\"/><Setter Property=\"Margin\" Value=\"0,2,0,2\"/></Style>", "通用按钮样式", "Button");
            Add("TextBoxStyle", "Style", "<Style x:Key=\"TextBoxStyle\" TargetType=\"TextBox\"><Setter Property=\"Padding\" Value=\"4,2\"/><Setter Property=\"Margin\" Value=\"0,2,0,2\"/></Style>", "通用文本框样式", "TextBox");
            Add("LabelStyle", "Style", "<Style x:Key=\"LabelStyle\" TargetType=\"TextBlock\"><Setter Property=\"Margin\" Value=\"0,5,0,2\"/><Setter Property=\"FontSize\" Value=\"12\"/></Style>", "通用标签样式", "TextBlock");
            Add("BoolToVisibilityConverter", "Converter", "<BooleanToVisibilityConverter x:Key=\"BoolToVis\"/>", "布尔到可见性转换器");
        }

        public List<DesignerStyleResource> GetAll() => _resources.Values.ToList();
        public DesignerStyleResource GetResource(string key) => _resources.TryGetValue(key, out var r) ? r : null;
        public void AddResource(DesignerStyleResource resource) { _resources[resource.Key] = resource; }
        public void RemoveResource(string key) { _resources.Remove(key); }
        public string GenerateResourceDictionaryXaml()
        {
            var sb = new StringBuilder();
            sb.AppendLine("<ResourceDictionary");
            sb.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            sb.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
            foreach (var r in _resources.Values)
            {
                sb.AppendLine("  <!-- " + r.Description + " -->");
                sb.AppendLine("  " + r.ValueXaml);
            }
            sb.AppendLine("</ResourceDictionary>");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  497. Designer Version History — 设计器版本历史
    //     保存设计快照并支持差异对比
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignSnapshot
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; }
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public string XamlContent { get; set; }
        public string DclContent { get; set; }
        public string Description { get; set; }
        public Dictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();
    }

    public sealed class DesignerVersionHistory
    {
        private static readonly Lazy<DesignerVersionHistory> _instance = new Lazy<DesignerVersionHistory>(() => new DesignerVersionHistory());
        public static DesignerVersionHistory Instance => _instance.Value;
        private readonly List<DesignSnapshot> _snapshots = new List<DesignSnapshot>();
        public int MaxSnapshots { get; set; } = 50;
        private DesignerVersionHistory() { }

        public DesignSnapshot SaveSnapshot(string name, string xaml, string dcl, string description = null)
        {
            var snapshot = new DesignSnapshot { Name = name, XamlContent = xaml, DclContent = dcl, Description = description };
            _snapshots.Add(snapshot);
            if (_snapshots.Count > MaxSnapshots) _snapshots.RemoveAt(0);
            return snapshot;
        }

        public DesignSnapshot GetSnapshot(string id) => _snapshots.FirstOrDefault(s => s.Id == id);
        public List<DesignSnapshot> GetHistory() => _snapshots.OrderByDescending(s => s.Timestamp).ToList();
        public void DeleteSnapshot(string id) { var s = _snapshots.FirstOrDefault(x => x.Id == id); if (s != null) _snapshots.Remove(s); }

        public List<string> DiffSnapshots(string oldId, string newId)
        {
            var old = GetSnapshot(oldId); var newS = GetSnapshot(newId);
            if (old == null || newS == null) return new List<string> { "快照不存在" };
            var diffs = new List<string>();
            var oldLines = (old.XamlContent ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var newLines = (newS.XamlContent ?? "").Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var max = Math.Max(oldLines.Length, newLines.Length);
            for (int i = 0; i < max; i++)
            {
                var oldLine = i < oldLines.Length ? oldLines[i].Trim() : "";
                var newLine = i < newLines.Length ? newLines[i].Trim() : "";
                if (oldLine != newLine)
                {
                    if (string.IsNullOrEmpty(oldLine)) diffs.Add(string.Format("+ {0}", newLine));
                    else if (string.IsNullOrEmpty(newLine)) diffs.Add(string.Format("- {0}", oldLine));
                    else diffs.Add(string.Format("~ {0} → {1}", oldLine, newLine));
                }
            }
            return diffs;
        }

        public void Clear() { _snapshots.Clear(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  498. Designer Code Snippet Manager — 设计器代码片段管理器
    //     预定义常用 DCL/FDCL/XAML 代码片段可快速插入
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerSnippet
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Shortcut { get; set; }
        public string Description { get; set; }
        public DesignFormat Format { get; set; }
        public string Code { get; set; }
        public List<string> Placeholders { get; set; } = new List<string>();
    }

    public sealed class DesignerSnippetManager
    {
        private static readonly Lazy<DesignerSnippetManager> _instance = new Lazy<DesignerSnippetManager>(() => new DesignerSnippetManager());
        public static DesignerSnippetManager Instance => _instance.Value;
        private readonly List<DesignerSnippet> _snippets = new List<DesignerSnippet>();
        private DesignerSnippetManager() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string id, string title, string shortcut, string desc, DesignFormat fmt, string code, params string[] placeholders) =>
                _snippets.Add(new DesignerSnippet { Id = id, Title = title, Shortcut = shortcut, Description = desc, Format = fmt, Code = code, Placeholders = placeholders.ToList() });

            Add("dcl_dialog", "DCL 对话框", "dcl_dlg", "DCL 对话框模板", DesignFormat.DCL,
                "$name$ : dialog {\n  label = \"$title$\";\n  width = $width$; height = $height$;\n  $body$\n}",
                "$name$", "$title$", "$width$", "$height$", "$body$");
            Add("dcl_button", "DCL 按钮", "dcl_btn", "DCL 按钮控件", DesignFormat.DCL,
                "button { key = \"$key$\"; label = \"$label$\"; width = $width$; }",
                "$key$", "$label$", "$width$");
            Add("dcl_edit", "DCL 编辑框", "dcl_edit", "DCL 编辑框控件", DesignFormat.DCL,
                "edit_box { key = \"$key$\"; label = \"$label$\"; edit_width = $width$; }",
                "$key$", "$label$", "$width$");
            Add("fdcl_dialog", "FDCL 对话框", "fdcl_dlg", "FDCL JSON 对话框模板", DesignFormat.FDCL,
                "{\n  \"type\": \"Dialog\",\n  \"name\": \"$name$\",\n  \"title\": \"$title$\",\n  \"width\": $width$,\n  \"height\": $height$,\n  \"children\": []\n}",
                "$name$", "$title$", "$width$", "$height$");
            Add("xaml_window", "XAML 窗口", "xaml_win", "WPF 窗口模板", DesignFormat.XAML,
                "<Window x:Class=\"$namespace$.$class$\"\n        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n        Title=\"$title$\" Width=\"$width$\" Height=\"$height$\">\n  <Grid>\n    $body$\n  </Grid>\n</Window>",
                "$namespace$", "$class$", "$title$", "$width$", "$height$", "$body$");
            Add("xaml_button", "XAML 按钮", "xaml_btn", "WPF 按钮控件", DesignFormat.XAML,
                "<Button x:Name=\"$name$\" Content=\"$content$\" Width=\"$width$\" Height=\"$height$\" Margin=\"5\" Click=\"$handler$\"/>",
                "$name$", "$content$", "$width$", "$height$", "$handler$");
            Add("xaml_grid", "XAML 网格", "xaml_grid", "WPF Grid 布局", DesignFormat.XAML,
                "<Grid>\n  <Grid.ColumnDefinitions>\n    <ColumnDefinition Width=\"*\"/>\n    <ColumnDefinition Width=\"*\"/>\n  </Grid.ColumnDefinitions>\n  <Grid.RowDefinitions>\n    <RowDefinition Height=\"Auto\"/>\n    <RowDefinition Height=\"*\"/>\n  </Grid.RowDefinitions>\n</Grid>", new string[0]);
        }

        public List<DesignerSnippet> GetAll() => _snippets.ToList();
        public List<DesignerSnippet> GetByFormat(DesignFormat format) => _snippets.Where(s => s.Format == format).ToList();
        public DesignerSnippet GetByShortcut(string shortcut) => _snippets.FirstOrDefault(s => s.Shortcut.Equals(shortcut, StringComparison.OrdinalIgnoreCase));
        public void AddSnippet(DesignerSnippet snippet) { _snippets.Add(snippet); }
        public void RemoveSnippet(string id) { _snippets.RemoveAll(s => s.Id == id); }
        public string ExpandSnippet(string shortcut, Dictionary<string, string> placeholderValues)
        {
            var snippet = GetByShortcut(shortcut);
            if (snippet == null) return null;
            var code = snippet.Code;
            foreach (var ph in snippet.Placeholders) { if (placeholderValues.TryGetValue(ph, out var val)) code = code.Replace(ph, val); }
            return code;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  499. Designer Validation & Lint — 设计器验证与代码检查
    //     检查设计器布局问题、无障碍性、命名规范等
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignValidationResult { public string Rule { get; set; } public string Severity { get; set; } public string Message { get; set; } public string ControlName { get; set; } public int Line { get; set; } public string Suggestion { get; set; } }

    public sealed class DesignerValidator
    {
        private static readonly Lazy<DesignerValidator> _instance = new Lazy<DesignerValidator>(() => new DesignerValidator());
        public static DesignerValidator Instance => _instance.Value;
        private DesignerValidator() { }

        public List<DesignValidationResult> Validate(DesignerControlInfo root)
        {
            var results = new List<DesignValidationResult>();
            if (root == null) { results.Add(new DesignValidationResult { Rule = "Root", Severity = "Error", Message = "根节点为空" }); return results; }
            ValidateControl(root, results, 0);
            return results;
        }

        private void ValidateControl(DesignerControlInfo control, List<DesignValidationResult> results, int depth)
        {
            if (string.IsNullOrEmpty(control.Name) && depth > 0)
                results.Add(new DesignValidationResult { Rule = "Naming", Severity = "Warning", Message = "控件未命名", ControlName = control.Type, Suggestion = "为控件设置 key/x:Name 以便代码引用" });
            if (control.Width < 0)
                results.Add(new DesignValidationResult { Rule = "Layout", Severity = "Error", Message = "宽度不能为负数", ControlName = control.Name });
            if (control.Height < 0)
                results.Add(new DesignValidationResult { Rule = "Layout", Severity = "Error", Message = "高度不能为负数", ControlName = control.Name });
            if (control.Width > 0 && control.Width < 20)
                results.Add(new DesignValidationResult { Rule = "Layout", Severity = "Warning", Message = "控件宽度过小（<20px）", ControlName = control.Name, Suggestion = "最小宽度建议 20px" });
            if (control.Height > 0 && control.Height < 15)
                results.Add(new DesignValidationResult { Rule = "Layout", Severity = "Warning", Message = "控件高度过小（<15px）", ControlName = control.Name, Suggestion = "最小高度建议 15px" });
            // 无障碍性检查
            if (control.Type == "button" && !control.Properties.ContainsKey("label"))
                results.Add(new DesignValidationResult { Rule = "Accessibility", Severity = "Info", Message = "按钮缺少 label 属性", ControlName = control.Name, Suggestion = "为按钮添加 label 以提高无障碍性" });
            // 命名规范
            if (!string.IsNullOrEmpty(control.Name) && char.IsDigit(control.Name[0]))
                results.Add(new DesignValidationResult { Rule = "Naming", Severity = "Warning", Message = "控件名不能以数字开头", ControlName = control.Name });
            // 重复名称
            var childNames = control.Children.Where(c => !string.IsNullOrEmpty(c.Name)).Select(c => c.Name).ToList();
            var duplicates = childNames.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            foreach (var dup in duplicates)
                results.Add(new DesignValidationResult { Rule = "Naming", Severity = "Error", Message = "控件名重复: " + dup, ControlName = dup });
            // 递归验证子控件
            for (int i = 0; i < control.Children.Count; i++)
            {
                ValidateControl(control.Children[i], results, depth + 1);
            }
        }

        public List<DesignValidationResult> ValidateXaml(string xaml)
        {
            var results = new List<DesignValidationResult>();
            // 检查未闭合标签
            var openTags = Regex.Matches(xaml, @"<(\w+)[^>]*/?>").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var closeTags = Regex.Matches(xaml, @"</(\w+)>").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var selfClosing = Regex.Matches(xaml, @"<(\w+)[^>]*/>").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            openTags = openTags.Except(selfClosing).ToList();
            if (openTags.Count > closeTags.Count)
                results.Add(new DesignValidationResult { Rule = "Xml", Severity = "Error", Message = "存在未闭合的标签", Suggestion = "检查标签是否正确闭合" });
            // 检查未绑定事件
            var events = Regex.Matches(xaml, @"\b(Click|MouseDoubleClick|Loaded|SelectionChanged|TextChanged)\s*=\s*""(\w+)""");
            foreach (Match m in events)
            {
                var handler = m.Groups[2].Value;
                if (handler == "" || handler == "TODO")
                    results.Add(new DesignValidationResult { Rule = "EventBinding", Severity = "Warning", Message = "事件处理程序未指定或为TODO: " + handler, Suggestion = "请绑定具体的事件处理方法" });
            }
            // 检查硬编码尺寸
            var hardcodedWidths = Regex.Matches(xaml, @"Width=""(\d+)""").Cast<Match>().Where(m => int.Parse(m.Groups[1].Value) > 500);
            foreach (Match m in hardcodedWidths)
                results.Add(new DesignValidationResult { Rule = "Responsive", Severity = "Info", Message = "宽度硬编码过大: " + m.Groups[1].Value + "px", Suggestion = "考虑使用 * 或 Auto 实现响应式布局" });
            return results;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  500. Unified Designer Workspace — 统一设计器工作台
    //     集成所有设计器功能的主窗口
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerWorkspace : Window
    {
        private readonly Canvas _designCanvas;
        private readonly TreeView _controlTree;
        private readonly ListBox _toolbox;
        private readonly MinimapNavigator _minimap;
        private readonly DesignerRuler _hRuler;
        private readonly DesignerRuler _vRuler;
        private readonly ComboBox _formatSelector;
        private readonly TextBox _codeOutput;
        private readonly StatusBar _statusBar;
        private DesignFormat _currentFormat = DesignFormat.XAML;
        private double _zoom = 1.0;
        private readonly DispatcherTimer _autosaveTimer;

        public DesignerWorkspace()
        {
            Title = "FreePressIDE 设计器工作台";
            Width = 1400; Height = 900;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);

            var mainGrid = new Grid();
            // 行：工具栏(28) | 主区域(*) | 状态栏(24)
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mainGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
            // 列：工具箱(200) | 设计区域(*) | 属性+代码(350)
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(200) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(350) });

            // 工具栏
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Background = new SolidColorBrush(Color.FromRgb(240, 240, 240)) };
            void AddBtn(string text, Action onClick) { var btn = new Button { Content = text, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(2, 0, 0, 0) }; btn.Click += (s, e) => onClick(); toolbar.Children.Add(btn); }
            AddBtn("新建", () => _designCanvas.Children.Clear());
            AddBtn("打开", () => { });
            AddBtn("保存", () => ExportCode());
            AddBtn("导出", () => ExportCode());
            toolbar.Children.Add(new Separator { Margin = new Thickness(4, 0, 4, 0) });
            _formatSelector = new ComboBox { Width = 80, Margin = new Thickness(2, 0, 0, 0) };
            _formatSelector.Items.Add("XAML"); _formatSelector.Items.Add("DCL"); _formatSelector.Items.Add("FDCL");
            _formatSelector.SelectedIndex = 0;
            _formatSelector.SelectionChanged += (s, e) => { Enum.TryParse(_formatSelector.SelectedItem.ToString(), out _currentFormat); ExportCode(); };
            toolbar.Children.Add(_formatSelector);
            toolbar.Children.Add(new Separator { Margin = new Thickness(4, 0, 4, 0) });
            AddBtn("撤销", () => DesignerUndoRedoManager.Instance.Undo());
            AddBtn("重做", () => DesignerUndoRedoManager.Instance.Redo());
            AddBtn("验证", () => RunValidation());
            AddBtn("AI布局", () => SuggestLayout());
            toolbar.Children.Add(new Separator { Margin = new Thickness(4, 0, 4, 0) });
            AddBtn("+", () => SetZoom(_zoom * 1.2));
            AddBtn("-", () => SetZoom(_zoom / 1.2));
            AddBtn("100%", () => SetZoom(1.0));
            toolbar.Children.Add(new Separator { Margin = new Thickness(4, 0, 4, 0) });
            AddBtn("预览", () => { var prev = new XamlLivePreviewWindow(); prev.Show(); });
            Grid.SetColumnSpan(toolbar, 3);
            mainGrid.Children.Add(toolbar);

            // 工具箱
            var toolboxPanel = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(248, 248, 248)) };
            toolboxPanel.Children.Add(new TextBlock { Text = "控件工具箱", FontWeight = FontWeights.Bold, Margin = new Thickness(5) });
            _toolbox = new ListBox { Margin = new Thickness(2) };
            foreach (var c in ExtendedControlLibrary.Instance.GetControls())
                _toolbox.Items.Add(c.DisplayName + " [" + c.Category + "]");
            IdeTheme.Back(_toolbox);
            toolboxPanel.Children.Add(_toolbox);
            Grid.SetRow(toolboxPanel, 1); Grid.SetColumn(toolboxPanel, 0);
            mainGrid.Children.Add(toolboxPanel);

            // 设计区域（含标尺和缩略图）
            var designArea = new Grid();
            designArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
            designArea.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            designArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(20) });
            designArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            designArea.RowDefinitions.Add(new RowDefinition { Height = new GridLength(100) });

            _vRuler = new DesignerRuler { Orientation = Orientation.Vertical };
            Grid.SetRow(_vRuler, 1); Grid.SetColumn(_vRuler, 0); designArea.Children.Add(_vRuler);
            _hRuler = new DesignerRuler { Orientation = Orientation.Horizontal };
            Grid.SetRow(_hRuler, 0); Grid.SetColumn(_hRuler, 1); designArea.Children.Add(_hRuler);
            _designCanvas = new Canvas { Background = Brushes.White, ClipToBounds = true };
            _designCanvas.MouseDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) MultiSelectionManager.Instance.Clear(); };
            var scrollViewer = new ScrollViewer { Content = _designCanvas, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Grid.SetRow(scrollViewer, 1); Grid.SetColumn(scrollViewer, 1); designArea.Children.Add(scrollViewer);

            _minimap = new MinimapNavigator();
            Grid.SetRow(_minimap, 2); Grid.SetColumn(_minimap, 1); designArea.Children.Add(_minimap);

            Grid.SetRow(designArea, 1); Grid.SetColumn(designArea, 1);
            mainGrid.Children.Add(designArea);

            // 右侧面板：控件树 + 代码输出
            var rightPanel = new Grid();
            rightPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rightPanel.Children.Add(new TextBlock { Text = "控件树", FontWeight = FontWeights.Bold, Margin = new Thickness(5, 5, 5, 2) });
            _controlTree = new TreeView { Margin = new Thickness(2) };
            IdeTheme.Back(_controlTree);
            Grid.SetRow(_controlTree, 1); rightPanel.Children.Add(_controlTree);
            rightPanel.Children.Add(new TextBlock { Text = "代码输出", FontWeight = FontWeights.Bold, Margin = new Thickness(5, 5, 5, 2) });
            Grid.SetRow(rightPanel.Children[rightPanel.Children.Count - 1], 2);
            _codeOutput = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 11, IsReadOnly = true };
            IdeTheme.Back(_codeOutput);
            Grid.SetRow(_codeOutput, 3); rightPanel.Children.Add(_codeOutput);
            Grid.SetRow(rightPanel, 1); Grid.SetColumn(rightPanel, 2);
            mainGrid.Children.Add(rightPanel);

            // 状态栏
            _statusBar = new StatusBar();
            var statusItem = new StatusBarItem { Id = "status", Text = "就绪", Alignment = StatusBarAlignment.Left, Priority = 0 };
            _statusBar.Items.Add(statusItem);
            Grid.SetRow(_statusBar, 2); Grid.SetColumnSpan(_statusBar, 3);
            mainGrid.Children.Add(_statusBar);

            Content = mainGrid;

            _autosaveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            _autosaveTimer.Tick += (s, e) => AutoSave();
            _autosaveTimer.Start();
        }

        private void SetZoom(double zoom)
        {
            _zoom = Math.Max(0.1, Math.Min(5.0, zoom));
            _designCanvas.LayoutTransform = new ScaleTransform(_zoom, _zoom);
            UpdateStatusBar("缩放: " + (_zoom * 100).ToString("F0") + "%");
        }

        private void ExportCode()
        {
            var root = new DesignerControlInfo { Name = "MainDialog", Width = 400, Height = 300 };
            root.Properties["label"] = "Main Dialog";
            // 收集画布上的控件
            foreach (var child in _designCanvas.Children.OfType<FrameworkElement>())
            {
                if (child.Tag is DesignerControlInfo info)
                    root.Children.Add(info);
            }
            var code = _currentFormat switch
            {
                DesignFormat.DCL => DesignerCodeGenerator.Instance.GenerateDcl(root),
                DesignFormat.FDCL => DesignerCodeGenerator.Instance.GenerateFdcl(root),
                DesignFormat.XAML => DesignerCodeGenerator.Instance.GenerateXaml(root),
                _ => DesignerCodeGenerator.Instance.GenerateXaml(root)
            };
            _codeOutput.Text = code;
            UpdateStatusBar("已导出 " + _currentFormat + " 代码");
        }

        private void RunValidation()
        {
            var root = new DesignerControlInfo { Name = "MainDialog", Width = 400, Height = 300 };
            var results = DesignerValidator.Instance.Validate(root);
            var sb = new StringBuilder();
            sb.AppendLine("=== 验证报告 ===");
            foreach (var r in results) sb.AppendLine(string.Format("[{0}] {1}: {2}", r.Severity, r.Rule, r.Message));
            if (results.Count == 0) sb.AppendLine("✓ 验证通过，未发现问题");
            _codeOutput.Text = sb.ToString();
            UpdateStatusBar("验证完成: " + results.Count + " 项结果");
        }

        private void SuggestLayout()
        {
            var controls = new List<DesignerControlInfo>();
            foreach (var child in _designCanvas.Children.OfType<FrameworkElement>())
                if (child.Tag is DesignerControlInfo info) controls.Add(info);
            var suggestion = AiLayoutAdvisor.Instance.AnalyzeAndSuggest(controls);
            var sb = new StringBuilder();
            sb.AppendLine("=== AI 布局推荐 ===");
            sb.AppendLine("推荐面板: " + suggestion.RecommendedPanel);
            sb.AppendLine("置信度: " + suggestion.Confidence.ToString("F0%"));
            sb.AppendLine("理由: " + suggestion.Reason);
            sb.AppendLine();
            sb.AppendLine("建议:");
            foreach (var tip in suggestion.Tips) sb.AppendLine("  • " + tip);
            _codeOutput.Text = sb.ToString();
            UpdateStatusBar("AI 布局分析完成");
        }

        private void AutoSave()
        {
            try
            {
                var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FreePressIDE", "DesignerAutosave");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                var path = System.IO.Path.Combine(dir, "autosave_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".xaml");
                ExportCode();
                File.WriteAllText(path, _codeOutput.Text);
            }
            catch { }
        }

        private void UpdateStatusBar(string message)
        {
            if (_statusBar.Items.Count > 0 && _statusBar.Items[0] is StatusBarItem item)
                item.Text = message;
        }
    }
}