using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using FreePress.Debugger.Core;
using FreePressIde.Dcl;
using FreePressIde.Editing;

namespace FreePressIde
{
    /// <summary>
    /// 实用组件接入层。
    ///
    /// 仓库里有一批"写好了但没人调用"的工具类（C# 语言服务、C++ 折叠、ARX 模板、
    /// NX Open 索引、几何计算、LISP 依赖排序/编译扫描/索引增量、OpenDCL 桥、栈解析…）。
    /// 这个文件把它们一个个挂到命令、菜单、编辑器和运行期链路上，让功能真正可用，
    /// 同时提供 WiringAudit() 作为"接入自检"，避免以后再退化成没人调的死代码。
    /// </summary>
    public partial class MainWindow
    {
        // ------------------------------------------------------------------
        // 命令入口（由 RegisterCommands 调用）
        // ------------------------------------------------------------------

        /// <summary>自检结果直接铺到运行输出面板，方便截图留证。</summary>
        private void RunWiringAuditFromMenu()
        {
            string result = WiringAudit();
            AppendRunNote(result);
            Log("接入自检完成。");
        }

        /// <summary>组件工具台：公差分析 / BOM / 表达式 / 坐标转换 / XAML 校验 / 设计器速查。</summary>
        public void ShowComponentTools()
        {
            var window = new FreePressIde.Editing.ComponentToolsWindow { Owner = this };
            window.Show();
            Log("已打开组件工具台。");
        }

        // ------------------------------------------------------------------
        // C# 语言服务：整理 using / 实现接口 / 签名帮助
        // ------------------------------------------------------------------

        /// <summary>整理当前 C# 文件的 using：删未使用 + 排序（CSharpOrganizeUsings）。</summary>
        /// <summary>清理当前编辑器里的异常行终止符（不可见的 U+2028/U+2029/U+0085）。</summary>
        private void NormalizeLineTerminators()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("清理行终止符：没有打开的编辑器。");
                return;
            }
            try
            {
                int fixedCount = editor.NormalizeLineTerminators();
                SetStatus(fixedCount == 0
                    ? "没有异常行终止符。"
                    : "已替换 " + fixedCount + " 个异常行终止符（U+2028/U+2029/U+0085）。");
            }
            catch (Exception ex)
            {
                SetStatus("清理失败：" + ex.Message);
            }
        }

        /// <summary>打开当前文件的本地历史（LocalHistoryService，保存时自动记录）。</summary>
        private void ShowLocalHistory()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("本地历史：没有打开的编辑器。");
                return;
            }
            if (string.IsNullOrEmpty(editor.FilePath))
            {
                SetStatus("本地历史：当前文件还没保存过，没有历史。");
                return;
            }
            try
            {
                editor.ShowLocalHistory();
            }
            catch (Exception ex)
            {
                SetStatus("本地历史打开失败：" + ex.Message);
            }
        }
        // ------------------------------------------------------------------
        // 编辑器 / 帮助侧：Emmet、Markdown 预览、交互式表达式、性能报告、问题报告、Tab 焦点模式
        // ------------------------------------------------------------------

        /// <summary>展开光标前的 Emmet 缩写（HTML / XAML 片段）。</summary>
        private void ExpandEmmetAbbreviation()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("Emmet：没有打开的编辑器。");
                return;
            }
            try
            {
                bool ok = editor.ExpandEmmet();
                SetStatus(ok ? "Emmet 已展开。" : "Emmet：光标前没有可展开的缩写（例：div>span.item）。");
            }
            catch (Exception ex)
            {
                SetStatus("Emmet 展开失败：" + ex.Message);
            }
        }

        /// <summary>Markdown 预览当前编辑器内容（不改文件，只读渲染）。</summary>
        private void ShowMarkdownPreview()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null)
            {
                SetStatus("Markdown 预览：没有打开的编辑器。");
                return;
            }
            try
            {
                var window = new MarkdownPreviewWindow(editor.Text) { Owner = this };
                window.Show();
                Log("Markdown 预览：" + (editor.FilePath ?? "(未保存)"));
            }
            catch (Exception ex)
            {
                SetStatus("Markdown 预览失败：" + ex.Message);
            }
        }

        /// <summary>交互式窗口：逐行输入表达式，走 NX 表达式求值器（+ - * / ^ sqrt sin … 与自定义表达式名）。</summary>
        private void ShowInteractiveWindow()
        {
            try
            {
                var window = new InteractiveWindow("表达式交互窗口")
                {
                    Owner = this,
                    Evaluator = input =>
                    {
                        string expr = input ?? "";
                        if (expr.StartsWith("?"))
                        {
                            expr = expr.Substring(1).Trim();
                        }
                        double value = NxExpressionEvaluator.Instance.Evaluate(expr);
                        return value.ToString("0.############", System.Globalization.CultureInfo.InvariantCulture);
                    }
                };
                window.Show();
                Log("已打开表达式交互窗口。");
            }
            catch (Exception ex)
            {
                SetStatus("交互窗口打开失败：" + ex.Message);
            }
        }

        /// <summary>性能报告：启动以来的阶段标记 + 内存 / 线程 / 句柄。</summary>
        private void ShowPerformanceReport()
        {
            try
            {
                PerformanceMonitor.Instance.Mark("性能报告");
                string report = PerformanceMonitor.Instance.GetReport();
                MessageBox.Show(this, report, "性能报告", MessageBoxButton.OK, MessageBoxImage.Information);
                SetStatus("性能报告已生成。");
            }
            catch (Exception ex)
            {
                SetStatus("性能报告失败：" + ex.Message);
            }
        }

        /// <summary>报告问题：填标题/描述，附系统信息，写入本地日志目录。</summary>
        private void ShowIssueReporter()
        {
            try
            {
                var window = new IssueReporterWindow { Owner = this };
                window.ShowDialog();
                SetStatus("问题报告窗口已关闭。");
            }
            catch (Exception ex)
            {
                SetStatus("打开问题报告窗口失败：" + ex.Message);
            }
        }

        /// <summary>Tab 焦点模式：开启后编辑器里 Tab 不再插入制表符，改为移动焦点（无障碍）。</summary>
        private void ToggleTabFocusModeCommand()
        {
            TabFocusModeController.Instance.Toggle();
            SetStatus(TabFocusModeController.Instance.TabMovesFocus
                ? "Tab 焦点模式：开（Tab 移动焦点）。"
                : "Tab 焦点模式：关（Tab 插入制表符）。");
        }

        private void OrganizeUsings()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || !editor.IsCSharpFile)
            {
                SetStatus("整理 using：当前不是 C# 文件。");
                return;
            }
            try
            {
                var organizer = new CSharpOrganizeUsings();
                string before = editor.Text;
                string after = organizer.Organize(before, true, true);
                if (string.Equals(before, after, StringComparison.Ordinal))
                {
                    SetStatus("整理 using：没有需要改动的地方。");
                    return;
                }
                editor.Text = after;
                Log("整理 using 完成：" + editor.FilePath);
                SetStatus("整理 using 完成。");
            }
            catch (Exception ex)
            {
                SetStatus("整理 using 失败：" + ex.Message);
            }
        }

        /// <summary>按接口定义生成实现骨架，追加到当前类末尾（CSharpImplementInterface）。</summary>
        private void ImplementInterfaceMembers()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || !editor.IsCSharpFile)
            {
                SetStatus("实现接口：当前不是 C# 文件。");
                return;
            }
            string name = Prompt("实现接口", "接口名（同一文件里声明的接口，例如 IMyService）：", "I");
            if (string.IsNullOrWhiteSpace(name))
            {
                return;
            }
            try
            {
                var impl = new CSharpImplementInterface();
                string code = impl.GenerateImplementation(editor.Text, name.Trim());
                if (string.IsNullOrEmpty(code))
                {
                    SetStatus("实现接口：没找到接口 " + name + " 的声明。");
                    return;
                }
                editor.Document.Insert(editor.Document.TextLength, Environment.NewLine + code);
                Log("已生成 " + name + " 的实现骨架。");
                SetStatus("已生成 " + name + " 的实现骨架。");
            }
            catch (Exception ex)
            {
                SetStatus("实现接口失败：" + ex.Message);
            }
        }

        /// <summary>光标处显示可用重载签名（CSharpSignatureHelp）。</summary>
        private void ShowSignatureHelp()
        {
            CodeEditor editor = CurrentEditor();
            if (editor == null || !editor.IsCSharpFile)
            {
                SetStatus("签名帮助：当前不是 C# 文件。");
                return;
            }
            try
            {
                int line = editor.TextArea.Caret.Line;
                int col = editor.TextArea.Caret.Column;
                var help = new CSharpSignatureHelp();
                List<SignatureInfo> sigs = help.GetSignatures(editor.FilePath, editor.Text, line, col);
                if (sigs == null || sigs.Count == 0)
                {
                    SetStatus("签名帮助：光标处没有可用的方法调用。");
                    return;
                }
                var sb = new StringBuilder();
                foreach (SignatureInfo sig in sigs.Take(8))
                {
                    sb.AppendLine(help.FormatSignature(sig));
                    if (!string.IsNullOrWhiteSpace(sig.Documentation))
                    {
                        sb.AppendLine("    " + sig.Documentation.Trim());
                    }
                }
                Log("签名帮助（" + sigs.Count + " 个重载）：" + Environment.NewLine + sb);
                SetStatus("签名帮助：" + help.FormatSignature(sigs[0]));
            }
            catch (Exception ex)
            {
                SetStatus("签名帮助失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // LISP：编译型文件扫描 / 依赖排序 / 索引增量更新
        // ------------------------------------------------------------------

        /// <summary>扫描工程目录里无法断点调试的编译型 LISP（.vlx/.fas/.arx）。</summary>
        private void ScanCompiledLisp()
        {
            string folder = CurrentProjectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                SetStatus("扫描编译型 LISP：先打开工程或文件夹。");
                return;
            }
            try
            {
                List<string> found = LispCompiledScanner.EnumerateCompiled(
                    new List<string> { folder }, null, true);
                if (found.Count == 0)
                {
                    SetStatus("扫描编译型 LISP：目录里没有 .vlx/.fas。");
                    Log("扫描编译型 LISP：" + folder + " 无编译型文件。");
                    return;
                }
                var sb = new StringBuilder();
                sb.AppendLine("编译型 LISP 文件（无法设断点，只能整体加载）：");
                foreach (string f in found.Take(50))
                {
                    sb.AppendLine("  " + f);
                }
                AppendRunNote(sb.ToString());
                Log("扫描编译型 LISP：" + found.Count + " 个。");
                SetStatus("扫描编译型 LISP：" + found.Count + " 个。");
            }
            catch (Exception ex)
            {
                SetStatus("扫描编译型 LISP 失败：" + ex.Message);
            }
        }

        /// <summary>按 (defun) 定义/引用关系给出多文件加载顺序（LispDependencySorter）。</summary>
        private void ShowLispLoadOrder()
        {
            string folder = CurrentProjectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                SetStatus("加载顺序：先打开工程或文件夹。");
                return;
            }
            try
            {
                List<string> files = Directory.EnumerateFiles(folder, "*.lsp", SearchOption.AllDirectories)
                    .Where(p => !p.Contains("\\bin\\") && !p.Contains("\\obj\\"))
                    .ToList();
                if (files.Count == 0)
                {
                    SetStatus("加载顺序：目录里没有 .lsp 文件。");
                    return;
                }
                LispDependencyPlan plan = LispDependencySorter.Order(files);
                var sb = new StringBuilder();
                sb.AppendLine("建议加载顺序（共 " + plan.Ordered.Count + " 个文件）：");
                int index = 1;
                foreach (string f in plan.Ordered)
                {
                    sb.AppendLine(index++.ToString().PadLeft(3) + ". " + Path.GetFileName(f));
                }
                if (plan.Warnings.Count > 0)
                {
                    sb.AppendLine("警告：");
                    foreach (string w in plan.Warnings)
                    {
                        sb.AppendLine("  " + w);
                    }
                }
                if (plan.Cycles.Count > 0)
                {
                    sb.AppendLine("循环依赖（已按原顺序保留）：");
                    foreach (string c in plan.Cycles)
                    {
                        sb.AppendLine("  " + c);
                    }
                }
                AppendRunNote(sb.ToString());
                Log("LISP 加载顺序已生成：" + files.Count + " 个文件 → " + plan.Ordered.Count + " 项。");
                SetStatus("加载顺序已生成（" + plan.Ordered.Count + " 个文件）。");
            }
            catch (Exception ex)
            {
                SetStatus("加载顺序生成失败：" + ex.Message);
            }
        }

        /// <summary>只更新改动过的文件到符号索引（LispIndexUpdater），比重建索引快得多。</summary>
        private void UpdateLispIndexIncremental()
        {
            string folder = CurrentProjectFolder();
            if (string.IsNullOrEmpty(folder))
            {
                SetStatus("增量索引：先打开工程或文件夹。");
                return;
            }
            try
            {
                var updater = new LispIndexUpdater();
                LispIndexUpdateReport report = updater.Update(folder, _lispIndex, null, true);
                string text = "增量索引：" + (report == null
                    ? "完成"
                    : "共 " + report.TotalFiles + " 个文件，重解析 " + report.Parsed
                      + "，缓存 " + report.LoadedFromCache + "，剔除 " + report.Removed
                      + "，耗时 " + report.ElapsedMs + "ms");
                Log(text);
                SetStatus(report != null && report.Parsed > 0
                    ? "索引已更新（重解析 " + report.Parsed + " / 共 " + report.TotalFiles + "）。"
                    : "索引已是最新。");
            }
            catch (Exception ex)
            {
                SetStatus("增量索引失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 工具：NX Open API 查询 / 几何计算 / OpenDCL 扩展控件
        // ------------------------------------------------------------------

        /// <summary>查 NX Open API（NxOpenApiBinding 内置索引）。</summary>
        private void QueryNxOpenApi()
        {
            string key = Prompt("NX Open API 查询", "输入类名或方法名（例如 Session / CreateBlock / Point3d）：", "");
            if (string.IsNullOrWhiteSpace(key))
            {
                return;
            }
            try
            {
                List<NxOpenApiInfo> hits = NxOpenApiBinding.Instance.Search(key.Trim());
                if (hits.Count == 0)
                {
                    SetStatus("NX Open API：没有匹配 “" + key + "”。");
                    return;
                }
                var sb = new StringBuilder();
                sb.AppendLine("NX Open API 匹配 " + hits.Count + " 条：");
                foreach (NxOpenApiInfo api in hits.Take(40))
                {
                    sb.AppendLine("  " + api.ReturnType + " " + api.ClassName + "." + api.MethodName
                        + "(" + string.Join(", ", api.Parameters ?? new List<string>()) + ")"
                        + (string.IsNullOrEmpty(api.Description) ? "" : "   // " + api.Description));
                }
                AppendRunNote(sb.ToString());
                Log("NX Open API 查询 “" + key + "”：命中 " + hits.Count + "。");
                SetStatus("NX Open API：命中 " + hits.Count + " 条。");
            }
            catch (Exception ex)
            {
                SetStatus("NX Open API 查询失败：" + ex.Message);
            }
        }

        /// <summary>几何计算：两点距离 / 方位角 / 中点（CadGeometryCalculator）。</summary>
        private void ShowGeometryCalculator()
        {
            string input = Prompt("几何计算", "输入 x1,y1,x2,y2（可带 z：x1,y1,z1,x2,y2,z2）：", "0,0,100,0");
            if (string.IsNullOrWhiteSpace(input))
            {
                return;
            }
            try
            {
                double[] v = input.Split(new[] { ',', '，', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => double.Parse(s.Trim(), System.Globalization.CultureInfo.InvariantCulture))
                    .ToArray();
                var calc = new CadGeometryCalculator();
                string result;
                if (v.Length >= 6)
                {
                    double d3 = calc.Distance3D(v[0], v[1], v[2], v[3], v[4], v[5]);
                    CadCoordinate mid = calc.Midpoint(
                        new CadCoordinate { X = v[0], Y = v[1], Z = v[2] },
                        new CadCoordinate { X = v[3], Y = v[4], Z = v[5] });
                    result = "3D 距离 = " + d3.ToString("0.####")
                        + "，中点 = (" + mid.X.ToString("0.###") + ", " + mid.Y.ToString("0.###") + ", " + mid.Z.ToString("0.###") + ")";
                }
                else if (v.Length >= 4)
                {
                    double d2 = calc.Distance2D(v[0], v[1], v[2], v[3]);
                    double ang = calc.Angle2D(v[0], v[1], v[2], v[3]);
                    CadCoordinate mid = calc.Midpoint(
                        new CadCoordinate { X = v[0], Y = v[1] },
                        new CadCoordinate { X = v[2], Y = v[3] });
                    result = "2D 距离 = " + d2.ToString("0.####")
                        + "，方位角 = " + ang.ToString("0.###") + "°"
                        + "，中点 = (" + mid.X.ToString("0.###") + ", " + mid.Y.ToString("0.###") + ")";
                }
                else
                {
                    SetStatus("几何计算：至少给 4 个数（x1,y1,x2,y2）。");
                    return;
                }
                Log("几何计算 " + input + " → " + result);
                SetStatus(result);
            }
            catch (Exception ex)
            {
                SetStatus("几何计算失败：" + ex.Message);
            }
        }

        /// <summary>列出 OpenDCL 扩展控件类型，并检查当前 DCL 文件用到了哪些（OpenDclControls）。</summary>
        private void CheckOpenDclTiles()
        {
            try
            {
                string[] known =
                {
                    "grid", "listview", "tree", "tabcontrol", "splitter", "slider", "progressbar",
                    "richlabel", "hyperlink", "calendar", "thumbnail", "picturebox", "animation"
                };
                var extended = known.Where(OpenDclControls.IsExtendedType).ToList();
                var sb = new StringBuilder();
                sb.AppendLine("ODCL 扩展控件支持：" + extended.Count + " / " + known.Length + " 种");
                sb.AppendLine("  " + string.Join(", ", extended));

                CodeEditor editor = CurrentEditor();
                if (editor != null && !string.IsNullOrEmpty(editor.FilePath)
                    && editor.FilePath.EndsWith(".dcl", StringComparison.OrdinalIgnoreCase))
                {
                    var used = new List<string>();
                    foreach (string type in extended)
                    {
                        if (editor.Text.IndexOf(":" + type, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            FrameworkElement preview = OpenDclControls.CreateExtendedControl(type, null);
                            used.Add(type + (preview != null ? "（可预览：" + preview.GetType().Name + "）" : "（无预览）"));
                        }
                    }
                    sb.AppendLine("当前 DCL 用到：" + (used.Count == 0 ? "无扩展控件" : string.Join("、", used)));
                }
                AppendRunNote(sb.ToString());
                Log("ODCL 扩展控件检测：" + extended.Count + " 种可用。");
                SetStatus("ODCL 扩展控件：" + extended.Count + " 种可用。");
            }
            catch (Exception ex)
            {
                SetStatus("ODCL 检测失败：" + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        // 接入自检
        // ------------------------------------------------------------------

        /// <summary>
        /// 逐个把"曾经没人调用"的组件真跑一遍，返回 已接入/失败 清单。
        /// 任何一项抛异常都会写进结果，所以这个自检同时充当回归。
        /// </summary>
        public string WiringAudit()
        {
            string core = WiringAuditRunner.Run();

            // 编辑器侧再补一条：词部件移动必须在真实 TextEditor 上生效（算法探针在 Runner 里）
            var extra = new StringBuilder();
            try
            {
                CodeEditor ed = CurrentEditor();
                if (ed != null)
                {
                    int before = ed.TextArea.Caret.Offset;
                    ed.TextArea.Caret.Offset = 0;
                    WordPartOperations.MoveWordPartRight(ed);
                    int after = ed.TextArea.Caret.Offset;
                    ed.TextArea.Caret.Offset = before;
                    extra.AppendLine("[OK]   WordPartOperations（编辑器实机）  光标 0 → " + after);
                }
                else
                {
                    extra.AppendLine("[SKIP] WordPartOperations（编辑器实机）  没有活动编辑器");
                }
            }
            catch (Exception ex)
            {
                extra.AppendLine("[FAIL] WordPartOperations（编辑器实机）  " + ex.GetType().Name + ": " + ex.Message);
            }

            string result = core.TrimEnd() + Environment.NewLine + extra.ToString().TrimEnd();
            Log(result);
            SetStatus("接入自检：" + (result.Contains("[FAIL]") ? "有失败项，见状态/日志" : "全部通过"));
            return result;
        }

        /// <summary>当前工程/文件夹根目录（没有工程时用当前文件所在目录）。</summary>
        private string CurrentProjectFolder()
        {
            try
            {
                if (_project != null && !string.IsNullOrEmpty(_project.RootDirectory))
                {
                    return _project.RootDirectory;
                }
            }
            catch
            {
            }
            CodeEditor editor = CurrentEditor();
            if (editor != null && !string.IsNullOrEmpty(editor.FilePath))
            {
                return Path.GetDirectoryName(editor.FilePath);
            }
            return null;
        }
    }
}

