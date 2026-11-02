using System;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using FreePress.LispDebugger.Core;

namespace FreePress.LispDebugger.UI
{
    /// <summary>
    /// 断点编辑窗口：行号、条件表达式、命中次数条件、日志消息。
    /// 对应 VS Code 的 “Edit Breakpoint”：条件成立才暂停，命中条件控制第几次停，
    /// 日志消息非空时变成日志断点（只记录、不暂停）。
    /// </summary>
    public sealed class LispBreakpointEditDialog : Form
    {
        private readonly NumericUpDown _lineInput;
        private readonly TextBox _conditionInput;
        private readonly TextBox _hitInput;
        private readonly TextBox _logInput;
        private readonly Label _validationLabel;

        public LispBreakpointSpec Spec { get; private set; }

        public LispBreakpointEditDialog(LispBreakpointSpec existing, int defaultLine, int maxLine)
        {
            Spec = existing ?? new LispBreakpointSpec(defaultLine);
            int initialLine = Spec.Line > 0 ? Spec.Line : Math.Max(1, defaultLine);

            Text = existing == null ? "添加断点 - FreeLispDebugger" : "编辑断点 - FreeLispDebugger";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(560, 300);
            Font = new Font("Microsoft YaHei UI", 9F);
            KeyPreview = true;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 7,
                Padding = new Padding(12)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 5; i++)
            {
                root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            }
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));

            root.Controls.Add(MakeLabel("行号："), 0, 0);
            _lineInput = new NumericUpDown
            {
                Minimum = 1,
                Maximum = Math.Max(1, maxLine),
                Value = Math.Max(1, Math.Min(initialLine, Math.Max(1, maxLine))),
                Dock = DockStyle.Left,
                Width = 120,
                Margin = new Padding(0, 4, 0, 4)
            };
            root.Controls.Add(_lineInput, 1, 0);

            root.Controls.Add(MakeLabel("条件："), 0, 1);
            _conditionInput = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5F),
                Margin = new Padding(0, 4, 0, 4),
                Text = Spec.Condition ?? string.Empty
            };
            root.Controls.Add(_conditionInput, 1, 1);

            root.Controls.Add(MakeLabel("命中条件："), 0, 2);
            _hitInput = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5F),
                Margin = new Padding(0, 4, 0, 4),
                Text = Spec.HitCondition ?? string.Empty
            };
            root.Controls.Add(_hitInput, 1, 2);

            root.Controls.Add(MakeLabel("日志消息："), 0, 3);
            _logInput = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Consolas", 9.5F),
                Margin = new Padding(0, 4, 0, 4),
                Text = Spec.LogMessage ?? string.Empty
            };
            root.Controls.Add(_logInput, 1, 3);

            root.Controls.Add(MakeLabel(""), 0, 4);
            CheckBox enabled = new CheckBox
            {
                Text = "启用该断点",
                AutoSize = true,
                Checked = Spec.Enabled,
                Margin = new Padding(0, 6, 0, 0)
            };
            enabled.CheckedChanged += delegate { Spec.Enabled = enabled.Checked; };
            root.Controls.Add(enabled, 1, 4);

            _validationLabel = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = Color.DimGray,
                Text = "条件示例：(> n 3)   /   (= s \"OK\")\r\n"
                     + "命中条件：5（第 5 次）、>=3、<=10、%2（每 2 次）\r\n"
                     + "日志消息：可为空；写 {变量名} 会在命中时替换成变量值，且不暂停。",
                Margin = new Padding(0, 4, 0, 4)
            };
            root.Controls.Add(_validationLabel, 0, 5);
            root.SetColumnSpan(_validationLabel, 2);

            FlowLayoutPanel buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                Margin = new Padding(0, 4, 0, 0)
            };
            Button cancel = new Button { Text = "取消", AutoSize = true, DialogResult = DialogResult.Cancel };
            Button ok = new Button { Text = "确定", AutoSize = true };
            ok.Click += OnOkClick;
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            root.Controls.Add(buttons, 0, 6);
            root.SetColumnSpan(buttons, 2);

            Controls.Add(root);
            AcceptButton = ok;
            CancelButton = cancel;
        }

        private static Label MakeLabel(string text)
        {
            return new Label
            {
                Text = text,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(2, 9, 6, 0)
            };
        }

        private void OnOkClick(object sender, EventArgs e)
        {
            string condition = (_conditionInput.Text ?? string.Empty).Trim();
            string hit = (_hitInput.Text ?? string.Empty).Trim();
            string log = (_logInput.Text ?? string.Empty).Trim();

            if (condition.Length > 0 && !IsBalanced(condition))
            {
                Warn("条件表达式的括号不配对，请检查后再保存。");
                return;
            }

            LispHitCondition.Parsed parsedHit = LispHitCondition.Parse(hit);
            if (hit.Length > 0 && parsedHit.IsAlways)
            {
                Warn("命中条件无法识别。可用：5、>=3、<=10、%2（每 2 次）。");
                return;
            }

            Spec.Line = (int)_lineInput.Value;
            Spec.Condition = condition;
            Spec.HitCondition = hit;
            Spec.LogMessage = log;
            DialogResult = DialogResult.OK;
            Close();
        }

        private void Warn(string message)
        {
            _validationLabel.ForeColor = Color.Firebrick;
            _validationLabel.Text = message;
        }

        /// <summary>括号配对检查（忽略字符串与 ; 注释），避免把坏条件插进源码。</summary>
        private static bool IsBalanced(string text)
        {
            int depth = 0;
            bool inString = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '\\' && i + 1 < text.Length)
                {
                    i++;
                    continue;
                }
                if (c == '"')
                {
                    inString = !inString;
                    continue;
                }
                if (inString)
                {
                    continue;
                }
                if (c == ';')
                {
                    break;
                }
                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth < 0)
                    {
                        return false;
                    }
                }
            }
            return depth == 0 && !inString;
        }
    }
}
