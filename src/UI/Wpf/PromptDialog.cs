using System.Windows;
using System.Windows.Controls;

namespace FreePressIde
{
    /// <summary>单输入框对话框，用于项目名/目录等单行输入。</summary>
    public sealed class PromptDialog : Window
    {
        private readonly TextBox _box;

        public string Value { get { return _box.Text; } }

        public PromptDialog(string title, string message, string defaultValue)
        {
            Title = title;
            Width = 460;
            Height = 150;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            Themes.IdeTheme.Apply(this);
            Themes.IdeTheme.Whole(this);

            var panel = new StackPanel { Margin = new Thickness(12) };
            panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
            _box = new TextBox { Text = defaultValue, FontFamily = new System.Windows.Media.FontFamily("Consolas") };
            panel.Children.Add(_box);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "确定", Width = 80, Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
            ok.Click += (s, e) => { DialogResult = true; };
            var cancel = new Button { Content = "取消", Width = 80, IsCancel = true };
            cancel.Click += (s, e) => { DialogResult = false; };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);

            Content = panel;
            Loaded += (s, e) => { _box.Focus(); _box.SelectAll(); };
            KeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Enter) { DialogResult = true; } };
        }
    }
}
