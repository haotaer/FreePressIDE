using System.Windows;

namespace FreePressIde
{
    /// <summary>断点属性编辑对话框：条件 / 命中计数 / 日志消息。</summary>
    public partial class BreakpointEditDialog : Window
    {
        public BreakpointEditDialog(string condition, string hitCount, string logMessage)
        {
            InitializeComponent();
            Themes.IdeTheme.Apply(this);
            Themes.IdeTheme.Whole(this);
            txtCondition.Text = condition ?? "";
            txtHitCount.Text = hitCount ?? "";
            txtLogMessage.Text = logMessage ?? "";
            btnOk.Click += (s, e) => DialogResult = true;
            btnCancel.Click += (s, e) => DialogResult = false;
            Loaded += (s, e) => { txtCondition.Focus(); txtCondition.SelectAll(); };
        }

        public string Condition => txtCondition.Text.Trim();
        public string HitCount => txtHitCount.Text.Trim();
        public string LogMessage => txtLogMessage.Text.Trim();
    }
}
