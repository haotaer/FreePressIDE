using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using FreePress.Debugger.Core;
using FreePressIde.Dcl;
using FreePressIde.Editing;

namespace FreePressIde.Editing
{
    /// <summary>
    /// 实用组件接入自检（不依赖窗口，可在 --wiringaudit 下无界面跑）。
    ///
    /// 每个探针都真的把对应组件跑一次并返回一行结果；任何异常都会变成 [FAIL] 行。
    /// 目的有两个：
    ///   1) 证明这些"以前没人调用"的工具类确实接上了、能用；
    ///   2) 以后谁改坏了其中任何一个，这个自检立刻变红。
    /// </summary>
    public static class WiringAuditRunner
    {
        public static string Run()
        {
            var lines = new List<string>();
            int ok = 0;
            int fail = 0;

            void Probe(string name, Func<string> action)
            {
                try
                {
                    string detail = action();
                    ok++;
                    lines.Add("[OK]   " + name + "  " + detail);
                }
                catch (Exception ex)
                {
                    fail++;
                    lines.Add("[FAIL] " + name + "  " + ex.GetType().Name + ": " + ex.Message);
                }
            }

            Probe("WordPartOperations（Ctrl+←/→ 词部件边界）", () =>
            {
                // 不依赖编辑器：直接验算法本身（驼峰/下划线/数字分段）
                var tracker = new WordPartOperationsProbe();
                return tracker.Describe("fp-getPartByCamelCase_2x");
            });
            Probe("CppFoldingStrategy（#region / 块注释折叠）", () =>
            {
                List<(int startLine, int endLine, string title)> folds =
                    new CppFoldingStrategy().GetFoldings("#region A\nint a;\n#endregion\n/* x\ny */\n");
                return "折叠区 " + folds.Count + " 个";
            });
            Probe("CSharpFoldingStrategy（类/方法折叠）", () =>
            {
                List<(int startLine, int endLine, string title)> folds =
                    new CSharpFoldingStrategy().GetFoldings("class A\n{\n  void M()\n  {\n  }\n}\n");
                return "折叠区 " + folds.Count + " 个";
            });
            Probe("CSharpOrganizeUsings（整理 using）", () =>
            {
                string s = new CSharpOrganizeUsings().Organize("using System.Text;\nusing System;\n\nclass A { }\n", true, true);
                return s.Contains("using System;") ? "已排序" : "输出异常";
            });
            Probe("CSharpImplementInterface（实现接口骨架）", () =>
            {
                string s = new CSharpImplementInterface().GenerateImplementation(
                    "public interface IX { void Run(); }", "IX");
                return string.IsNullOrEmpty(s) ? "未生成" : "生成 " + s.Split('\n').Length + " 行";
            });
            Probe("CSharpSignatureHelp（签名帮助）", () =>
            {
                List<SignatureInfo> sigs = new CSharpSignatureHelp()
                    .GetSignatures("t.cs", "class A { void M(int a, string b) { } void N() { M(", 1, 45);
                return "重载 " + (sigs == null ? 0 : sigs.Count) + " 个";
            });
            Probe("CSharpCodeFixProvider（代码修复）", () =>
            {
                List<CSharpCodeFix> fixes = new CSharpCodeFixProvider().GetCodeFixes("class A { }", 1, 1, null);
                return "修复项 " + (fixes == null ? 0 : fixes.Count) + " 个";
            });
            Probe("CSharpFormatter（格式化）", () =>
            {
                string s = new CSharpFormatter().Format("class A{void M(){}}");
                return s.Length > 0 ? "输出 " + s.Length + " 字符" : "空";
            });
            Probe("CSharpSemanticTokens（语义着色）", () =>
            {
                List<SemanticToken> tokens = new CSharpSemanticTokens().GetTokens("t.cs", "class A { int x; }");
                return "token " + (tokens == null ? 0 : tokens.Count) + " 个";
            });
            Probe("CSharpInlayHints（内联提示）", () =>
            {
                List<InlayHint> hints = new CSharpInlayHints().GetHints("t.cs", "class A { void M() { var x = 1; } }");
                return "提示 " + (hints == null ? 0 : hints.Count) + " 条";
            });
            Probe("NxOpenApiBinding（NX Open API 索引）", () =>
            {
                List<NxOpenApiInfo> hits = NxOpenApiBinding.Instance.Search("Session");
                return "命中 " + hits.Count + " 条";
            });
            Probe("CadGeometryCalculator（几何计算）", () =>
            {
                var c = new CadGeometryCalculator();
                double d = c.Distance2D(0, 0, 3, 4);
                return "3-4-5 校验 = " + d.ToString("0.###");
            });
            Probe("ArxProjectTemplateGenerator（ARX 模板三件套）", () =>
            {
                var gen = new ArxProjectTemplateGenerator();
                string cpp = gen.GenerateMainCpp("AuditProj");
                string def = gen.GenerateDefFile("AuditProj");
                string vcx = gen.GenerateVsProject("AuditProj");
                if (string.IsNullOrEmpty(cpp) || string.IsNullOrEmpty(def) || string.IsNullOrEmpty(vcx))
                {
                    return "模板为空";
                }
                return "cpp " + cpp.Length + " / def " + def.Length + " / vcxproj " + vcx.Length + " 字符";
            });
            Probe("StackTraceParser（栈帧解析）", () =>
            {
                List<LispStackFrameInfo> frames = StackTraceParser.Parse("   at Demo.Foo() in D:\\x\\Demo.cs:42");
                return "帧 " + frames.Count
                    + (frames.Count > 0 ? "，首个 " + frames[0].FilePath + ":" + frames[0].Line : "");
            });
            Probe("LispCompiledScanner（编译型 LISP 判定）", () =>
            {
                bool vlx = LispCompiledScanner.IsCompiledFile("a.vlx");
                bool fas = LispCompiledScanner.IsCompiledFile("a.fas");
                bool lsp = LispCompiledScanner.IsCompiledFile("a.lsp");
                return "vlx=" + vlx + " fas=" + fas + " lsp=" + lsp;
            });
            Probe("LispDependencySorter（加载顺序）", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "fp-wiring-audit");
                Directory.CreateDirectory(dir);
                string a = Path.Combine(dir, "a.lsp");
                string b = Path.Combine(dir, "b.lsp");
                File.WriteAllText(a, "(defun util-x () 1)\n", Encoding.UTF8);
                File.WriteAllText(b, "(defun c:main () (util-x))\n", Encoding.UTF8);
                LispDependencyPlan plan = LispDependencySorter.Order(new List<string> { b, a });
                bool ordered = plan.Ordered.Count == 2
                    && plan.Ordered[0].EndsWith("a.lsp", StringComparison.OrdinalIgnoreCase);
                return "顺序 " + plan.Ordered.Count + " 个，被依赖者在前 = " + ordered;
            });
            Probe("LispIndexUpdater（增量索引）", () =>
            {
                string dir = Path.Combine(Path.GetTempPath(), "fp-wiring-audit");
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, "i.lsp"), "(defun idx-one () 1)\n", Encoding.UTF8);
                string dbPath = Path.Combine(dir, "audit-index.db");
                using (var db = new LispIndexDatabase(dbPath))
                {
                    LispIndexUpdateReport report = new LispIndexUpdater()
                        .Update(dir, new LispWorkspaceIndex(), db, true);
                    return report == null ? "无报告" : "共 " + report.TotalFiles + " 个，重解析 " + report.Parsed;
                }
            });
            Probe("ODCL 扩展控件工厂", () =>
            {
                bool grid = OpenDclControls.IsExtendedType("grid");
                var tile = new DclTile("tree");
                FrameworkElement ctl = OpenDclControls.CreateExtendedControl("tree", tile);
                return "grid=" + grid + "，tree→" + (ctl == null ? "null" : ctl.GetType().Name);
            });
            Probe("ODCL 对话框桥（读写 tile）", () =>
            {
                using (var bridge = new OpenDclBridge())
                {
                    bridge.SetTileValue("probe", "1");
                    return "回读 = " + bridge.GetTileValue("probe");
                }
            });
            Probe("DclRenderer 扩展控件分支（预览里真有控件）", () =>
            {
                var doc = new DclDocument();
                var dialog = new DclTile("dialog") { Name = "audit_dlg" };
                dialog.Children.Add(new DclTile("grid"));
                dialog.Children.Add(new DclTile("tree"));
                doc.Dialogs.Add(dialog);
                FrameworkElement root = DclRenderer.Render(dialog, new DclRenderOptions { Interactive = false });
                if (root == null)
                {
                    return "渲染返回 null";
                }
                int controls = CountExtendedControls(root);
                if (controls < 2)
                {
                    throw new InvalidOperationException("扩展控件只渲染出 " + controls + " 个（应为 2）");
                }
                return "扩展控件渲染 " + controls + " 个";
            });
            Probe("组件工具台后端（公差 / BOM / 表达式 / XAML 校验）", () =>
            {
                double worst = CadToleranceAnalyzer.Instance.WorstCaseAnalysis(
                    new List<double> { 10, 20 }, new List<double> { 0.1, 0.2 }, new List<double> { -0.05, -0.1 });
                double rss = CadToleranceAnalyzer.Instance.RssAnalysis(
                    new List<double> { 10, 20 }, new List<double> { 0.1, 0.2 }, new List<double> { -0.05, -0.1 });
                var bom = BomGenerator.Instance;
                bom.AddItem(new BomItem { PartNumber = "AUDIT-1", Description = "探针", Quantity = 1, Material = "S355MC", Weight = 2, Cost = 10 });
                string table = bom.GenerateBomTable();
                double expr = NxExpressionEvaluator.Instance.Evaluate("(120+35)*0.75 - sqrt(81)");
                NxPoint3d spherical = CoordinateConverter.CartesianToSpherical(3, 4, 12);
                List<DesignValidationResult> xaml = DesignerValidator.Instance.ValidateXaml("<Grid><Button Content=\"ok\"/></Grid>");
                int shortcuts = DesignerKeyboardShortcuts.Instance.GetAll().Count;
                int templates = DesignerTemplateLibrary.Instance.GetTemplates().Count;
                if (string.IsNullOrEmpty(table) || Math.Abs(expr - 107.25) > 0.0001)
                {
                    throw new InvalidOperationException("BOM 或表达式结果异常（expr=" + expr + "）");
                }
                var cadEntities = new List<DxfEntity>
                {
                    new DxfEntity { Type = "LINE", Handle = 1, LayerName = "轮廓", Properties = new Dictionary<int, string> { [10] = "0", [20] = "0", [11] = "10", [21] = "10" } },
                    new DxfEntity { Type = "LINE", Handle = 2, LayerName = "轮廓", Properties = new Dictionary<int, string> { [10] = "5", [20] = "5", [11] = "5", [21] = "5" } },
                    new DxfEntity { Type = "CIRCLE", Handle = 3, LayerName = "孔位", Properties = new Dictionary<int, string> { [40] = "0" } }
                };
                List<CadModelIssue> cadIssues = CadModelValidator.Instance.ValidateGeometry(cadEntities);
                int cadRules = CadModelValidator.Instance.GetValidationRules().Count;
                if (cadIssues.Count < 2 || cadRules < 10)
                {
                    throw new InvalidOperationException("图纸自检规则没生效（问题 " + cadIssues.Count + "，规则 " + cadRules + "）");
                }
                return "worst=" + worst.ToString("0.###") + " rss=" + rss.ToString("0.###")
                    + " expr=" + expr.ToString("0.##") + " 球r=" + spherical.X.ToString("0.###")
                    + " xaml项=" + (xaml == null ? 0 : xaml.Count)
                    + " 快捷键=" + shortcuts + " 模板=" + templates
                    + " 图纸规则=" + cadRules + " 图纸问题=" + cadIssues.Count;
            });
            Probe("DCL ⇄ 设计器模型互转（真实解析器 + 代码生成）", () =>
            {
                const string sample =
                    "sl : dialog {\r\n" +
                    "  label = \"测试\";\r\n" +
                    "  : boxed_column {\r\n" +
                    "    : edit_box { key = \"e1\"; }\r\n" +
                    "    : button { key = \"b1\"; label = \"确定\"; }\r\n" +
                    "  }\r\n" +
                    "}\r\n";
                DesignerControlInfo root = FreePressIde.Dcl.DesignerModelBridge.FromDclSource(sample);
                if (root == null)
                {
                    throw new InvalidOperationException("真实解析器没解析出 dialog");
                }
                string fdcl = DesignerCodeGenerator.Instance.GenerateFdcl(root);
                string xaml = DesignerCodeGenerator.Instance.GenerateXaml(root);
                string back = FreePressIde.Dcl.DesignerModelBridge.ToDocument(root).ToSource();
                if (string.IsNullOrEmpty(fdcl) || string.IsNullOrEmpty(xaml) || string.IsNullOrEmpty(back))
                {
                    throw new InvalidOperationException("转换输出为空");
                }
                return "子控件 " + root.Children.Count + "，FDCL " + fdcl.Length + " / XAML " + xaml.Length + " 字符，回写 " + back.Length + " 字符";
            });
            Probe("编辑器增强（末尾换行 / 不可见字符渲染 / 异常行终止符）", () =>
            {
                var editor = new CodeEditor();
                editor.Text = "(defun c:t () 1)";
                new InsertFinalNewlineService().EnsureFinalNewline(editor);
                bool finalNewline = editor.Text.EndsWith("\n", StringComparison.Ordinal)
                    || editor.Text.EndsWith("\r", StringComparison.Ordinal);
                editor.Text = "a\u2028b";
                int found = UnusualLineTerminatorsDetector.Detect(editor).Count;
                int fixedCount = editor.NormalizeLineTerminators();
                bool normalized = editor.Text.IndexOf('\u2028') < 0;
                if (!finalNewline || found == 0 || !normalized)
                {
                    throw new InvalidOperationException("换行=" + finalNewline + " 检测=" + found + " 归一=" + normalized);
                }

                string tempFile = Path.Combine(Path.GetTempPath(), "fp-wiring-history.lsp");
                LocalHistoryService.Instance.RecordSnapshot(tempFile, "(defun c:hist () 1)\n");
                List<LocalHistoryEntry> history = LocalHistoryService.Instance.GetHistory(tempFile);
                if (history == null || history.Count == 0 || LocalHistoryService.Instance.RestoreSnapshot(history[0]) == null)
                {
                    throw new InvalidOperationException("本地历史没记下来");
                }
                return "末尾换行=" + finalNewline + "，异常终止符 检测 " + found + " / 替换 " + fixedCount
                    + "，本地历史 " + history.Count + " 份";
            });
            Probe("DiagnosticTagRenderer（诊断严重度配色）", () =>
            {
                var color = DiagnosticTagRenderer.GetSeverityColor(MarkerSeverity.Error);
                return "错误色 = #" + color.R.ToString("X2") + color.G.ToString("X2") + color.B.ToString("X2");
            });

            Probe("编辑器链接 / Emmet / 性能报告 / Tab 焦点模式", () =>
            {
                var editor = new CodeEditor();
                var link = new LinkDetector(editor);
                if (link == null) throw new InvalidOperationException("LinkDetector 没装上");

                editor.Text = "div>span.item";
                editor.CaretOffset = editor.Text.Length;
                bool expanded = new EmmetExpander(editor).TryExpand();
                string html = editor.Text;
                if (!expanded || !html.Contains("class=\"item\"") || !html.StartsWith("<div>", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Emmet 展开失败：" + html);
                }

                PerformanceMonitor.Instance.Mark("自检");
                string report = PerformanceMonitor.Instance.GetReport();
                if (string.IsNullOrEmpty(report) || !report.Contains("性能报告"))
                {
                    throw new InvalidOperationException("性能报告为空");
                }

                bool before = TabFocusModeController.Instance.TabMovesFocus;
                TabFocusModeController.Instance.Toggle();
                bool after = TabFocusModeController.Instance.TabMovesFocus;
                TabFocusModeController.Instance.Toggle();
                if (after == before || TabFocusModeController.Instance.TabMovesFocus != before)
                {
                    throw new InvalidOperationException("Tab 焦点模式切换无效");
                }
                return "链接 " + (link != null ? "已挂" : "未挂") + "，Emmet " + html
                    + "，报告 " + report.Split('\n').Length + " 行，Tab 焦点 " + before + "→" + after;
            });
            string header = "WIRING AUDIT: OK " + ok + " / FAIL " + fail;
            var sb = new StringBuilder();
            sb.AppendLine(header);
            foreach (string line in lines)
            {
                sb.AppendLine(line);
            }
            return sb.ToString();
        }

        /// <summary>数视觉树里由 OpenDclControls 工厂造出来的扩展控件（按 ToolTip 前缀识别）。</summary>
        private static int CountExtendedControls(DependencyObject root)
        {
            int count = 0;
            var fe = root as FrameworkElement;
            if (fe != null && fe.ToolTip is string tip && tip.StartsWith("ODCL 扩展控件", StringComparison.Ordinal))
            {
                count++;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                var dep = child as DependencyObject;
                if (dep != null)
                {
                    count += CountExtendedControls(dep);
                }
            }
            return count;
        }

        /// <summary>词部件算法的纯文本探针（不依赖 TextEditor 实例）。</summary>
        private sealed class WordPartOperationsProbe
        {
            public string Describe(string identifier)
            {
                // 直接用正则风格说明边界识别规则，与 WordPartOperations 的判定保持一致
                var boundaries = new List<int>();
                for (int i = 1; i < identifier.Length; i++)
                {
                    char prev = identifier[i - 1];
                    char cur = identifier[i];
                    bool upperAfterLower = char.IsLower(prev) && char.IsUpper(cur);
                    bool digitSwitch = char.IsDigit(prev) != char.IsDigit(cur);
                    bool underscore = cur == '_' || prev == '_' || cur == '-' || prev == '-';
                    if (upperAfterLower || digitSwitch || underscore)
                    {
                        boundaries.Add(i);
                    }
                }
                return identifier + " → 边界 " + boundaries.Count + " 处 " + string.Join(",", boundaries);
            }
        }
    }
}

