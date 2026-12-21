using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using FreePressIde.Fdcl.AutoCAD;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 渲染选项。
    ///
    /// 显示层已统一到运行时的 FdclFormHost + FdclUiBuilder：
    /// 这里只保留“设计态/预览态”的开关，不再另走一套视觉树。
    /// 旧字段（Selected/OnSelect/Values/OnEvent/UseHandyControl）仅为调用方源码兼容保留。
    /// </summary>
    public sealed class FdclRenderOptions
    {
        /// <summary>true 才接线控件事件（设计器预览传 false，点击/输入不派发事件）。</summary>
        public bool Interactive = true;
        public FdclControl Selected;
        public Action<FdclControl> OnSelect;
        public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public Action<FdclControl, string> OnEvent;
        /// <summary>兼容旧签名保留；显示层统一后不再按此开关切换控件实现。</summary>
        public bool UseHandyControl = true;
    }

    /// <summary>
    /// Fdcl → WPF 视觉树（唯一显示层入口）。
    ///
    /// 以前设计器预览与运行时各有一套渲染器（FdclRenderer / FdclUiBuilder）。
    /// 现在统一由 <see cref="FdclUiBuilder.Build"/> 构建，本类只负责：
    ///   · 给设计器用的元素 → FdclControl 反查映射（点选/命中/选中框）；
    ///   · 保留原有 <see cref="Render"/> 调用签名。
    /// 这样设计器里看到的界面就是 CAD 里弹出的那一份。
    /// </summary>
    public static class FdclRenderer
    {
        /// <summary>设计器专用：元素 → 它对应的 FdclControl，用于画布上点选/命中测试。</summary>
        public static readonly DependencyProperty DesignerControlProperty =
            DependencyProperty.RegisterAttached("DesignerControl", typeof(object), typeof(FdclRenderer),
                new PropertyMetadata(null));

        public static void SetDesignerControl(DependencyObject element, object value)
        {
            if (element != null) element.SetValue(DesignerControlProperty, value);
        }

        public static FdclControl GetDesignerControl(DependencyObject element)
        {
            return element == null ? null : element.GetValue(DesignerControlProperty) as FdclControl;
        }

        /// <summary>
        /// 把 FdclControl 渲染为 WPF FrameworkElement（与运行态同一份 FdclUiBuilder）。
        /// </summary>
        public static FrameworkElement Render(FdclControl control, FdclRenderOptions opt)
        {
            if (control == null) return null;
            if (opt == null) opt = new FdclRenderOptions();

            var host = new FdclFormHost
            {
                ProjectKey = "Design",
                FormName = string.IsNullOrEmpty(control.Name) ? "Dialog" : control.Name,
                Dialog = control,
                Format = "fdcl",
                Theme = FdclTheme.Current,
                SuppressEvents = !opt.Interactive
            };

            FrameworkElement root = FdclUiBuilder.Build(control, host);
            if (root == null) return null;

            AttachDesignerMap(root, control);
            return root;
        }

        /// <summary>给整棵树挂上元素 → FdclControl 的反查映射（根节点对应 dialog 自身）。</summary>
        private static void AttachDesignerMap(FrameworkElement root, FdclControl dialog)
        {
            var visited = new HashSet<DependencyObject>();
            var pending = new Stack<FrameworkElement>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                FrameworkElement element = pending.Pop();
                if (element == null || !visited.Add(element)) continue;

                FdclControl owner = FdclUiBuilder.OwnerOf(element);
                if (owner == null && ReferenceEquals(element, root)) owner = dialog;
                if (owner != null) SetDesignerControl(element, owner);

                foreach (object child in ChildObjects(element))
                {
                    FrameworkElement fe = child as FrameworkElement;
                    if (fe != null) pending.Push(fe);
                }
            }
        }

        private static IEnumerable<object> ChildObjects(DependencyObject node)
        {
            if (node == null) yield break;

            var panel = node as Panel;
            if (panel != null)
            {
                foreach (UIElement child in panel.Children) yield return child;
            }
            var decorator = node as Decorator;
            if (decorator != null && decorator.Child != null) yield return decorator.Child;
            var content = node as ContentControl;
            if (content != null && content.Content != null) yield return content.Content;
            var items = node as ItemsControl;
            if (items != null)
            {
                foreach (object item in items.Items) yield return item;
            }
            foreach (object child in LogicalTreeHelper.GetChildren(node)) yield return child;
        }
    }
}
