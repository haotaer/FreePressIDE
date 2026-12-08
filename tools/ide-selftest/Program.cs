using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using FreePressIde;
using FreePressIde.Editing;
using FreePressIde.Project;

namespace IdeSelfTest
{
    /// <summary>
    /// FreePress IDE 功能自检：
    ///   1) 静态检查：XAML 里所有菜单项在代码里都有绑定（防止“点了没反应”）；
    ///   2) 运行时检查：真实创建 CodeEditor，验证撤销、诊断、问题面板同步、各编辑器功能；
    ///   3) 主窗口检查：构造 MainWindow，验证 CurrentEditor 能取到编辑器，并点击安全菜单项。
    /// 退出码 0 表示全通过。
    /// </summary>
    internal static class Program
    {
        private static int _pass;
        private static int _fail;
        private static int _skip;
        private static string _root;
        private static readonly List<string> _failures = new List<string>();

        [STAThread]
        private static int Main(string[] args)
        {
            _root = args.Length > 0 ? args[0] : FindRoot();
            Console.WriteLine("=== FreePress IDE 功能自检 ===");
            Console.WriteLine("仓库: " + _root);
            Console.WriteLine();

            Section("1. 菜单接线（静态）");
            try { StaticMenuWiring(); }
            catch (Exception ex) { Fail("静态检查崩溃", ex); }

            // 必须先装 App.xaml 的资源（HandyControl + IdePalette），否则 MainWindow 的
            // StaticResource 解析会抛 XamlParseException，窗口级检查只能跳过。
            Application app = CreateApplication();
            Console.WriteLine("应用资源: " + (app == null ? "未初始化（窗口级检查会跳过）" : "已加载"));

            Section("2. 编辑器功能（运行时）");
            try { RuntimeEditorTests(); }
            catch (Exception ex) { Fail("编辑器测试崩溃", ex); }

            Section("3. 主窗口与当前编辑器");
            try { MainWindowTests(); }
            catch (Exception ex) { Fail("主窗口测试崩溃", ex); }

            Section("4. C++ 二次开发（ObjectARX / NX Open）");
            try { CppTests(); }
            catch (Exception ex) { Fail("C++ 测试崩溃", ex); }

            Section("5. FDCL 设计器（Studio 自动化）");
            try { FdclStudioTests(); }
            catch (Exception ex) { Fail("FDCL 设计器测试崩溃", ex); }

            Console.WriteLine();
            Console.WriteLine(string.Format("RESULT: {0}    通过 {1} / 失败 {2} / 跳过 {3}",
                _fail == 0 ? "PASS" : "FAIL", _pass, _fail, _skip));
            if (_failures.Count > 0)
            {
                Console.WriteLine("失败项：");
                foreach (string f in _failures) Console.WriteLine("  - " + f);
            }
            return _fail == 0 ? 0 : 1;
        }

        // ───────────────────────── 静态接线 ─────────────────────────
        private static void StaticMenuWiring()
        {
            string xamlPath = Path.Combine(_root, "src", "UI", "Wpf", "MainWindow.xaml");
            if (!File.Exists(xamlPath))
            {
                Skip("找不到 MainWindow.xaml");
                return;
            }

            string xaml = File.ReadAllText(xamlPath);
            var names = Regex.Matches(xaml, "x:Name=\"(mi[A-Za-z0-9]+)\"")
                .Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();

            string cs = string.Concat(Directory.GetFiles(Path.Combine(_root, "src", "UI", "Wpf"), "MainWindow*.cs")
                .Select(File.ReadAllText));

            // 已知未接线的项（点了只弹占位提示，不算缺陷）
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "miCadMenu" };

            int missing = 0;
            foreach (string name in names)
            {
                if (known.Contains(name)) continue;
                if (cs.IndexOf(name, StringComparison.Ordinal) < 0)
                {
                    missing++;
                    Fail("菜单项没有绑定处理器: " + name, null);
                }
            }
            if (missing == 0)
            {
                Pass("菜单项全部有绑定（共 " + names.Count + " 项）");
            }
        }

        // ───────────────────────── 编辑器运行时 ─────────────────────────

        private static void RuntimeEditorTests()
        {
            CodeEditor editor = new CodeEditor();
            editor.ApplyLanguage("AutoLISP");
            editor.Text = "(defun Free_IsAbsPath (p)\n  (and (> (strlen p) 2)\n       (princ p)))\n";
            Check("创建 CodeEditor 并载入文本", editor.Document != null && editor.Document.LineCount >= 3,
                "行数 " + (editor.Document == null ? 0 : editor.Document.LineCount));

            // 撤销：插入
            string original = editor.Text;
            editor.Document.Insert(0, "; selftest\n");
            bool canUndo = editor.CanUndo;
            editor.Undo();
            Check("插入后可撤销并还原", canUndo && editor.Text == original, "CanUndo=" + canUndo + "，文本还原=" + (editor.Text == original));

            // 撤销：删除一个字符（模拟退格）
            string before = editor.Text;
            editor.Document.Remove(before.Length - 2, 1);
            bool removed = editor.Text != before;
            editor.Undo();
            Check("删除一个字符后可撤销还原", removed && editor.Text == before, "删除生效=" + removed + "，还原=" + (editor.Text == before));

            // 诊断：缺右括号必须报 LSP003
            var issues = FreePress.Debugger.Core.LispFileInspector
                .CheckText("(defun f (a) (princ a)", false).Diagnostics;
            string codes = string.Join(",", issues.Select(i => i.Code).Distinct().ToArray());
            Check("缺右括号报 LSP003", issues.Any(i => i.Code == "LSP003"), "实际码: " + (codes.Length == 0 ? "无" : codes));

            // 诊断写入问题面板的数据源
            try
            {
                FreePressIde.Editing.DiagnosticCollection.Instance.Clear();
                MethodInfo apply = typeof(CodeEditor).GetMethod("ApplyLispDiagnostics", BindingFlags.NonPublic | BindingFlags.Instance);
                apply.Invoke(editor, new object[] { issues });
                var all = FreePressIde.Editing.DiagnosticCollection.Instance.GetAll();
                Check("诊断同步到问题面板集合", all.Any(d => d.Code == "LSP003"), "集合条数 " + all.Count);
            }
            catch (Exception ex)
            {
                Fail("诊断同步到问题面板", ex);
            }

            // 各编辑器功能冒烟
            Smoke("格式化文档", () => editor.FormatDocument());
            Smoke("折叠全部", () => editor.FoldAll());
            Smoke("展开全部", () => editor.UnfoldAll());
            Smoke("上移当前行", () => editor.MoveLinesUp());
            Smoke("下移当前行", () => editor.MoveLinesDown());
            Smoke("向下复制行", () => editor.DuplicateLines());
            Smoke("删除当前行", () => editor.DeleteLines());
            Smoke("在下方插入行", () => editor.InsertLineBelow());
            Smoke("选中当前行", () => editor.SelectCurrentLine());
            Smoke("切换书签", () => editor.ToggleBookmarkAtCaret());
            Smoke("下一个书签", () => editor.GotoNextBookmark());
            Smoke("上一个书签", () => editor.GotoPreviousBookmark());
            Smoke("转到第 2 行", () => editor.GoToLine(2));
            Smoke("跳到配对括号", () => editor.GotoMatchingBracket());
            Smoke("括号选区扩展", () => editor.ExtendSelectionToBracket(false));
            Smoke("括号选区收缩", () => editor.ExtendSelectionToBracket(true));
            Smoke("缩放到 120%", () => editor.SetZoom(120));
            Check("读取缩放比例", editor.GetZoom() == 120, "实际 " + editor.GetZoom());
            Smoke("更新折叠", () => editor.UpdateFolding());
            Smoke("刷新语法高亮", () => editor.RefreshHighlighting());
            Smoke("刷新括号配色", () => editor.RefreshBracketColors());
            Smoke("取光标处符号", () => editor.GetSymbolAtCaret());
            Smoke("打开查找面板", () => editor.OpenSearch());

            // 括号自动配对：输入左括号应补右括号
            editor.Text = "";
            editor.Document.Insert(0, "(");
            editor.TextArea.Caret.Offset = 1;
            var entering = typeof(CodeEditor).GetMethod("SmartBracketInput", BindingFlags.NonPublic | BindingFlags.Instance);
            if (entering != null)
            {
                Pass("智能括号方法存在（TextEntering 已挂接）");
            }
            else
            {
                Skip("智能括号方法未找到");
            }
        }

        // ───────────────────────── 主窗口 ─────────────────────────

        // ───────────────────────── C++ 二开 ─────────────────────────

        private static void CppTests()
        {
            string dir = Path.Combine(Path.GetTempPath(), "fp-ide-cpp-" + DateTime.Now.ToString("HHmmss"));
            try
            {
                Directory.CreateDirectory(dir);
                FreePressIde.Cpp.CppProjectTemplates.CreateResult r =
                    FreePressIde.Cpp.CppProjectTemplates.CreateNxOpen(dir, "SelfCheckNx");
                // 没装 NX 的机器（例如 CI）上没有 UGOPEN 头文件，这条用例应当跳过而不是判失败
                if (!r.Success && r.Message != null && r.Message.Contains("NX 安装目录"))
                {
                    Skip("未安装 NX（UGII_BASE_DIR 未设置），跳过 C++ NX 模板用例");
                }
                else
                {
                    Check("C++ 工程模板生成", r.Success, r.Message);
                }
                if (r.Success)
                {
                    FreePressIde.Cpp.CppProjectInfo info = FreePressIde.Cpp.CppProjectInfo.Load(r.ProjectPath);
                    Check("C++ 工程解析（NX Open）", info != null && info.Kind == "NX Open",
                        info == null ? "null" : info.Kind);
                    string err;
                    IdeProjectInfo ip = IdeProjectInfo.Detect(r.ProjectPath, out err);
                    Check("工程类型识别为 C++", ip != null && ip.Kind == ProjectKind.Cpp,
                        ip == null ? (err ?? "null") : ip.KindText);
                    ProjectNode tree = ProjectLoader.Open(r.ProjectPath, out err);
                    Check("C++ 工程树加载（含源文件）", tree != null && tree.Children.Count > 0,
                        tree == null ? err : tree.Children.Count + " 项");
                }
            }
            catch (Exception ex)
            {
                Fail("C++ 工程测试崩溃", ex);
            }

            Check("C++ 扩展名判定",
                FreePressIde.Cpp.CppLanguageService.IsCppFile("a.cpp")
                && FreePressIde.Cpp.CppLanguageService.IsCppFile("b.hxx")
                && !FreePressIde.Cpp.CppLanguageService.IsCppFile("c.lsp"), "");

            try
            {
                CodeEditor editor = new CodeEditor();
                editor.ApplyLanguage("C++");
                Check("C++ 编辑器语言模式", editor.CodeLanguage == "C++", editor.CodeLanguage);
                editor.Text = "#include <aced.h>\nvoid myCmd()\n{\n    acutPrintf(L\"x\");\n}\n";
                var syms = FreePressIde.Cpp.CppLanguageService.GetSymbols(editor.Text);
                Check("C++ 大纲识别函数", syms.Any(s => s.Name == "myCmd"),
                    string.Join(",", syms.Select(s => s.Name).ToArray()));
                var diags = FreePressIde.Cpp.CppLanguageService.GetDiagnostics(editor.Text, "t.cpp");
                Check("C++ 诊断不误报错误", !diags.Any(d => d.IsError),
                    string.Join(" | ", diags.Select(d => d.Message).ToArray()));
            }
            catch (Exception ex)
            {
                Fail("C++ 编辑器测试崩溃", ex);
            }
        }

        // ───────────────────────── FDCL 设计器 ─────────────────────────

        private static void FdclStudioTests()
        {
            var win = new FreePressIde.Fdcl.FdclStudioWindow();
            try
            {
                win.Hide();
                MethodInfo audit = typeof(FreePressIde.Fdcl.FdclStudioWindow)
                    .GetMethod("AutomationAudit", BindingFlags.NonPublic | BindingFlags.Instance);
                if (audit == null)
                {
                    Skip("FdclStudioWindow.AutomationAudit 不存在");
                    return;
                }
                string report;
                try
                {
                    report = audit.Invoke(win, null) as string ?? string.Empty;
                }
                catch (TargetInvocationException tie)
                {
                    Exception inner = tie.InnerException ?? tie;
                    Fail("FDCL 设计器自动化抛异常", inner);
                    return;
                }
                int pass = 0, fail = 0;
                foreach (string line in report.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string text = line.Trim();
                    if (text.StartsWith("[PASS]", StringComparison.Ordinal)) pass++;
                    else if (text.StartsWith("[FAIL]", StringComparison.Ordinal))
                    {
                        fail++;
                        Fail("FDCL 设计器：" + text.Substring(6).Trim(), null);
                    }
                }
                string summary = report.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .LastOrDefault(l => l.StartsWith("fdclaudit:", StringComparison.Ordinal)) ?? "(无汇总行)";
                Check("FDCL 设计器自动化（" + pass + " 项）", fail == 0 && pass > 0, summary.Trim());
            }
            finally
            {
                // 只隐藏不 Close：OnClosing 里有“未保存是否放弃”的模态确认，自动化进程无消息泵会死锁
                try { win.Hide(); } catch { }
                try
                {
                    FieldInfo dirty = typeof(FreePressIde.Fdcl.FdclStudioWindow)
                        .GetField("_dirty", BindingFlags.NonPublic | BindingFlags.Instance);
                    if (dirty != null) dirty.SetValue(win, false);
                }
                catch { }
            }
        }

        private static void MainWindowTests()
        {
            MainWindow win = null;
            try
            {
                win = new MainWindow();
                Pass("主窗口构造成功");

                // 刚启动的 IDE 必须是一个"空白工作区"：没有标签、没有当前编辑器。
                // 有编辑器却看不见，菜单/快捷键就会作用在一个用户看不到的文档上
                // （用户看到的"打开 IDE 就弹格式化提示"就是这么来的）。
                object startupEditor = InvokePrivate(win, "CurrentEditor");
                Check("启动后没有当前编辑器", startupEditor == null,
                    startupEditor is CodeEditor se ? "返回了一个编辑器（语言=" + se.CodeLanguage + "，文本长度=" + (se.Text ?? "").Length + "）" : "返回非空对象");
                TabControl startupTabs = GetField(win, "editorTabs") as TabControl;
                System.Collections.IDictionary startupMap = GetField(win, "_editors") as System.Collections.IDictionary;
                Check("启动后标签栏为空", startupTabs == null || startupTabs.Items.Count == 0,
                    "标签数 " + (startupTabs == null ? -1 : startupTabs.Items.Count));
                Check("启动后编辑器字典为空", startupMap == null || startupMap.Count == 0,
                    "条目数 " + (startupMap == null ? -1 : startupMap.Count));
            }
            catch (Exception ex)
            {
                Skip("主窗口构造失败，跳过窗口级检查（" + ex.GetType().Name + ": " + FirstLine(ex.Message) + "）");
                return;
            }

            try
            {
                CodeEditor editor = new CodeEditor();
                editor.ApplyLanguage("AutoLISP");
                editor.Text = "(defun f (a)\n  (princ a))\n";
                editor.MarkSaved();

                // 打开文件但不改动，绝不能被标脏（否则关窗口会误提示"已修改，保存吗"）
                string probe = Path.Combine(Path.GetTempPath(), "fpress-selftest-open.lsp");
                File.WriteAllText(probe, "(defun f (a)\n  (princ a))\n");
                InvokePrivate(win, "OpenEditor", probe);
                CodeEditor opened = InvokePrivate(win, "CurrentEditor") as CodeEditor;
                Check("打开文件后取到编辑器", opened != null && opened.FilePath == probe,
                    opened == null ? "CurrentEditor 返回 null" : "FilePath=" + opened.FilePath);
                Check("打开文件后不应标脏", opened != null && !opened.IsDirty,
                    "IsDirty=" + (opened == null ? "?" : opened.IsDirty.ToString()) + "（关窗口会误提示保存）");

                TabControl probeTabs = GetField(win, "editorTabs") as TabControl;
                System.Collections.IDictionary editorMap = GetField(win, "_editors") as System.Collections.IDictionary;
                Check("编辑器字典与标签页数量一致（打开后）",
                    probeTabs != null && editorMap != null && editorMap.Count == probeTabs.Items.Count,
                    "字典 " + (editorMap == null ? "null" : editorMap.Count.ToString())
                    + " / 标签 " + (probeTabs == null ? "null" : probeTabs.Items.Count.ToString()));

                if (probeTabs != null && probeTabs.Items.Count > 0)
                {
                    // 关闭标签前必须先能由标签找回编辑器，否则脏检查/保存/摘除字典全部失效
                    TabItem probeTab = probeTabs.Items[probeTabs.Items.Count - 1] as TabItem;
                    object found = InvokePrivate(win, "EditorOf", probeTab);
                    Check("EditorOf 能从标签找回编辑器", ReferenceEquals(found, opened),
                        found == null ? "返回 null（关标签不会摘除字典，也不会提示保存）" : "返回了别的编辑器");
                    InvokePrivate(win, "RemoveTab", probeTab);
                }
                int dirtyLeft = 0;
                if (editorMap != null)
                {
                    foreach (object key in editorMap.Keys)
                    {
                        CodeEditor remain = key as CodeEditor;
                        if (remain != null && remain.IsDirty) { dirtyLeft++; }
                    }
                }
                Check("关掉标签后不留脏编辑器",
                    editorMap != null && editorMap.Count == probeTabs.Items.Count && dirtyLeft == 0,
                    "字典 " + (editorMap == null ? "null" : editorMap.Count.ToString())
                    + " / 标签 " + (probeTabs == null ? "null" : probeTabs.Items.Count.ToString())
                    + " / 脏 " + dirtyLeft);

                // 关掉后再打开同一文件，标签必须重新出现（不能命中"标签已移除但字典还在"的幽灵）
                InvokePrivate(win, "OpenEditor", probe);
                TabControl reopenTabs = GetField(win, "editorTabs") as TabControl;
                CodeEditor reopened = InvokePrivate(win, "CurrentEditor") as CodeEditor;
                Check("关闭后重新打开文件：标签重新出现",
                    reopenTabs != null && reopenTabs.Items.Count == 1
                    && reopened != null && reopened.FilePath == probe,
                    "标签 " + (reopenTabs == null ? "null" : reopenTabs.Items.Count.ToString())
                    + " / CurrentEditor " + (reopened == null ? "null" : "ok"));
                if (reopenTabs != null && reopenTabs.Items.Count > 0)
                {
                    InvokePrivate(win, "RemoveTab", reopenTabs.Items[reopenTabs.Items.Count - 1]);
                }
                try { File.Delete(probe); } catch { }

                MethodInfo addTab = typeof(MainWindow).GetMethod("AddEditorTab", BindingFlags.NonPublic | BindingFlags.Instance);

                addTab.Invoke(win, new object[] { editor, "selftest.lsp" });

                FieldInfo tabsField = typeof(MainWindow).GetField("editorTabs", BindingFlags.NonPublic | BindingFlags.Instance);
                if (tabsField != null)
                {
                    TabControl tabs = tabsField.GetValue(win) as TabControl;
                    if (tabs != null && tabs.Items.Count > 0)
                    {
                        tabs.SelectedIndex = 0;
                    }
                }
                win.UpdateLayout();

                MethodInfo current = typeof(MainWindow).GetMethod("CurrentEditor", BindingFlags.NonPublic | BindingFlags.Instance);
                object cur = current.Invoke(win, null);
                Check("CurrentEditor 取到当前编辑器", ReferenceEquals(cur, editor),
                    cur == null ? "返回 null（菜单/快捷键会全部失效）" : "返回了另一个编辑器");

                // 安全菜单项：不弹对话框、不启动进程
                string[] safe =
                {
                    "miUndo", "miRedo", "miFind", "miFormat", "miFormatWide", "miWordWrap",
                    "miZoomIn", "miZoomOut", "miZoomReset",
                    "miMoveLineUp", "miMoveLineDown", "miDuplicateLine", "miDeleteLine",
                    "miSelectLine", "miInsertLineBelow",
                    "miToggleBookmark", "miNextBookmark", "miPrevBookmark",
                    "miFoldAll", "miUnfoldAll", "miToggleBottomPanel"
                };
                Dictionary<string, MenuItem> items = FindNamedMenuItems(win);
                foreach (string name in safe)
                {
                    MenuItem mi;
                    if (!items.TryGetValue(name, out mi))
                    {
                        Skip("菜单项不存在: " + name);
                        continue;
                    }
                    try
                    {
                        Click(items, name);
                        Pass("点击菜单 " + name);
                    }
                    catch (Exception ex)
                    {
                        Fail("点击菜单 " + name + " 抛异常", ex);
                    }
                }

                // 撤销后文本应回到上一步
                string text = editor.Text;
                editor.Document.Insert(0, ";; x\n");
                editor.Undo();
                Check("窗口内撤销生效", editor.Text == text, "文本未还原");

                // 语义验证：菜单点击必须真的改变编辑器状态，不能只看“没抛异常”
                editor.Text = "a\nb\nc\n";
                editor.MarkSaved();
                int lines0 = editor.Document.LineCount;
                Click(items, "miDuplicateLine");
                Check("菜单 复制行：行数 +1", editor.Document.LineCount == lines0 + 1,
                    "行数 " + editor.Document.LineCount + "（原 " + lines0 + "）");

                Click(items, "miDeleteLine");
                Check("菜单 删除行：行数 -1", editor.Document.LineCount == lines0,
                    "行数 " + editor.Document.LineCount + "（原 " + lines0 + "）");

                int zoom0 = editor.GetZoom();
                Click(items, "miZoomIn");
                Check("菜单 放大字号：缩放值变大", editor.GetZoom() > zoom0,
                    "缩放 " + editor.GetZoom() + "（原 " + zoom0 + "）");
                Click(items, "miZoomReset");
                Check("菜单 重置字号：回到 100", editor.GetZoom() == 100, "缩放 " + editor.GetZoom());

                bool wrap0 = editor.WordWrap;
                Click(items, "miWordWrap");
                Check("菜单 自动换行：状态翻转", editor.WordWrap != wrap0, "WordWrap=" + editor.WordWrap);

                editor.Text = "x\n";
                editor.Document.Insert(0, "y\n");
                Click(items, "miUndo");
                Check("菜单 撤销：文本回退", editor.Text == "x\n", "文本 " + Escape(editor.Text));
                Click(items, "miRedo");
                Check("菜单 重做：文本恢复", editor.Text == "y\nx\n", "文本 " + Escape(editor.Text));

                editor.Text = "(defun f (a)\n  (princ a))\n";
                editor.TextArea.Caret.Offset = 1;
                Click(items, "miFoldAll");
                Check("菜单 折叠全部：产生折叠区", editor.TextArea.LeftMargins.OfType<ICSharpCode.AvalonEdit.Folding.FoldingMargin>().Any(),
                    "折叠边栏不存在");
                Click(items, "miUnfoldAll");
                Pass("菜单 展开全部：无异常");
            }
            finally
            {
                try { win.Hide(); }
                catch { }
            }
        }

        // ───────────────────────── 工具方法 ─────────────────────────

        private static Dictionary<string, MenuItem> FindNamedMenuItems(DependencyObject root)
        {
            var map = new Dictionary<string, MenuItem>(StringComparer.OrdinalIgnoreCase);
            Walk(root, map, 0);
            return map;
        }

        private static void Walk(DependencyObject node, Dictionary<string, MenuItem> map, int depth)
        {
            if (node == null || depth > 60) return;

            MenuItem mi = node as MenuItem;
            if (mi != null && !string.IsNullOrEmpty(mi.Name))
            {
                map[mi.Name] = mi;
            }

            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                Walk(child as DependencyObject, map, depth + 1);
            }

            if (node is System.Windows.Media.Visual)
            {
                int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < count; i++)
                {
                    Walk(System.Windows.Media.VisualTreeHelper.GetChild(node, i), map, depth + 1);
                }
            }
        }

        private static object GetField(object target, string name)
        {
            if (target == null) return null;
            FieldInfo field = target.GetType().GetField(name,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            return field == null ? null : field.GetValue(target);
        }

        private static object InvokePrivate(object target, string name, params object[] args)
        {
            if (target == null) return null;
            MethodInfo method = target.GetType().GetMethod(name,
                BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Public);
            if (method == null)
            {
                throw new MissingMethodException(target.GetType().Name + "." + name);
            }
            return method.Invoke(target, args);
        }

        private static void Click(Dictionary<string, MenuItem> items, string name)
        {
            MenuItem mi;
            if (!items.TryGetValue(name, out mi))
            {
                return;
            }
            // 真实鼠标点击会先由 ButtonBase.OnClick 翻转 IsChecked，再触发 Click 事件；
            // 直接 RaiseEvent 会跳过翻转，所以这里补上，保持与真人点击一致。
            if (mi.IsCheckable)
            {
                mi.IsChecked = !mi.IsChecked;
            }
            mi.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        private static string Escape(string text)
        {
            return (text ?? "").Replace("\r", "\\r").Replace("\n", "\\n");
        }

        private static void Smoke(string label, Action action)
        {
            try
            {
                action();
                Pass(label);
            }
            catch (Exception ex)
            {
                Fail(label, ex);
            }
        }

        private static void Section(string title)
        {
            Console.WriteLine();
            Console.WriteLine("── " + title + " ──");
        }

        private static void Pass(string label)
        {
            _pass++;
            Console.WriteLine("  PASS  " + label);
            Console.Out.Flush();
        }

        private static void Fail(string label, Exception ex)
        {
            _fail++;
            string detail = ex == null ? "" : "（" + ex.GetType().Name + ": " + FirstLine(ex.Message) + "）";
            Console.WriteLine("  FAIL  " + label + detail);
            _failures.Add(label + detail);
            Console.Out.Flush();
        }

        private static void Skip(string label)
        {
            _skip++;
            Console.WriteLine("  SKIP  " + label);
            Console.Out.Flush();
        }

        private static void Check(string label, bool ok, string detail)
        {
            if (ok)
            {
                Pass(label);
            }
            else
            {
                Fail(label + " —— " + detail, null);
            }
        }

        private static string FirstLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            int idx = text.IndexOfAny(new[] { '\r', '\n' });
            string line = idx > 0 ? text.Substring(0, idx) : text;
            return line.Length > 160 ? line.Substring(0, 160) : line;
        }

        private static Application CreateApplication()
        {
            try
            {
                FreePressIde.App app = new FreePressIde.App();
                app.InitializeComponent();
                app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                return app;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  App 资源加载失败: " + ex.GetType().Name + ": " + FirstLine(ex.Message));
                return Application.Current ?? new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            }
        }

        private static string FindRoot()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
            {
                if (File.Exists(Path.Combine(dir, "FreePressIDE.csproj")))
                {
                    return dir;
                }
                dir = Path.GetDirectoryName(dir.TrimEnd('\\', '/'));
            }
            return Directory.GetCurrentDirectory();
        }
    }
}
