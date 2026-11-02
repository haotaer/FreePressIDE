using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace FreePressIde.Editing
{
    /// <summary>
    /// HandyControl.dll 控件/属性目录：反射读 D:\FreePress\DLL\HandyControl.dll 的
    /// HandyControl.Controls 命名空间公共控件类型与依赖属性（DP），供 XAML 补全/悬停使用。
    /// </summary>
    public static class HandyControlCatalog
    {
        private static bool _loaded;
        private static readonly List<string> ControlNames = new List<string>();
        private static readonly Dictionary<string, List<string>> PropertiesByType = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        private static readonly string[] CommonWpfProps =
        {
            "Width","Height","Margin","Padding","HorizontalAlignment","VerticalAlignment","Background","Foreground",
            "FontSize","FontWeight","FontFamily","IsEnabled","Visibility","ToolTip","Content","Text","Tag","Style",
            "MinWidth","MinHeight","MaxWidth","MaxHeight","Opacity","HorizontalContentAlignment","VerticalContentAlignment"
        };

        private static void EnsureLoaded()
        {
            if (_loaded)
            {
                return;
            }
            _loaded = true;
            try
            {
                Assembly asm = Assembly.Load("HandyControl");
                foreach (Type t in asm.GetExportedTypes())
                {
                    if (t.Namespace == null || !t.Namespace.StartsWith("HandyControl.Controls", StringComparison.Ordinal))
                    {
                        continue;
                    }
                    if (!t.IsPublic || !typeof(FrameworkElement).IsAssignableFrom(t) || t.IsAbstract)
                    {
                        continue;
                    }
                    ControlNames.Add(t.Name);
                    var props = new List<string>();
                    foreach (FieldInfo f in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                    {
                        if (f.FieldType == typeof(DependencyProperty) && f.Name.EndsWith("Property", StringComparison.Ordinal))
                        {
                            string prop = f.Name.Substring(0, f.Name.Length - "Property".Length);
                            if (!string.IsNullOrEmpty(prop))
                            {
                                props.Add(prop);
                            }
                        }
                    }
                    props.Sort(StringComparer.OrdinalIgnoreCase);
                    PropertiesByType[t.Name] = props;
                }
            }
            catch
            {
                // HandyControl 未加载时跳过（仍可提供通用 WPF 补全）
            }
        }

        public static List<string> GetControlNames()
        {
            EnsureLoaded();
            return ControlNames.Distinct().OrderBy(x => x).ToList();
        }

        public static List<string> GetProperties(string typeName)
        {
            EnsureLoaded();
            var result = new List<string>(CommonWpfProps);
            if (!string.IsNullOrEmpty(typeName) && PropertiesByType.TryGetValue(typeName, out var dp))
            {
                result.AddRange(dp);
            }
            return result.Distinct().OrderBy(x => x).ToList();
        }

        public static bool IsHandyControlLoaded()
        {
            EnsureLoaded();
            return ControlNames.Count > 0;
        }
    }

    /// <summary>XAML 补全：HandyControl 控件名（hc: 后）+ 控件属性 + 通用 WPF 控件。</summary>
    public static class HandyXamlCompletion
    {
        private static readonly string[] CommonWpfControls =
        {
            "Button","TextBox","CheckBox","RadioButton","ComboBox","ListBox","Slider","ProgressBar","Label",
            "Grid","StackPanel","DockPanel","WrapPanel","Canvas","Border","Image","TabControl","DataGrid",
            "DatePicker","RichTextBox","TreeView","MenuItem","ToolBar","StatusBar","ScrollViewer","GroupBox",
            "Expander","UniformGrid","Viewbox","ContentControl","UserControl","Window"
        };

        /// <summary>text=文档全文, offset=光标位置。返回补全候选。</summary>
        public static List<string> GetCompletion(string text, int offset, string prefix, string prefixText)
        {
            var result = new List<string>();
            string before = text.Substring(0, offset);

            // 1) 正在输入 hc: 前缀 → 补 HandyControl 控件名
            int hcIndex = before.LastIndexOf("hc:", StringComparison.Ordinal);
            bool afterHcColon = hcIndex >= 0 && hcIndex + 3 == offset - prefix.Length + 0
                && (offset == before.Length && !before.Substring(hcIndex + 3).Contains("<"));
            if (before.EndsWith("hc:") || (before.EndsWith("hc:" + prefix, StringComparison.Ordinal) && before.Contains("hc:")))
            {
                foreach (string name in HandyControlCatalog.GetControlNames())
                {
                    result.Add("hc:" + name);
                }
                result.Add("hc:Window");
                return result.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => string.IsNullOrEmpty(prefix) || x.StartsWith("hc:" + prefix, StringComparison.OrdinalIgnoreCase) || x.StartsWith("hc:" + GetRaw(prefix), StringComparison.OrdinalIgnoreCase)).ToList();
            }

            // 2) 当前处于某个 <hc:元素 标签的属性位置 → 补该控件属性
            string elementType = DetectElementType(before);
            if (elementType != null && before.Contains("<hc:"))
            {
                string raw = elementType.StartsWith("hc:", StringComparison.OrdinalIgnoreCase) ? elementType.Substring(3) : elementType;
                result.AddRange(HandyControlCatalog.GetProperties(raw));
                result.Add("x:Name");
                return result.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => string.IsNullOrEmpty(prefix) || x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            // 3) 通用 WPF 控件名 + 常见属性
            result.AddRange(CommonWpfControls);
            result.AddRange(HandyControlCatalog.GetControlNames().Select(n => "hc:" + n));
            if (elementType != null)
            {
                result.AddRange(HandyControlCatalog.GetProperties(elementType));
                result.Add("x:Name");
            }
            else
            {
                result.AddRange(HandyControlCatalog.GetProperties(null));
            }
            result.Add("x:Name");
            result.Add("x:Key");
            result.Add("x:Class");
            return result.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => string.IsNullOrEmpty(prefix) || x.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private static string GetRaw(string prefix)
        {
            return prefix;
        }

        /// <summary>从光标前的文本中识别最近打开的 XML 元素标签名。</summary>
        private static string DetectElementType(string before)
        {
            int lt = before.LastIndexOf('<');
            if (lt < 0)
            {
                return null;
            }
            string after = before.Substring(lt + 1);
            if (after.StartsWith("/", StringComparison.Ordinal))
            {
                return null; // 闭合标签
            }
            int sp = after.IndexOf(' ');
            int gt = after.IndexOf('>');
            int end = -1;
            if (sp >= 0 && (gt < 0 || sp < gt))
            {
                end = sp;
            }
            else if (gt >= 0)
            {
                end = gt;
            }
            if (end <= 0)
            {
                return null;
            }
            return after.Substring(0, end);
        }
    }
}
