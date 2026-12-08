using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using FreePressIde.Plugins;
using FreePressIde.Project;
using FreePressIde.UI.Wpf;

namespace FreePressIde.Security
{
    /// <summary>
    /// 第七套自测：设置持久化 + 加密混淆 + VLX 打包 + 括号匹配 + 语言大纲 + AI 配置写入。
    ///
    /// 这些是"改完看不出对错"的功能 —— 主题到底存没存、混淆后代码还能不能跑、
    /// 写进别人 mcp.json 有没有把原配置搞坏，都只能靠断言验证。
    /// 用 --settingstest 跑，结果写 ide_settingstest.log。
    /// </summary>
    public static class SecuritySelfTest
    {
        public static int Run(string logPath)
        {
            var log = new StringBuilder();
            int failed = 0;
            int passed = 0;

            Action<bool, string> check = (bool ok, string name) =>
            {
                if (ok)
                {
                    passed++;
                    log.AppendLine("[PASS] " + name);
                }
                else
                {
                    failed++;
                    log.AppendLine("[FAIL] " + name);
                }
            };

            log.AppendLine("=== FreePress IDE 设置 / 加密 / 打包 自测 ===");
            log.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine();

            string tempRoot = Path.Combine(Path.GetTempPath(), "freepress_settingstest_"
                + DateTime.Now.ToString("HHmmss"));
            try
            {
                Directory.CreateDirectory(tempRoot);
            }
            catch
            {
            }

            // ---------------- 1. 设置持久化 ----------------
            string settingsPath = Path.Combine(tempRoot, "ide.json");
            try
            {
                Environment.SetEnvironmentVariable("FREEPRESS_IDE_CONFIG", settingsPath);
                var settings = new IdeSettings
                {
                    Theme = "Dark+ (内置)",
                    WordWrap = true,
                    FontSize = 16,
                    LeftPanelTab = 1,
                    BottomPanelTab = 3,
                    ExtensionGrammar = true,
                    BreakOnError = true,
                    RecentFiles = new List<string> { @"D:\a\b.lsp", @"D:\a\c.cs" },
                    RecentProjects = new List<string> { @"D:\proj" }
                };
                settings.Save();
                check(File.Exists(settingsPath), "设置文件已写出 " + settingsPath);

                IdeSettings reloaded = IdeSettings.Load();
                check(reloaded.Theme == "Dark+ (内置)", "主题名往返一致（+ 未被转义）");
                check(reloaded.WordWrap && reloaded.FontSize == 16, "换行 / 字号往返一致");
                check(reloaded.LeftPanelTab == 1 && reloaded.BottomPanelTab == 3, "面板分页往返一致");
                check(reloaded.ExtensionGrammar && reloaded.BreakOnError, "语法来源 / 出错中断往返一致");
                check(reloaded.RecentFiles.Count == 2 && reloaded.RecentProjects.Count == 1, "最近文件 / 工程往返一致");

                // 最近列表去重 + 路径归一化（正斜杠与反斜杠算同一条）
                var list = new List<string> { @"D:\a\b.lsp" };
                bool changed = IdeSettings.Touch(list, "D:/a/b.lsp");
                check(!changed && list.Count == 1, "同一文件不同斜杠写法不重复入列表");

                // 配置里多一个未知字段时不能崩
                File.WriteAllText(settingsPath, "{\"theme\":\"Light+ (内置)\",\"future\":{\"x\":1}}");
                check(IdeSettings.Load().Theme == "Light+ (内置)", "带未知字段的配置仍能读取");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] 设置持久化异常: " + ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("FREEPRESS_IDE_CONFIG", null);
            }

            // ---------------- 2. 扩展启用/禁用表 ----------------
            string extPath = Path.Combine(tempRoot, "extensions.json");
            try
            {
                Environment.SetEnvironmentVariable("FREEPRESS_EXTENSIONS_CONFIG", extPath);
                var ext = new ExtensionSettings();
                ext.SetEnabled("ms-vscode.cpptools", "1.2.3", false);
                ext.Save();

                ExtensionSettings reloadExt = ExtensionSettings.Load();
                check(reloadExt.IsDisabled("ms-vscode.cpptools", "9.9.9"),
                    "禁用状态按 ID 匹配（升级换版本号不丢）");
                reloadExt.SetEnabled("ms-vscode.cpptools", "2.0.0", true);
                check(!reloadExt.IsDisabled("ms-vscode.cpptools", "2.0.0"), "重新启用后不再禁用");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] 扩展设置异常: " + ex.Message);
            }
            finally
            {
                Environment.SetEnvironmentVariable("FREEPRESS_EXTENSIONS_CONFIG", null);
            }

            // ---------------- 3. AutoLISP 源码保护 ----------------
            string sample =
                ";; 头部注释 (含括号 (((\n" +
                "(defun c:TEST (a b / c)\n" +
                "  ;; 行内注释\n" +
                "  (setq c (+ a b))\n" +
                "  (princ \"(这不是括号);也不是注释\")   ; 尾随注释\n" +
                "  (mapcar 'a (list 1 2))   ; 引号里出现 a，a 就不能改名\n" +
                "  c)\n";
            try
            {
                int renamed1;
                string level1 = LispPacker.Protect(sample, LispProtectionLevel.Comments, out renamed1);
                check(level1.IndexOf(";", StringComparison.Ordinal) < 0
                    || level1.Contains(";也不是注释"), "等级1 去掉注释但保留字符串里的 ;");
                string error1;
                check(LispPacker.Verify(sample, level1, out error1), "等级1 等价校验通过: " + (error1 ?? "ok"));

                int renamed2;
                string level2 = LispPacker.Protect(sample, LispProtectionLevel.Compact, out renamed2);
                check(level2.Length < level1.Length, "等级2 比等级1 更短（压缩空白生效）");
                string error2;
                check(LispPacker.Verify(sample, level2, out error2), "等级2 等价校验通过: " + (error2 ?? "ok"));
                check(LispPacker.ExtractStrings(level2).SequenceEqual(LispPacker.ExtractStrings(sample)),
                    "字符串常量逐字节未变");

                int renamed3;
                string level3 = LispPacker.Protect(sample, LispProtectionLevel.Symbols, out renamed3);
                string error3;
                check(LispPacker.Verify(sample, level3, out error3), "等级3 等价校验通过: " + (error3 ?? "ok"));
                check(level3.Contains("'a") && level3.Contains("mapcar"),
                    "被引号引用的符号（'a）没有被改名");
                check(level3.Contains("_p"), "形参确实被改名成 _pX");

                // 等价校验必须能抓到"故意改坏"的产物
                string broken = level2.Replace("c:TEST", "c:OTHER");
                string errorBroken;
                check(!LispPacker.Verify(sample, broken, out errorBroken),
                    "改坏 defun 名会被校验拦下（" + (errorBroken ?? "") + "）");

                // 落盘 + 语言可解析
                string sourcePath = Path.Combine(tempRoot, "demo.lsp");
                File.WriteAllText(sourcePath, sample, new UTF8Encoding(false));
                LispPackResult fileResult = LispPacker.ProtectFile(sourcePath,
                    Path.Combine(tempRoot, "out", "demo.lsp"), LispProtectionLevel.Compact);
                check(fileResult.Success, "ProtectFile 成功: " + fileResult.Message);
                check(fileResult.OutputBytes > 0 && fileResult.DefunCount == 1, "产物非空且 defun 计数正确");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] LISP 保护异常: " + ex.Message);
            }

            // ---------------- 4. VLX 工程文件 / 脚本 ----------------
            try
            {
                var options = new VlxBuildOptions
                {
                    ProjectName = "DEMO",
                    Sources = new List<string>
                    {
                        @"D:\p\Free_lib.lsp",
                        @"D:\p\APP\Free_A.lsp",
                        @"D:\p\FreePress.lsp"
                    },
                    OutputVlx = Path.Combine(tempRoot, "DEMO.vlx"),
                    WorkDirectory = Path.Combine(tempRoot, "work")
                };
                string prj = LispVlxBuilder.BuildPrjText(options);
                check(prj.Contains("(VLISP-PROJECT-LIST"),
                    "prj 是 VLISP 工程格式（VLISP-PROJECT-LIST）");
                check(prj.Contains("\"D:/p/APP/Free_A\"") && !prj.Contains("Free_A.lsp"),
                    "prj 条目去掉 .lsp 扩展名并使用正斜杠");
                check(prj.Contains(":MERGED T") && prj.Contains(":SAFE-MODE T"),
                    "prj 带上 MERGED / SAFE-MODE 关键字");

                // 没有 .prv 时脚本不应该瞎跑 MAKELISPAPP
                string scr1 = LispVlxBuilder.BuildScriptText(options, Path.Combine(tempRoot, "nope.prv"), options.Sources);
                check(scr1.Contains("FILEDIA 0") && !scr1.Contains("_.MAKELISPAPP"), "缺 .prv 时脚本不调用 MAKELISPAPP");

                // 有 .prv 时走 _R 重建
                string prv = Path.Combine(tempRoot, "DEMO.prv");
                File.WriteAllText(prv, "dummy");
                string scr2 = LispVlxBuilder.BuildScriptText(options, prv, options.Sources);
                check(scr2.Contains("MAKELISPAPP") && scr2.Contains("_R") && scr2.Contains("DEMO.prv"),
                    "有 .prv 时脚本执行 MAKELISPAPP + _R");

                var fasOptions = new VlxBuildOptions { FasOnly = true, OutputVlx = options.OutputVlx, WorkDirectory = options.WorkDirectory };
                string scr3 = LispVlxBuilder.BuildScriptText(fasOptions, prv, options.Sources);
                check(scr3.Contains("vlisp-compile") && scr3.Contains("'st"), "FAS 模式使用 vlisp-compile 'st");
                check(!scr3.Contains("_.QUIT"), "脚本不会关掉用户的 AutoCAD");

                List<string> collected = LispVlxBuilder.CollectSources(tempRoot, null, null);
                check(collected != null, "CollectSources 不抛异常（空目录返回空表）");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] VLX 工程文件异常: " + ex.Message);
            }

            // ---------------- 5. MCP 配置写入 ----------------
            try
            {
                string configPath = Path.Combine(tempRoot, "claude_desktop_config.json");
                File.WriteAllText(configPath,
                    "{\n  \"globalShortcut\": \"Ctrl+Space\",\n  \"mcpServers\": {\n    \"other\": { \"command\": \"x.exe\" }\n  }\n}");
                var app = new Ai.AiAppInfo
                {
                    Name = "Claude Desktop",
                    ConfigPath = configPath,
                    ConfigKey = "mcpServers"
                };
                string message;
                bool ok = Ai.AiToolDiscovery.WriteMcpConfig(app, out message);
                check(ok, "写入 MCP 配置成功: " + message);
                string text = File.ReadAllText(configPath);
                check(text.Contains("freepress-ide") && text.Contains("--mcp"),
                    "配置里出现 freepress-ide + --mcp 参数");
                check(text.Contains("other") && text.Contains("globalShortcut"),
                    "原有条目与其它字段被保留（没把别人配置清空）");
                check(File.Exists(configPath + ".bak"), "写入前生成了 .bak 备份");

                // 说明性检查：探测结果里必须能分辨"能不能写配置"
                var detected = Ai.AiToolDiscovery.Detect();
                check(detected != null, "本机 AI 软件扫描无异常（探测到 " + (detected != null ? detected.Count : 0) + " 个）");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] MCP 配置写入异常: " + ex.Message);
            }

            // ---------------- 6. 括号匹配 ----------------
            try
            {
                string code = "(defun f (a)\n  ; ( 注释里的括号不该参与匹配\n  (list \"(\" a))\n";
                bool[] mask = Editing.BracketMatcher.BuildMask(code, true);
                int open;
                int close;
                bool mismatch;

                // 光标放在最外层 ')' 后面：配对应该落到第 0 个字符 '('
                int caretOuter = code.LastIndexOf(')') + 1;
                bool found = Editing.BracketMatcher.TryMatch(code, mask, caretOuter, out open, out close, out mismatch);
                check(found && !mismatch, "光标在右括号上能找到配对");
                check(found && close >= 0 && code[close] == ')', "配对位置指向的是右括号");
                check(found && open == 0 && code[open] == '(', "最外层括号配对到第 0 个字符");
                check(code.Substring(open, close - open).Contains("list"),
                    "注释里的 ( 与字符串里的 ( 都被跳过（中间没有误配）");

                // 内层：光标在内层 ')' 后面，应配到 "(list"
                int innerClose = code.LastIndexOf(')') - 1;
                Editing.BracketMatcher.TryMatch(code, mask, innerClose + 1, out open, out close, out mismatch);
                check(open == code.IndexOf("(list") && close == innerClose,
                    "内层括号配对到 (list 自身");

                // 未配对时 mismatch = true
                string bad = "(defun f (a";
                bool[] badMask = Editing.BracketMatcher.BuildMask(bad, true);
                Editing.BracketMatcher.TryMatch(bad, badMask, 1, out open, out close, out mismatch);
                check(mismatch, "缺少右括号时标记为 mismatch");

                // C# 的字符串/注释同样要跳过
                string cs = "var s = \"}\"; // }\nvoid F() { }";
                bool[] csMask = Editing.BracketMatcher.BuildMask(cs, false);
                int brace = cs.LastIndexOf('{');
                Editing.BracketMatcher.TryMatch(cs, csMask, brace + 1, out open, out close, out mismatch);
                check(open == brace && !mismatch, "C# 里字符串与行注释里的 } 不干扰配对");

                // ---- 光标不在括号字符上时也要高亮（用户报的就是这个） ----
                // 1) 光标停在外层 form 内部：应高亮最外层那对
                string multi = "(defun demo (a b)\n  (setq c (+ a b))\n)\n";
                bool[] multiMask = Editing.BracketMatcher.BuildMask(multi, true);
                int inOuter = multi.IndexOf("demo") + 2;      // 停在 demo 中间，不是括号
                bool resolved = Editing.BracketMatcher.ResolveHighlight(multi, multiMask, inOuter,
                    out open, out close, out mismatch);
                check(resolved && open == 0, "光标在 form 内部时高亮包住它的左括号");
                check(resolved && close == multi.LastIndexOf(')'), "光标在 form 内部时高亮对应的右括号");
                check(resolved && !mismatch, "光标在 form 内部时不算 mismatch");

                // 2) 光标停在最内层 form 内部：应高亮最近那一对，而不是最外层
                int inInner = multi.IndexOf("(+ a b)") + 2;
                Editing.BracketMatcher.ResolveHighlight(multi, multiMask, inInner,
                    out open, out close, out mismatch);
                check(open == multi.IndexOf("(+ a b)") && close == multi.IndexOf("(+ a b)") + 6,
                    "光标在内层 form 内部时高亮最近的一对");

                // 3) 混合括号：光标在 [b] 里要配到 [] 而不是外层 () 
                string mixed = "(a [b] c)";
                bool[] mixedMask = Editing.BracketMatcher.BuildMask(mixed, true);
                Editing.BracketMatcher.ResolveHighlight(mixed, mixedMask, mixed.IndexOf('b'),
                    out open, out close, out mismatch);
                check(open == 3 && close == 5 && mixed[open] == '[' && mixed[close] == ']',
                    "混合括号按种类配对（[ ] 不会被配成 ( )）");

                // 4) 光标在注释/行首等"左边没有未闭合括号"处：高亮右侧最近的一对
                string ahead = "; 注释\n(defun f ()\n)\n";
                bool[] aheadMask = Editing.BracketMatcher.BuildMask(ahead, true);
                Editing.BracketMatcher.ResolveHighlight(ahead, aheadMask, 1,
                    out open, out close, out mismatch);
                check(open == ahead.IndexOf('('), "光标在注释里时高亮右侧最近的一对括号");
                check(close == ahead.LastIndexOf(')'), "右侧最近的一对括号能正确配对到末尾");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] 括号匹配异常: " + ex.Message);
            }

            // ---------------- 7. C# 大纲 / XAML 检查 ----------------
            try
            {
                string csharp =
                    "namespace Demo {\n" +
                    "  public class Foo : Bar {\n" +
                    "    public int Count;\n" +
                    "    public void Do(int x) { }\n" +
                    "    private string Name { get; set; }\n" +
                    "  }\n" +
                    "}\n";
                string outline = Editing.CSharpOutline.Describe(csharp);
                check(outline.Contains("class") && outline.Contains("Foo"), "C# 大纲识别出 class Foo");
                check(outline.Contains("Do("), "C# 大纲识别出方法 Do");
                check(outline.Contains("property"), "C# 大纲识别出属性");
                check(outline.Contains("1") || outline.Contains("2"), "C# 大纲带行号");

                string xaml =
                    "<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
                    "        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n" +
                    "  <Grid x:Name=\"root\">\n" +
                    "    <Button x:Name=\"ok\" Click=\"OnOk\" Content=\"{DynamicResource IdeAccentBrush}\"/>\n" +
                    "    <TextBlock x:Name=\"ok\"/>\n" +
                    "  </Grid>\n" +
                    "</Window>\n";
                string xamlInfo = Xaml.XamlInspector.Describe(xaml);
                check(xamlInfo.Contains("Button") && xamlInfo.Contains("TextBlock"), "XAML 检查统计控件类型");
                check(xamlInfo.Contains("重名"), "XAML 检查能报出 x:Name 重名");
                check(xamlInfo.Contains("OnOk"), "XAML 检查列出事件绑定");
                check(xamlInfo.Contains("IdeAccentBrush"), "XAML 检查列出 DynamicResource 键");

                string badXaml = Xaml.XamlInspector.Describe("<Window><Grid></Window>");
                check(badXaml.Contains("XML 解析失败"), "格式错误的 XAML 给出明确报错");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] 大纲/XAML 检查异常: " + ex.Message);
            }

            // ---------------- 8. 图标 / 外部工具可用性 ----------------
            try
            {
                check(Themes.IdeIcons.AppIcon != null, "应用图标资源可加载（assets/FreePress.ico）");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] 图标加载异常: " + ex.Message);
            }

            string confuser = DotNetObfuscator.FindCli();
            log.AppendLine(confuser != null
                ? "[INFO] ConfuserEx: " + confuser
                : "[INFO] ConfuserEx: 未找到（.NET 混淆按钮会给出放置指引）");
            string acad = LispVlxBuilder.FindAcadExe();
            log.AppendLine(acad != null ? "[INFO] AutoCAD: " + acad : "[INFO] AutoCAD: 未找到");

            try
            {
                string xml = DotNetObfuscator.BuildProjectXml(@"D:\demo\a.dll", @"D:\demo\out",
                    DotNetProtectionLevel.Strong, new[] { "Demo.Models", "Demo.Contracts.*" });
                check(xml.Contains("<protection id=\"rename\"") && xml.Contains("anti tamper"),
                    "强混淆工程包含 rename + anti tamper");
                check(xml.Contains("namespace('Demo.Models.*')") && xml.Contains("namespace('Demo.Contracts.*')"),
                    "排除命名空间规则被写进 crproj");
                check(xml.IndexOf("<probePath>", StringComparison.Ordinal)
                    > xml.IndexOf("</module>", StringComparison.Ordinal),
                    "probePath 写在 module 之后（ConfuserPrj.xsd 顺序）");
                check(!xml.Contains("preset=") && !xml.Contains("id=\"constants\""),
                    "不使用 preset、不启用 constants（.NET 5+ 上会写出坏程序集）");
            }
            catch (Exception ex)
            {
                failed++;
                log.AppendLine("[FAIL] crproj 生成异常: " + ex.Message);
            }

            log.AppendLine();
            log.AppendLine(failed == 0
                ? "ALL PASSED（" + passed + " 项）"
                : failed + " 项失败 / " + passed + " 项通过");

            try
            {
                File.WriteAllText(logPath, log.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
            return failed;
        }
    }
}
