using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using PerfCounters = FreePressIde.Fdcl.AutoCAD.FdclUiBuilder.FdclPerf;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// FDCL 运行时性能基准（由 UiPreview perf 调用，仅测试/诊断用，不参与正常界面路径）。
    /// 每项先热身再取多轮最小值，输出总耗时与单次耗时（ms），用于优化前后对比。
    /// </summary>
    internal static class FdclPerfBench
    {
        public static string Run()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== FDCL perf bench ===");

            // 事件出口挂空钩子：基准测纯派发开销，不落到“无 CAD 文档”的异常日志路径
            Action<string, string, string> prevHook = FdclSession.DispatchHook;
            int hooked = 0;
            FdclSession.DispatchHook = delegate { hooked++; };

            var items300 = new List<string>(300);
            for (int i = 0; i < 300; i++) items300.Add("项目 " + i.ToString("000", CultureInfo.InvariantCulture));

            FdclFormHost benchHost;
            try
            {
                // 预热：JIT / 静态构造 / WPF 类型初始化
                string werr;
                FdclFormHost warm = FdclFormHost.BuildCore("PerfWarm", "fdcl", MakeDialog(12, 20, 0), IntPtr.Zero, out werr);
                if (warm != null)
                {
                    warm.SetProperty("txt0", "value", "x");
                    warm.ReadValue("txt0");
                    warm.RaiseEvent("btn0", "click", null);
                }
                FdclExtension.BuildDclShims();
                FdclExtension.BuildFdclShims();
                FdclExtension.NativeDclNames();
                FdclExtension.BootstrapDclNames();

                FdclControl dialog = MakeDialog(120, 300, 2);
                string err;
                benchHost = FdclFormHost.BuildCore("Perf", "fdcl", dialog, IntPtr.Zero, out err);
                if (benchHost == null)
                {
                    sb.AppendLine("BuildCore failed: " + err);
                    return sb.ToString();
                }

                FrameworkElement tb0 = benchHost.Tile("txt0");
                FrameworkElement btn0 = benchHost.Tile("btn0");
                if (tb0 == null || btn0 == null || benchHost.Tile("cbo0") == null || benchHost.Tile("lst0") == null)
                {
                    sb.AppendLine("bench setup: missing tiles (txt0/btn0/cbo0/lst0)");
                    return sb.ToString();
                }
                bool setItemsOk = benchHost.SetItems("cbo0", items300, 0);
                var cbo0 = benchHost.Tile("cbo0") as ComboBox;
                bool count300 = cbo0 != null && cbo0.Items.Count == 300 && cbo0.SelectedIndex == 0;
                bool appendOk = false;
                if (cbo0 != null)
                {
                    cbo0.Items.Add("追加");
                    appendOk = cbo0.Items.Count == 301 && string.Equals(Convert.ToString(cbo0.Items[300]), "追加");
                    cbo0.Items.RemoveAt(300);
                }
                var lst0 = benchHost.Tile("lst0") as ListBox;
                sb.AppendLine("setup: tiles=" + benchHost.Tiles.Count
                              + " setProp=" + benchHost.SetProperty("txt0", "value", "x")
                              + " setItems=" + setItemsOk
                              + " combo300=" + count300
                              + " appendAfterBulk=" + appendOk
                              + " listCount=" + (lst0 != null ? lst0.Items.Count : -1)
                              + " readValue=" + (benchHost.ReadValue("txt0") != null));

                Measure(sb, "shims.dcl", 3, 3, delegate { return FdclExtension.BuildDclShims().Length; });
                Measure(sb, "shims.fdcl", 3, 3, delegate { return FdclExtension.BuildFdclShims().Length; });
                Measure(sb, "shims.nativeNames", 5, 3, delegate { return FdclExtension.NativeDclNames().Length; });
                Measure(sb, "shims.bootstrapNames", 5, 3, delegate { return FdclExtension.BootstrapDclNames().Length; });

                Measure(sb, "ui.build.120", 4, 3, delegate
                {
                    var ph = new FdclFormHost { ProjectKey = "Perf", FormName = "Perf", Dialog = dialog, Format = "fdcl" };
                    return FdclUiBuilder.Build(dialog, ph);
                });
                double bestCreate = 0, bestCommon = 0, bestWire = 0, bestCanvas = 0, bestTheme = 0, bestReapply = 0;
                for (int r = 0; r < 4; r++)
                {
                    PerfCounters.TCreate = PerfCounters.TCommon = PerfCounters.TWire = PerfCounters.TControls = 0;
                    PerfCounters.TCanvas = PerfCounters.TThemeApply = PerfCounters.TReapply = 0;
                    PerfCounters.TAbsRest = PerfCounters.TAbsReal = PerfCounters.TAbsSize = PerfCounters.TAbsAdd = 0;
                    PerfCounters.Profiling = true;
                    var pd = new FdclFormHost { ProjectKey = "Perf", FormName = "Perf", Dialog = dialog, Format = "fdcl" };
                    FdclUiBuilder.Build(dialog, pd);
                    PerfCounters.Profiling = false;
                    double tf = 1000.0 / Stopwatch.Frequency;
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "raw build: controls={0} create={1:N2} common={2:N2} wire={3:N2} absRest={4:N2}(real={5:N2} size={6:N2} add={7:N2}) canvas={8:N2} theme={9:N2} reapply={10:N2}",
                        PerfCounters.TControls, PerfCounters.TCreate * tf, PerfCounters.TCommon * tf, PerfCounters.TWire * tf, PerfCounters.TAbsRest * tf, PerfCounters.TAbsReal * tf, PerfCounters.TAbsSize * tf, PerfCounters.TAbsAdd * tf, PerfCounters.TCanvas * tf, PerfCounters.TThemeApply * tf, PerfCounters.TReapply * tf));
                    if (r == 0) continue;
                    double c1 = PerfCounters.TCreate * tf, c2 = PerfCounters.TCommon * tf, c3 = PerfCounters.TWire * tf;
                    double c4 = PerfCounters.TCanvas * tf, c5 = PerfCounters.TThemeApply * tf, c6 = PerfCounters.TReapply * tf;
                    if (r == 1 || c1 + c2 + c3 + c4 + c5 + c6 < bestCreate + bestCommon + bestWire + bestCanvas + bestTheme + bestReapply)
                    {
                        bestCreate = c1; bestCommon = c2; bestWire = c3;
                        bestCanvas = c4; bestTheme = c5; bestReapply = c6;
                    }
                }
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "build breakdown: controls={0} create={1:N2} ms common={2:N2} ms wire={3:N2} ms canvas(incl.above)={4:N2} ms themeApply={5:N2} ms reapply={6:N2} ms",
                    PerfCounters.TControls, bestCreate, bestCommon, bestWire, bestCanvas, bestTheme, bestReapply));

                Measure(sb, "buildcore.120", 4, 3, delegate
                {
                    string e2;
                    return FdclFormHost.BuildCore("Perf", "fdcl", dialog, IntPtr.Zero, out e2);
                });

                FdclTheme theme = FdclTheme.Current;
                Measure(sb, "theme.apply.120", 6, 3, delegate
                {
                    theme.Apply(benchHost.Window);
                    return benchHost.Window;
                });

                Measure(sb, "prop.set.value", 2000, 3, delegate
                {
                    benchHost.SetProperty("txt0", "value", "abc");
                    return null;
                });
                Measure(sb, "prop.set.fg", 2000, 3, delegate
                {
                    benchHost.SetProperty("txt0", "foreground", "#123456");
                    return null;
                });
                Measure(sb, "prop.set.enabled", 2000, 3, delegate
                {
                    benchHost.SetProperty("txt0", "enabled", "1");
                    return null;
                });
                Measure(sb, "prop.read.txt+cbo", 3000, 3, delegate
                {
                    return benchHost.ReadValue("txt0") ?? benchHost.ReadValue("cbo0");
                });

                Measure(sb, "items.combo.300", 60, 3, delegate
                {
                    benchHost.SetItems("cbo0", items300, 0);
                    return null;
                });
                Measure(sb, "items.list.300", 60, 3, delegate
                {
                    benchHost.SetItems("lst0", items300, 0);
                    return null;
                });

                Measure(sb, "focus.report", 1500, 3, delegate
                {
                    benchHost.ReportFocus(tb0);
                    benchHost.ReportFocus(btn0);
                    return null;
                });
                FrameworkElement lastTile = null;
                foreach (KeyValuePair<string, FrameworkElement> kv in benchHost.Tiles) lastTile = kv.Value;
                if (lastTile != null && lastTile != tb0)
                {
                    Measure(sb, "focus.report.last", 1500, 3, delegate
                    {
                        benchHost.ReportFocus(tb0);
                        benchHost.ReportFocus(lastTile);
                        return null;
                    });
                }

                // 按控件类型分别测构建：看哪类控件建得最慢
                FdclControlType[] kinds = { FdclControlType.Button, FdclControlType.TextBox,
                    FdclControlType.ComboBox, FdclControlType.CheckBox, FdclControlType.Label };
                string[] kindNames = { "button", "textbox", "combobox", "checkbox", "label" };
                for (int k = 0; k < kinds.Length; k++)
                {
                    FdclControl single = MakeSingle(kinds[k], 24);
                    string kindName = "ui.build." + kindNames[k];
                    Measure(sb, kindName, 4, 3, delegate
                    {
                        var ph = new FdclFormHost { ProjectKey = "Perf", FormName = "Perf", Dialog = single, Format = "fdcl" };
                        return FdclUiBuilder.Build(single, ph);
                    });
                }

                Measure(sb, "event.click", 2000, 3, delegate
                {
                    benchHost.RaiseEvent("btn0", "click", null);
                    return null;
                });
                Measure(sb, "event.change.debounce", 2000, 3, delegate
                {
                    benchHost.RaiseEvent("txt0", "change", null);
                    return null;
                });

                // 底层对照：裸 WPF 控件构造 / 列表灌入方式
                Measure(sb, "micro.canvas.add120", 2, 3, delegate
                {
                    var cv = new Canvas();
                    for (int i = 0; i < 120; i++)
                    {
                        var b = new Button();
                        cv.Children.Add(b);
                    }
                    return null;
                });
                Measure(sb, "micro.stack.add120", 2, 3, delegate
                {
                    var cv = new StackPanel();
                    for (int i = 0; i < 120; i++)
                    {
                        var b = new Button();
                        cv.Children.Add(b);
                    }
                    return null;
                });
                Measure(sb, "micro.new.textbox", 2, 3, delegate
                {
                    for (int i = 0; i < 24; i++) { var t = new TextBox(); t.Text = "x"; }
                    return null;
                });
                Measure(sb, "micro.new.button", 2, 3, delegate
                {
                    for (int i = 0; i < 24; i++) { var t = new Button(); t.Content = "x"; }
                    return null;
                });
                Measure(sb, "micro.new.combo", 2, 3, delegate
                {
                    for (int i = 0; i < 24; i++) { var t = new ComboBox(); }
                    return null;
                });
                Measure(sb, "micro.items.add300", 20, 3, delegate
                {
                    var c = new ComboBox();
                    for (int i = 0; i < items300.Count; i++) c.Items.Add(items300[i]);
                    return null;
                });
                Measure(sb, "micro.items.source300", 20, 3, delegate
                {
                    var c = new ComboBox();
                    c.ItemsSource = items300;
                    return null;
                });
                Measure(sb, "micro.list.add300", 20, 3, delegate
                {
                    var c = new ListBox();
                    for (int i = 0; i < items300.Count; i++) c.Items.Add(items300[i]);
                    return null;
                });
                Measure(sb, "micro.items.begininit300", 20, 3, delegate
                {
                    var c = new ComboBox();
                    c.BeginInit();
                    for (int i = 0; i < items300.Count; i++) c.Items.Add(items300[i]);
                    c.EndInit();
                    return c.Items.Count;
                });
                Measure(sb, "micro.items.bulklist300", 20, 3, delegate
                {
                    var c = new ComboBox();
                    var list = new List<string>(items300);
                    c.ItemsSource = list;
                    return c.Items.Count;
                });

                // 属性模型查找（构建器里最频繁的调用之一）
                FdclControl probe = MakeDialog(120, 300, 2);
                Measure(sb, "model.getprops", 20, 3, delegate
                {
                    int hits = 0;
                    for (int i = 0; i < probe.Children.Count; i++)
                    {
                        FdclControl c = probe.Children[i];
                        if (c.Get("Width") != null) hits++;
                        if (c.Get("Height") != null) hits++;
                        if (c.Get("Left") != null) hits++;
                        if (c.Get("Top") != null) hits++;
                    }
                    return hits;
                });
            }
            catch (Exception ex)
            {
                sb.AppendLine("bench threw: " + ex.GetType().Name + ": " + ex.Message);
                sb.AppendLine(ex.StackTrace);
            }
            finally
            {
                FdclSession.DispatchHook = prevHook;
            }
            sb.AppendLine("hook events: " + hooked);
            return sb.ToString();
        }

        private static FdclControl MakeSingle(FdclControlType type, int count)
        {
            var dialog = new FdclControl(FdclControlType.Dialog) { Name = "Perf", Key = "Perf" };
            dialog.Set("Width", 960.0);
            dialog.Set("Height", 720.0);
            for (int i = 0; i < count; i++)
            {
                string key = "c" + i;
                var c = new FdclControl(type) { Name = key, Key = key };
                c.Set("Left", 16.0 + (i % 4) * 150.0);
                c.Set("Top", 16.0 + (i / 4) * 32.0);
                c.Set("Width", 120.0);
                c.Set("Height", 26.0);
                c.Set("Text", "控件 " + i);
                dialog.AddChild(c);
            }
            return dialog;
        }

        /// <summary>iters=单轮操作次数，rounds=取几轮最小值。</summary>
        private static void Measure(StringBuilder sb, string name, int iters, int rounds, Func<object> body)
        {
            // 热身一轮
            try { body(); } catch { }
            double best = double.MaxValue;
            for (int r = 0; r < rounds; r++)
            {
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < iters; i++) body();
                sw.Stop();
                double ms = sw.Elapsed.TotalMilliseconds;
                if (ms < best) best = ms;
            }
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "{0,-22} {1,9:N2} ms total   {2,9:N4} ms/op   x{3}",
                name, best, best / Math.Max(1, iters), iters));
        }

        /// <summary>构造示例表单：controlCount 个控件（Button/TextBox/ComboBox/CheckBox/Label 轮转），前 comboItems 个下拉框各带 300 项，外加一个 300 项列表框。</summary>
        private static FdclControl MakeDialog(int controlCount, int itemCount, int comboItems)
        {
            var dialog = new FdclControl(FdclControlType.Dialog) { Name = "Perf", Key = "Perf" };
            dialog.Set("Width", 960.0);
            dialog.Set("Height", 720.0);
            dialog.Set("Text", "性能基准");
            string joined = null;
            if (itemCount > 0)
            {
                var parts = new string[itemCount];
                for (int i = 0; i < itemCount; i++) parts[i] = "项目 " + i.ToString("000", CultureInfo.InvariantCulture);
                joined = string.Join("\n", parts);
            }
            int combos = 0;
            int nBtn = 0, nTxt = 0, nCbo = 0, nChk = 0, nLbl = 0;
            for (int i = 0; i < controlCount; i++)
            {
                FdclControlType type;
                string key;
                switch (i % 5)
                {
                    case 0: type = FdclControlType.Button; key = "btn" + (nBtn++); break;
                    case 1: type = FdclControlType.TextBox; key = "txt" + (nTxt++); break;
                    case 2: type = FdclControlType.ComboBox; key = "cbo" + (nCbo++); break;
                    case 3: type = FdclControlType.CheckBox; key = "chk" + (nChk++); break;
                    default: type = FdclControlType.Label; key = "lbl" + (nLbl++); break;
                }
                var c = new FdclControl(type) { Name = key, Key = key };
                c.Set("Left", 16.0 + (i % 6) * 150.0);
                c.Set("Top", 16.0 + (i / 6) * 32.0);
                c.Set("Width", 120.0);
                c.Set("Height", 26.0);
                c.Set("Text", "控件 " + i);
                if (type == FdclControlType.ComboBox && joined != null && combos++ < comboItems)
                {
                    c.Set("Items", joined);
                }
                dialog.AddChild(c);
            }
            if (itemCount > 0)
            {
                var lst = new FdclControl(FdclControlType.ListBox) { Name = "lst0", Key = "lst0" };
                lst.Set("Left", 700.0);
                lst.Set("Top", 16.0);
                lst.Set("Width", 200.0);
                lst.Set("Height", 300.0);
                lst.Set("Items", joined);
                dialog.AddChild(lst);
            }
            return dialog;
        }
    }
}