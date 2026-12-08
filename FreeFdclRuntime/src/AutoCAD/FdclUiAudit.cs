using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 运行时控件覆盖自检：把 FdclControlType 里的每种控件都真正构造成 WPF 元素，
    /// 用来验证「工具箱里有的类型，运行时都能建出来」。
    ///
    /// 只在进程内跑（tools/fdcl-runtime-check 反射调用），不暴露成 LISP 命令：
    /// 在 AutoCAD 的 LISP 上下文里批量建控件没有消息泵，实测会把进程带崩，
    /// 所以这项检查放在独立宿主里做，加载的仍是发布目录里的同一份 DLL。
    /// </summary>
    internal static class FdclUiAudit
    {
        /// <summary>全量检查；filter 为空时测所有类型，否则只测名字包含 filter 的类型。返回可读报告。</summary>
        internal static string Audit(string filter)
        {
            var lines = new List<string>();
            int pass = 0, fail = 0;

            foreach (FdclControlType type in Enum.GetValues(typeof(FdclControlType)))
            {
                if (type == FdclControlType.Dialog) continue;
                string name = type.ToString();
                if (!string.IsNullOrEmpty(filter) &&
                    name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;

                string error = TryBuild(type);
                if (error == null) { pass++; lines.Add("  PASS  " + name); }
                else { fail++; lines.Add("  FAIL  " + name + "  " + error); }
            }

            var sb = new StringBuilder();
            sb.AppendLine("── FDCL 运行时控件覆盖 ──");
            foreach (string line in lines) sb.AppendLine(line);
            sb.AppendLine("fdcl-runtime-check: " + (fail == 0 ? "PASS" : "FAILED") +
                          " (pass=" + pass + " fail=" + fail + ")");
            return sb.ToString().TrimEnd();
        }

        /// <summary>构造一张只有一个控件的对话框；成功返回 null，失败返回原因。</summary>
        private static string TryBuild(FdclControlType type)
        {
            try
            {
                var dialog = new FdclControl(FdclControlType.Dialog) { Name = "audit", Key = "audit" };
                dialog.Set("Width", 420.0);
                dialog.Set("Height", 260.0);

                var ctrl = new FdclControl(type) { Name = "c1", Key = "c1" };
                ctrl.Set("Left", 12.0);
                ctrl.Set("Top", 12.0);
                ctrl.Set("Width", 160.0);
                ctrl.Set("Height", 28.0);
                SeedRuntimeProps(ctrl);

                if (FdclControl.IsContainerType(type) || type == FdclControlType.TabItem)
                {
                    var leaf = new FdclControl(FdclControlType.Label) { Name = "leaf", Key = "leaf" };
                    leaf.Set("Left", 4.0);
                    leaf.Set("Top", 4.0);
                    leaf.Set("Width", 80.0);
                    leaf.Set("Height", 20.0);
                    leaf.Set("Text", "x");
                    ctrl.AddChild(leaf);
                }
                dialog.AddChild(ctrl);

                var host = new FdclFormHost
                {
                    ProjectKey = "AUDIT",
                    FormName = "audit",
                    Format = "fdcl",
                    Theme = FdclTheme.Current,
                    Dialog = dialog
                };

                FrameworkElement element = FdclUiBuilder.Build(dialog, host);
                if (element == null) return "构建返回 null";

                // 占位判定：没实现的类型在运行时会退化成「[类型名]」灰字块，等于没做
                string placeholder = FindPlaceholder(element);
                if (placeholder != null) return "占位：" + placeholder;
                return null;
            }
            catch (Exception ex)
            {
                Exception inner = ex;
                while (inner.InnerException != null) inner = inner.InnerException;
                return inner.GetType().Name + ": " + inner.Message;
            }
        }

        /// <summary>给自检控件灌几条典型属性，让 Items 类分支也被走到。</summary>
        private static void SeedRuntimeProps(FdclControl ctrl)
        {
            switch (ctrl.Type)
            {
                case FdclControlType.ComboBox:
                case FdclControlType.ListBox:
                case FdclControlType.CheckedListBox:
                case FdclControlType.AutoCompleteBox:
                case FdclControlType.Transfer:
                case FdclControlType.SplitButton:
                case FdclControlType.Menu:
                case FdclControlType.ContextMenu:
                case FdclControlType.ToolBar:
                    ctrl.Set("Items", "A|B|C");
                    break;
                case FdclControlType.ListView:
                    ctrl.Set("Columns", "名称|数量");
                    ctrl.Set("Items", "甲|1");
                    break;
                case FdclControlType.TreeView:
                    ctrl.Set("Items", "根");
                    break;
                case FdclControlType.DataGrid:
                    ctrl.Set("Columns", "名称|数量");
                    break;
                case FdclControlType.StepBar:
                    ctrl.Set("Steps", "一|二|三");
                    break;
                case FdclControlType.TimeLine:
                    ctrl.Set("Items", "一|二");
                    break;
                case FdclControlType.Rating:
                    ctrl.Set("Value", 3.0);
                    break;
                case FdclControlType.TabItem:
                    ctrl.Set("Header", "页1");
                    break;
                case FdclControlType.OkOnly:
                    ctrl.Set("AcceptText", "确定");
                    break;
                case FdclControlType.OkCancel:
                case FdclControlType.OkCancelHelp:
                case FdclControlType.OkCancelError:
                    ctrl.Set("AcceptText", "确定");
                    ctrl.Set("CancelText", "取消");
                    break;
            }
        }

        private static string FindPlaceholder(DependencyObject node)
        {
            var text = node as TextBlock;
            if (text != null && text.Text != null &&
                text.Text.StartsWith("[", StringComparison.Ordinal))
                return text.Text;

            int count = VisualTreeHelper.GetChildrenCount(node);
            for (int i = 0; i < count; i++)
            {
                string hit = FindPlaceholder(VisualTreeHelper.GetChild(node, i));
                if (hit != null) return hit;
            }

            var content = node as ContentControl;
            if (content?.Content is DependencyObject contentNode)
            {
                string hit = FindPlaceholder(contentNode);
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
