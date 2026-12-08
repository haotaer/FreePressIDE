﻿using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  466. Smart Alignment Guides — 智能对齐线
    //     参考: Visual Studio / Blend designer snap lines
    // ════════════════════════════════════════════════════════════════

    public sealed class SnapLine { public double Position { get; set; } public bool IsHorizontal { get; set; } public double Start { get; set; } public double End { get; set; } public string Type { get; set; } }

    public sealed class SmartAlignmentService
    {
        private static readonly Lazy<SmartAlignmentService> _instance = new Lazy<SmartAlignmentService>(() => new SmartAlignmentService());
        public static SmartAlignmentService Instance => _instance.Value;
        public double SnapThreshold { get; set; } = 5.0;
        public bool ShowGrid { get; set; } = true;
        public double GridSize { get; set; } = 8.0;
        public bool EnableSnapToGrid { get; set; } = true;
        public bool EnableSnapToControls { get; set; } = true;
        private SmartAlignmentService() { }

        public List<SnapLine> CalculateSnapLines(Rect draggingBounds, List<Rect> otherControls)
        {
            var lines = new List<SnapLine>();
            if (!EnableSnapToControls) return lines;

            foreach (var ctrl in otherControls)
            {
                // 水平对齐：上边对齐、下边对齐、中线对齐
                double[] dragYPositions = { draggingBounds.Top, draggingBounds.Bottom, draggingBounds.Top + draggingBounds.Height / 2 };
                double[] ctrlYPositions = { ctrl.Top, ctrl.Bottom, ctrl.Top + ctrl.Height / 2 };
                for (int i = 0; i < 3; i++) { if (Math.Abs(dragYPositions[i] - ctrlYPositions[i]) < SnapThreshold) { lines.Add(new SnapLine { Position = ctrlYPositions[i], IsHorizontal = true, Start = Math.Min(draggingBounds.Left, ctrl.Left), End = Math.Max(draggingBounds.Right, ctrl.Right), Type = i == 2 ? "center" : (i == 0 ? "top" : "bottom") }); break; } }
                // 垂直对齐：左边对齐、右边对齐、中线对齐
                double[] dragXPositions = { draggingBounds.Left, draggingBounds.Right, draggingBounds.Left + draggingBounds.Width / 2 };
                double[] ctrlXPositions = { ctrl.Left, ctrl.Right, ctrl.Left + ctrl.Width / 2 };
                for (int i = 0; i < 3; i++) { if (Math.Abs(dragXPositions[i] - ctrlXPositions[i]) < SnapThreshold) { lines.Add(new SnapLine { Position = ctrlXPositions[i], IsHorizontal = false, Start = Math.Min(draggingBounds.Top, ctrl.Top), End = Math.Max(draggingBounds.Bottom, ctrl.Bottom), Type = i == 2 ? "center" : (i == 0 ? "left" : "right") }); break; } }
            }
            return lines;
        }

        public Point SnapToGrid(Point position) { if (!EnableSnapToGrid) return position; return new Point(Math.Round(position.X / GridSize) * GridSize, Math.Round(position.Y / GridSize) * GridSize); }
        public Point SnapToControls(Point position, Size draggingSize, List<Rect> others) { if (!EnableSnapToControls) return position; var bounds = new Rect(position, draggingSize); var snapX = (double?)null; var snapY = (double?)null; foreach (var ctrl in others) { foreach (var cx in new[] { ctrl.Left, ctrl.Right, ctrl.Left + ctrl.Width / 2 }) foreach (var dx in new[] { bounds.Left, bounds.Right, bounds.Left + bounds.Width / 2 }) if (Math.Abs(dx - cx) < SnapThreshold) snapX = cx - (dx - position.X); foreach (var cy in new[] { ctrl.Top, ctrl.Bottom, ctrl.Top + ctrl.Height / 2 }) foreach (var dy in new[] { bounds.Top, bounds.Bottom, bounds.Top + bounds.Height / 2 }) if (Math.Abs(dy - cy) < SnapThreshold) snapY = cy - (dy - position.Y); } return new Point(snapX ?? position.X, snapY ?? position.Y); }
    }

    // ════════════════════════════════════════════════════════════════
    //  467. Designer Drag & Drop Enhancer — 设计器拖放增强
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerDragDropState { public bool IsDragging { get; set; } public Point StartPosition { get; set; } public Point CurrentPosition { get; set; } public FrameworkElement DraggedElement { get; set; } public FrameworkElement DropTarget { get; set; } public int InsertIndex { get; set; } = -1; public bool CopyOnDrop { get; set; } }

    public sealed class DesignerDragDropEnhancer
    {
        private static readonly Lazy<DesignerDragDropEnhancer> _instance = new Lazy<DesignerDragDropEnhancer>(() => new DesignerDragDropEnhancer());
        public static DesignerDragDropEnhancer Instance => _instance.Value;
        public DesignerDragDropState State { get; } = new DesignerDragDropState();
        public Action<FrameworkElement, FrameworkElement> OnDropped { get; set; }
        public Action OnDragStarted { get; set; }
        public Action OnDragCompleted { get; set; }
        private DesignerDragDropEnhancer() { }

        public void StartDrag(FrameworkElement element, Point startPosition) { State.IsDragging = true; State.DraggedElement = element; State.StartPosition = startPosition; State.CurrentPosition = startPosition; OnDragStarted?.Invoke(); }
        public void UpdateDrag(Point currentPosition) { if (!State.IsDragging) return; State.CurrentPosition = currentPosition; }
        public FrameworkElement EndDrag(FrameworkElement dropTarget) { if (!State.IsDragging) return null; var result = State.DraggedElement; OnDropped?.Invoke(result, dropTarget); State.IsDragging = false; State.DraggedElement = null; State.DropTarget = null; OnDragCompleted?.Invoke(); return result; }
        public void CancelDrag() { State.IsDragging = false; State.DraggedElement = null; OnDragCompleted?.Invoke(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  468. Smart Property Panel — 智能属性面板
    //     参考: Visual Studio Properties window
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerPropertyGrid : Window
    {
        private readonly DataGrid _grid;
        private readonly ComboBox _categoryCombo;
        private object _selectedObject;

        public DesignerPropertyGrid()
        {
            Title = "属性"; Width = 300; Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            IdeTheme.Apply(this);
            var panel = new StackPanel { Margin = new Thickness(4) };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            _categoryCombo = new ComboBox { Width = 120, Margin = new Thickness(0, 0, 4, 0) };
            _categoryCombo.Items.Add("全部"); _categoryCombo.Items.Add("布局"); _categoryCombo.Items.Add("外观"); _categoryCombo.Items.Add("行为"); _categoryCombo.SelectedIndex = 0;
            toolbar.Children.Add(_categoryCombo);
            panel.Children.Add(toolbar);
            _grid = new DataGrid { AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false, HeadersVisibility = DataGridHeadersVisibility.Column };
            _grid.Columns.Add(new DataGridTextColumn { Header = "属性", Binding = new System.Windows.Data.Binding("Name"), Width = 100 });
            _grid.Columns.Add(new DataGridTextColumn { Header = "值", Binding = new System.Windows.Data.Binding("Value"), Width = 150 });
            IdeTheme.Back(_grid);
            panel.Children.Add(_grid);
            Content = panel;
        }

        public object SelectedObject
        {
            get => _selectedObject;
            set { _selectedObject = value; RefreshGrid(); }
        }

        private void RefreshGrid()
        {
            if (_selectedObject == null) { _grid.ItemsSource = null; return; }
            var props = new List<PropertyRow>();
            foreach (PropertyDescriptor prop in TypeDescriptor.GetProperties(_selectedObject))
            {
                if (prop.IsBrowsable) { try { props.Add(new PropertyRow { Name = prop.Name, Value = prop.GetValue(_selectedObject)?.ToString() ?? "", Category = prop.Category }); } catch { } }
            }
            _grid.ItemsSource = props;
        }
    }

    public sealed class PropertyRow { public string Name { get; set; } public string Value { get; set; } public string Category { get; set; } }

    // ════════════════════════════════════════════════════════════════
    //  469. Designer Code Generator — 设计器代码生成器
    //     生成 DCL / FDCL / XAML / C# 代码
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerControlInfo { public string Type { get; set; } public string Name { get; set; } public double X { get; set; } public double Y { get; set; } public double Width { get; set; } public double Height { get; set; } public Dictionary<string, string> Properties { get; set; } = new Dictionary<string, string>(); public List<DesignerControlInfo> Children { get; set; } = new List<DesignerControlInfo>(); }

    public sealed class DesignerCodeGenerator
    {
        private static readonly Lazy<DesignerCodeGenerator> _instance = new Lazy<DesignerCodeGenerator>(() => new DesignerCodeGenerator());
        public static DesignerCodeGenerator Instance => _instance.Value;
        private DesignerCodeGenerator() { }

        public string GenerateDcl(DesignerControlInfo root)
        {
            var sb = new StringBuilder();
            sb.AppendLine(root.Name + " : dialog {");
            sb.AppendLine(string.Format("  label = \"{0}\";", root.Properties.GetValueOrDefault("label", root.Name)));
            sb.AppendLine(string.Format("  width = {0}; height = {1};", (int)root.Width, (int)root.Height));
            foreach (var child in root.Children) GenerateDclControl(sb, child, 2);
            sb.AppendLine("}");
            return sb.ToString();
        }

        private void GenerateDclControl(StringBuilder sb, DesignerControlInfo ctrl, int indent)
        {
            string pad = new string(' ', indent * 2);
            sb.AppendLine(pad + ctrl.Type + " {");
            if (!string.IsNullOrEmpty(ctrl.Name)) sb.AppendLine(pad + "  key = \"" + ctrl.Name + "\";");
            if (ctrl.Width > 0) sb.AppendLine(pad + "  width = " + (int)ctrl.Width + ";");
            if (ctrl.Height > 0) sb.AppendLine(pad + "  height = " + (int)ctrl.Height + ";");
            foreach (var prop in ctrl.Properties) sb.AppendLine(pad + "  " + prop.Key + " = \"" + prop.Value + "\";");
            foreach (var child in ctrl.Children) GenerateDclControl(sb, child, indent + 1);
            sb.AppendLine(pad + "}");
        }

        public string GenerateFdcl(DesignerControlInfo root)
        {
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine("  \"type\": \"Dialog\",");
            sb.AppendLine("  \"name\": \"" + root.Name + "\",");
            sb.AppendLine("  \"key\": \"" + (root.Properties.GetValueOrDefault("key", root.Name)) + "\",");
            sb.AppendLine("  \"title\": \"" + root.Properties.GetValueOrDefault("label", root.Name) + "\",");
            sb.AppendLine("  \"width\": " + root.Width + ",");
            sb.AppendLine("  \"height\": " + root.Height + ",");
            sb.AppendLine("  \"children\": [");
            for (int i = 0; i < root.Children.Count; i++) GenerateFdclControl(sb, root.Children[i], 4, i == root.Children.Count - 1);
            sb.AppendLine("  ]");
            sb.AppendLine("}");
            return sb.ToString();
        }

        private void GenerateFdclControl(StringBuilder sb, DesignerControlInfo ctrl, int indent, bool isLast)
        {
            string pad = new string(' ', indent * 2);
            sb.AppendLine(pad + "{");
            sb.AppendLine(pad + "  \"type\": \"" + ctrl.Type + "\",");
            sb.AppendLine(pad + "  \"name\": \"" + ctrl.Name + "\",");
            sb.AppendLine(pad + "  \"x\": " + ctrl.X + ", \"y\": " + ctrl.Y + ",");
            sb.AppendLine(pad + "  \"width\": " + ctrl.Width + ", \"height\": " + ctrl.Height);
            if (ctrl.Children.Count > 0) { sb.AppendLine(pad + "  ,\"children\": ["); for (int i = 0; i < ctrl.Children.Count; i++) GenerateFdclControl(sb, ctrl.Children[i], indent + 2, i == ctrl.Children.Count - 1); sb.AppendLine(pad + "  ]"); }
            sb.AppendLine(pad + "}" + (isLast ? "" : ","));
        }

        public string GenerateXaml(DesignerControlInfo root)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<Window x:Class=\"" + root.Name + "\"");
            sb.AppendLine("        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            sb.AppendLine("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            sb.AppendLine("        Title=\"" + root.Properties.GetValueOrDefault("label", root.Name) + "\"");
            sb.AppendLine("        Width=\"" + root.Width + "\" Height=\"" + root.Height + "\">");
            sb.AppendLine("  <Grid>");
            foreach (var child in root.Children) GenerateXamlControl(sb, child, 2);
            sb.AppendLine("  </Grid>");
            sb.AppendLine("</Window>");
            return sb.ToString();
        }

        private void GenerateXamlControl(StringBuilder sb, DesignerControlInfo ctrl, int indent)
        {
            string pad = new string(' ', indent * 2);
            var wpfType = MapToWpfType(ctrl.Type);
            sb.Append(pad + "<" + wpfType);
            if (!string.IsNullOrEmpty(ctrl.Name)) sb.Append(" x:Name=\"" + ctrl.Name + "\"");
            sb.Append(" Margin=\"" + ctrl.X + "," + ctrl.Y + ",0,0\"");
            if (ctrl.Width > 0) sb.Append(" Width=\"" + ctrl.Width + "\"");
            if (ctrl.Height > 0) sb.Append(" Height=\"" + ctrl.Height + "\"");
            foreach (var prop in ctrl.Properties) { var wpfProp = MapToWpfProperty(prop.Key); if (!string.IsNullOrEmpty(wpfProp)) sb.Append(" " + wpfProp + "=\"" + prop.Value + "\""); }
            if (ctrl.Children.Count > 0) { sb.AppendLine(">"); foreach (var child in ctrl.Children) GenerateXamlControl(sb, child, indent + 1); sb.AppendLine(pad + "</" + wpfType + ">"); }
            else sb.AppendLine("/>");
        }

        private string MapToWpfType(string dclType) { var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "button", "Button" }, { "edit_box", "TextBox" }, { "text", "TextBlock" }, { "list_box", "ListBox" }, { "toggle", "CheckBox" }, { "radio_button", "RadioButton" }, { "slider", "Slider" }, { "image", "Image" }, { "popup_list", "ComboBox" }, { "column", "ColumnDefinition" }, { "row", "RowDefinition" }, { "boxed_column", "GroupBox" } }; return map.TryGetValue(dclType, out var wpf) ? wpf : "ContentControl"; }
        private string MapToWpfProperty(string dclProp) { var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "label", "Content" }, { "width", "Width" }, { "height", "Height" }, { "value", "Text" }, { "is_enabled", "IsEnabled" }, { "is_tab_stop", "IsTabStop" } }; return map.TryGetValue(dclProp, out var wpf) ? wpf : null; }
    }

    // ════════════════════════════════════════════════════════════════
    //  470. XAML Live Preview — XAML 实时预览
    //     参考: Visual Studio XAML Designer
    // ════════════════════════════════════════════════════════════════

    public sealed class XamlLivePreviewWindow : Window
    {
        private readonly Border _previewBorder;
        private readonly TextBox _xamlInput;
        private readonly DispatcherTimer _updateTimer;

        public XamlLivePreviewWindow()
        {
            Title = "XAML 实时预览"; Width = 1000; Height = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            IdeTheme.Apply(this);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _previewBorder = new Border { BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)) };
            Grid.SetColumn(_previewBorder, 0); grid.Children.Add(_previewBorder);

            var splitter = new GridSplitter { Width = 5, HorizontalAlignment = HorizontalAlignment.Stretch, Background = Brushes.Gray };
            Grid.SetColumn(splitter, 1); grid.Children.Add(splitter);

            _xamlInput = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontFamily = new FontFamily("Consolas"), FontSize = 12 };
            _xamlInput.Text = "<StackPanel>\n  <Button Content=\"Hello\" Width=\"100\" Height=\"30\"/>\n  <TextBlock Text=\"World\" FontSize=\"20\"/>\n</StackPanel>";
            IdeTheme.Back(_xamlInput);
            Grid.SetColumn(_xamlInput, 2); grid.Children.Add(_xamlInput);

            Content = grid;
            _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _updateTimer.Tick += (s, e) => { _updateTimer.Stop(); UpdatePreview(); };
            _xamlInput.TextChanged += (s, e) => _updateTimer.Stop();
            _xamlInput.TextChanged += (s, e) => _updateTimer.Start();
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            try
            {
                var xaml = _xamlInput.Text.Trim();
                if (string.IsNullOrEmpty(xaml)) { _previewBorder.Child = null; return; }
                // 使用 XamlReader 解析（简化版）
                var content = System.Windows.Markup.XamlReader.Parse(xaml) as UIElement;
                _previewBorder.Child = content;
            }
            catch (Exception ex) { _previewBorder.Child = new TextBlock { Text = "解析错误: " + ex.Message, Foreground = Brushes.Red, Margin = new Thickness(8) }; }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  471. DCL → WPF Migration Assistant — DCL 到 WPF 迁移助手
    // ════════════════════════════════════════════════════════════════

    public sealed class DclToWpfMigrator
    {
        private static readonly Lazy<DclToWpfMigrator> _instance = new Lazy<DclToWpfMigrator>(() => new DclToWpfMigrator());
        public static DclToWpfMigrator Instance => _instance.Value;
        private DclToWpfMigrator() { }

        public string Migrate(string dclSource)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<Window xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
            sb.AppendLine("        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
            // 解析 DCL 对话框
            var dialogMatch = Regex.Match(dclSource, @"(\w+)\s*:\s*dialog\s*\{([^}]+)\}");
            if (dialogMatch.Success)
            {
                var dialogName = dialogMatch.Groups[1].Value;
                var dialogBody = dialogMatch.Groups[2].Value;
                var labelMatch = Regex.Match(dialogBody, @"label\s*=\s*""([^""]+)""");
                var widthMatch = Regex.Match(dialogBody, @"width\s*=\s*(\d+)");
                var heightMatch = Regex.Match(dialogBody, @"height\s*=\s*(\d+)");
                sb.AppendLine("        Title=\"" + (labelMatch.Success ? labelMatch.Groups[1].Value : dialogName) + "\"");
                sb.AppendLine("        Width=\"" + (widthMatch.Success ? widthMatch.Groups[1].Value : "400") + "\" Height=\"" + (heightMatch.Success ? heightMatch.Groups[1].Value : "300") + "\">");
            }
            else { sb.AppendLine("        Title=\"Converted Dialog\" Width=\"400\" Height=\"300\">"); }
            sb.AppendLine("  <StackPanel Margin=\"10\">");
            // 解析控件
            var controlPattern = @"(\w+)\s*\{([^}]+)\}";
            foreach (Match m in Regex.Matches(dclSource, controlPattern))
            {
                var type = m.Groups[1].Value;
                var body = m.Groups[2].Value;
                var labelMatch = Regex.Match(body, @"label\s*=\s*""([^""]+)""");
                var keyMatch = Regex.Match(body, @"key\s*=\s*""([^""]+)""");
                var widthMatch = Regex.Match(body, @"width\s*=\s*(\d+)");
                switch (type)
                {
                    case "button": sb.AppendLine("    <Button Content=\"" + (labelMatch.Success ? labelMatch.Groups[1].Value : "Button") + "\" x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "button") + "\" Width=\"" + (widthMatch.Success ? widthMatch.Groups[1].Value : "100") + "\" Margin=\"0,5,0,0\"/>"); break;
                    case "edit_box": sb.AppendLine("    <Label Content=\"" + (labelMatch.Success ? labelMatch.Groups[1].Value : "Label") + "\"/>"); sb.AppendLine("    <TextBox x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "editBox") + "\" Width=\"" + (widthMatch.Success ? widthMatch.Groups[1].Value : "200") + "\" Margin=\"0,2,0,5\"/>"); break;
                    case "text": sb.AppendLine("    <TextBlock Text=\"" + (labelMatch.Success ? labelMatch.Groups[1].Value : "Text") + "\" Margin=\"0,5,0,0\"/>"); break;
                    case "toggle": sb.AppendLine("    <CheckBox Content=\"" + (labelMatch.Success ? labelMatch.Groups[1].Value : "Toggle") + "\" x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "toggle") + "\" Margin=\"0,5,0,0\"/>"); break;
                    case "list_box": sb.AppendLine("    <ListBox x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "listBox") + "\" Height=\"100\" Margin=\"0,5,0,0\"/>"); break;
                    case "popup_list": sb.AppendLine("    <ComboBox x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "comboBox") + "\" Margin=\"0,5,0,0\"/>"); break;
                    case "slider": sb.AppendLine("    <Slider x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "slider") + "\" Margin=\"0,5,0,0\"/>"); break;
                    case "image": sb.AppendLine("    <Image x:Name=\"" + (keyMatch.Success ? keyMatch.Groups[1].Value : "image") + "\" Width=\"100\" Height=\"100\"/>"); break;
                    case "spacer": sb.AppendLine("    <Border Height=\"10\"/>"); break;
                    case "separator": sb.AppendLine("    <Separator Margin=\"0,5,0,5\"/>"); break;
                }
            }
            sb.AppendLine("  </StackPanel>");
            sb.AppendLine("</Window>");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  472. OpenDCL Compatibility Layer — ODCL 兼容层
    // ════════════════════════════════════════════════════════════════

    public sealed class OdclCompatibilityLayer
    {
        private static readonly Lazy<OdclCompatibilityLayer> _instance = new Lazy<OdclCompatibilityLayer>(() => new OdclCompatibilityLayer());
        public static OdclCompatibilityLayer Instance => _instance.Value;
        private readonly Dictionary<string, string> _eventMappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private OdclCompatibilityLayer() { LoadEventMappings(); }

        private void LoadEventMappings()
        {
            _eventMappings["OnInitialize"] = "Loaded";
            _eventMappings["OnClicked"] = "Click";
            _eventMappings["OnChanged"] = "SelectionChanged";
            _eventMappings["OnEditChanged"] = "TextChanged";
            _eventMappings["OnDoubleClick"] = "MouseDoubleClick";
            _eventMappings["OnKeyDown"] = "KeyDown";
            _eventMappings["OnKeyUp"] = "KeyUp";
            _eventMappings["OnMouseMove"] = "MouseMove";
            _eventMappings["OnMouseEnter"] = "MouseEnter";
            _eventMappings["OnMouseLeave"] = "MouseLeave";
            _eventMappings["OnFocus"] = "GotFocus";
            _eventMappings["OnLostFocus"] = "LostFocus";
            _eventMappings["OnClose"] = "Closing";
            _eventMappings["OnResize"] = "SizeChanged";
            _eventMappings["OnScroll"] = "ScrollChanged";
            _eventMappings["OnDblClick"] = "MouseDoubleClick";
        }

        public string MapEventName(string odclEvent) { return _eventMappings.TryGetValue(odclEvent, out var wpf) ? wpf : odclEvent; }
        public string ConvertOdclToWpfEvent(string odclEvent, string controlName) { var wpfEvent = MapEventName(odclEvent); return controlName + "." + wpfEvent + " += (s, e) => { /* TODO */ };"; }
        public string ConvertOdclProperty(string odclProp, string value)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { "Caption", "Content" }, { "Enabled", "IsEnabled" }, { "Visible", "Visibility" }, { "Color", "Background" }, { "TextAlign", "TextAlignment" }, { "FontBold", "FontWeight" }, { "FontItalic", "FontStyle" }, { "FontSize", "FontSize" }, { "FontName", "FontFamily" } };
            var wpfProp = map.TryGetValue(odclProp, out var w) ? w : odclProp;
            return wpfProp + " = " + (value == "True" ? "true" : value == "False" ? "false" : "\"" + value + "\"") + ";";
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  473. Designer Theme Support — 设计器主题支持
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerThemeManager
    {
        private static readonly Lazy<DesignerThemeManager> _instance = new Lazy<DesignerThemeManager>(() => new DesignerThemeManager());
        public static DesignerThemeManager Instance => _instance.Value;
        public string CurrentTheme { get; set; } = "Light";
        private DesignerThemeManager() { }

        public Dictionary<string, Color> GetThemeColors()
        {
            if (CurrentTheme == "Dark") return new Dictionary<string, Color> { { "Background", Color.FromRgb(30, 30, 30) }, { "Panel", Color.FromRgb(45, 45, 45) }, { "Control", Color.FromRgb(60, 60, 60) }, { "Text", Color.FromRgb(220, 220, 220) }, { "Border", Color.FromRgb(80, 80, 80) }, { "Accent", Color.FromRgb(0, 120, 215) } };
            return new Dictionary<string, Color> { { "Background", Color.FromRgb(255, 255, 255) }, { "Panel", Color.FromRgb(240, 240, 240) }, { "Control", Color.FromRgb(255, 255, 255) }, { "Text", Color.FromRgb(30, 30, 30) }, { "Border", Color.FromRgb(200, 200, 200) }, { "Accent", Color.FromRgb(0, 120, 215) } };
        }

        public void ApplyTheme(Window window) { if (CurrentTheme == "Dark") { window.Background = new SolidColorBrush(Color.FromRgb(30, 30, 30)); } else { window.Background = Brushes.White; } }
        public List<string> GetAvailableThemes() => new List<string> { "Light", "Dark", "Blue", "HighContrast" };
        public void SetTheme(string theme) { CurrentTheme = theme; }
        public string GenerateThemeXaml() { var colors = GetThemeColors(); var sb = new StringBuilder(); sb.AppendLine("<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">"); foreach (var c in colors) sb.AppendLine(string.Format("  <SolidColorBrush x:Key=\"Designer{0}Brush\" Color=\"#{1:X2}{2:X2}{3:X2}\"/>", c.Key, c.Value.R, c.Value.G, c.Value.B)); sb.AppendLine("</ResourceDictionary>"); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  474. Extended Control Library — 扩展控件库
    //     为 FDCL/DCL 设计器添加更多现代控件
    // ════════════════════════════════════════════════════════════════

    public sealed class ExtendedControlInfo { public string Name { get; set; } public string DisplayName { get; set; } public string Category { get; set; } public string WpfType { get; set; } public string DclType { get; set; } public string Description { get; set; } public string DefaultProperties { get; set; } }

    public sealed class ExtendedControlLibrary
    {
        private static readonly Lazy<ExtendedControlLibrary> _instance = new Lazy<ExtendedControlLibrary>(() => new ExtendedControlLibrary());
        public static ExtendedControlLibrary Instance => _instance.Value;
        private readonly List<ExtendedControlInfo> _controls = new List<ExtendedControlInfo>();
        private ExtendedControlLibrary() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string name, string display, string cat, string wpf, string dcl, string desc) => _controls.Add(new ExtendedControlInfo { Name = name, DisplayName = display, Category = cat, WpfType = wpf, DclType = dcl, Description = desc });
            // 现代输入控件
            Add("NumericUpDown", "数字输入", "输入", "hc:NumericUpDown", "numeric_box", "带增减按钮的数字输入");
            Add("AutoCompleteBox", "自动补全", "输入", "AutoCompleteBox", "auto_complete", "带自动补全的文本框");
            Add("PasswordBox", "密码框", "输入", "PasswordBox", "password", "密码输入框");
            Add("RichTextBox", "富文本", "输入", "RichTextBox", "rich_text", "富文本编辑器");
            Add("WatermarkTextBox", "水印文本框", "输入", "hc:TextBox", "watermark_edit", "带水印提示的文本框");
            // 选择控件
            Add("CheckListBox", "勾选列表", "选择", "hc:CheckListBox", "check_list", "带勾选的列表");
            Add("Transfer", "穿梭框", "选择", "hc:Transfer", "transfer", "双列表穿梭选择");
            Add("Rate", "评分", "选择", "hc:Rate", "rating", "星级评分控件");
            Add("ColorPicker", "颜色选择", "选择", "hc:ColorPicker", "color_picker", "颜色选择器");
            Add("DatePicker", "日期选择", "选择", "hc:DatePicker", "date_picker", "日期选择器");
            Add("TimePicker", "时间选择", "选择", "hc:TimePicker", "time_picker", "时间选择器");
            Add("Calendar", "日历", "选择", "Calendar", "calendar", "日历控件");
            // 按钮
            Add("SplitButton", "分割按钮", "按钮", "hc:SplitButton", "split_button", "带下拉菜单的按钮");
            Add("IconButton", "图标按钮", "按钮", "Button", "icon_button", "带图标的按钮");
            Add("Badge", "徽章", "装饰", "hc:Badge", "badge", "数字徽章");
            Add("Loading", "加载动画", "装饰", "hc:Loading", "loading", "加载动画指示器");
            // 导航
            Add("TabControl", "选项卡", "导航", "TabControl", "tab_control", "选项卡容器");
            Add("TreeView", "树视图", "导航", "TreeView", "tree_view", "树形导航");
            Add("Step", "步骤条", "导航", "hc:Step", "step", "步骤导航条");
            Add("Breadcrumb", "面包屑", "导航", "hc:Breadcrumb", "breadcrumb", "面包屑导航");
            // 反馈
            Add("Notification", "通知", "反馈", "hc:Growl", "notification", "通知提示");
            Add("MessageBox", "对话框", "反馈", "Window", "message_box", "消息对话框");
            Add("ProgressBar", "进度条", "反馈", "hc:ProgressBar", "progress", "进度指示器");
            Add("LoadingCircle", "加载圆圈", "反馈", "hc:LoadingCircle", "loading_circle", "圆形加载动画");
            // 数据
            Add("DataGrid", "数据网格", "数据", "hc:DataGrid", "data_grid", "数据表格");
            Add("Chart", "图表", "数据", "Chart", "chart", "图表控件");
            Add("PropertyGrid", "属性网格", "数据", "hc:PropertyGrid", "property_grid", "属性编辑器");
        }

        public List<ExtendedControlInfo> GetControls() => _controls.ToList();
        public List<ExtendedControlInfo> GetByCategory(string category) => _controls.Where(c => c.Category == category).ToList();
        public List<string> GetCategories() => _controls.Select(c => c.Category).Distinct().OrderBy(c => c).ToList();
        public ExtendedControlInfo GetControl(string name) => _controls.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        public void AddControl(ExtendedControlInfo info) => _controls.Add(info);
        public void RemoveControl(string name) => _controls.RemoveAll(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        public string GenerateControlXaml(ExtendedControlInfo info)
        {
            var sb = new StringBuilder();
            sb.Append("<" + info.WpfType);
            sb.Append(" x:Name=\"" + (info.Name ?? "control") + "\"");
            sb.Append(" Margin=\"10,5,10,5\"");
            if (!string.IsNullOrEmpty(info.DefaultProperties))
            {
                var props = info.DefaultProperties.Split(';');
                foreach (var p in props) { var kv = p.Split('='); if (kv.Length == 2) sb.Append(" " + kv[0].Trim() + "=\"" + kv[1].Trim() + "\""); }
            }
            sb.AppendLine("/>");
            return sb.ToString();
        }
        public string GenerateControlDcl(ExtendedControlInfo info)
        {
            var sb = new StringBuilder();
            sb.AppendLine(info.DclType + " {");
            sb.AppendLine("  key = \"" + (info.Name ?? "control") + "\";");
            if (!string.IsNullOrEmpty(info.DefaultProperties))
            {
                var props = info.DefaultProperties.Split(';');
                foreach (var p in props) { var kv = p.Split('='); if (kv.Length == 2) sb.AppendLine("  " + kv[0].Trim() + " = \"" + kv[1].Trim() + "\";"); }
            }
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  475. Designer Undo/Redo Manager — 设计器撤销/重做管理
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerUndoUnit { public string Description { get; set; } public Action UndoAction { get; set; } public Action RedoAction { get; set; } public DateTime Timestamp { get; set; } = DateTime.Now; }

    public sealed class DesignerUndoRedoManager
    {
        private static readonly Lazy<DesignerUndoRedoManager> _instance = new Lazy<DesignerUndoRedoManager>(() => new DesignerUndoRedoManager());
        public static DesignerUndoRedoManager Instance => _instance.Value;
        private readonly Stack<DesignerUndoUnit> _undoStack = new Stack<DesignerUndoUnit>();
        private readonly Stack<DesignerUndoUnit> _redoStack = new Stack<DesignerUndoUnit>();
        public int MaxHistory { get; set; } = 100;
        public bool CanUndo => _undoStack.Count > 0;
        public bool CanRedo => _redoStack.Count > 0;
        private DesignerUndoRedoManager() { }

        public void Execute(string description, Action doAction, Action undoAction)
        {
            doAction?.Invoke();
            var unit = new DesignerUndoUnit { Description = description, UndoAction = undoAction, RedoAction = doAction };
            _undoStack.Push(unit);
            _redoStack.Clear();
            if (_undoStack.Count > MaxHistory) { var temp = new Stack<DesignerUndoUnit>(_undoStack); temp.Pop(); _undoStack.Clear(); foreach (var u in temp) _undoStack.Push(u); }
        }

        public void Undo() { if (!CanUndo) return; var unit = _undoStack.Pop(); unit.UndoAction?.Invoke(); _redoStack.Push(unit); }
        public void Redo() { if (!CanRedo) return; var unit = _redoStack.Pop(); unit.RedoAction?.Invoke(); _undoStack.Push(unit); }
        public void Clear() { _undoStack.Clear(); _redoStack.Clear(); }
        public List<string> GetUndoHistory() => _undoStack.Select(u => u.Description).ToList();
        public List<string> GetRedoHistory() => _redoStack.Select(u => u.Description).ToList();
    }

    // ════════════════════════════════════════════════════════════════
    //  476. Smart Layout Engine — 智能布局引擎
    //     自动推断最佳布局：StackPanel / Grid / WrapPanel / DockPanel
    // ════════════════════════════════════════════════════════════════

    public enum LayoutType { StackVertical, StackHorizontal, Grid, WrapPanel, DockPanel, Canvas, UniformGrid }

    public sealed class SmartLayoutEngine
    {
        private static readonly Lazy<SmartLayoutEngine> _instance = new Lazy<SmartLayoutEngine>(() => new SmartLayoutEngine());
        public static SmartLayoutEngine Instance => _instance.Value;
        private SmartLayoutEngine() { }

        public LayoutType SuggestLayout(List<DesignerControlInfo> controls)
        {
            if (controls.Count == 0) return LayoutType.StackVertical;
            var xs = controls.Select(c => c.X).Distinct().Count();
            var ys = controls.Select(c => c.Y).Distinct().Count();
            if (xs == 1 && ys > 1) return LayoutType.StackVertical;
            if (ys == 1 && xs > 1) return LayoutType.StackHorizontal;
            if (controls.Count <= 3 && xs > 1 && ys > 1) return LayoutType.Grid;
            if (controls.All(c => c.Width > 0 && c.Height > 0)) return LayoutType.WrapPanel;
            return LayoutType.Grid;
        }

        public string GenerateLayoutXaml(LayoutType layout, List<DesignerControlInfo> controls)
        {
            var sb = new StringBuilder();
            switch (layout)
            {
                case LayoutType.StackVertical:
                    sb.AppendLine("<StackPanel Orientation=\"Vertical\">");
                    foreach (var c in controls) sb.AppendLine("  <ContentControl x:Name=\"" + c.Name + "\" Width=\"" + c.Width + "\" Height=\"" + c.Height + "\"/>");
                    sb.AppendLine("</StackPanel>");
                    break;
                case LayoutType.StackHorizontal:
                    sb.AppendLine("<StackPanel Orientation=\"Horizontal\">");
                    foreach (var c in controls) sb.AppendLine("  <ContentControl x:Name=\"" + c.Name + "\" Width=\"" + c.Width + "\" Height=\"" + c.Height + "\"/>");
                    sb.AppendLine("</StackPanel>");
                    break;
                case LayoutType.Grid:
                    var rows = controls.Select(c => c.Y).Distinct().OrderBy(v => v).Count();
                    var cols = controls.Select(c => c.X).Distinct().OrderBy(v => v).Count();
                    sb.AppendLine("<Grid>");
                    for (int i = 0; i < rows; i++) sb.AppendLine("  <RowDefinition/>");
                    for (int i = 0; i < cols; i++) sb.AppendLine("  <ColumnDefinition/>");
                    int rowIdx = 0; var rowVals = controls.Select(c => c.Y).Distinct().OrderBy(v => v).ToList();
                    var colVals = controls.Select(c => c.X).Distinct().OrderBy(v => v).ToList();
                    foreach (var c in controls)
                    {
                        int r = rowVals.IndexOf(c.Y); int col = colVals.IndexOf(c.X);
                        sb.AppendLine(string.Format("  <ContentControl x:Name=\"{0}\" Grid.Row=\"{1}\" Grid.Column=\"{2}\" Width=\"{3}\" Height=\"{4}\"/>", c.Name, r, col, c.Width, c.Height));
                    }
                    sb.AppendLine("</Grid>");
                    break;
                case LayoutType.WrapPanel:
                    sb.AppendLine("<WrapPanel>");
                    foreach (var c in controls) sb.AppendLine("  <ContentControl x:Name=\"" + c.Name + "\" Width=\"" + c.Width + "\" Height=\"" + c.Height + "\"/>");
                    sb.AppendLine("</WrapPanel>");
                    break;
                case LayoutType.UniformGrid:
                    int cnt = controls.Count; int rc = (int)Math.Ceiling(Math.Sqrt(cnt));
                    sb.AppendLine(string.Format("<UniformGrid Rows=\"{0}\" Columns=\"{0}\">", rc));
                    foreach (var c in controls) sb.AppendLine("  <ContentControl x:Name=\"" + c.Name + "\"/>");
                    sb.AppendLine("</UniformGrid>");
                    break;
                default:
                    sb.AppendLine("<Canvas>");
                    foreach (var c in controls) sb.AppendLine(string.Format("  <ContentControl x:Name=\"{0}\" Canvas.Left=\"{1}\" Canvas.Top=\"{2}\" Width=\"{3}\" Height=\"{4}\"/>", c.Name, c.X, c.Y, c.Width, c.Height));
                    sb.AppendLine("</Canvas>");
                    break;
            }
            return sb.ToString();
        }

        public int SuggestGridColumns(int controlCount, double availableWidth, double minControlWidth)
        {
            if (controlCount <= 0 || availableWidth <= 0 || minControlWidth <= 0) return 1;
            return Math.Max(1, Math.Min(controlCount, (int)(availableWidth / (minControlWidth + 10))));
        }

        public List<Rect> AutoArrange(List<Size> controlSizes, double availableWidth, double margin = 8.0)
        {
            var result = new List<Rect>();
            double x = margin; double y = margin; double rowHeight = 0;
            foreach (var size in controlSizes)
            {
                if (x + size.Width + margin > availableWidth) { x = margin; y += rowHeight + margin; rowHeight = 0; }
                result.Add(new Rect(x, y, size.Width, size.Height));
                x += size.Width + margin;
                rowHeight = Math.Max(rowHeight, size.Height);
            }
            return result;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  477. Designer Visual Designer Surface — 可视化设计画布
    //     集成拖放、选择、缩放、对齐、属性编辑
    // ════════════════════════════════════════════════════════════════

    public sealed class DesignerCanvas : Canvas
    {
        private readonly List<DesignerControlInfo> _controls = new List<DesignerControlInfo>();
        private DesignerControlInfo _selected;
        private double _zoom = 1.0;
        private Point _panOffset;
        private bool _isPanning;
        private Point _panStart;
        private readonly ScaleTransform _scaleTransform = new ScaleTransform();

        public double Zoom { get => _zoom; set { _zoom = Math.Max(0.1, Math.Min(5.0, value)); _scaleTransform.ScaleX = _zoom; _scaleTransform.ScaleY = _zoom; InvalidateVisual(); } }
        public string TargetFormat { get; set; } = "XAML";
        public Func<List<Rect>> GetOtherControlBounds { get; set; }

        public void AddControl(DesignerControlInfo info)
        {
            _controls.Add(info);
            RenderControl(info);
        }

        private void RenderControl(DesignerControlInfo info)
        {
            var border = new Border { Width = info.Width, Height = info.Height, Background = Brushes.LightBlue, BorderBrush = Brushes.Blue, BorderThickness = new Thickness(1), Cursor = Cursors.Hand, Tag = info };
            Canvas.SetLeft(border, info.X * _zoom);
            Canvas.SetTop(border, info.Y * _zoom);
            var label = new TextBlock { Text = info.Properties.GetValueOrDefault("label", info.Name), Margin = new Thickness(2), IsHitTestVisible = false };
            border.Child = label;
            border.MouseLeftButtonDown += (s, e) => SelectControl(info);
            border.MouseMove += (s, e) => { if (e.LeftButton == MouseButtonState.Pressed) { var pos = e.GetPosition(this); info.X = (pos.X - info.Width / 2) / _zoom; info.Y = (pos.Y - info.Height / 2) / _zoom; Canvas.SetLeft(border, info.X * _zoom); Canvas.SetTop(border, info.Y * _zoom); CheckSnapLines(info); } };
            Children.Add(border);
        }

        private void CheckSnapLines(DesignerControlInfo info)
        {
            var bounds = new Rect(info.X, info.Y, info.Width, info.Height);
            var others = GetOtherControlBounds?.Invoke() ?? new List<Rect>();
            var snapped = SmartAlignmentService.Instance.SnapToControls(new Point(info.X, info.Y), new Size(info.Width, info.Height), others);
            info.X = snapped.X; info.Y = snapped.Y;
        }

        public void SelectControl(DesignerControlInfo info)
        {
            _selected = info;
            var grid = new DesignerPropertyGrid();
            grid.SelectedObject = info;
            grid.Show();
        }

        public void Clear() { _controls.Clear(); Children.Clear(); }

        public string Export() { return TargetFormat switch { "DCL" => DesignerCodeGenerator.Instance.GenerateDcl(CreateRootFromControls()), "FDCL" => DesignerCodeGenerator.Instance.GenerateFdcl(CreateRootFromControls()), "XAML" => DesignerCodeGenerator.Instance.GenerateXaml(CreateRootFromControls()), _ => DesignerCodeGenerator.Instance.GenerateXaml(CreateRootFromControls()) }; }

        private DesignerControlInfo CreateRootFromControls() { var root = new DesignerControlInfo { Name = "MainDialog", Width = 400, Height = 300 }; root.Properties["label"] = "Main Dialog"; root.Children.AddRange(_controls); return root; }
    }
}