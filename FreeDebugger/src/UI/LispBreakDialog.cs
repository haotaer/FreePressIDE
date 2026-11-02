using System;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using FreePress.LispDebugger.Core;

namespace FreePress.LispDebugger.UI
{
    /// <summary>
    /// 断点命中时显示的暂停窗口。AutoLISP 解释器不暴露调用栈，
    /// 因此这里提供当前位置、变量快照、“最近执行轨迹”、“表达式求值”（快速监视）
    /// 以及继续 / 单步 / 停止操作。
    ///
    /// 变量快照来自插桩代码：命中前把当前作用域（参数、局部变量、foreach 变量）的值
    /// 一起传给 __freelsp_break，因此不需要运行期内省。
    /// </summary>
    public sealed class LispBreakDialog : Form
    {
        private readonly Func<string, string> _evaluator;
        private readonly TextBox _watchInput;
        private readonly TextBox _watchOutput;
        private readonly Label _locationLabel;
        private readonly Label _sourceLabel;
        private readonly ListView _variablesList;
        private readonly Button _continueButton;
        private readonly Button _stopButton;
        private readonly StringBuilder _history;

        public LispBreakEventArgs BreakArgs { get; private set; }

        public LispBreakDialog(LispBreakEventArgs args, string sourceLine, Func<string, string> evaluator)
        {
            BreakArgs = args;
            _evaluator = evaluator;
            _history = new StringBuilder();

            Text = args.IsStep ? "单步暂停 - FreeLispDebugger" : "断点命中 - FreeLispDebugger";
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            TopMost = true;
            MinimumSize = new Size(620, 520);
            Size = new Size(780, 620);
            Font = new Font("Microsoft YaHei UI", 9f);
            KeyPreview = true;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(10)
            };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            string location = string.Format(CultureInfo.InvariantCulture, "{0}{1} 第 {2} 行",
                args.IsStep ? "已单步暂停：" : "已暂停：", args.FilePath, args.Line);
            if (args.HitCount > 0)
            {
                location += string.Format(CultureInfo.InvariantCulture, "（本次会话第 {0} 次命中）", args.HitCount);
            }
            _locationLabel = new Label
            {
                AutoSize = true,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Text = location
            };
            root.Controls.Add(_locationLabel, 0, 0);

            _sourceLabel = new Label
            {
                AutoSize = true,
                ForeColor = Color.FromArgb(40, 40, 40),
                Text = string.IsNullOrEmpty(sourceLine) ? "（无法读取该行源码）" : sourceLine
            };
            root.Controls.Add(_sourceLabel, 0, 1);

            TabControl tabs = new TabControl { Dock = DockStyle.Fill };

            TabPage variablesPage = new TabPage("变量");
            _variablesList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                Font = new Font("Consolas", 9.5f)
            };
            _variablesList.Columns.Add("名称", 160);
            _variablesList.Columns.Add("值", 560);
            for (int i = 0; i < args.Variables.Count; i++)
            {
                ListViewItem item = new ListViewItem(args.Variables[i].Name);
                item.SubItems.Add(args.Variables[i].Value);
                item.Tag = args.Variables[i].Name;
                _variablesList.Items.Add(item);
            }
            _variablesList.DoubleClick += delegate { AddSelectedToWatch(); };
            variablesPage.Controls.Add(_variablesList);

            TabPage tracePage = new TabPage("最近执行轨迹");
            ListView traceList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                HideSelection = false,
                Font = new Font("Consolas", 9.5f)
            };
            traceList.Columns.Add("位置", 150);
            traceList.Columns.Add("变量值", 600);
            if (args.History != null)
            {
                for (int i = 0; i < args.History.Count; i++)
                {
                    LispTraceRecord record = args.History[i];
                    if (record == null)
                    {
                        continue;
                    }
                    ListViewItem item = new ListViewItem("第 " + record.Line.ToString(CultureInfo.InvariantCulture) + " 行");
                    item.SubItems.Add(LispVariableSnapshot.FormatLine(record.Variables));
                    traceList.Items.Add(item);
                }
            }
            tracePage.Controls.Add(traceList);

            tabs.TabPages.Add(variablesPage);
            tabs.TabPages.Add(tracePage);
            root.Controls.Add(tabs, 0, 2);

            string variablesHint = args.Variables.Count == 0
                ? "变量（该位置没有可捕获的局部变量，可用下方快速监视查看全局变量）："
                : "变量（双击一行可加入快速监视，切到“最近执行轨迹”可回看之前的语句与变量值）：";
            Label watchTitle = new Label
            {
                AutoSize = true,
                Text = variablesHint
            };
            root.Controls.Add(watchTitle, 0, 3);

            _watchInput = new TextBox
            {
                Dock = DockStyle.Top,
                Font = new Font("Consolas", 10f)
            };
            _watchInput.KeyDown += OnWatchKeyDown;
            _watchOutput = new TextBox
            {
                Dock = DockStyle.Bottom,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                Height = 96,
                Font = new Font("Consolas", 9f),
                BackColor = Color.FromArgb(250, 250, 250)
            };

            Panel watchPanel = new Panel { Dock = DockStyle.Fill, MinimumSize = new Size(0, 128) };
            watchPanel.Controls.Add(_watchOutput);
            watchPanel.Controls.Add(_watchInput);
            root.Controls.Add(watchPanel, 0, 4);

            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true
            };
            _stopButton = new Button { Text = "停止 (Shift+F5)", AutoSize = true };
            _stopButton.Click += delegate { Stop(); };
            _continueButton = new Button { Text = "继续 (F5)", AutoSize = true };
            _continueButton.Click += delegate { Continue(); };
            Button stepButton = new Button { Text = "单步 (F10)", AutoSize = true };
            stepButton.Click += delegate { Step(); };
            Button copyVariables = new Button { Text = "复制变量快照", AutoSize = true };
            copyVariables.Click += delegate { CopyVariables(); };
            Button copyButton = new Button { Text = "复制位置", AutoSize = true };
            copyButton.Click += delegate { CopyLocation(); };

            buttons.Controls.Add(_stopButton);
            buttons.Controls.Add(_continueButton);
            buttons.Controls.Add(stepButton);
            buttons.Controls.Add(copyVariables);
            buttons.Controls.Add(copyButton);
            root.Controls.Add(buttons, 0, 5);

            Controls.Add(root);
            CancelButton = _stopButton;
            AcceptButton = _continueButton;
            AttachMiddleClick(root);
            _watchInput.Select();
        }

        /// <summary>把选中的变量名填进快速监视并立即求值，方便查看复杂对象。</summary>
        private void AddSelectedToWatch()
        {
            if (_variablesList.SelectedItems.Count == 0)
            {
                return;
            }

            object tag = _variablesList.SelectedItems[0].Tag;
            string name = Convert.ToString(tag, CultureInfo.InvariantCulture);
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            _watchInput.Text = name;
            _watchInput.Focus();
            _watchInput.SelectAll();
            EvaluateWatch();
        }

        private void OnWatchKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                e.Handled = true;
                EvaluateWatch();
            }
        }

        private void EvaluateWatch()
        {
            string expression = (_watchInput.Text ?? string.Empty).Trim();
            if (expression.Length == 0 || _evaluator == null)
            {
                return;
            }

            string result;
            try
            {
                result = _evaluator(expression) ?? "nil";
            }
            catch (Exception ex)
            {
                result = "求值失败：" + ex.Message;
            }

            _history.AppendLine("> " + expression);
            _history.AppendLine(result);
            _history.AppendLine();
            _watchOutput.Text = _history.ToString();
            _watchOutput.SelectionStart = _watchOutput.TextLength;
            _watchOutput.ScrollToCaret();
        }

        private void Continue()
        {
            BreakArgs.Action = LispBreakAction.Continue;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>继续执行，但下一条语句立即再次暂停（AutoLISP 没有调用栈，单步即“逐语句”）。</summary>
        private void Step()
        {
            BreakArgs.Action = LispBreakAction.Continue;
            BreakArgs.ContinueWithStep = true;
            DialogResult = DialogResult.OK;
            Close();
        }

        /// <summary>鼠标中键映射到“继续”（项目规则：中键等于确认）。</summary>
        private void AttachMiddleClick(Control control)
        {
            if (control == null)
            {
                return;
            }

            control.MouseDown += OnAnyMouseDown;
            for (int i = 0; i < control.Controls.Count; i++)
            {
                AttachMiddleClick(control.Controls[i]);
            }
        }

        private void OnAnyMouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Middle)
            {
                return;
            }

            Continue();
        }

        private void Stop()
        {
            BreakArgs.Action = LispBreakAction.Stop;
            DialogResult = DialogResult.Cancel;
            Close();
        }

        private void CopyVariables()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture, "{0}:{1}", BreakArgs.FilePath, BreakArgs.Line));
            for (int i = 0; i < BreakArgs.Variables.Count; i++)
            {
                sb.AppendLine(BreakArgs.Variables[i].ToString());
            }

            try
            {
                Clipboard.SetText(sb.ToString());
            }
            catch (Exception)
            {
                // 剪贴板被占用时忽略。
            }
        }

        private void CopyLocation()
        {
            try
            {
                Clipboard.SetText(string.Format(CultureInfo.InvariantCulture, "{0}:{1}",
                    BreakArgs.FilePath, BreakArgs.Line));
            }
            catch (Exception)
            {
                // 剪贴板被占用时忽略。
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F5 && e.Shift)
            {
                Stop();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.F10)
            {
                Step();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.F5)
            {
                Continue();
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }
    }
}
