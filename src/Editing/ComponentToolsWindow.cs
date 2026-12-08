using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    /// <summary>
    /// 组件工具台：把库里那些"算得出来但没地方点"的能力集中到一个窗口里 ——
    /// 公差分析、BOM 汇总、NX 表达式求值、坐标转换、XAML 校验、设计器速查。
    /// 每个页签都是真调对应类，不是演示数据。
    /// </summary>
    public sealed class ComponentToolsWindow : Window
    {
        private readonly TabControl _tabs = new TabControl();

        public ComponentToolsWindow()
        {
            Title = "组件工具台 — 公差 / BOM / 表达式 / 坐标 / XAML 校验 / 图纸自检";
            Width = 940;
            Height = 660;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);

            _tabs.Margin = new Thickness(8);
            _tabs.Items.Add(BuildToleranceTab());
            _tabs.Items.Add(BuildBomTab());
            _tabs.Items.Add(BuildExpressionTab());
            _tabs.Items.Add(BuildCoordinateTab());
            _tabs.Items.Add(BuildXamlValidationTab());
            _tabs.Items.Add(BuildDesignerReferenceTab());
            _tabs.Items.Add(BuildCadAuditTab());
            Content = _tabs;
        }

        // ------------------------------------------------------------------
        // 1. 公差分析
        // ------------------------------------------------------------------
        private TabItem BuildToleranceTab()
        {
            var input = MultilineBox(
                "每行一组：尺寸 上偏差 下偏差\r\n10 0.1 -0.05\r\n20 0.2 -0.1");
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;

            var runWorst = new Button { Content = "最坏情况（Worst Case）", Margin = new Thickness(0, 0, 8, 0) };
            var runRss = new Button { Content = "均方根（RSS）" };
            var types = new TextBlock
            {
                Text = "可用公差类型：" + string.Join("、", CadToleranceAnalyzer.Instance.GetToleranceTypes()),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            };

            Action<bool> run = rss =>
            {
                var dims = new List<double>();
                var ups = new List<double>();
                var lows = new List<double>();
                string error = ParseToleranceRows(input.Text, dims, ups, lows);
                if (error != null)
                {
                    output.Text = error;
                    return;
                }
                CadToleranceAnalyzer analyzer = CadToleranceAnalyzer.Instance;
                double value = rss
                    ? analyzer.RssAnalysis(dims, ups, lows)
                    : analyzer.WorstCaseAnalysis(dims, ups, lows);
                var sb = new StringBuilder();
                sb.AppendLine("参与计算的尺寸 " + dims.Count.ToString(CultureInfo.InvariantCulture) + " 组");
                for (int i = 0; i < dims.Count; i++)
                {
                    sb.AppendLine("  #" + (i + 1).ToString(CultureInfo.InvariantCulture)
                        + "  " + dims[i].ToString("0.###", CultureInfo.InvariantCulture)
                        + "  +" + ups[i].ToString("0.###", CultureInfo.InvariantCulture)
                        + " / " + lows[i].ToString("0.###", CultureInfo.InvariantCulture));
                }
                sb.AppendLine();
                sb.AppendLine((rss ? "RSS 公差带" : "Worst Case 公差带") + " = " + value.ToString("0.####", CultureInfo.InvariantCulture));
                output.Text = sb.ToString();
            };

            runWorst.Click += (s, e) => run(false);
            runRss.Click += (s, e) => run(true);
            return Tab("公差分析", input, Row(runWorst, runRss), output, types);
        }

        private static string ParseToleranceRows(string text, List<double> dims, List<double> ups, List<double> lows)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return "先填几组数据：尺寸 上偏差 下偏差";
            }
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0)
                {
                    continue;
                }
                string[] parts = line.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3)
                {
                    return "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 行不足三列：" + line;
                }
                double d;
                double u;
                double l;
                if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out d)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out u)
                    || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out l))
                {
                    return "第 " + (i + 1).ToString(CultureInfo.InvariantCulture) + " 行有非数字：" + line;
                }
                dims.Add(d);
                ups.Add(u);
                lows.Add(l);
            }
            if (dims.Count == 0)
            {
                return "没有有效数据行。";
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 2. BOM 汇总
        // ------------------------------------------------------------------
        private TabItem BuildBomTab()
        {
            var input = MultilineBox(
                "每行一项：零件号|描述|数量|材料|单重|单价\r\nFP-001|上模座|1|S355MC|12.5|860\r\nFP-002|导柱|4|GCr15|1.2|45");
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;

            var run = new Button { Content = "生成 BOM", Margin = new Thickness(0, 0, 8, 0) };
            var copy = new Button { Content = "复制 CSV" };
            string lastCsv = null;

            run.Click += (s, e) =>
            {
                BomGenerator gen = BomGenerator.Instance;
                string[] lines = input.Text.Replace("\r", string.Empty).Split('\n');
                int line_no = 0;
                foreach (string raw in lines)
                {
                    line_no++;
                    string line = raw.Trim();
                    if (line.Length == 0)
                    {
                        continue;
                    }
                    string[] p = line.Split('|');
                    if (p.Length < 6)
                    {
                        output.Text = "第 " + line_no.ToString(CultureInfo.InvariantCulture) + " 行应写 6 段（用 | 分隔）：" + line;
                        return;
                    }
                    double weight = ParseDouble(p[4]);
                    double cost = ParseDouble(p[5]);
                    gen.AddItem(new BomItem
                    {
                        PartNumber = p[0].Trim(),
                        Description = p[1].Trim(),
                        Quantity = (int)ParseDouble(p[2]),
                        Material = p[3].Trim(),
                        Weight = weight,
                        Cost = cost,
                        Supplier = string.Empty
                    });
                }
                lastCsv = gen.GenerateBomCsv();
                var sb = new StringBuilder();
                sb.Append(gen.GenerateBomTable());
                sb.AppendLine();
                sb.AppendLine("总重量 = " + gen.GetTotalWeight().ToString("0.###", CultureInfo.InvariantCulture) + " kg");
                sb.AppendLine("总价   = " + gen.GetTotalCost().ToString("0.##", CultureInfo.InvariantCulture));
                sb.AppendLine("明细行 = " + gen.GetItems().Count.ToString(CultureInfo.InvariantCulture));
                output.Text = sb.ToString();
            };

            copy.Click += (s, e) =>
            {
                if (string.IsNullOrEmpty(lastCsv))
                {
                    output.Text = "先点一次“生成 BOM”。";
                    return;
                }
                try
                {
                    Clipboard.SetText(lastCsv);
                    output.Text = "CSV 已复制到剪贴板（" + lastCsv.Length.ToString(CultureInfo.InvariantCulture) + " 字符）";
                }
                catch (Exception ex)
                {
                    output.Text = "复制失败：" + ex.Message;
                }
            };

            return Tab("BOM 汇总", input, Row(run, copy), output, null);
        }

        // ------------------------------------------------------------------
        // 3. 表达式求值（NX 表达式）
        // ------------------------------------------------------------------
        private TabItem BuildExpressionTab()
        {
            var formula = new TextBox { Text = "(120+35)*0.75 - sqrt(81)", MinHeight = 26, Margin = new Thickness(0, 0, 0, 6) };
            var name = new TextBox { Text = "t_strip", MinHeight = 26, Margin = new Thickness(0, 0, 8, 0), Width = 160 };
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;

            var evaluate = new Button { Content = "求值", Margin = new Thickness(0, 0, 8, 0) };
            var register = new Button { Content = "登记为表达式" };
            var code = new Button { Content = "生成 NX 表达式代码", Margin = new Thickness(8, 0, 0, 0) };

            NxExpressionEvaluator evaluator = NxExpressionEvaluator.Instance;

            evaluate.Click += (s, e) =>
            {
                try
                {
                    double value = evaluator.Evaluate(formula.Text);
                    output.Text = formula.Text + " = " + value.ToString("0.####", CultureInfo.InvariantCulture);
                }
                catch (Exception ex)
                {
                    output.Text = "求值失败：" + ex.Message;
                }
            };

            register.Click += (s, e) =>
            {
                try
                {
                    double value = evaluator.Evaluate(formula.Text);
                    evaluator.AddExpression(string.IsNullOrWhiteSpace(name.Text) ? "expr" + (evaluator.GetExpressions().Count + 1) : name.Text.Trim(),
                        formula.Text, "工具台登记 " + DateTime.Now.ToString("HH:mm:ss"));
                    output.Text = "已登记 " + evaluator.GetExpressions().Count.ToString(CultureInfo.InvariantCulture) + " 条表达式，"
                        + formula.Text + " = " + value.ToString("0.####", CultureInfo.InvariantCulture);
                }
                catch (Exception ex)
                {
                    output.Text = "登记失败：" + ex.Message;
                }
            };

            code.Click += (s, e) =>
            {
                string generated = evaluator.GenerateNxExpressionCode();
                output.Text = string.IsNullOrEmpty(generated) ? "还没有登记任何表达式。" : generated;
            };

            var row = Row(evaluate, register, code);
            var nameRow = Row(new TextBlock { Text = "名称", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) }, name);
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock { Text = "公式（支持 + - * / % ^ 括号与 sqrt/abs/sin/cos/tan）", Margin = new Thickness(0, 0, 0, 4) });
            panel.Children.Add(formula);
            panel.Children.Add(nameRow);
            panel.Children.Add(row);
            panel.Children.Add(output);

            var item = new TabItem { Header = "表达式" };
            item.Content = new ScrollViewer { Content = panel, Padding = new Thickness(10), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            return item;
        }

        // ------------------------------------------------------------------
        // 4. 坐标转换
        // ------------------------------------------------------------------
        private TabItem BuildCoordinateTab()
        {
            var x = new TextBox { Text = "3", Width = 90, Margin = new Thickness(0, 0, 6, 0) };
            var y = new TextBox { Text = "4", Width = 90, Margin = new Thickness(0, 0, 6, 0) };
            var z = new TextBox { Text = "12", Width = 90 };
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;

            var run = new Button { Content = "转换", Margin = new Thickness(0, 0, 8, 0) };

            run.Click += (s, e) =>
            {
                try
                {
                    double px = double.Parse(x.Text, CultureInfo.InvariantCulture);
                    double py = double.Parse(y.Text, CultureInfo.InvariantCulture);
                    double pz = double.Parse(z.Text, CultureInfo.InvariantCulture);

                    NxPoint3d spherical = CoordinateConverter.CartesianToSpherical(px, py, pz);
                    NxPoint3d cylindrical = CoordinateConverter.CartesianToCylindrical(px, py, pz);
                    NxPoint3d back = CoordinateConverter.SphericalToCartesian(spherical.X, spherical.Y, spherical.Z);

                    var sb = new StringBuilder();
                    sb.AppendLine("直角坐标  (" + px.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                        + py.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                        + pz.ToString("0.###", CultureInfo.InvariantCulture) + ")");
                    sb.AppendLine("球坐标    半径 r=" + spherical.X.ToString("0.####", CultureInfo.InvariantCulture)
                        + "  θ=" + spherical.Y.ToString("0.###", CultureInfo.InvariantCulture) + "°"
                        + "  φ=" + spherical.Z.ToString("0.###", CultureInfo.InvariantCulture) + "°");
                    sb.AppendLine("柱坐标    半径 ρ=" + cylindrical.X.ToString("0.####", CultureInfo.InvariantCulture)
                        + "  θ=" + cylindrical.Y.ToString("0.###", CultureInfo.InvariantCulture) + "°"
                        + "  z=" + cylindrical.Z.ToString("0.###", CultureInfo.InvariantCulture));
                    sb.AppendLine("球→直角  (" + back.X.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                        + back.Y.ToString("0.###", CultureInfo.InvariantCulture) + ", "
                        + back.Z.ToString("0.###", CultureInfo.InvariantCulture) + ")");
                    sb.AppendLine("单位化法向  " + DescribeVector(NxGeometryHelpers.Normalize(NxGeometryHelpers.CreateVector(px, py, pz))));
                    sb.AppendLine("到原点距离  " + NxGeometryHelpers.Distance(NxGeometryHelpers.CreatePoint(0, 0, 0),
                        NxGeometryHelpers.CreatePoint(px, py, pz)).ToString("0.####", CultureInfo.InvariantCulture));
                    output.Text = sb.ToString();
                }
                catch (Exception ex)
                {
                    output.Text = "转换失败：" + ex.Message;
                }
            };

            var inputRow = Row(
                new TextBlock { Text = "X", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, x,
                new TextBlock { Text = "Y", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) }, y,
                new TextBlock { Text = "Z", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }, z,
                run);

            return Tab("坐标转换", inputRow, null, output, null);
        }

        private static string DescribeVector(NxVector3d v)
        {
            return "(" + v.X.ToString("0.####", CultureInfo.InvariantCulture) + ", "
                + v.Y.ToString("0.####", CultureInfo.InvariantCulture) + ", "
                + v.Z.ToString("0.####", CultureInfo.InvariantCulture) + ")";
        }

        // ------------------------------------------------------------------
        // 5. XAML 校验
        // ------------------------------------------------------------------
        private TabItem BuildXamlValidationTab()
        {
            var input = MultilineBox(
                "<Grid>\r\n  <Button Content=\"确定\" Width=\"80\" Height=\"24\"/>\r\n</Grid>");
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;
            var run = new Button { Content = "校验 XAML", Margin = new Thickness(0, 0, 8, 0) };

            run.Click += (s, e) =>
            {
                try
                {
                    List<DesignValidationResult> results = DesignerValidator.Instance.ValidateXaml(input.Text);
                    if (results == null || results.Count == 0)
                    {
                        output.Text = "没有发现问题。";
                        return;
                    }
                    var sb = new StringBuilder();
                    foreach (DesignValidationResult r in results)
                    {
                        sb.AppendLine("[" + (r.Severity ?? "info") + "] " + (r.Rule ?? string.Empty)
                            + (string.IsNullOrEmpty(r.ControlName) ? string.Empty : "  (" + r.ControlName + ")")
                            + "  " + (r.Message ?? string.Empty));
                        if (!string.IsNullOrEmpty(r.Suggestion))
                        {
                            sb.AppendLine("    建议：" + r.Suggestion);
                        }
                    }
                    output.Text = sb.ToString();
                }
                catch (Exception ex)
                {
                    output.Text = "校验失败：" + ex.Message;
                }
            };

            return Tab("XAML 校验", input, Row(run), output, null);
        }

        // ------------------------------------------------------------------
        // 6. 设计器速查（快捷键 + 模板库）
        // ------------------------------------------------------------------
        private TabItem BuildDesignerReferenceTab()
        {
            var list = new ListBox { MinHeight = 260 };
            var templates = new ListBox { MinHeight = 120, Margin = new Thickness(0, 8, 0, 0) };

            List<DesignerShortcut> shortcuts = DesignerKeyboardShortcuts.Instance.GetAll();
            foreach (DesignerShortcut sc in shortcuts.OrderBy(x => x.Category).ThenBy(x => x.Name))
            {
                list.Items.Add((sc.Category ?? "其它") + " — " + sc.Name
                    + (sc.Gesture == null ? string.Empty : "  [" + sc.Gesture.DisplayString + "]")
                    + (string.IsNullOrEmpty(sc.Description) ? string.Empty : "  " + sc.Description));
            }

            int templateCount = 0;
            foreach (ControlTemplateInfo info in DesignerTemplateLibrary.Instance.GetTemplates())
            {
                templates.Items.Add(info.Name + (string.IsNullOrEmpty(info.Description) ? string.Empty : "  " + info.Description));
                templateCount++;
            }

            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = "设计器快捷键（" + shortcuts.Count.ToString(CultureInfo.InvariantCulture) + " 条，共 "
                    + DesignerKeyboardShortcuts.Instance.GetCategories().Count.ToString(CultureInfo.InvariantCulture) + " 类）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 4)
            });
            panel.Children.Add(list);
            panel.Children.Add(new TextBlock
            {
                Text = "控件模板库（" + templateCount.ToString(CultureInfo.InvariantCulture) + " 个）",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 4)
            });
            panel.Children.Add(templates);

            var item = new TabItem { Header = "设计器速查" };
            item.Content = new ScrollViewer { Content = panel, Padding = new Thickness(10), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            return item;
        }

        // ------------------------------------------------------------------
        // 7. 图纸自检（CadModelValidator：零长度线 / 零半径圆 / 未分配图层）
        // ------------------------------------------------------------------
        private TabItem BuildCadAuditTab()
        {
            var input = MultilineBox(
                "每行一个实体：类型 参数… [图层]\r\nLINE 0 0 10 10 轮廓\r\nLINE 5 5 5 5 轮廓\r\nCIRCLE 0 轮廓\r\nCIRCLE 12 孔位");
            var output = MultilineBox(string.Empty);
            output.IsReadOnly = true;

            var rules = new TextBlock
            {
                Text = "校验规则：" + string.Join("、", CadModelValidator.Instance.GetValidationRules()),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };

            var run = new Button { Content = "开始自检" };
            var clear = new Button { Content = "清空结果", Margin = new Thickness(8, 0, 0, 0) };
            clear.Click += (s, e) => output.Text = string.Empty;
            run.Click += (s, e) =>
            {
                List<DxfEntity> entities;
                string error = ParseEntityRows(input.Text, out entities);
                if (error != null)
                {
                    output.Text = error;
                    return;
                }
                List<CadModelIssue> issues = CadModelValidator.Instance.ValidateGeometry(entities);
                var sb = new StringBuilder();
                sb.AppendLine("实体 " + entities.Count.ToString(CultureInfo.InvariantCulture) + " 个，问题 "
                    + issues.Count.ToString(CultureInfo.InvariantCulture) + " 条");
                foreach (CadModelIssue issue in issues)
                {
                    sb.AppendLine("[" + issue.Severity + "] " + issue.Message
                        + (string.IsNullOrEmpty(issue.Entity) ? "" : "（" + issue.Entity + "）")
                        + (string.IsNullOrEmpty(issue.Fix) ? "" : " → " + issue.Fix));
                }
                if (issues.Count == 0)
                {
                    sb.AppendLine("没有发现零长度线段 / 零半径圆 / 未分配图层。");
                }
                output.Text = sb.ToString();
            };

            return Tab("图纸自检", input, Row(run, clear), rules, output);
        }

        /// <summary>
        /// 解析“类型 参数…”的行式实体输入（LINE x1 y1 x2 y2 [图层] / CIRCLE 半径 [图层]）。
        /// 这里只做界面录入的轻量解析，几何判断全部交给 CadModelValidator。
        /// </summary>
        private static string ParseEntityRows(string text, out List<DxfEntity> entities)
        {
            entities = new List<DxfEntity>();
            string[] lines = (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int handle = 1;
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                {
                    continue;
                }
                string[] parts = line.Split(new[] { ' ', '\t', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0)
                {
                    continue;
                }
                string type = parts[0].ToUpperInvariant();
                int lineNo = handle++;
                var entity = new DxfEntity { Type = type, Handle = lineNo };
                if (type == "LINE")
                {
                    if (parts.Length < 5)
                    {
                        return "第 " + lineNo + " 行 LINE 需要 4 个坐标：LINE x1 y1 x2 y2 [图层]";
                    }
                    entity.Properties[10] = parts[1];
                    entity.Properties[20] = parts[2];
                    entity.Properties[11] = parts[3];
                    entity.Properties[21] = parts[4];
                    if (parts.Length >= 6) { entity.LayerName = parts[5]; }
                }
                else if (type == "CIRCLE")
                {
                    if (parts.Length < 2)
                    {
                        return "第 " + lineNo + " 行 CIRCLE 需要半径：CIRCLE 半径 [图层]";
                    }
                    entity.Properties[40] = parts[1];
                    if (parts.Length >= 3) { entity.LayerName = parts[2]; }
                }
                else
                {
                    // 其它类型只参与“图层检查”，参数原样留存
                    for (int i = 1; i < parts.Length; i++)
                    {
                        entity.Properties[i] = parts[i];
                    }
                }
                entities.Add(entity);
            }
            if (entities.Count == 0)
            {
                return "没有可校验的实体行。示例：LINE 0 0 10 10 轮廓";
            }
            return null;
        }

        // ------------------------------------------------------------------
        // 布局小工具
        // ------------------------------------------------------------------
        private static TabItem Tab(string header, params UIElement[] children)
        {
            var panel = new StackPanel();
            foreach (UIElement child in children)
            {
                if (child != null)
                {
                    panel.Children.Add(child);
                }
            }
            return new TabItem
            {
                Header = header,
                Content = new ScrollViewer { Content = panel, Padding = new Thickness(10), VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
            };
        }

        private static WrapPanel Row(params UIElement[] items)
        {
            var panel = new WrapPanel { Margin = new Thickness(0, 6, 0, 6) };
            foreach (UIElement item in items)
            {
                if (item != null)
                {
                    panel.Children.Add(item);
                }
            }
            return panel;
        }

        private static TextBox MultilineBox(string text)
        {
            return new TextBox
            {
                Text = text,
                AcceptsReturn = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                MinHeight = 110,
                MaxHeight = 260,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                Margin = new Thickness(0, 6, 0, 6)
            };
        }

        private static double ParseDouble(string text)
        {
            double value;
            if (double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return 0;
        }
    }
}
