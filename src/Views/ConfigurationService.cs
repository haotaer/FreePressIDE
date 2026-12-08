using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/configuration/common/configuration.ts
    //  和 src/vs/workbench/browser/parts/preferences/preferencesEditor.ts
    //
    //  VS Code 的设置系统：
    //    - 扩展通过 contributes.configuration 声明设置 schema
    //    - WorkspaceConfigurationService 管理设置值的读写/合并/变更通知
    //    - 设置界面根据 schema 自动生成 UI（bool→勾选框, enum→下拉, string→输入框）
    //
    //  本实现将现有的 IdeSettings + ExtensionSettings 统一为
    //  WorkspaceConfigurationService + schema 驱动的设置界面。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 设置目标层级。对应 VS Code 的 ConfigurationTarget。
    /// </summary>
    public enum ConfigurationTarget
    {
        Default = 0,
        User = 1,
        Workspace = 2,
        Memory = 3
    }

    /// <summary>
    /// 配置变更事件参数。
    /// </summary>
    public sealed class ConfigurationChangedEventArgs
    {
        public List<string> AffectedKeys { get; set; } = new List<string>();
    }

    /// <summary>
    /// 配置服务。对应 VS Code 的 IConfigurationService。
    /// 管理所有设置项的读写、合并、变更通知。
    /// </summary>
    public sealed class WorkspaceConfigurationService
    {
        private static WorkspaceConfigurationService _instance;
        public static WorkspaceConfigurationService Instance
        {
            get { return _instance ?? (_instance = new WorkspaceConfigurationService()); }
        }

        // 设置值存储：key → value
        private readonly Dictionary<string, string> _values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // 设置 schema：key → definition
        private readonly Dictionary<string, ConfigurationSchema> _schemas =
            new Dictionary<string, ConfigurationSchema>(StringComparer.OrdinalIgnoreCase);

        /// <summary>设置变更事件。</summary>
        public event Action<ConfigurationChangedEventArgs> OnDidChangeConfiguration;

        /// <summary>注册设置 schema。</summary>
        public void RegisterSchema(string key, ConfigurationSchema schema)
        {
            if (string.IsNullOrEmpty(key) || schema == null) return;
            _schemas[key] = schema;
        }

        /// <summary>获取 schema。</summary>
        public ConfigurationSchema GetSchema(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            _schemas.TryGetValue(key, out ConfigurationSchema schema);
            return schema;
        }

        /// <summary>获取所有已注册的 schema。</summary>
        public IReadOnlyDictionary<string, ConfigurationSchema> AllSchemas => _schemas;

        /// <summary>读取设置值（字符串形式）。</summary>
        public string GetValue(string key, string defaultValue = null)
        {
            if (string.IsNullOrEmpty(key)) return defaultValue;
            _values.TryGetValue(key, out string value);
            return value ?? defaultValue;
        }

        /// <summary>读取设置值（泛型）。</summary>
        public T GetValue<T>(string key, T defaultValue = default(T))
        {
            string raw = GetValue(key);
            if (string.IsNullOrEmpty(raw)) return defaultValue;
            try
            {
                if (typeof(T) == typeof(bool))
                    return (T)(object)string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase);
                if (typeof(T) == typeof(int))
                    return (T)(object)int.Parse(raw);
                if (typeof(T) == typeof(double))
                    return (T)(object)double.Parse(raw);
                return (T)Convert.ChangeType(raw, typeof(T));
            }
            catch { return defaultValue; }
        }

        /// <summary>写入设置值。</summary>
        public void SetValue(string key, string value, ConfigurationTarget target = ConfigurationTarget.User)
        {
            if (string.IsNullOrEmpty(key)) return;
            string old = GetValue(key);
            if (string.Equals(old, value, StringComparison.Ordinal)) return;
            _values[key] = value;
            OnDidChangeConfiguration?.Invoke(new ConfigurationChangedEventArgs
            {
                AffectedKeys = { key }
            });
        }

        /// <summary>批量读取设置（返回 key-value 字典）。</summary>
        public Dictionary<string, string> GetValues()
        {
            return new Dictionary<string, string>(_values, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>从字典批量加载设置。</summary>
        public void LoadValues(Dictionary<string, string> values)
        {
            if (values == null) return;
            foreach (var kv in values)
            {
                _values[kv.Key] = kv.Value;
            }
        }
    }

    /// <summary>
    /// 设置项 schema。对应 VS Code 的 IConfigurationPropertySchema。
    /// </summary>
    public sealed class ConfigurationSchema
    {
        /// <summary>类型：boolean / string / number / integer / array / object。</summary>
        public string Type { get; set; } = "string";

        /// <summary>显示标题。</summary>
        public string Title { get; set; }

        /// <summary>说明文字。</summary>
        public string Description { get; set; }

        /// <summary>默认值。</summary>
        public string Default { get; set; }

        /// <summary>枚举可选值（Type=string/number 时有效）。</summary>
        public List<string> EnumValues { get; set; } = new List<string>();

        /// <summary>枚举显示标签。</summary>
        public List<string> EnumLabels { get; set; } = new List<string>();

        /// <summary>贡献来源（扩展 ID）。</summary>
        public string Source { get; set; } = "builtin";

        /// <summary>分类。</summary>
        public string Category { get; set; }

        public bool IsBoolean => string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase);
        public bool IsNumber => string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase)
            || string.Equals(Type, "integer", StringComparison.OrdinalIgnoreCase);
        public bool HasEnum => EnumValues != null && EnumValues.Count > 0;
    }

    /// <summary>
    /// 设置界面控件。对应 VS Code 的 Settings Editor。
    /// 根据 schema 自动生成：bool→勾选框, enum→下拉, 其余→输入框。
    /// </summary>
    public class SettingsEditorControl : UserControl
    {
        private readonly ScrollViewer _scrollViewer;
        private readonly StackPanel _rootPanel;
        private string _filterText;

        /// <summary>创建设置编辑器。</summary>
        public SettingsEditorControl()
        {
            _scrollViewer = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = new Thickness(12)
            };
            IdeTheme.Bind(_scrollViewer, Control.BackgroundProperty, IdeTheme.BackgroundKey);

            _rootPanel = new StackPanel();

            // 搜索框
            var searchBox = new TextBox
            {
                FontSize = 13,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 0, 0, 8)
            };
            IdeTheme.Input(searchBox);
            searchBox.TextChanged += (s, e) =>
            {
                _filterText = searchBox.Text?.ToLowerInvariant() ?? "";
                Rebuild();
            };
            _rootPanel.Children.Add(searchBox);

            _scrollViewer.Content = _rootPanel;
            Content = _scrollViewer;

            WorkspaceConfigurationService.Instance.OnDidChangeConfiguration += (e) => Rebuild();
            Rebuild();
        }

        /// <summary>重建设置项列表。</summary>
        public void Rebuild()
        {
            // 保留搜索框
            var searchBox = _rootPanel.Children.OfType<TextBox>().FirstOrDefault();
            _rootPanel.Children.Clear();
            if (searchBox != null) _rootPanel.Children.Add(searchBox);

            var schemas = WorkspaceConfigurationService.Instance.AllSchemas
                .OrderBy(kv => kv.Value.Category ?? "")
                .ThenBy(kv => kv.Key)
                .ToList();

            string lastCategory = null;
            foreach (var kv in schemas)
            {
                string key = kv.Key;
                ConfigurationSchema schema = kv.Value;

                // 过滤
                if (!string.IsNullOrEmpty(_filterText))
                {
                    bool match = (key?.ToLowerInvariant().Contains(_filterText) == true)
                        || (schema.Title?.ToLowerInvariant().Contains(_filterText) == true)
                        || (schema.Description?.ToLowerInvariant().Contains(_filterText) == true);
                    if (!match) continue;
                }

                // 分类标题
                string category = schema.Category ?? "其他";
                if (category != lastCategory)
                {
                    var catHeader = new TextBlock
                    {
                        Text = category,
                        FontSize = 13,
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, 12, 0, 4)
                    };
                    IdeTheme.Fore(catHeader);
                    _rootPanel.Children.Add(catHeader);
                    lastCategory = category;
                }

                _rootPanel.Children.Add(CreateSettingRow(key, schema));
            }
        }

        /// <summary>创建一行设置项。</summary>
        private FrameworkElement CreateSettingRow(string key, ConfigurationSchema schema)
        {
            var border = new Border
            {
                Padding = new Thickness(0, 4, 0, 6),
                Margin = new Thickness(0, 0, 0, 2),
                BorderThickness = new Thickness(0, 0, 0, 1)
            };
            IdeTheme.Bind(border, Border.BorderBrushProperty, IdeTheme.BorderKey);

            var stack = new StackPanel();

            // 标题
            var title = new TextBlock
            {
                Text = schema.Title ?? key.Substring(key.LastIndexOf('.') + 1),
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.Fore(title);
            stack.Children.Add(title);

            // 描述
            if (!string.IsNullOrEmpty(schema.Description))
            {
                var desc = new TextBlock
                {
                    Text = schema.Description,
                    FontSize = 11,
                    Opacity = 0.6,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                IdeTheme.ForeDim(desc);
                stack.Children.Add(desc);
            }

            // 键名
            var keyText = new TextBlock
            {
                Text = key,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 10,
                Opacity = 0.5,
                TextWrapping = TextWrapping.Wrap
            };
            IdeTheme.ForeDim(keyText);
            stack.Children.Add(keyText);

            // 值编辑器
            string currentValue = WorkspaceConfigurationService.Instance.GetValue(key, schema.Default);

            FrameworkElement editor;
            if (schema.IsBoolean)
            {
                var check = new CheckBox
                {
                    IsChecked = string.Equals(currentValue, "true", StringComparison.OrdinalIgnoreCase),
                    Margin = new Thickness(0, 4, 0, 0),
                    Content = schema.Title
                };
                IdeTheme.Fore(check);
                check.Checked += (s, e) => WorkspaceConfigurationService.Instance.SetValue(key, "true");
                check.Unchecked += (s, e) => WorkspaceConfigurationService.Instance.SetValue(key, "false");
                editor = check;
            }
            else if (schema.HasEnum)
            {
                var combo = new ComboBox { Width = 250, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
                IdeTheme.Input(combo);
                foreach (string opt in schema.EnumValues) combo.Items.Add(opt);
                int idx = schema.EnumValues.FindIndex(o => string.Equals(o, currentValue, StringComparison.OrdinalIgnoreCase));
                combo.SelectedIndex = idx >= 0 ? idx : -1;
                combo.SelectionChanged += (s, e) =>
                {
                    string sel = combo.SelectedItem as string;
                    if (sel != null) WorkspaceConfigurationService.Instance.SetValue(key, sel);
                };
                editor = combo;
            }
            else
            {
                var input = new TextBox
                {
                    Width = 250,
                    FontSize = 12,
                    Text = currentValue ?? string.Empty,
                    Margin = new Thickness(0, 4, 0, 0),
                    Padding = new Thickness(4, 2, 4, 2)
                };
                IdeTheme.Input(input);
                input.LostFocus += (s, e) => WorkspaceConfigurationService.Instance.SetValue(key, input.Text);
                editor = input;
            }

            stack.Children.Add(editor);
            border.Child = stack;
            return border;
        }
    }
}
