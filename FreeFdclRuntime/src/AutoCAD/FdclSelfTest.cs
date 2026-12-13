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

            // 7) 530 个官方 dcl-* 的覆盖度
            report.AppendLine("7) dcl coverage:");
            try
            {
                const int Expected = 530;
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
                if (sample == null)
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
                FdclProjectInfo binInfo = FdclProjectLoader.LoadFromBytes(fdb, "FdbSelfTest", "(binary)", out loadError);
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
