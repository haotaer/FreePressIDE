using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using System.Windows;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 兼容层自检：不弹窗、不写磁盘，可安全地在命令行执行（FDCLTEST）。
    /// 覆盖：函数注册、DCL 解析、控件树、WPF 构建、odcl 二进制探测。
    /// </summary>
    internal static class FdclSelfTest
    {
        private const string SampleDcl =
            "selftest : dialog { label = \"Fdcl self test\";"
            + "  : row {"
            + "    : edit_box { key = \"txtName\"; label = \"Name\"; edit_width = 16; }"
            + "  }"
            + "  : row {"
            + "    : toggle { key = \"chkOpt\"; label = \"Option\"; value = \"1\"; }"
            + "  }"
            + "  spacer_1;"
            + "  ok_cancel;"
            + "}";

        public static string Run()
        {
            return RunCore(true);
        }

        /// <summary>
        /// 无 CAD 宿主（如命令行 UiPreview.exe selftest）时使用：跳过依赖 ResultBuffer/Lisp 运行时的第 5 步，
        /// 该步骤在 AutoCAD 进程外创建 ResultBuffer 会在释放时触发访问冲突。
        /// </summary>
        public static string RunHeadless()
        {
            return RunCore(false);
        }

        private static string RunCore(bool includeLispArgs)
        {
            var report = new StringBuilder();
            report.AppendLine("=== Fdcl compatibility self test ===");

            // 0) 启动注入链路：垫片文件是否释放、是否真的被 LISP 执行过。
            //    （曾经的故障：启动阶段直接 SendStringToExecute，(load …) 停在命令行里不执行）
            try
            {
                string bootstrap = FdclExtension.BootstrapPath;
                string marker = FdclExtension.LoadedMarkerPath;
                bool hasBootstrap = System.IO.File.Exists(bootstrap);
                bool injected = System.IO.File.Exists(marker);
                report.AppendLine("0) bootstrap: released=" + (hasBootstrap ? "OK" : "MISSING")
                                  + ", injected=" + (injected ? "OK" : "MISSING（执行 FDCLINIT 重试）")
                                  + (injected
                                      ? ", at=" + System.IO.File.GetLastWriteTime(marker).ToString("yyyy-MM-dd HH:mm:ss")
                                      : string.Empty));
            }
            catch (Exception ex)
            {
                report.AppendLine("0) bootstrap: probe failed " + ex.Message);
            }

            // 1) LISP 原语注册
            var names = new List<string>();
            foreach (Type type in typeof(FdclExtension).Assembly.GetTypes())
            {
                MethodInfo[] methods;
                try { methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static); }
                catch { continue; }
                foreach (MethodInfo method in methods)
                {
                    object[] attributes = method.GetCustomAttributes(typeof(LispFunctionAttribute), false);
                    if (attributes.Length == 0) continue;
                    foreach (LispFunctionAttribute attribute in attributes)
                        names.Add(attribute.GlobalName ?? method.Name);
                }
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            report.AppendLine("1) LISP primitives: " + names.Count);
            report.AppendLine("   " + string.Join(", ", names.ToArray()));

            // 2) DCL 解析
            FdclDocument document = FdclUiBuilder.FromDclText(SampleDcl);
            report.AppendLine("2) DCL parse: dialogs=" + document.Dialogs.Count);
            if (document.Dialogs.Count == 0)
            {
                report.AppendLine("   FAILED: DclParser 未解析出 dialog");
                return report.ToString();
            }

            FdclControl dialog = document.Dialogs[0];
            dialog.Name = "SelfTest";
            int tiles = CountTiles(dialog);
            report.AppendLine("   form=" + dialog.Name + ", controls=" + tiles);

            // 3) WPF 构建（不显示）
            try
            {
                var project = new FdclProjectInfo
                {
                    Key = "SelfTest",
                    LoadedPath = "(memory)",
                    RequestedPath = "(memory)",
                    Format = "dcl",
                    Doc = document
                };
                var host = new FdclFormHost
                {
                    ProjectKey = project.Key,
                    FormName = dialog.Name,
                    Dialog = dialog
                };
                FrameworkElement element = FdclUiBuilder.Build(dialog, host);
                report.AppendLine("3) WPF build: OK, mapped tiles=" + host.Tiles.Count
                                  + ", root=" + (element != null ? element.GetType().Name : "null"));
            }
            catch (Exception ex)
            {
                report.AppendLine("3) WPF build: FAILED " + ex.Message);
            }

            // 4) odcl 二进制探测样本
            report.AppendLine("4) odcl binary probe:");
            string sample = @"D:\FreePress\已被.net替代功能\odcl\InitForm.odcl";
            try
            {
                if (System.IO.File.Exists(sample))
                {
                    byte[] head = FdclProjectLoader.ReadHead(sample, 32);
                    report.AppendLine("   " + System.IO.Path.GetFileName(sample) + " -> "
                                      + (OdclBinary.IsOdclContainer(head)
                                          ? OdclBinary.Describe(head)
                                          : "not an ODCL container"));
                    string text, why;
                    bool ok = OdclBinary.TryDecodeToText(sample, out text, out why);
                    report.AppendLine("   decode: " + (ok ? "OK" : "unsupported") + " - " + why);
                }
                else
                {
                    report.AppendLine("   (sample not found, skipped)");
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("   probe failed: " + ex.Message);
            }

            // 5) ODCL 参数/报错语义（抑制弹窗，只验行为）
            report.AppendLine("5) ODCL argument semantics:");
            if (!includeLispArgs)
            {
                report.AppendLine("   skipped (headless: 需在 AutoCAD 进程内执行 FDCLTEST 验证)");
            }
            else
            {
            bool previousSuppress = OdclError.MessagesSuppressed;
            OdclError.MessagesSuppressed = true;
            try
            {
                string chs = OdclError.BuildArgumentText("dcl-Form-Show", 2, ArgFault.TooMany);
                report.AppendLine("   text(CHS): " + chs.Replace("\r\n", "\\n"));
                report.AppendLine("   kind=参数太多 -> " + (chs.Contains("参数太多") ? "OK" : "FAILED"));
                report.AppendLine("   func/arg -> " + (chs.Contains("dcl-Form-Show") && chs.Contains("参数: 2") ? "OK" : "FAILED"));

                report.AppendLine("   str(nil)->empty: " + (CheckString(Tv(LispDataType.Nil), true)));
                report.AppendLine("   int(1.5)->invalid: " + (CheckInt(Tv(LispDataType.Double, 1.5), false)));
                report.AppendLine("   int(2.0)->ok: " + (CheckInt(Tv(LispDataType.Double, 2.0), true)));
                report.AppendLine("   bool(\"X\")->wrongtype: " + (CheckBool(Tv(LispDataType.Text, "X"), false)));
                report.AppendLine("   bool(T)->true: " + (CheckBool(Tv(LispDataType.T_atom), true)));
                report.AppendLine("   outofargs(extra)->too many: " + CheckTooMany());
                report.AppendLine("   path(\"P/F\"): " + CheckPath("P/F", true));
                report.AppendLine("   path(\"P\") single->not enough: " + CheckPath("P", false));
                report.AppendLine("   official function names: " + OdclFunctionTable.Count);
            }
            finally
            {
                OdclError.MessagesSuppressed = previousSuppress;
            }
            }

            // 6) 主题 / 绝对定位 / 动态界面
            report.AppendLine("6) theme & layout:");
            try
            {
                FdclTheme classic = FdclTheme.Classic();
                report.AppendLine("   classic font=" + classic.FontFamily + "/" + classic.FontSize
                                  + " radius=" + classic.Radius
                                  + " (ODCL MS Shell Dlg/10/0) -> "
                                  + (classic.FontFamily == "MS Shell Dlg" && classic.FontSize == 10 && classic.Radius == 0 ? "OK" : "FAILED"));
                report.AppendLine("   themes: light=" + (FdclTheme.Parse("light") != null)
                                  + " dark=" + (FdclTheme.Parse("dark") != null)
                                  + " classic=" + (FdclTheme.Parse("classic") != null));

                var abs = new FdclControl(FdclControlType.Dialog) { Name = "AbsTest", Key = "AbsTest" };
                abs.Set("Title", "abs");
                abs.Set("Width", 300.0);
                abs.Set("Height", 200.0);
                var btn = new FdclControl(FdclControlType.Button) { Name = "ok", Key = "ok" };
                btn.Set("Left", 180.0);
                btn.Set("Top", 150.0);
                btn.Set("Width", 90.0);
                btn.Set("Height", 30.0);
                btn.Set("Label", "确定");
                abs.AddChild(btn);

                var absDoc = new FdclDocument();
                absDoc.Dialogs.Add(abs);
                var absHost = new FdclFormHost { ProjectKey = "AbsTest", FormName = "AbsTest", Dialog = abs };
                FrameworkElement absRoot = FdclUiBuilder.Build(abs, absHost);
                var canvas = FindCanvas(absRoot);
                report.AppendLine("   absolute layout -> root=" + (absRoot != null ? absRoot.GetType().Name : "null")
                                  + (canvas != null ? " (Canvas)" : " (NOT absolute!)"));
                if (canvas != null && canvas.Children.Count > 0)
                {
                    var first = canvas.Children[0] as FrameworkElement;
                    double left = System.Windows.Controls.Canvas.GetLeft(first);
                    double top = System.Windows.Controls.Canvas.GetTop(first);
                    report.AppendLine("   ok button at " + left + "," + top
                                      + " -> " + (Math.Abs(left - 180) < 0.01 && Math.Abs(top - 150) < 0.01 ? "OK" : "FAILED"));
                }

                // 显式颜色：有色无字 → 自动可读；有色有字 → 用指定的
                var ctest = new FdclControl(FdclControlType.Dialog) { Name = "ColorTest", Key = "ColorTest" };
                ctest.Set("Width", 240.0);
                ctest.Set("Height", 120.0);
                var c1 = new FdclControl(FdclControlType.Button) { Name = "c1", Key = "c1" };
                c1.Set("Left", 10.0); c1.Set("Top", 10.0); c1.Set("Width", 100.0); c1.Set("Height", 30.0);
                c1.Set("background", "#000000");
                var c2 = new FdclControl(FdclControlType.Button) { Name = "c2", Key = "c2" };
                c2.Set("Left", 120.0); c2.Set("Top", 10.0); c2.Set("Width", 100.0); c2.Set("Height", 30.0);
                c2.Set("background", "#FFFFFF");
                c2.Set("foreground", "#CC0000");
                var c3 = new FdclControl(FdclControlType.Button) { Name = "c3", Key = "c3" };
                c3.Set("Left", 10.0); c3.Set("Top", 50.0); c3.Set("Width", 100.0); c3.Set("Height", 30.0);
                // 带底色的容器不能把内部控件一起染色
                var c4 = new FdclControl(FdclControlType.GroupBox) { Name = "c4", Key = "c4" };
                c4.Set("Left", 10.0); c4.Set("Top", 90.0); c4.Set("Width", 200.0); c4.Set("Height", 60.0);
                c4.Set("background", "#FF00FF");
                c4.Set("label", "分组");
                var c4b = new FdclControl(FdclControlType.Button) { Name = "c4b", Key = "c4b" };
                c4b.Set("Width", 80.0); c4b.Set("Height", 25.0);
                c4.AddChild(c4b);
                ctest.AddChild(c1);
                ctest.AddChild(c2);
                ctest.AddChild(c3);
                ctest.AddChild(c4);
                var cHost = new FdclFormHost { ProjectKey = "ColorTest", FormName = "ColorTest", Format = "odcl", Dialog = ctest };
                cHost.Theme = FdclDefaults.ThemeFor("odcl");
                FrameworkElement cRoot = FdclUiBuilder.Build(ctest, cHost);
                var cCanvas = FindCanvas(cRoot);
                string cReport = "FAILED";
                if (cCanvas != null && cCanvas.Children.Count >= 3)
                {
                    var e1 = cCanvas.Children[0] as System.Windows.Controls.Control;
                    var e2 = cCanvas.Children[1] as System.Windows.Controls.Control;
                    var e3 = cCanvas.Children[2] as System.Windows.Controls.Control;
                    var fg1 = (e1 != null ? ((System.Windows.Media.SolidColorBrush)e1.Foreground).Color : System.Windows.Media.Colors.Black);
                    var fg2 = (e2 != null ? ((System.Windows.Media.SolidColorBrush)e2.Foreground).Color : System.Windows.Media.Colors.Black);
                    bool autoReadable = Contrast(System.Windows.Media.Colors.Black, fg1) >= 4.5;
                    bool honorsExplicit = fg2.R > 150 && fg2.G < 80;
                    bool themeFallback = e3 != null && e3.Background != null && !(e3.Background is System.Windows.Media.SolidColorBrush && ((System.Windows.Media.SolidColorBrush)e3.Background).Color == System.Windows.Media.Colors.White);
                    var innerButton = cCanvas.Children.Count > 3 ? FindButton(cCanvas.Children[3]) : null;
                    bool noBleed = innerButton != null && !(innerButton.Background is System.Windows.Media.SolidColorBrush
                                   && ((System.Windows.Media.SolidColorBrush)innerButton.Background).Color.R == 0xFF
                                   && ((System.Windows.Media.SolidColorBrush)innerButton.Background).Color.G == 0x00);
                    cReport = "bg#000->text" + Hex(fg1) + "(" + Contrast(System.Windows.Media.Colors.Black, fg1).ToString("0.0") + ":1)"
                              + " bg#FFF+fg#CC0000->text" + Hex(fg2)
                              + " group-NO-bleed=" + (noBleed ? "OK" : "FAILED")
                              + " => " + (autoReadable && honorsExplicit && themeFallback && noBleed ? "OK" : "FAILED");
                }
                report.AppendLine("   explicit colors: " + cReport);

                // 滚动条：必须挂主题样式且滑块用主题边框色（不是系统灰白）
                var sdlg = new FdclControl(FdclControlType.Dialog) { Name = "ScrollTest", Key = "ScrollTest" };
                sdlg.Set("Width", 260.0);
                sdlg.Set("Height", 150.0);
                var lb = new FdclControl(FdclControlType.ListBox) { Name = "lb", Key = "lb" };
                lb.Set("Left", 10.0); lb.Set("Top", 10.0); lb.Set("Width", 200.0); lb.Set("Height", 100.0);
                var sbText = new StringBuilder();
                for (int i = 1; i <= 60; i++) sbText.Append("项目 ").Append(i).Append('\n');
                lb.Set("List", sbText.ToString());
                sdlg.AddChild(lb);
                var sHost = new FdclFormHost { ProjectKey = "ScrollTest", FormName = "ScrollTest", Format = "odcl", Dialog = sdlg };
                sHost.Theme = FdclDefaults.ThemeFor("odcl");
                FrameworkElement sRoot = FdclUiBuilder.Build(sdlg, sHost);
                sRoot.Measure(new Size(260, 150));
                sRoot.Arrange(new Rect(0, 0, 260, 150));
                sRoot.UpdateLayout();
                var scrollBar = FindScrollBar(sRoot);
                string scrollReport;
                if (scrollBar == null)
                {
                    scrollReport = "FAILED (no scrollbar)";
                }
                else
                {
                    var thumb = FindThumb(scrollBar);
                    var thumbBrush = thumb != null ? thumb.Background as System.Windows.Media.SolidColorBrush : null;
                    bool ok = scrollBar.Style != null && thumbBrush != null
                              && thumbBrush.Color == sHost.Theme.MutedForeground;
                    scrollReport = "style=" + (scrollBar.Style != null)
                                   + " thumb=" + (thumbBrush != null ? Hex(thumbBrush.Color) : "-")
                                   + " themeThumb=" + Hex(sHost.Theme.MutedForeground)
                                   + " -> " + (ok ? "OK" : "FAILED");
                }
                report.AppendLine("   scrollbar: " + scrollReport);
                try
                {
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(260, 150, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(sRoot);
                    var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    string png = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fdcl_scrollbar.png");
                    using (System.IO.Stream stream = System.IO.File.Create(png)) encoder.Save(stream);
                    report.AppendLine("   scrollbar png: " + png);
                }
                catch { }
                FdclTheme sharedProbe = FdclDefaults.ThemeFor("odcl");
                report.AppendLine("   theme styles: " + string.Join(",", sharedProbe.StyleKeys)
                                  + (string.IsNullOrEmpty(sharedProbe.StyleError) ? " -> OK" : " -> ERROR " + sharedProbe.StyleError));

                report.AppendLine("   dynamic api: ui-new=" + (HasLisp("fdcl:ui-new"))
                                  + " ui-add=" + (HasLisp("fdcl:ui-add"))
                                  + " ui-show=" + (HasLisp("fdcl:ui-show"))
                                  + " ui-on=" + (HasLisp("fdcl:ui-on"))
                                  + " ui-theme=" + (HasLisp("fdcl:ui-theme")));

                report.AppendLine("   defaults(专有参数缺省): corner_radius=" + FdclDefaults.GetReal("corner_radius", -99)
                                  + " variant=" + FdclDefaults.GetText("variant")
                                  + " gap=" + FdclDefaults.GetReal("gap", -99)
                                  + " resizable=" + FdclDefaults.GetText("resizable"));
                FdclTheme legacy = FdclDefaults.ThemeFor("dcl");
                FdclTheme modern = FdclDefaults.ThemeFor("fdcl");
                FdclTheme odcl = FdclDefaults.ThemeFor("odcl");
                report.AppendLine("   theme by format: dcl->" + legacy.Name + " fdcl->" + modern.Name
                                  + " odcl->" + (odcl != null ? odcl.Name : "null")
                                  + " -> " + (legacy.Name == "Classic" && modern.Name != "Classic"
                                              && odcl != null && odcl.Name.StartsWith("Shared:") ? "OK" : "FAILED"));
                report.AppendLine("   theme source: " + FdclSharedTheme.Describe());
                report.AppendLine("   odcl theme colors: bg=" + (odcl != null ? Hex(odcl.Background) : "-")
                                  + " fg=" + (odcl != null ? Hex(odcl.Foreground) : "-")
                                  + " button=" + (odcl != null ? Hex(odcl.ButtonFill) + "/" + Hex(odcl.ButtonText) : "-")
                                  + " contrast(bg,fg)=" + (odcl != null ? Contrast(odcl.Background, odcl.Foreground).ToString("0.0") : "-"));
                report.AppendLine("   data api: ui-items=" + (HasLisp("fdcl:ui-items"))
                                  + " ui-grid=" + (HasLisp("fdcl:ui-grid"))
                                  + " ui-tree=" + (HasLisp("fdcl:ui-tree"))
                                  + " ui-progress=" + (HasLisp("fdcl:ui-progress"))
                                  + " ui-input=" + (HasLisp("fdcl:ui-input"))
                                  + " ui-toast=" + (HasLisp("fdcl:ui-toast"))
                                  + " ui-key=" + (HasLisp("fdcl:ui-key"))
                                  + " ui-defaults=" + (HasLisp("fdcl:ui-defaults")));
            }
            catch (Exception ex)
            {
                report.AppendLine("6) FAILED " + ex.Message);
            }

            // 7) 运行时 dcl-* 函数表覆盖度（884 个运行时名覆盖官方 877 个 dcl-*：
            //    含 320 个 Control-Get/Set<Prop> 属性访问器 + 34 个顶层全局函数 dcl-MessageBox 等）
            report.AppendLine("7) dcl coverage:");
            try
            {
                const int Expected = 884;
                int total = OdclFunctionTable.Count;
                string shims = FdclExtension.BuildDclShims();
                var covered = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(shims, "\\(defun dcl-([^\\s\\)]+) \\("))
                {
                    covered.Add(m.Groups[1].Value);
                }
                int generated = covered.Count;
                int baseline = FdclExtension.BootstrapDclNames().Length;
                int native = FdclExtension.NativeDclNames().Length;
                foreach (string name in FdclExtension.BootstrapDclNames()) covered.Add(name);
                foreach (string name in FdclExtension.NativeDclNames()) covered.Add(name);
                report.AppendLine("   table=" + total + "/" + Expected + " -> " + (total == Expected ? "OK" : "FAILED"));
                report.AppendLine("   shim=" + generated + " baseline(LISP)=" + baseline + " native(.NET)=" + native);
                int inTable = 0;
                foreach (string name in OdclFunctionTable.Names)
                {
                    if (covered.Contains(name)) inTable++;
                }
                report.AppendLine("   covered=" + inTable + "/" + total + " -> " + (inTable == total ? "OK" : "FAILED"));
                report.AppendLine("   entry fdcl:dcl=" + (HasLisp("fdcl:dcl")));
                var missing = new List<string>();
                foreach (string name in OdclFunctionTable.Names)
                {
                    if (!covered.Contains(name)) missing.Add(name);
                }
                report.AppendLine("   missing entry: " + (missing.Count == 0 ? "none -> OK" : string.Join(",", missing.ToArray())));
                int unsupported = 0;
                foreach (string name in DclCompatApi.UnsupportedNames) unsupported++;
                report.AppendLine("   unsupported hits so far=" + unsupported);
                int fdclAliases = 0;
                foreach (string line in FdclExtension.BuildFdclShims().Split('\n'))
                {
                    if (line.StartsWith("(defun fdcl-", StringComparison.Ordinal)) fdclAliases++;
                }
                report.AppendLine("   fdcl-* aliases=" + fdclAliases + "（官方 " + total + " + 额外手写名） -> "
                                  + (fdclAliases >= total ? "OK" : "FAILED"));
            }
            catch (Exception ex)
            {
                report.AppendLine("7) FAILED " + ex.Message);
            }

            // 8) 真实 .odcl 二进制解析（用用户在用的界面文件回归）
            report.AppendLine("8) odcl binary parse:");
            try
            {
                const string dir = @"D:\FreePress\ODCL";
                if (!System.IO.Directory.Exists(dir))
                {
                    report.AppendLine("   skip: " + dir + " 不存在");
                }
                else
                {
                    int ok = 0, fail = 0, controls = 0;
                    foreach (string file in System.IO.Directory.GetFiles(dir, "*.odcl"))
                    {
                        OdclArchiveReader.Project project;
                        string why;
                        if (OdclArchiveReader.TryRead(file, out project, out why)
                            && project != null && project.Forms.Count > 0)
                        {
                            FdclDocument doc = OdclArchiveReader.ToDocument(project, file);
                            int n = doc.Dialogs.Count > 0 ? doc.Dialogs[0].Children.Count : 0;
                            controls += n;
                            ok++;
                            report.AppendLine("   " + System.IO.Path.GetFileName(file) + " -> " + doc.Dialogs.Count + " form, "
                                              + n + " controls, " + why);
                        }
                        else
                        {
                            fail++;
                            report.AppendLine("   " + System.IO.Path.GetFileName(file) + " -> FAILED " + why);
                        }
                    }
                    report.AppendLine("   parsed=" + ok + " failed=" + fail + " controls=" + controls
                                      + " -> " + (fail == 0 && ok > 0 ? "OK" : "FAILED"));
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("8) FAILED " + ex.Message);
            }

            // 9) 项目图片表 + 标题栏图标（属性 135 TitleBarIcon）
            report.AppendLine("9) odcl pictures / titlebar icon:");
            try
            {
                const string picDir = @"D:\FreePress\ODCL";
                if (!System.IO.Directory.Exists(picDir))
                {
                    report.AppendLine("   skip: " + picDir + " 不存在");
                }
                else
                {
                    int totalPics = 0, usable = 0, formsWithIcon = 0, files = 0;
                    foreach (string file in System.IO.Directory.GetFiles(picDir, "*.odcl"))
                    {
                        files++;
                        OdclArchiveReader.Project project;
                        string why;
                        if (!OdclArchiveReader.TryRead(file, out project, out why) || project == null) continue;
                        totalPics += project.Pictures.Count;
                        foreach (OdclPictures.Picture pic in project.Pictures.Values)
                            if (pic.Usable) usable++;
                        foreach (OdclArchiveReader.Node form in project.Forms)
                        {
                            foreach (OdclArchiveReader.Node child in form.Children)
                            {
                                if (child.TypeId == 1 && child.IconId >= 0) formsWithIcon++;
                            }
                        }
                        report.AppendLine("   " + System.IO.Path.GetFileName(file) + " pictures=" + project.Pictures.Count
                                          + " declared=" + project.PictureCount
                                          + (project.PictureWarnings.Count > 0 ? " warn=" + project.PictureWarnings.Count : ""));
                    }
                    report.AppendLine("   files=" + files + " pictures=" + totalPics + " usable=" + usable
                                      + " formsWithIcon135=" + formsWithIcon);
                    report.AppendLine("   picture decode -> " + (totalPics == 0 || usable > 0 ? "OK" : "FAILED"));

                    // 属性 135 的落点：图片可用 → 表单 IconFile 非空 → SetWindowIcon 成功
                    string iconProbe = null;
                    foreach (string file in System.IO.Directory.GetFiles(picDir, "*.odcl"))
                    {
                        OdclArchiveReader.Project project;
                        string why;
                        if (!OdclArchiveReader.TryRead(file, out project, out why) || project == null) continue;
                        if (project.Pictures.Count == 0) continue;
                        FdclDocument doc = OdclArchiveReader.ToDocument(project, file);
                        foreach (FdclControl dialogProbe in doc.Dialogs)
                        {
                            string path = dialogProbe.GetText("IconFile");
                            if (string.IsNullOrEmpty(path))
                            {
                                // 样例项目都没设 135，这里直接把第一张图片当作表单图标来验证显示链路
                                foreach (OdclPictures.Picture pic in project.Pictures.Values)
                                {
                                    if (!pic.Usable) continue;
                                    path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fdcl_selftest_icon.png");
                                    System.IO.File.WriteAllBytes(path, pic.Png);
                                    break;
                                }
                            }
                            if (!string.IsNullOrEmpty(path)) { iconProbe = path; break; }
                        }
                        if (iconProbe != null) break;
                    }
                    if (iconProbe != null)
                    {
                        var win = new Window();
                        bool applied = FdclFormHost.SetWindowIcon(win, iconProbe);
                        report.AppendLine("   SetWindowIcon(" + System.IO.Path.GetFileName(iconProbe) + ")=" + applied
                                          + " Window.Icon=" + (win.Icon == null ? "null" : win.Icon.Width + "x" + win.Icon.Height)
                                          + " -> " + (applied && win.Icon != null ? "OK" : "FAILED"));
                    }
                    else
                    {
                        report.AppendLine("   no picture available for icon probe");
                    }
                }
                report.AppendLine("   LISP: (fdcl-Form-SetIcon \"Proj/Form\" \"x.ico\") / (fdcl:form-seticon ...)");
            }
            catch (Exception ex)
            {
                report.AppendLine("9) FAILED " + ex.Message);
            }

            // 10) 内嵌项目数据：导出→base64→导入→SaveAs→再解析
            report.AppendLine("10) project import/export (embedded project data):");
            try
            {
                const string dir10 = @"D:\FreePress\ODCL";
                string sample10 = System.IO.Directory.Exists(dir10)
                    ? (System.IO.Directory.GetFiles(dir10, "*.odcl").Length > 0
                        ? System.IO.Directory.GetFiles(dir10, "*.odcl")[0] : null)
                    : null;
                if (sample10 == null)
                {
                    report.AppendLine("   skip: 没有样本 .odcl");
                }
                else
                {
                    byte[] all = System.IO.File.ReadAllBytes(sample10);
                    byte[] payload;
                    string why10;
                    bool dec = OdclBinary.TryDecodePayload(all, out payload, out why10);
                    report.AppendLine("   decode(" + System.IO.Path.GetFileName(sample10) + ")=" + dec
                                      + " payload=" + (payload == null ? 0 : payload.Length));
                    byte[] container;
                    bool enc = OdclBinary.TryEncodeContainer(payload, out container, out why10);
                    report.AppendLine("   encode container=" + enc + " size=" + (container == null ? 0 : container.Length));
                    if (enc)
                    {
                        OdclArchiveReader.Project round;
                        string whyR;
                        bool okR = OdclArchiveReader.TryReadPayload(
                            DecodeAgain(container, out whyR), out round, out whyR);
                        report.AppendLine("   re-read=" + okR + " forms=" + (round == null ? 0 : round.Forms.Count)
                                          + " -> " + (okR && round != null && round.Forms.Count > 0 ? "OK" : "FAILED"));
                    }
                    string b64 = Convert.ToBase64String(payload);
                    byte[] back = Convert.FromBase64String(b64);
                    string err;
                    FdclProjectInfo imported = FdclProjectLoader.LoadFromBytes(back, "SelfTestIO", "import-base64", out err);
                    report.AppendLine("   import(base64 " + b64.Length + " chars)=" + (imported != null)
                                      + (imported == null ? " " + err
                                          : " key=" + imported.Key + " dialogs=" + imported.Doc.Dialogs.Count
                                            + " pictures=" + imported.Pictures.Count
                                            + " format=" + imported.Format));
                }
            }
            catch (Exception ex)
            {
                report.AppendLine("10) FAILED " + ex.Message);
            }

            // 11) 事件覆盖：宿主实际派发的事件 vs 真实 odcl 里配置的事件
            report.AppendLine("11) control events vs lisp callbacks:");
            report.AppendLine("   dispatched: form #OnInitialize/#OnClose/#OnCancelClose(通知)/"
                              + "#OnSize/#OnMove/#OnMouse*/#OnKey*/#OnSetFocus/#OnKillFocus/"
                              + "#OnScrolled/#OnPaint/#OnTimer, "
                              + "button #OnClicked/#OnOptionsApply/#OnOptionsCancel/#OnOptionsOk, "
                              + "check/radio #OnClicked, combo/list #OnSelChanged, "
                              + "list #OnDblClicked, textbox #OnEditChanged/#OnReturnPressed, "
                              + "slider #OnChanged/#OnScroll, grid #OnSelChanged/#OnDblClicked/#OnButtonClicked, "
                              + "listview #OnColumnClick, tree #OnNodeClicked/#OnItemExpanded, "
                              + "splitter #OnSplitterMove, drag&drop #OnDragnDropBegin/#OnDragnDropFromControl/"
                              + "#OnDragnDropFromOther/#OnDragnDropToAutoCAD");
            report.AppendLine("   callback form: c:<ProjectKey>/<Form>[/<Tile>]#On<Event>, 由 fdcl:_ev 派发到 LISP");
            report.AppendLine("   note: ToAutoCAD 为拖放通知，写图元仍需 LISP 处理；OnCancelClose 为通知，"
                              + "需要同步取消请设置 FdclFormHost.CloseGuard");

            // 12) 键位绑定：任意键盘键 / 修饰组合 / 鼠标中键侧键滚轮 / 双击
            report.AppendLine("12) key bindings (keyboard + mouse):");
            try
            {
                int pass = 0, total = 0;
                Func<string, FdclKeyBinding.Binding> P = delegate(string spec)
                {
                    FdclKeyBinding.Binding b;
                    string why;
                    if (!FdclKeyBinding.TryParse(spec, out b, out why))
                    {
                        report.AppendLine("   parse(" + spec + ") FAILED " + why);
                        return null;
                    }
                    return b;
                };
                Action<string, bool> A = delegate(string label, bool ok)
                {
                    total++;
                    if (ok) pass++;
                    else report.AppendLine("   " + label + " -> FAILED");
                };

                A("escape", FdclKeyBinding.Matches(P("escape"), System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None));
                A("esc+ctrl 不误触", !FdclKeyBinding.Matches(P("escape"), System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.Control));
                A("ctrl+s", FdclKeyBinding.Matches(P("ctrl+s"), System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.Control));
                A("ctrl+s 无修饰不触发", !FdclKeyBinding.Matches(P("ctrl+s"), System.Windows.Input.Key.S, System.Windows.Input.ModifierKeys.None));
                A("alt+shift+f5", FdclKeyBinding.Matches(P("alt+shift+f5"), System.Windows.Input.Key.F5,
                    System.Windows.Input.ModifierKeys.Alt | System.Windows.Input.ModifierKeys.Shift));
                A("f12", FdclKeyBinding.Matches(P("f12"), System.Windows.Input.Key.F12, System.Windows.Input.ModifierKeys.None));
                A("0 兼容小键盘", FdclKeyBinding.Matches(P("0"), System.Windows.Input.Key.NumPad0, System.Windows.Input.ModifierKeys.None));
                A("pageup", FdclKeyBinding.Matches(P("pageup"), System.Windows.Input.Key.PageUp, System.Windows.Input.ModifierKeys.None));
                A("中键", FdclKeyBinding.MatchesMouse(P("中键"), System.Windows.Input.MouseButton.Middle, 1, System.Windows.Input.ModifierKeys.None));
                A("mmb 不认左键", !FdclKeyBinding.MatchesMouse(P("mmb"), System.Windows.Input.MouseButton.Left, 1, System.Windows.Input.ModifierKeys.None));
                A("x1 侧键", FdclKeyBinding.MatchesMouse(P("x1"), System.Windows.Input.MouseButton.XButton1, 1, System.Windows.Input.ModifierKeys.None));
                A("shift+rmb", FdclKeyBinding.MatchesMouse(P("shift+rmb"), System.Windows.Input.MouseButton.Right, 1, System.Windows.Input.ModifierKeys.Shift));
                A("dblclick", FdclKeyBinding.MatchesMouse(P("dblclick"), System.Windows.Input.MouseButton.Left, 2, System.Windows.Input.ModifierKeys.None));
                A("dblclick 单击不触发", !FdclKeyBinding.MatchesMouse(P("dblclick"), System.Windows.Input.MouseButton.Left, 1, System.Windows.Input.ModifierKeys.None));
                A("wheelup", FdclKeyBinding.MatchesWheel(P("wheelup"), 120, System.Windows.Input.ModifierKeys.None));
                A("wheeldown", FdclKeyBinding.MatchesWheel(P("wheeldown"), -120, System.Windows.Input.ModifierKeys.None));
                { FdclKeyBinding.Binding bad; A("非法键名被拒", !FdclKeyBinding.TryParse("nosuchkey", out bad)); }

                FdclControl probe = new FdclControl(FdclControlType.TextBox);
                probe.Set("EventOnMouseMove", "c:P/F/T#OnMouseMove");
                A("事件模型 OnMouseMove", FdclUiBuilder.HasEvent(probe, "OnMouseMove"));
                A("未配置事件不挂", !FdclUiBuilder.HasEvent(probe, "OnMouseEntered"));

                List<string> problems;
                List<FdclKeyBinding.Binding> pairs = FdclKeyBinding.ParsePairs(
                    "escape=cancel;mmb=ok;ctrl+s=save;f5=refresh;dblclick=edit;中键=ok2", out problems);
                A("多条解析 6 条", pairs.Count == 6 && problems.Count == 0);
                A("第一条 escape→cancel",
                    pairs.Count > 0 && pairs[0].Spec == "escape" && pairs[0].TileKey == "cancel");
                A("第三条 ctrl+s→save",
                    pairs.Count > 2 && pairs[2].Spec == "ctrl+s" && pairs[2].TileKey == "save");

                report.AppendLine("   parsed " + pass + "/" + total + " -> " + (pass == total ? "OK" : "FAILED"));
                report.AppendLine("   forms: shortcuts/keys/keymap/hotkeys/accelerators 同义；"
                                  + "运行期 fdcl-Form-BindKey / fdcl:ui-key 任意组 键=控件");
                report.AppendLine("   text-input 保护: 焦点在文本框时可打字键(字母/数字/空格/退格)不抢，ctrl/alt 组合仍生效");
            }
            catch (Exception ex)
            {
                report.AppendLine("12) FAILED " + ex.Message);
            }

            // 13) 自启动安装：注册表项四值 + 两条路径
            report.AppendLine("13) self-install (startup suite + support paths):");
            string proc = "";
            try { proc = System.Diagnostics.Process.GetCurrentProcess().ProcessName ?? ""; } catch { }
            bool inCad = proc.IndexOf("acad", StringComparison.OrdinalIgnoreCase) >= 0
                         || proc.IndexOf("zwcad", StringComparison.OrdinalIgnoreCase) >= 0
                         || proc.IndexOf("gcad", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!inCad)
            {
                report.AppendLine("   skip：非 CAD 进程（" + proc + "），注册表与 Preferences 需宿主");
            }
            else
            {
                try
                {
                    report.AppendLine("   registry: " + FdclInstaller.DescribeRegistry());
                    report.AppendLine("   support:  " + FdclInstaller.DescribeSupportPath());
                    report.AppendLine("   trusted:  " + FdclInstaller.DescribeTrustedPaths());
                    FdclInstaller.Status st = FdclInstaller.Query();
                    report.AppendLine("   installed=" + st.Registered.ToString().ToLowerInvariant()
                                      + "  loaderMatches=" + st.LoaderMatches.ToString().ToLowerInvariant()
                                      + "  pathsReady=" + FdclInstaller.PathsReady().ToString().ToLowerInvariant());
                }
                catch (Exception ex)
                {
                    report.AppendLine("13) FAILED " + ex.Message);
                }
            }

            // 14) FDB1 二进制 / 加密 / 内嵌 base64（IDE 打包 → CAD 读取）
            try
            {
                string fdclJson = "{\"sourcePath\":\"\",\"dialogs\":[{\"type\":\"Dialog\",\"key\":\"fdb\","
                    + "\"name\":\"FdbSelfTest\",\"properties\":[{\"name\":\"Width\",\"value\":\"300\",\"category\":\"布局\"}],"
                    + "\"children\":[{\"type\":\"TextBox\",\"key\":\"txt\",\"name\":\"输入\","
                    + "\"properties\":[{\"name\":\"Value\",\"value\":\"abc\",\"category\":\"常用\"}],\"children\":[]}]}]}";
                byte[] fdb = FdclBinary.Compile(fdclJson, "pw", true);
                string round, why;
                bool binaryOk = FdclBinary.TryRead(fdb, "pw", out round, out why);
                bool rejected = !FdclBinary.TryRead(fdb, "bad", out round, out why);
                report.AppendLine("14) FDB1 binary: " + (binaryOk ? "read OK" : "FAILED " + why)
                                  + ", wrong password rejected=" + rejected.ToString().ToLowerInvariant());

                string loadError;
                string oldKey = Environment.GetEnvironmentVariable(FdclBinary.PasswordEnvironmentVariable);
                FdclProjectInfo binInfo = null;
                Environment.SetEnvironmentVariable(FdclBinary.PasswordEnvironmentVariable, "pw");
                try
                {
                    binInfo = FdclProjectLoader.LoadFromBytes(fdb, "FdbSelfTest", "(binary)", out loadError);
                }
                finally
                {
                    Environment.SetEnvironmentVariable(FdclBinary.PasswordEnvironmentVariable, oldKey);
                }
                report.AppendLine("   runtime loader: " + (binInfo != null && binInfo.Doc.Dialogs.Count == 1
                    ? "OK, form=" + binInfo.Doc.Dialogs[0].Name
                    : "FAILED " + loadError));

                string base64 = Convert.ToBase64String(fdb);
                byte[] decoded = Convert.FromBase64String(base64);
                report.AppendLine("   embedded base64: " + (decoded.Length == fdb.Length ? "OK" : "FAILED"));
            }
            catch (Exception ex)
            {
                report.AppendLine("14) FDB1 FAILED " + ex.Message);
            }

            // 15) 内嵌 FDCL 的进程内缓存：同样的字节第二次不再写临时文件
            try
            {
                byte[] cacheBytes = FdclBinary.Compile("{\"dialogs\":[]}", string.Empty, false);
                bool reused1, reused2;
                string p1 = FdclLispApi.ResolveEmbedFile(cacheBytes, "cachetest", out reused1);
                DateTime t1 = System.IO.File.GetLastWriteTimeUtc(p1);
                System.Threading.Thread.Sleep(30);
                string p2 = FdclLispApi.ResolveEmbedFile(cacheBytes, "cachetest", out reused2);
                bool same = p1 == p2 && System.IO.File.Exists(p2) && reused2 && !reused1
                            && System.IO.File.GetLastWriteTimeUtc(p2) == t1;
                report.AppendLine("15) embed cache: " + (same ? "OK (second load reused " + p2 + ")" : "FAILED"));
            }
            catch (Exception ex)
            {
                report.AppendLine("15) embed cache FAILED " + ex.Message);
            }

            // 16) 许可证段：到期/机器绑定/签名
            try
            {
                string machine = FdclBinary.CurrentMachineId();
                var license = new FdclLicense { ExpiresUtc = DateTime.UtcNow.AddDays(1), MachineId = machine };
                byte[] licensed = FdclBinary.Compile("{\"dialogs\":[]}", "pw", true, license);
                string text;
                FdclLicense read;
                string why;
                bool ok = FdclBinary.TryRead(licensed, "pw", out text, out read, out why);
                bool wrongMachine = !FdclBinary.TryRead(licensed,
                    new FdclReadOptions { Password = "pw", MachineId = "OTHER" }, out text, out read, out why);
                byte[] expired = FdclBinary.Compile("{\"dialogs\":[]}", "pw", true,
                    new FdclLicense { ExpiresUtc = DateTime.UtcNow.AddDays(-1), MachineId = machine });
                bool expiredRejected = !FdclBinary.TryRead(expired, "pw", out text, out read, out why);
                report.AppendLine("16) license: " + (ok && read != null && wrongMachine && expiredRejected
                    ? "OK, machine=" + machine
                    : "FAILED ok=" + ok + " wrongMachineRejected=" + wrongMachine + " expiredRejected=" + expiredRejected));
            }
            catch (Exception ex)
            {
                report.AppendLine("16) license FAILED " + ex.Message);
            }

            // 17) 独立界面宿主（FreeFdclHost）的属性设置：ui-set 走宿主 IPC 后的同一实现
            try
            {
                var pdlg = new FdclControl(FdclControlType.Dialog) { Name = "PropTest", Key = "PropTest" };
                pdlg.Set("Width", 260.0);
                pdlg.Set("Height", 160.0);
                var txt = new FdclControl(FdclControlType.TextBox) { Name = "txt", Key = "txt" };
                txt.Set("Left", 10.0); txt.Set("Top", 10.0); txt.Set("Width", 160.0); txt.Set("Height", 24.0);
                pdlg.AddChild(txt);
                var pd = new FdclDocument();
                pd.Dialogs.Add(pdlg);
                var ph = new FdclFormHost { ProjectKey = "PropTest", FormName = "PropTest", Dialog = pdlg };
                FdclUiBuilder.Build(pdlg, ph);

                System.Windows.FrameworkElement txtEl = ph.Tile("txt");
                var txtCtrl = txtEl as System.Windows.Controls.Control;
                bool valueOk = ph.SetProperty("txt", "value", "abc") && txtEl is System.Windows.Controls.TextBox
                               && ((System.Windows.Controls.TextBox)txtEl).Text == "abc";
                bool enabledOk = ph.SetProperty("txt", "enabled", "0") && !ph.IsTileEnabled("txt")
                                 && ph.SetProperty("txt", "enabled", "1") && ph.IsTileEnabled("txt");
                bool visibleOk = ph.SetProperty("txt", "visible", "0") && !ph.IsTileVisible("txt")
                                 && ph.SetProperty("txt", "visible", "1") && ph.IsTileVisible("txt");
                bool fgOk = ph.SetProperty("txt", "foreground", "#FF0000") && txtCtrl != null
                            && txtCtrl.Foreground is System.Windows.Media.SolidColorBrush
                            && ((System.Windows.Media.SolidColorBrush)txtCtrl.Foreground).Color == System.Windows.Media.Colors.Red;
                bool fontOk = ph.SetProperty("txt", "fontsize", "14") && txtCtrl != null
                              && Math.Abs(txtCtrl.FontSize - 14) < 0.01;
                bool tipOk = ph.SetProperty("txt", "tooltip", "提示")
                             && string.Equals(System.Windows.Controls.ToolTipService.GetToolTip(txtEl) as string, "提示");
                bool unknownRejected = !ph.SetProperty("txt", "no_such_prop", "1");
                bool missingRejected = !ph.SetProperty("nope", "enabled", "1");
                bool allOk = txtEl != null && valueOk && enabledOk && visibleOk && fgOk && fontOk && tipOk
                             && unknownRejected && missingRejected;
                report.AppendLine("17) host ui-set: " + (allOk ? "OK" : "FAILED")
                                  + " (value=" + valueOk + " enabled=" + enabledOk + " visible=" + visibleOk
                                  + " fg=" + fgOk + " font=" + fontOk + " tooltip=" + tipOk
                                  + " unknown-rejected=" + unknownRejected + " missing-rejected=" + missingRejected + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("17) host ui-set FAILED " + ex.Message);
            }

            // 18) 动态界面状态层：快照/回填、值文件往返、窗口几何解析
            try
            {
                var dlg18 = new FdclControl(FdclControlType.Dialog) { Name = "StateTest", Key = "StateTest" };
                dlg18.Set("Width", 300.0);
                dlg18.Set("Height", 180.0);
                var t18 = new FdclControl(FdclControlType.TextBox) { Name = "txt", Key = "txt" };
                t18.Set("Left", 10.0); t18.Set("Top", 10.0); t18.Set("Width", 160.0); t18.Set("Height", 24.0);
                t18.Set("Value", "初始");
                dlg18.AddChild(t18);
                var c18 = new FdclControl(FdclControlType.CheckBox) { Name = "chk", Key = "chk" };
                c18.Set("Left", 10.0); c18.Set("Top", 44.0); c18.Set("Width", 120.0); c18.Set("Height", 24.0);
                dlg18.AddChild(c18);
                var r18 = new FdclControl(FdclControlType.RichTextBox) { Name = "rch", Key = "rch" };
                r18.Set("Left", 10.0); r18.Set("Top", 74.0); r18.Set("Width", 160.0); r18.Set("Height", 60.0);
                dlg18.AddChild(r18);
                var l18 = new FdclControl(FdclControlType.Label) { Name = "lbl", Key = "lbl" };
                l18.Set("Label", "标签");
                dlg18.AddChild(l18);

                var h18 = new FdclFormHost { ProjectKey = "StateTest", FormName = "StateTest", Dialog = dlg18 };
                FdclUiBuilder.Build(dlg18, h18);

                h18.SetProperty("txt", "value", "第一行\n第二行\\尾");
                h18.SetProperty("chk", "value", "1");
                h18.SetProperty("rch", "value", "富文本");

                List<KeyValuePair<string, string>> snap = FdclUiApi.SnapshotHost(h18);
                Func<string, string> pick = delegate(string k)
                {
                    foreach (KeyValuePair<string, string> p in snap)
                        if (string.Equals(p.Key, k, StringComparison.OrdinalIgnoreCase)) return p.Value;
                    return null;
                };
                bool snapOk = pick("txt") == "第一行\n第二行\\尾" && pick("chk") == "1"
                              && pick("rch") == "富文本" && pick("lbl") == null;

                int restored = FdclUiApi.RestoreHost(h18, new[]
                {
                    new KeyValuePair<string, string>("txt", "回填值"),
                    new KeyValuePair<string, string>("chk", "0"),
                    new KeyValuePair<string, string>("nope", "x")
                });
                bool restoreOk = restored == 2
                                 && Convert.ToString(h18.ReadValue("txt")) == "回填值"
                                 && Convert.ToString(h18.ReadValue("chk")) == "0";

                string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "fdcl-selftest-" + Guid.NewGuid().ToString("N") + ".ini");
                string err18;
                bool saved = FdclUiApi.SavePairsFile(tmp, snap, out err18);
                List<KeyValuePair<string, string>> loaded = null;
                bool loadedOk = saved && FdclUiApi.LoadPairsFile(tmp, out loaded, out err18);
                bool roundtrip = loadedOk && loaded.Count == snap.Count;
                if (roundtrip)
                {
                    for (int i = 0; i < snap.Count; i++)
                    {
                        if (loaded[i].Key != snap[i].Key || loaded[i].Value != snap[i].Value)
                        {
                            roundtrip = false;
                            break;
                        }
                    }
                }
                try { System.IO.File.Delete(tmp); } catch { }

                double gl, gt, gw, gh;
                int gs;
                bool boundsOk = FdclUiApi.TryParseBounds("100,80,420.5,300,2", out gl, out gt, out gw, out gh, out gs)
                                && Math.Abs(gl - 100) < 0.001 && Math.Abs(gw - 420.5) < 0.001 && gs == 2
                                && !FdclUiApi.TryParseBounds("oops", out gl, out gt, out gw, out gh, out gs)
                                && !FdclUiApi.TryParseBounds("10,10,0,50", out gl, out gt, out gw, out gh, out gs);

                bool all18 = snapOk && restoreOk && roundtrip && boundsOk;
                report.AppendLine("18) ui state layer: " + (all18 ? "OK" : "FAILED")
                                  + " (snapshot=" + snapOk + " restore=" + restoreOk
                                  + " values-file=" + roundtrip + " bounds=" + boundsOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("18) ui state layer FAILED " + ex.Message);
            }

            // 19) CAD 互动扩展：纯参数解析与无文档安全退化
            try
            {
                double px, py, pz;
                bool pointOk = FdclCadApi.ParsePoint("12.5,-3.25", out px, out py, out pz)
                               && Math.Abs(px - 12.5) < 1e-9 && Math.Abs(py + 3.25) < 1e-9 && Math.Abs(pz) < 1e-9
                               && FdclCadApi.ParsePoint("1, 2, 3", out px, out py, out pz)
                               && Math.Abs(pz - 3) < 1e-9
                               && !FdclCadApi.ParsePoint("oops", out px, out py, out pz)
                               && !FdclCadApi.ParsePoint("1", out px, out py, out pz);

                short ci;
                bool colorOk = FdclCadApi.TryParseColor("5", out ci) && ci == 5
                               && FdclCadApi.TryParseColor("ByLayer", out ci) && ci == 256
                               && FdclCadApi.TryParseColor("ByBlock", out ci) && ci == 0
                               && !FdclCadApi.TryParseColor("999", out ci)
                               && !FdclCadApi.TryParseColor("abc", out ci);

                bool typeOk = FdclCadApi.WildcardMatch("Line", "L*")
                              && FdclCadApi.WildcardMatch("DBText", "*text")
                              && !FdclCadApi.WildcardMatch("Line", "CIRCLE")
                              && FdclCadApi.MatchesType("Line", "LINE")
                              && FdclCadApi.MatchesType("DBText", "TEXT")
                              && FdclCadApi.MatchesType("BlockReference", "INSERT,MTEXT")
                              && !FdclCadApi.MatchesType("Circle", "L*")
                              && !FdclCadApi.MatchesType("Circle", "*text");

                // 没有 CAD 文档时原语应安全返回 nil，不抛异常
                bool safeOk = FdclCadApi.CadInfo(null) == null
                              && FdclCadApi.CadEntity(null) == null
                              && FdclCadApi.CadLayers(null) == null;

                bool all19 = pointOk && colorOk && typeOk && safeOk;
                report.AppendLine("19) cad interaction: " + (all19 ? "OK" : "FAILED")
                                  + " (point=" + pointOk + " color=" + colorOk
                                  + " type=" + typeOk + " safe=" + safeOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("19) cad interaction FAILED " + ex.Message);
            }

            // 20) CAD 互动扩展 v2：过滤条件解析 / 角度规范化 / 新原语无文档安全退化
            try
            {
                string k, v;
                bool kvOk = FdclCadApi.TryParseKeyValue("type=LINE,*TEXT", out k, out v)
                            && k == "type" && v == "LINE,*TEXT"
                            && FdclCadApi.TryParseKeyValue(" space = all ", out k, out v)
                            && k == "space" && v == "all"
                            && !FdclCadApi.TryParseKeyValue("plain", out k, out v)
                            && !FdclCadApi.TryParseKeyValue("=x", out k, out v)
                            && !FdclCadApi.TryParseKeyValue("type=", out k, out v);

                bool listOk = FdclCadApi.MatchesList("WALLS-1", "0,L*,WALLS*")
                              && FdclCadApi.MatchesList("Layer1", "0,Layer?")
                              && !FdclCadApi.MatchesList("Layer10", "0,Layer?")
                              && !FdclCadApi.MatchesList("WALLS", "0,DOOR")
                              && FdclCadApi.MatchesList("anything", null);

                bool protOk = FdclCadApi.IsProtectedBlockName("*Model_Space")
                              && FdclCadApi.IsProtectedBlockName("*Paper_Space0")
                              && FdclCadApi.IsProtectedBlockName("")
                              && !FdclCadApi.IsProtectedBlockName("MyBlock");

                double sr, er, sr2, er2;
                bool angOk = FdclCadApi.TryNormalizeArcAngles(0, 90, out sr, out er)
                             && Math.Abs(sr) < 1e-9 && Math.Abs(er - Math.PI / 2) < 1e-9
                             && FdclCadApi.TryNormalizeArcAngles(350, 10, out sr2, out er2)
                             && Math.Abs(sr2 - 350.0 * Math.PI / 180.0) < 1e-9
                             && Math.Abs(er2 - 370.0 * Math.PI / 180.0) < 1e-9
                             && !FdclCadApi.TryNormalizeArcAngles(double.NaN, 10, out sr, out er);

                bool safeOk = FdclCadApi.CadFind(null) == null
                              && FdclCadApi.CadSelectWindow(null) == null
                              && FdclCadApi.CadSelectPolygon(null) == null
                              && FdclCadApi.CadAddMText(null) == null
                              && FdclCadApi.CadAddPolyline(null) == null
                              && FdclCadApi.CadAddArc(null) == null
                              && FdclCadApi.CadAddPoint(null) == null
                              && FdclCadApi.CadAddEllipse(null) == null
                              && FdclCadApi.CadMove(null) == null
                              && FdclCadApi.CadCopy(null) == null
                              && FdclCadApi.CadRotate(null) == null
                              && FdclCadApi.CadScale(null) == null
                              && FdclCadApi.CadMirror(null) == null
                              && FdclCadApi.CadExplode(null) == null
                              && FdclCadApi.CadBlockInfo(null) == null
                              && FdclCadApi.CadBlockCreate(null) == null
                              && FdclCadApi.CadBlockDelete(null) == null
                              && FdclCadApi.CadAttribs(null) == null
                              && FdclCadApi.CadAttribSet(null) == null
                              && FdclCadApi.CadXDataSet(null) == null
                              && FdclCadApi.CadXDataGet(null) == null
                              && FdclCadApi.CadXDataClear(null) == null
                              && FdclCadApi.CadLinetypes(null) == null
                              && FdclCadApi.CadLinetypeLoad(null) == null
                              && FdclCadApi.CadTextStyles(null) == null
                              && FdclCadApi.CadDimStyles(null) == null
                              && FdclCadApi.CadLayerRename(null) == null
                              && FdclCadApi.CadLayouts(null) == null
                              && FdclCadApi.CadLayout(null) == null
                              && FdclCadApi.CadView(null) == null
                              && FdclCadApi.CadViewSet(null) == null
                              && FdclCadApi.CadOpen(null) == null
                              && FdclCadApi.CadSaveAs(null) == null;

                bool all20 = kvOk && listOk && protOk && angOk && safeOk;
                report.AppendLine("20) cad interaction v2: " + (all20 ? "OK" : "FAILED")
                                  + " (kv=" + kvOk + " list=" + listOk + " protected=" + protOk
                                  + " angles=" + angOk + " safe=" + safeOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("20) cad interaction v2 FAILED " + ex.Message);
            }

            // 21) 性能与 CAD 互动扩展 v3：通配线性匹配语义 / 几何辅助 / 新原语无文档安全退化
            try
            {
                bool wildOk = FdclCadApi.WildcardMatch("Line", "L*")
                              && FdclCadApi.WildcardMatch("Line", "*e")
                              && FdclCadApi.WildcardMatch("Line", "*i*")
                              && FdclCadApi.WildcardMatch("abc", "a*b*c")
                              && FdclCadApi.WildcardMatch("aaa", "a*a*a")
                              && FdclCadApi.WildcardMatch("ABC", "abc")
                              && FdclCadApi.WildcardMatch("a.b", "a?b")
                              && FdclCadApi.WildcardMatch("Layer(1)", "Layer(?)")
                              && !FdclCadApi.WildcardMatch("ab", "a*b*c")
                              && !FdclCadApi.WildcardMatch("axb", "a.b")
                              && !FdclCadApi.WildcardMatch("Line", "")
                              && !FdclCadApi.WildcardMatch("", "*")
                              && !FdclCadApi.WildcardMatch("a\nb", "a*")
                              && !FdclCadApi.WildcardMatch("a\nb", "a?b")
                              && FdclCadApi.MatchesList("WALLS-1", "0,L*,WALLS*")
                              && !FdclCadApi.MatchesList("X", ",,")
                              && FdclCadApi.MatchesType("Line", "line")
                              && !FdclCadApi.MatchesType("Circle", "L*");

                double deg;
                double px, py, mx, my;
                bool geomOk = Math.Abs(FdclCadApi.GeomDist(0, 0, 3, 4) - 5.0) < 1e-9
                              && FdclCadApi.TryGeomAngle(0, 0, 1, 0, out deg) && Math.Abs(deg) < 1e-9
                              && FdclCadApi.TryGeomAngle(0, 0, 0, 1, out deg) && Math.Abs(deg - 90) < 1e-9
                              && FdclCadApi.TryGeomAngle(0, 0, -1, 0, out deg) && Math.Abs(deg - 180) < 1e-9
                              && FdclCadApi.TryGeomAngle(0, 0, 0, -1, out deg) && Math.Abs(deg - 270) < 1e-9
                              && FdclCadApi.TryGeomAngle(0, 0, 1, 1, out deg) && Math.Abs(deg - 45) < 1e-9
                              && !FdclCadApi.TryGeomAngle(1, 1, 1, 1, out deg);
                FdclCadApi.GeomPolar(0, 0, 90, 10, out px, out py);
                geomOk = geomOk && Math.Abs(px) < 1e-9 && Math.Abs(py - 10) < 1e-9;
                FdclCadApi.GeomPolar(5, 5, 180, 5, out px, out py);
                geomOk = geomOk && Math.Abs(px) < 1e-9 && Math.Abs(py - 5) < 1e-9;
                FdclCadApi.GeomMid(0, 0, 4, 6, out mx, out my);
                geomOk = geomOk && Math.Abs(mx - 2) < 1e-9 && Math.Abs(my - 3) < 1e-9;

                bool safeOk = FdclCadApi.CadGeomDist(null) == null
                              && FdclCadApi.CadGeomAngle(null) == null
                              && FdclCadApi.CadGeomPolar(null) == null
                              && FdclCadApi.CadGeomMid(null) == null
                              && FdclCadApi.CadAddDimLinear(null) == null
                              && FdclCadApi.CadAddDimAligned(null) == null
                              && FdclCadApi.CadAddDimRadial(null) == null
                              && FdclCadApi.CadEntityBounds(null) == null
                              && FdclCadApi.CadReplaceText(null) == null
                              && FdclCadApi.CadSetLayer(null) == null
                              && FdclCadApi.CadBlockRename(null) == null
                              && FdclCadApi.CadBlockEntities(null) == null
                              && FdclCadApi.CadXrefs(null) == null
                              && FdclCadApi.CadXrefAttach(null) == null
                              && FdclCadApi.CadXrefDetach(null) == null
                              && FdclIpc.Request(null, "ping") == null;

                bool all21 = wildOk && geomOk && safeOk;
                report.AppendLine("21) cad interaction v3 + perf: " + (all21 ? "OK" : "FAILED")
                                  + " (wildcard=" + wildOk + " geom=" + geomOk + " safe=" + safeOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("21) cad interaction v3 + perf FAILED " + ex.Message);
            }

            // 22) IPC 常驻回执读线程：连续请求复用同一读线程、错误回执、并发串行、断管即返
            try
            {
                string pipe = "fdcl-selftest-" + Guid.NewGuid().ToString("N");
                var server = new System.IO.Pipes.NamedPipeServerStream(pipe, System.IO.Pipes.PipeDirection.InOut, 1);
                var client = new System.IO.Pipes.NamedPipeClientStream(".", pipe, System.IO.Pipes.PipeDirection.InOut);
                var serverThread = new System.Threading.Thread(delegate ()
                {
                    try
                    {
                        server.WaitForConnection();
                        using (var r = new System.IO.StreamReader(server, Encoding.UTF8))
                        using (var w = new System.IO.StreamWriter(server, new UTF8Encoding(false)))
                        {
                            w.AutoFlush = true;
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                string[] parts = line.Split('\t');
                                if (parts[0] == "echo" && parts.Length > 1)
                                    w.WriteLine("ok\t" + FdclIpc.B64(FdclIpc.UnB64(parts[1])));
                                else if (parts[0] == "no") w.WriteLine("err\tnope");
                                else if (parts[0] == "bye") { w.WriteLine("ok\t" + FdclIpc.B64("bye")); break; }
                                else w.WriteLine("ok");
                            }
                        }
                    }
                    catch { }
                });
                serverThread.IsBackground = true;
                serverThread.Start();
                client.Connect(3000);

                var fake = new FdclIpcForm();
                fake.Req = client;
                fake.ReqReader = new System.IO.StreamReader(client, Encoding.UTF8);
                fake.ReqWriter = new System.IO.StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
                FdclIpc.StartReplyPump(fake, "fdcl-rpl-selftest");

                bool echoOk = true;
                for (int i = 0; i < 50; i++)
                {
                    string want = "v" + i;
                    if (FdclIpc.Request(fake, "echo", want) != want) { echoOk = false; break; }
                }
                bool errOk = FdclIpc.Request(fake, "no") == null && FdclIpc.Request(fake, "other") == "";

                int bad = 0;
                System.Threading.ThreadStart worker = delegate ()
                {
                    string prefix = System.Threading.Thread.CurrentThread.Name;
                    for (int i = 0; i < 30; i++)
                    {
                        string want = prefix + i;
                        if (FdclIpc.Request(fake, "echo", want) != want)
                            System.Threading.Interlocked.Increment(ref bad);
                    }
                };
                var t1 = new System.Threading.Thread(worker) { Name = "a" };
                var t2 = new System.Threading.Thread(worker) { Name = "b" };
                t1.Start();
                t2.Start();
                t1.Join(8000);
                t2.Join(8000);
                bool parallelOk = bad == 0;

                bool byeOk = FdclIpc.Request(fake, "bye") == "bye";
                // 服务端关管后请求应立即返回 nil（写失败不再白等 1.8s 超时）
                var watch = System.Diagnostics.Stopwatch.StartNew();
                bool afterClose = FdclIpc.Request(fake, "echo", "late") == null;
                long elapsed = watch.ElapsedMilliseconds;
                bool deadOk = byeOk && afterClose && elapsed < 800;
                // 释放表单后常驻读线程应能立刻退出，不留悬挂线程
                try { fake.Dispose(); } catch { }
                bool pumpStopped = fake.ReplyThread != null && fake.ReplyThread.Join(1500);
                try { serverThread.Join(1000); } catch { }
                try { server.Close(); } catch { }

                bool all22 = echoOk && errOk && parallelOk && deadOk && pumpStopped;
                report.AppendLine("22) ipc reply pump: " + (all22 ? "OK" : "FAILED")
                                  + " (echo=" + echoOk + " err=" + errOk + " parallel=" + parallelOk
                                  + " closed=" + deadOk + " afterCloseMs=" + elapsed
                                  + " stopped=" + pumpStopped + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("22) ipc reply pump FAILED " + ex.Message);
            }

            // 23) Control 属性访问器（官方 320 个 Control-Get<Prop>/Control-Set<Prop>）
            try
            {
                var d23 = new FdclControl(FdclControlType.Dialog) { Name = "PropApiTest", Key = "PropApiTest" };
                d23.Set("Width", 320.0);
                d23.Set("Height", 220.0);
                var t23 = new FdclControl(FdclControlType.TextBox) { Name = "txt", Key = "txt" };
                t23.Set("Left", 10.0); t23.Set("Top", 10.0); t23.Set("Width", 160.0); t23.Set("Height", 24.0);
                d23.AddChild(t23);
                var c23 = new FdclControl(FdclControlType.CheckBox) { Name = "chk", Key = "chk" };
                c23.Set("Left", 10.0); c23.Set("Top", 40.0); c23.Set("Width", 120.0); c23.Set("Height", 24.0);
                d23.AddChild(c23);
                var cb23 = new FdclControl(FdclControlType.ComboBox) { Name = "cbo", Key = "cbo" };
                cb23.Set("Left", 10.0); cb23.Set("Top", 70.0); cb23.Set("Width", 160.0); cb23.Set("Height", 24.0);
                d23.AddChild(cb23);
                var b23 = new FdclControl(FdclControlType.Button) { Name = "btn", Key = "btn" };
                b23.Set("Left", 10.0); b23.Set("Top", 100.0); b23.Set("Width", 100.0); b23.Set("Height", 26.0);
                b23.Set("Label", "确定");
                d23.AddChild(b23);

                var h23 = new FdclFormHost { ProjectKey = "PropApiTest", FormName = "PropApiTest", Dialog = d23 };
                FdclUiBuilder.Build(d23, h23);
                FrameworkElement txt23 = h23.Tile("txt");
                FrameworkElement chk23 = h23.Tile("chk");
                FrameworkElement cbo23 = h23.Tile("cbo");
                FrameworkElement btn23 = h23.Tile("btn");

                object v;
                bool knownOk = FdclControlProps.IsKnown("BackColor") && FdclControlProps.IsKnown("ToolTip")
                               && FdclControlProps.IsKnown("Property") && !FdclControlProps.IsKnown("NoSuchProp")
                               && FdclControlProps.KnownCount == 161;

                bool textOk = FdclControlProps.TrySet(h23, "txt", txt23, "Text", "hello")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "Text", out v)
                              && Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) == "hello";

                bool enabledOk = FdclControlProps.TrySet(h23, "txt", txt23, "Enabled", "0")
                                 && FdclControlProps.TryGet(h23, "txt", txt23, "Enabled", out v) && !Convert.ToBoolean(v)
                                 && !h23.IsTileEnabled("txt")
                                 && FdclControlProps.TrySet(h23, "txt", txt23, "Enabled", "1")
                                 && FdclControlProps.TryGet(h23, "txt", txt23, "Enabled", out v) && Convert.ToBoolean(v);

                bool visibleOk = FdclControlProps.TrySet(h23, "txt", txt23, "Visible", "0")
                                 && FdclControlProps.TryGet(h23, "txt", txt23, "Visible", out v) && !Convert.ToBoolean(v)
                                 && !h23.IsTileVisible("txt")
                                 && FdclControlProps.TrySet(h23, "txt", txt23, "Visible", "1")
                                 && FdclControlProps.TryGet(h23, "txt", txt23, "Visible", out v) && Convert.ToBoolean(v);

                bool colorOk = FdclControlProps.TrySet(h23, "txt", txt23, "BackColor", "#FF0000")
                               && FdclControlProps.TryGet(h23, "txt", txt23, "BackColor", out v)
                               && (Convert.ToString(v) ?? string.Empty).IndexOf("FF0000", StringComparison.OrdinalIgnoreCase) >= 0;

                bool fontOk = FdclControlProps.TrySet(h23, "txt", txt23, "FontSize", "16")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "FontSize", out v) && Convert.ToInt32(v) == 16
                              && FdclControlProps.TrySet(h23, "txt", txt23, "FontBold", "1")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "FontBold", out v) && Convert.ToBoolean(v)
                              && !FdclControlProps.TrySet(h23, "txt", txt23, "FontSize", "abc");

                bool miscOk = FdclControlProps.TrySet(h23, "txt", txt23, "ReadOnly", "1")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "ReadOnly", out v) && Convert.ToBoolean(v)
                              && FdclControlProps.TrySet(h23, "txt", txt23, "TextLimit", "32")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "TextLimit", out v) && Convert.ToInt32(v) == 32
                              && FdclControlProps.TrySet(h23, "txt", txt23, "Left", "25")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "Left", out v) && Convert.ToInt32(v) == 25
                              && FdclControlProps.TrySet(h23, "txt", txt23, "ToolTip", "提示")
                              && FdclControlProps.TryGet(h23, "txt", txt23, "ToolTip", out v)
                              && string.Equals(Convert.ToString(v), "提示");

                bool checkOk = FdclControlProps.TrySet(h23, "chk", chk23, "Value", "1")
                               && FdclControlProps.TryGet(h23, "chk", chk23, "Value", out v) && Convert.ToInt32(v) == 1;

                bool listOk = FdclControlProps.TrySet(h23, "cbo", cbo23, "List", new List<string> { "a", "b" })
                              && FdclControlProps.TryGet(h23, "cbo", cbo23, "List", out v)
                              && v is IList<string> && ((IList<string>)v).Count == 2 && ((IList<string>)v)[1] == "b";

                bool buttonOk = FdclControlProps.TrySet(h23, "btn", btn23, "Caption", "确定X")
                                && FdclControlProps.TryGet(h23, "btn", btn23, "Caption", out v)
                                && string.Equals(Convert.ToString(v), "确定X");

                bool stateOk = FdclControlProps.TrySet(h23, "txt", txt23, "TabStyle", "3")
                               && FdclControlProps.TryGet(h23, "txt", txt23, "TabStyle", out v) && Convert.ToInt32(v) == 3
                               && FdclControlProps.TrySet(h23, "txt", txt23, "MultiRow", "1")
                               && FdclControlProps.TryGet(h23, "txt", txt23, "MultiRow", out v) && Convert.ToBoolean(v)
                               && FdclControlProps.TrySet(h23, "txt", txt23, "HatchScale", "1.5")
                               && FdclControlProps.TryGet(h23, "txt", txt23, "HatchScale", out v) && Math.Abs(Convert.ToDouble(v) - 1.5) < 0.001
                               && FdclControlProps.TrySet(h23, "txt", txt23, "ColumnCaptionList", new List<string> { "X", "Y" })
                               && FdclControlProps.TryGet(h23, "txt", txt23, "ColumnCaptionList", out v)
                               && v is IList<string> && ((IList<string>)v).Count == 2
                               && FdclControlProps.TrySet(h23, "txt", txt23, "Picture", "7")
                               && FdclControlProps.TryGet(h23, "txt", txt23, "Picture", out v) && Convert.ToInt32(v) == 7
                               && !FdclControlProps.TrySet(h23, "txt", txt23, "NoSuchProp", "1");

                string shims = FdclExtension.BuildDclShims();
                string listShim = null;
                foreach (string line in shims.Split('\n'))
                    if (line.StartsWith("(defun dcl-Control-GetTabCaptionList (", StringComparison.Ordinal)) listShim = line;
                bool shimOk = shims.Contains("(defun dcl-Control-GetBackColor (")
                              && shims.Contains("(fdcl:_g '(lambda () (fdcl:dcl \"Control-GetBackColor\"")
                              && shims.Contains("(defun dcl-Control-SetFontBold (")
                              && shims.Contains("(defun dcl-Control-GetProperty (")
                              && shims.Contains("(defun dcl-Control-SetProperty (")
                              && listShim != null && !listShim.Contains("fdcl:_g")
                              && !shims.Contains("(defun dcl-Control-GetText (")
                              && !shims.Contains("(defun dcl-Control-SetText (");

                // 批量灌列表（BeginInit/EndInit）之后：项数/顺序/选中都对，Items 仍能 Add/IndexOf/RemoveAt
                var bulkCombo = new System.Windows.Controls.ComboBox();
                FdclFormHost.FillItemsBulk(bulkCombo, new List<string> { "x0", "x1", "x2" }, true);
                bulkCombo.SelectedIndex = 1;
                bulkCombo.Items.Add("x3");
                bool bulkOk = bulkCombo.Items.Count == 4
                              && bulkCombo.Items.IndexOf("x2") == 2
                              && bulkCombo.SelectedIndex == 1
                              && string.Equals(Convert.ToString(bulkCombo.Items[3]), "x3");
                bulkCombo.Items.RemoveAt(3);

                bool all23 = txt23 != null && chk23 != null && cbo23 != null && btn23 != null
                             && knownOk && textOk && enabledOk && visibleOk && colorOk && fontOk
                             && miscOk && checkOk && listOk && buttonOk && stateOk && shimOk && bulkOk;
                report.AppendLine("23) control props: " + (all23 ? "OK" : "FAILED")
                                  + " (known=" + knownOk + " text=" + textOk + " enabled=" + enabledOk
                                  + " visible=" + visibleOk + " color=" + colorOk + " font=" + fontOk
                                  + " misc=" + miscOk + " check=" + checkOk + " list=" + listOk
                                  + " button=" + buttonOk + " state=" + stateOk + " shim=" + shimOk
                                  + " bulk=" + bulkOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("23) control props FAILED " + ex.Message);
            }

            // 24) 官方顶层全局函数（dcl-MessageBox / dcl-GetVersion / dcl-Invoke ... 34 个）
            report.AppendLine("24) odcl global functions:");
            try
            {
                string[] globals = new string[]
                {
                    "MessageBox", "GetVersion", "GetVersionEx", "GetScreenSize", "GetMouseCoords", "GetDwgMouseCoords",
                    "GetFocus", "GetOLEColorValue", "XPixelsToTwips", "XTwipsToPixels", "YPixelsToTwips", "YTwipsToPixels",
                    "DirFiles", "SelectFiles", "SelectFolder", "SelectLineType", "SelectLineWeight", "SendString",
                    "SetCmdBarFocus", "ForceDwgRedraw", "DelayedInvoke", "Invoke", "UpdateVarNames", "GetBlockSize",
                    "AttachXref", "InsertBlock", "GetProjects", "GetHardDriveSize", "ActivateEmail", "NavigateToURL",
                    "RegisterActiveXCtrl", "SetAutoUpdateCheck", "UpdateCheck", "SuppressMessages"
                };
                var tableSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string n in OdclFunctionTable.Names) tableSet.Add(n);
                var nativeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string n in FdclExtension.NativeDclNames()) nativeSet.Add(n);
                foreach (string n in FdclExtension.BootstrapDclNames()) nativeSet.Add(n);
                int inTable = 0, registered = 0;
                var missTable = new List<string>();
                var missReg = new List<string>();
                foreach (string n in globals)
                {
                    if (tableSet.Contains(n)) inTable++; else missTable.Add(n);
                    // 原生注册（[LispFunction]）或 LISP 垫片，任一即算可用
                    if (nativeSet.Contains(n)) registered++; else missReg.Add(n);
                }
                double ver = FdclOdclGlobalApi.TestVersion();
                string verEx = FdclOdclGlobalApi.TestVersionEx();
                int tw = FdclOdclGlobalApi.TestPixelsToTwips(100, true);
                int back = FdclOdclGlobalApi.TestTwipsToPixels(tw, true);
                int ole;
                bool c1 = FdclOdclGlobalApi.TestOleColor(1L, out ole) && ole == 0x000000FF;
                int ole2;
                bool c2 = FdclOdclGlobalApi.TestOleColor(new List<object> { 10L, 20L, 30L }, out ole2)
                          && ole2 == (10 | (20 << 8) | (30 << 16));
                bool focusOk;
                FdclSession.SetFocus("P/F", "btn");
                string ff, fk;
                focusOk = FdclSession.TryGetFocus(out ff, out fk) && ff == "P/F" && fk == "btn";
                FdclSession.ClearFocus("X/Y");
                focusOk = focusOk && FdclSession.TryGetFocus(out ff, out fk);
                FdclSession.ClearFocus("P/F");
                focusOk = focusOk && !FdclSession.TryGetFocus(out ff, out fk);

                bool all24 = inTable == globals.Length && registered == globals.Length
                             && Math.Abs(ver - 9.2) < 0.0001 && verEx == "9.2.0.0"
                             && tw > 0 && Math.Abs(back - 100) <= 1 && c1 && c2 && focusOk;
                report.AppendLine("   table=" + inTable + "/" + globals.Length + " registered=" + registered + "/" + globals.Length
                                  + " -> " + (all24 ? "OK" : "FAILED"));
                if (missTable.Count > 0) report.AppendLine("   missing table: " + string.Join(",", missTable.ToArray()));
                if (missReg.Count > 0) report.AppendLine("   missing reg: " + string.Join(",", missReg.ToArray()));
                report.AppendLine("   version=" + ver.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/" + verEx
                                  + " twips 100px=" + tw + "->" + back + " ole(1)=" + c1 + " ole(rgb)=" + c2 + " focus=" + focusOk);
            }
            catch (Exception ex)
            {
                report.AppendLine("24) odcl global functions FAILED " + ex.Message);
            }

            // 25) 扩展能力：真实 ScrollBar 控件 + 新 CAD API
            try
            {
                var d25 = new FdclControl(FdclControlType.Dialog) { Key = "ExtTest", Name = "ExtTest" };
                d25.Set("Title", "ExtTest");
                d25.Set("Width", 320.0);
                d25.Set("Height", 220.0);

                var vs = new FdclControl(FdclControlType.ScrollBar) { Key = "vs", Name = "vs" };
                vs.Set("Left", 10.0); vs.Set("Top", 10.0); vs.Set("Width", 18.0); vs.Set("Height", 120.0);
                vs.Set("Orientation", "Vertical");
                vs.Set("Minimum", 10.0); vs.Set("Maximum", 50.0); vs.Set("Value", 20.0);
                vs.Set("SmallChange", 2.0); vs.Set("LargeChange", 5.0);
                vs.Set("ViewportSize", 20.0);
                d25.AddChild(vs);

                var hs = new FdclControl(FdclControlType.ScrollBar) { Key = "hs", Name = "hs" };
                hs.Set("Left", 10.0); hs.Set("Top", 140.0); hs.Set("Width", 160.0); hs.Set("Height", 18.0);
                hs.Set("Orientation", "Horizontal");
                hs.Set("Minimum", 0.0); hs.Set("Maximum", 100.0); hs.Set("Value", 0.0);
                d25.AddChild(hs);

                var h25 = new FdclFormHost { ProjectKey = "ExtTest", FormName = "ExtTest", Dialog = d25 };
                FdclUiBuilder.Build(d25, h25);
                var vBar = h25.Tile("vs") as System.Windows.Controls.Primitives.ScrollBar;
                var hBar = h25.Tile("hs") as System.Windows.Controls.Primitives.ScrollBar;
                bool barOk = vBar != null && hBar != null
                             && vBar.Orientation == System.Windows.Controls.Orientation.Vertical
                             && hBar.Orientation == System.Windows.Controls.Orientation.Horizontal
                             && Math.Abs(vBar.Minimum - 10) < 1e-6 && Math.Abs(vBar.Maximum - 50) < 1e-6
                             && Math.Abs(vBar.Value - 20) < 1e-6 && Math.Abs(vBar.LargeChange - 5) < 1e-6
                             && Math.Abs(vBar.SmallChange - 2) < 1e-6 && Math.Abs(vBar.ViewportSize - 20) < 1e-6;

                object v25;
                bool propOk = vBar != null
                              && FdclControlProps.TrySet(h25, "vs", vBar, "Value", "30")
                              && FdclControlProps.TryGet(h25, "vs", vBar, "Value", out v25)
                              && Math.Abs(Convert.ToDouble(v25, System.Globalization.CultureInfo.InvariantCulture) - 30) < 1e-6
                              && FdclControlProps.TryGet(h25, "vs", vBar, "MaxValue", out v25) && Convert.ToInt32(v25) == 50
                              && FdclControlProps.TrySet(h25, "vs", vBar, "Value", "999")
                              && FdclControlProps.TryGet(h25, "vs", vBar, "Value", out v25)
                              && Math.Abs(Convert.ToDouble(v25, System.Globalization.CultureInfo.InvariantCulture) - 50) < 1e-6;
                h25.WriteValue("vs", 25);
                bool writeOk = vBar != null && Math.Abs(vBar.Value - 25) < 1e-6;

                bool kindOk = FdclUiApi.ParseType("scrollbar") == FdclControlType.ScrollBar
                              && FdclUiApi.ParseType("hscrollbar") == FdclControlType.ScrollBar
                              && FdclUiApi.ParseType("vscrollbar") == FdclControlType.ScrollBar
                              && FdclControlCatalog.All.Exists(delegate(FdclControlCatalog.CatalogEntry e)
                              { return e.Type == FdclControlType.ScrollBar; });

                bool cadArgOk = FdclCadApi.LayerStateAction("freeze") == 2
                                && FdclCadApi.LayerStateAction("THAW") == 3
                                && FdclCadApi.LayerStateAction("unlock") == 5
                                && FdclCadApi.LayerStateAction("bogus") == -1;
                var ext = FdclCadApi.ParseExtents("1.5,-2,30.25,40");
                bool extOk = ext != null && ext.Count == 4 && Math.Abs(ext[0] - 1.5) < 1e-9 && Math.Abs(ext[3] - 40) < 1e-9
                             && FdclCadApi.ParseExtents("bad") == null && FdclCadApi.ParseExtents("") == null;
                bool cadSafeOk = FdclCadApi.CadLayerState(null) == null && FdclCadApi.CadExtents(null) == null;

                bool all25 = barOk && propOk && writeOk && kindOk && cadArgOk && extOk && cadSafeOk;
                report.AppendLine("25) fdcl extensions: " + (all25 ? "OK" : "FAILED")
                                  + " (scrollbar=" + barOk + " props=" + propOk + " write=" + writeOk
                                  + " kind=" + kindOk + " cadArgs=" + cadArgOk + " extents=" + extOk
                                  + " cadSafe=" + cadSafeOk + ")");
            }
            catch (Exception ex)
            {
                report.AppendLine("25) fdcl extensions FAILED " + ex.Message);
            }

            report.AppendLine("=== done ===");
            return report.ToString();
        }

        private static byte[] DecodeAgain(byte[] container, out string why)
        {
            byte[] payload;
            if (OdclBinary.TryDecodePayload(container, out payload, out why)) return payload;
            return null;
        }

        private static System.Windows.Controls.Button FindButton(DependencyObject node)
        {
            if (node == null) return null;
            var button = node as System.Windows.Controls.Button;
            if (button != null) return button;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                var found = FindButton(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var dep = child as DependencyObject;
                if (dep != null)
                {
                    var found = FindButton(dep);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static System.Windows.Controls.Primitives.ScrollBar FindScrollBar(DependencyObject node)
        {
            return FindDescendant<System.Windows.Controls.Primitives.ScrollBar>(node);
        }

        private static System.Windows.Controls.Primitives.Thumb FindThumb(DependencyObject node)
        {
            return FindDescendant<System.Windows.Controls.Primitives.Thumb>(node);
        }

        private static T FindDescendant<T>(DependencyObject node) where T : DependencyObject
        {
            if (node == null) return null;
            var typed = node as T;
            if (typed != null) return typed;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                T found = FindDescendant<T>(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node))
            {
                var dep = child as DependencyObject;
                if (dep != null)
                {
                    T found = FindDescendant<T>(dep);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static string Hex(System.Windows.Media.Color c)
        {
            return "#" + c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }

        /// <summary>WCAG 相对亮度对比度（1~21）。</summary>
        private static double Contrast(System.Windows.Media.Color a, System.Windows.Media.Color b)
        {
            double la = RelLum(a), lb = RelLum(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        private static double RelLum(System.Windows.Media.Color c)
        {
            Func<byte, double> ch = v =>
            {
                double s = v / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            };
            return 0.2126 * ch(c.R) + 0.7152 * ch(c.G) + 0.0722 * ch(c.B);
        }

        private static System.Windows.Controls.Canvas FindCanvas(DependencyObject node)
        {
            if (node == null) return null;
            var canvas = node as System.Windows.Controls.Canvas;
            if (canvas != null) return canvas;
            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                System.Windows.Controls.Canvas found = FindCanvas(System.Windows.Media.VisualTreeHelper.GetChild(node, i));
                if (found != null) return found;
            }
            var panel = node as System.Windows.Controls.Panel;
            if (panel != null)
            {
                foreach (UIElement child in panel.Children)
                {
                    System.Windows.Controls.Canvas found = FindCanvas(child);
                    if (found != null) return found;
                }
            }
            return null;
        }

        private static bool HasLisp(string name)
        {
            foreach (Type type in typeof(FdclExtension).Assembly.GetTypes())
            {
                MethodInfo[] methods;
                try { methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static); }
                catch { continue; }
                foreach (MethodInfo method in methods)
                {
                    foreach (object attribute in method.GetCustomAttributes(typeof(LispFunctionAttribute), false))
                    {
                        var lisp = attribute as LispFunctionAttribute;
                        if (lisp == null) continue;
                        string global = lisp.GlobalName ?? method.Name;
                        if (string.Equals(global, name, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                }
            }
            return false;
        }

        private static int CountTiles(FdclControl control)
        {
            if (control == null) return 0;
            int count = string.IsNullOrEmpty(control.Key) ? 0 : 1;
            foreach (FdclControl child in control.Children) count += CountTiles(child);
            return count;
        }

        // ---------------- ODCL 语义自检助手 ----------------

        private static TypedValue Tv(LispDataType type, object value = null)
        {
            return new TypedValue((int)type, value);
        }

        private static string CheckString(TypedValue value, bool expectOk)
        {
            var args = new ArgReader("dcl-SelfTest", new ResultBuffer(value));
            string s;
            bool ok = args.TakeText(out s);
            return ok == expectOk ? "OK" : "FAILED(ok=" + ok + ")";
        }

        private static string CheckInt(TypedValue value, bool expectOk)
        {
            var args = new ArgReader("dcl-SelfTest", new ResultBuffer(value));
            int n;
            bool ok = args.TakeInt(out n);
            return ok == expectOk ? "OK" : "FAILED(ok=" + ok + ")";
        }

        private static string CheckBool(TypedValue value, bool expectOk)
        {
            var args = new ArgReader("dcl-SelfTest", new ResultBuffer(value));
            bool b;
            bool ok = args.TakeFlag(out b);
            return ok == expectOk ? "OK" : "FAILED(ok=" + ok + ")";
        }

        private static string CheckTooMany()
        {
            var args = new ArgReader("dcl-SelfTest", new ResultBuffer(
                Tv(LispDataType.Text, "a"), Tv(LispDataType.Text, "b")));
            return args.RejectExtra() ? "FAILED(accepted)" : "OK";
        }

        private static string CheckPath(string text, bool expectOk)
        {
            var args = new ArgReader("dcl-SelfTest", new ResultBuffer(Tv(LispDataType.Text, text)));
            string path;
            bool ok = args.TakeFormKey(out path);
            return ok == expectOk ? "OK(" + (path ?? "nil") + ")" : "FAILED(ok=" + ok + ")";
        }
    }
}
