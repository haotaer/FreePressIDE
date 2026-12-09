using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FreePressIde.Editing;

namespace FreePressIde.UI.Wpf
{
    /// <summary>模板创建后的"下一步"：要装什么、产物在哪、怎么加载，并可一键构建/打开目录。</summary>
    public sealed class TemplateGuideWindow : Window
    {
        public TemplateGuideWindow(string templateId, string projectName, string projectDirectory, Action build)
        {
            Title = "下一步 — " + (projectName ?? string.Empty);
            Width = 620;
            Height = 440;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;

            DevTemplateGuide guide = DevTemplateGuides.For(templateId, projectName);

            Grid root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock header = new TextBlock
            {
                Text = "工程已创建。下面是对这个模板的依赖与加载方式：",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 10)
            };
            root.Children.Add(header);

            StackPanel body = new StackPanel();
            body.Children.Add(Section("需要", guide.Requires));
            body.Children.Add(Section("产物", guide.Outputs));
            body.Children.Add(Section("加载", guide.LoadHint));

            TextBlock stepTitle = new TextBlock
            {
                Text = "下一步",
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 10, 0, 4)
            };
            body.Children.Add(stepTitle);
            for (int i = 0; i < guide.Steps.Count; i++)
            {
                body.Children.Add(new TextBlock
                {
                    Text = (i + 1) + ". " + guide.Steps[i],
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(12, 2, 0, 2)
                });
            }

            ScrollViewer scroll = new ScrollViewer
            {
                Content = body,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            StackPanel buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            Button buildButton = new Button { Content = "构建", Width = 96, Height = 30, Margin = new Thickness(0, 0, 8, 0) };
            buildButton.Click += (s, e) =>
            {
                Close();
                try { build?.Invoke(); } catch { }
            };
            buttons.Children.Add(buildButton);

            Button reveal = new Button { Content = "打开目录", Width = 96, Height = 30, Margin = new Thickness(0, 0, 8, 0) };
            reveal.Click += (s, e) =>
            {
                try
                {
                    if (!string.IsNullOrEmpty(projectDirectory) && Directory.Exists(projectDirectory))
                    {
                        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + projectDirectory + "\"") { UseShellExecute = true });
                    }
                }
                catch { }
            };
            buttons.Children.Add(reveal);

            Button close = new Button { Content = "关闭", Width = 88, Height = 30, IsCancel = true };
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);

            Grid.SetRow(buttons, 2);
            root.Children.Add(buttons);
            Content = root;
        }

        private static UIElement Section(string title, string text)
        {
            StackPanel panel = new StackPanel { Margin = new Thickness(0, 4, 0, 4) };
            panel.Children.Add(new TextBlock
            {
                Text = title,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44))
            });
            panel.Children.Add(new TextBlock
            {
                Text = string.IsNullOrEmpty(text) ? "—" : text,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(12, 2, 0, 0),
                Foreground = new SolidColorBrush(Color.FromRgb(0x22, 0x22, 0x22))
            });
            return panel;
        }
    }
}
