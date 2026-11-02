using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using FreePress.LispDebugger.AutoCAD;
using FreePress.LispDebugger.Core;

namespace FreePress.LispDebugger.UI
{
    public sealed class LispDebuggerForm : Form
    {
        private readonly TextBox _pathTextBox;
        private readonly Button _browseButton;
        private readonly Button _checkButton;
        private readonly Button _loadButton;
        private readonly Button _copyButton;
        private readonly CheckBox _debugModeCheckBox;
        private readonly Label _bannerLabel;
        private readonly TabControl _tabs;
        private readonly TabPage _problemsTab;
        private readonly TabPage _breakpointTab;
        private readonly TabPage _infoTab;
        private readonly TabPage _previewTab;
        private readonly TabPage _logTab;
        private ListView _problemList;
        private TextBox _detailTextBox;
        private ListView _breakpointList;
        private ListView _infoList;
        private ListView _moduleList;
        private TextBox _previewTextBox;
        private TextBox _logTextBox;
        private readonly ToolStripStatusLabel _statusLabel;

        private const string BreakpointStoreFileName = "breakpoints.txt";

        /// <summary>按源文件保存的断点定义：路径 → 断点列表。</summary>
        private readonly Dictionary<string, List<LispBreakpointSpec>> _breakpointMap =
            new Dictionary<string, List<LispBreakpointSpec>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>当前文件对应的断点列表（与 _breakpointMap 中的对象是同一份）。</summary>
        private List<LispBreakpointSpec> _breakpoints = new List<LispBreakpointSpec>();

        private LispFileInfo _fileInfo;
        private LispCheckResult _check;
        private LoadOutcome _lastOutcome;
        private bool _busy;

        public LispDebuggerForm()
        {
            Text = "FreeLispDebugger - LISP 加载与错误定位";
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(820, 560);
            ClientSize = new Size(1040, 720);
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.Dpi;
            AllowDrop = true;
            KeyPreview = true;

            DragEnter += OnFormDragEnter;
            DragDrop += OnFormDragDrop;
            KeyDown += OnFormKeyDown;

            TableLayoutPanel root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 4,
                Padding = new Padding(8, 8, 8, 4)
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            Label pathLabel = new Label
            {
                Text = "文件：",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(2, 8, 4, 0)
            };
            root.Controls.Add(pathLabel, 0, 0);

            _pathTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 6, 4),
                Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point)
            };
            _pathTextBox.KeyDown += OnPathKeyDown;
            root.Controls.Add(_pathTextBox, 1, 0);

            _browseButton = new Button
            {
                Text = "浏览(&B)...",
                AutoSize = true,
                Height = 28,
                Margin = new Padding(0, 3, 0, 3)
            };
            _browseButton.Click += OnBrowseClick;
            root.Controls.Add(_browseButton, 2, 0);

            _debugModeCheckBox = new CheckBox
            {
                Text = "逐表单调试（LSP 可定位到顶层表单行）",
                AutoSize = true,
                Checked = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(2, 8, 8, 0)
            };
            root.Controls.Add(_debugModeCheckBox, 0, 1);
            root.SetColumnSpan(_debugModeCheckBox, 2);

            FlowLayoutPanel actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            _copyButton = new Button
            {
                Text = "复制错误(&P)",
                AutoSize = true,
                Height = 28,
                Margin = new Padding(4, 3, 0, 3)
            };
            _copyButton.Click += OnCopyClick;
            actions.Controls.Add(_copyButton);

            _loadButton = new Button
            {
                Text = "加载(&L)",
                AutoSize = true,
                Height = 28,
                Margin = new Padding(4, 3, 0, 3),
                Enabled = false
            };
            _loadButton.Click += OnLoadClick;
            actions.Controls.Add(_loadButton);

            _checkButton = new Button
            {
                Text = "语法检查(&C)",
                AutoSize = true,
                Height = 28,
                Margin = new Padding(4, 3, 0, 3),
                Enabled = false
            };
            _checkButton.Click += OnCheckClick;
            actions.Controls.Add(_checkButton);

            root.Controls.Add(actions, 2, 1);

            _bannerLabel = new Label
            {
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 2, 0, 4),
                Text = "就绪。拖入 .lsp / .fas / .vlx 文件，或点击“浏览”。",
                BackColor = Color.FromArgb(240, 240, 240),
                ForeColor = Color.FromArgb(60, 60, 60)
            };
            root.Controls.Add(_bannerLabel, 0, 2);
            root.SetColumnSpan(_bannerLabel, 3);

            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0)
            };
            root.Controls.Add(_tabs, 0, 3);
            root.SetColumnSpan(_tabs, 3);

            _problemsTab = new TabPage("问题");
            _breakpointTab = new TabPage("断点");
            _infoTab = new TabPage("文件信息");
            _previewTab = new TabPage("源码预览");
            _logTab = new TabPage("加载日志");
            _tabs.TabPages.Add(_problemsTab);
            _tabs.TabPages.Add(_breakpointTab);
            _tabs.TabPages.Add(_infoTab);
            _tabs.TabPages.Add(_previewTab);
            _tabs.TabPages.Add(_logTab);

            BuildProblemsTab();
            BuildBreakpointTab();
            BuildInfoTab();
            BuildPreviewTab();
            BuildLogTab();
            LoadBreakpointStore();
            ReloadBreakpointList();

            StatusStrip statusStrip = new StatusStrip
            {
                SizingGrip = true
            };
            _statusLabel = new ToolStripStatusLabel
            {
                Spring = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = "就绪。支持 .lsp、.fas、.vlx。"
            };
            statusStrip.Items.Add(_statusLabel);

            Controls.Add(root);
            Controls.Add(statusStrip);

            AppendLog("FreeLispDebugger 已启动。");
            AppendLog("命令：LSPDBG 打开本窗口；LSPDBGLOAD 在命令行输入文件路径后加载。");
            AppendLog("提示：加载按钮会在 AutoCAD 命令上下文中执行，只有这样才能可靠地调用 (command ...)。");
        }

        public bool IsBusy
        {
            get { return _busy; }
        }

        private void BuildProblemsTab()
        {
            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Size = new Size(900, 500),
                SplitterDistance = 330,
                Panel1MinSize = 140,
                Panel2MinSize = 100
            };

            _problemList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                MultiSelect = false,
                ShowItemToolTips = true
            };
            _problemList.Columns.Add("级别", 60);
            _problemList.Columns.Add("说明", 560);
            _problemList.Columns.Add("行", 60, HorizontalAlignment.Right);
            _problemList.Columns.Add("列", 60, HorizontalAlignment.Right);
            _problemList.Columns.Add("代码", 80);
            _problemList.SelectedIndexChanged += OnProblemSelected;
            _problemList.DoubleClick += OnProblemDoubleClick;

            split.Panel1.Controls.Add(_problemList);

            _detailTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Vertical,
                WordWrap = true,
                Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.White
            };
            split.Panel2.Controls.Add(_detailTextBox);
            _problemsTab.Controls.Add(split);
        }

        private void BuildBreakpointTab()
        {
            Panel root = new Panel { Dock = DockStyle.Fill };

            FlowLayoutPanel toolbar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 36,
                Padding = new Padding(2, 4, 2, 2),
                WrapContents = false
            };
            Button add = new Button { Text = "添加(&A)", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            add.Click += delegate { AddBreakpoint(); };
            Button edit = new Button { Text = "编辑(&E)", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            edit.Click += delegate { EditSelectedBreakpoint(); };
            Button remove = new Button { Text = "删除(&D)", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            remove.Click += delegate { RemoveSelectedBreakpoint(); };
            Button toggle = new Button { Text = "启用/停用(&T)", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            toggle.Click += delegate { ToggleSelectedBreakpoint(); };
            Button import = new Button { Text = "导入...", AutoSize = true, Margin = new Padding(12, 0, 4, 0) };
            import.Click += delegate { ImportBreakpoints(); };
            Button export = new Button { Text = "导出...", AutoSize = true, Margin = new Padding(0, 0, 4, 0) };
            export.Click += delegate { ExportBreakpoints(); };
            Label hint = new Label
            {
                Text = "双击行编辑；断点在“加载”时插入源码，行号与原文件一致。",
                AutoSize = true,
                ForeColor = Color.DimGray,
                Margin = new Padding(12, 7, 0, 0)
            };
            toolbar.Controls.Add(add);
            toolbar.Controls.Add(edit);
            toolbar.Controls.Add(remove);
            toolbar.Controls.Add(toggle);
            toolbar.Controls.Add(import);
            toolbar.Controls.Add(export);
            toolbar.Controls.Add(hint);

            _breakpointList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                MultiSelect = false,
                ShowItemToolTips = true
            };
            _breakpointList.Columns.Add("行", 60, HorizontalAlignment.Right);
            _breakpointList.Columns.Add("状态", 70);
            _breakpointList.Columns.Add("类型", 70);
            _breakpointList.Columns.Add("条件", 260);
            _breakpointList.Columns.Add("命中条件", 120);
            _breakpointList.Columns.Add("日志消息", 300);
            _breakpointList.DoubleClick += delegate { EditSelectedBreakpoint(); };
            _breakpointList.KeyDown += OnBreakpointListKeyDown;

            root.Controls.Add(_breakpointList);
            root.Controls.Add(toolbar);
            _breakpointTab.Controls.Add(root);
        }

        private void OnBreakpointListKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.SuppressKeyPress = true;
                RemoveSelectedBreakpoint();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                EditSelectedBreakpoint();
            }
        }

        private void AddBreakpoint()
        {
            if (_busy)
            {
                return;
            }

            int maxLine = _fileInfo != null && _fileInfo.LineCount > 0
                ? _fileInfo.LineCount
                : Math.Max(1, _previewTextBox.Lines.Length);
            int defaultLine = 1;
            if (_previewTextBox.Focused && _previewTextBox.TextLength > 0)
            {
                defaultLine = _previewTextBox.GetLineFromCharIndex(_previewTextBox.SelectionStart) + 1;
            }

            using (LispBreakpointEditDialog dialog = new LispBreakpointEditDialog(null, defaultLine, maxLine))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                LispBreakpointSpec spec = dialog.Spec;
                LispBreakpointSpec existing = FindBreakpoint(spec.Line);
                if (existing != null)
                {
                    existing.Condition = spec.Condition;
                    existing.HitCondition = spec.HitCondition;
                    existing.LogMessage = spec.LogMessage;
                    existing.Enabled = spec.Enabled;
                }
                else
                {
                    _breakpoints.Add(spec);
                }
                SortBreakpoints();
                SaveBreakpointStore();
                ReloadBreakpointList();
                _statusLabel.Text = "已添加断点：第 " + spec.Line.ToString(CultureInfo.InvariantCulture) + " 行。";
            }
        }

        private void EditSelectedBreakpoint()
        {
            LispBreakpointSpec spec = SelectedBreakpoint();
            if (spec == null)
            {
                return;
            }

            int maxLine = _fileInfo != null && _fileInfo.LineCount > 0
                ? _fileInfo.LineCount
                : Math.Max(spec.Line, _previewTextBox.Lines.Length);
            using (LispBreakpointEditDialog dialog = new LispBreakpointEditDialog(spec, spec.Line, maxLine))
            {
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                // 行号可能被改到另一行：合并到已有断点，避免出现重复行。
                LispBreakpointSpec moved = dialog.Spec;
                LispBreakpointSpec duplicate = FindBreakpoint(moved.Line);
                if (duplicate != null && duplicate != spec)
                {
                    duplicate.Condition = moved.Condition;
                    duplicate.HitCondition = moved.HitCondition;
                    duplicate.LogMessage = moved.LogMessage;
                    duplicate.Enabled = moved.Enabled;
                    _breakpoints.Remove(spec);
                }
                SortBreakpoints();
                SaveBreakpointStore();
                ReloadBreakpointList();
            }
        }

        private void RemoveSelectedBreakpoint()
        {
            LispBreakpointSpec spec = SelectedBreakpoint();
            if (spec == null)
            {
                return;
            }

            _breakpoints.Remove(spec);
            SaveBreakpointStore();
            ReloadBreakpointList();
        }

        private void ToggleSelectedBreakpoint()
        {
            LispBreakpointSpec spec = SelectedBreakpoint();
            if (spec == null)
            {
                return;
            }

            spec.Enabled = !spec.Enabled;
            SaveBreakpointStore();
            ReloadBreakpointList();
        }

        private LispBreakpointSpec SelectedBreakpoint()
        {
            if (_breakpointList.SelectedItems.Count == 0)
            {
                return null;
            }
            return _breakpointList.SelectedItems[0].Tag as LispBreakpointSpec;
        }

        private LispBreakpointSpec FindBreakpoint(int line)
        {
            for (int i = 0; i < _breakpoints.Count; i++)
            {
                if (_breakpoints[i].Line == line)
                {
                    return _breakpoints[i];
                }
            }
            return null;
        }

        private void SortBreakpoints()
        {
            _breakpoints.Sort(delegate(LispBreakpointSpec a, LispBreakpointSpec b)
            {
                return a.Line.CompareTo(b.Line);
            });
        }

        private List<LispBreakpointSpec> EnabledBreakpoints()
        {
            List<LispBreakpointSpec> list = new List<LispBreakpointSpec>();
            for (int i = 0; i < _breakpoints.Count; i++)
            {
                if (_breakpoints[i].Enabled)
                {
                    list.Add(_breakpoints[i]);
                }
            }
            return list;
        }

        private void ReloadBreakpointList()
        {
            if (_breakpointList == null)
            {
                return;
            }

            _breakpointList.BeginUpdate();
            try
            {
                _breakpointList.Items.Clear();
                for (int i = 0; i < _breakpoints.Count; i++)
                {
                    LispBreakpointSpec spec = _breakpoints[i];
                    ListViewItem item = new ListViewItem(spec.Line.ToString(CultureInfo.InvariantCulture));
                    item.SubItems.Add(spec.Enabled ? "已启用" : "已停用");
                    item.SubItems.Add(spec.ModeText);
                    item.SubItems.Add(spec.Condition ?? string.Empty);
                    item.SubItems.Add(spec.HitCondition ?? string.Empty);
                    item.SubItems.Add(spec.LogMessage ?? string.Empty);
                    item.Tag = spec;
                    item.ToolTipText = spec.ToString();
                    item.ForeColor = spec.Enabled ? Color.Black : Color.Gray;
                    _breakpointList.Items.Add(item);
                }
            }
            finally
            {
                _breakpointList.EndUpdate();
            }
        }

        private static string BreakpointStorePath()
        {
            return Path.Combine(Path.GetTempPath(), "FreeLispDebugger", BreakpointStoreFileName);
        }

        private void LoadBreakpointStore()
        {
            _breakpointMap.Clear();
            string file = BreakpointStorePath();
            if (!File.Exists(file))
            {
                return;
            }

            try
            {
                string[] lines = File.ReadAllLines(file, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (string.IsNullOrEmpty(line) || line.StartsWith("#", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    string[] parts = line.Split('|');
                    if (parts.Length < 2)
                    {
                        continue;
                    }

                    int number;
                    if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
                        || number <= 0)
                    {
                        continue;
                    }

                    string path = parts[0];
                    LispBreakpointSpec spec = new LispBreakpointSpec(number);
                    spec.Enabled = parts.Length > 2 ? parts[2] == "1" : true;
                    spec.Condition = parts.Length > 3 ? parts[3] : string.Empty;
                    spec.HitCondition = parts.Length > 4 ? parts[4] : string.Empty;
                    spec.LogMessage = parts.Length > 5 ? parts[5] : string.Empty;

                    List<LispBreakpointSpec> list;
                    if (!_breakpointMap.TryGetValue(path, out list))
                    {
                        list = new List<LispBreakpointSpec>();
                        _breakpointMap[path] = list;
                    }
                    list.Add(spec);
                }
            }
            catch (Exception ex)
            {
                AppendLog("读取断点存储失败：" + ex.Message);
            }
        }

        private void SaveBreakpointStore()
        {
            try
            {
                string file = BreakpointStorePath();
                string folder = Path.GetDirectoryName(file);
                if (!string.IsNullOrEmpty(folder) && !Directory.Exists(folder))
                {
                    Directory.CreateDirectory(folder);
                }

                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# FreeLispDebugger 断点存储：文件|行|启用|条件|命中条件|日志消息");
                foreach (KeyValuePair<string, List<LispBreakpointSpec>> pair in _breakpointMap)
                {
                    List<LispBreakpointSpec> list = pair.Value;
                    for (int i = 0; i < list.Count; i++)
                    {
                        LispBreakpointSpec spec = list[i];
                        sb.Append(pair.Key).Append('|')
                          .Append(spec.Line.ToString(CultureInfo.InvariantCulture)).Append('|')
                          .Append(spec.Enabled ? "1" : "0").Append('|')
                          .Append((spec.Condition ?? string.Empty).Replace("|", "/")).Append('|')
                          .Append((spec.HitCondition ?? string.Empty).Replace("|", "/")).Append('|')
                          .Append((spec.LogMessage ?? string.Empty).Replace("|", "/"))
                          .AppendLine();
                    }
                }
                File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                AppendLog("保存断点失败：" + ex.Message);
            }
        }

        /// <summary>切换当前文件：保存旧文件的断点，加载新文件的断点。</summary>
        private void SetBreakpointFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            string key = SafeGetFullPath(path);
            List<LispBreakpointSpec> list;
            if (!_breakpointMap.TryGetValue(key, out list))
            {
                list = new List<LispBreakpointSpec>();
                _breakpointMap[key] = list;
            }
            _breakpoints = list;
            SortBreakpoints();
            ReloadBreakpointList();
        }

        private void ImportBreakpoints()
        {
            if (_fileInfo == null)
            {
                SetBanner("请先打开一个源文件，再导入断点。", BannerKind.Warning);
                return;
            }

            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "导入断点";
                dialog.Filter = "断点文件 (*.txt;*.bp)|*.txt;*.bp|所有文件 (*.*)|*.*";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    string[] lines = File.ReadAllLines(dialog.FileName, Encoding.UTF8);
                    int imported = 0;
                    for (int i = 0; i < lines.Length; i++)
                    {
                        string text = lines[i].Trim();
                        if (text.Length == 0 || text.StartsWith("#", StringComparison.Ordinal))
                        {
                            continue;
                        }

                        string[] parts = text.Split('|');
                        int number;
                        if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                            out number) || number <= 0)
                        {
                            continue;
                        }

                        LispBreakpointSpec spec = FindBreakpoint(number);
                        if (spec == null)
                        {
                            spec = new LispBreakpointSpec(number);
                            _breakpoints.Add(spec);
                        }
                        spec.Enabled = parts.Length > 1 ? parts[1].Trim() != "0" : true;
                        spec.Condition = parts.Length > 2 ? parts[2].Trim() : string.Empty;
                        spec.HitCondition = parts.Length > 3 ? parts[3].Trim() : string.Empty;
                        spec.LogMessage = parts.Length > 4 ? parts[4].Trim() : string.Empty;
                        imported++;
                    }

                    SortBreakpoints();
                    SaveBreakpointStore();
                    ReloadBreakpointList();
                    SetBanner("已导入 " + imported.ToString(CultureInfo.InvariantCulture) + " 个断点。", BannerKind.Success);
                }
                catch (Exception ex)
                {
                    SetBanner("导入失败：" + ex.Message, BannerKind.Error);
                }
            }
        }

        private void ExportBreakpoints()
        {
            if (_fileInfo == null)
            {
                SetBanner("请先打开一个源文件，再导出断点。", BannerKind.Warning);
                return;
            }

            using (SaveFileDialog dialog = new SaveFileDialog())
            {
                dialog.Title = "导出断点";
                dialog.Filter = "断点文件 (*.txt)|*.txt|所有文件 (*.*)|*.*";
                dialog.FileName = Path.GetFileNameWithoutExtension(_fileInfo.FileName) + ".breakpoints.txt";
                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    return;
                }

                try
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("# FreeLispDebugger 断点：行|启用|条件|命中条件|日志消息");
                    for (int i = 0; i < _breakpoints.Count; i++)
                    {
                        LispBreakpointSpec spec = _breakpoints[i];
                        sb.Append(spec.Line.ToString(CultureInfo.InvariantCulture)).Append('|')
                          .Append(spec.Enabled ? "1" : "0").Append('|')
                          .Append(spec.Condition ?? string.Empty).Append('|')
                          .Append(spec.HitCondition ?? string.Empty).Append('|')
                          .Append(spec.LogMessage ?? string.Empty)
                          .AppendLine();
                    }
                    File.WriteAllText(dialog.FileName, sb.ToString(), new UTF8Encoding(false));
                    SetBanner("断点已导出：" + dialog.FileName, BannerKind.Success);
                }
                catch (Exception ex)
                {
                    SetBanner("导出失败：" + ex.Message, BannerKind.Error);
                }
            }
        }

        private void BuildInfoTab()
        {
            SplitContainer split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Horizontal,
                Size = new Size(900, 500),
                SplitterDistance = 260,
                Panel1MinSize = 120,
                Panel2MinSize = 120
            };

            _infoList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false
            };
            _infoList.Columns.Add("项目", 150);
            _infoList.Columns.Add("值", 820);
            split.Panel1.Controls.Add(_infoList);

            _moduleList = new ListView
            {
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false
            };
            _moduleList.Columns.Add("序号", 50, HorizontalAlignment.Right);
            _moduleList.Columns.Add("模块名", 260);
            _moduleList.Columns.Add("偏移", 100, HorizontalAlignment.Right);
            _moduleList.Columns.Add("大小", 100, HorizontalAlignment.Right);
            _moduleList.Columns.Add("模块头", 100);
            split.Panel2.Controls.Add(_moduleList);

            _infoTab.Controls.Add(split);
        }

        private void BuildPreviewTab()
        {
            _previewTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Consolas", 10F, FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.White
            };
            _previewTab.Controls.Add(_previewTextBox);
        }

        private void BuildLogTab()
        {
            _logTextBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                WordWrap = false,
                ScrollBars = ScrollBars.Both,
                Font = new Font("Consolas", 9.5F, FontStyle.Regular, GraphicsUnit.Point),
                BackColor = Color.White
            };
            _logTab.Controls.Add(_logTextBox);
        }

        public void OpenFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }
            _pathTextBox.Text = path;
            AnalyzeFile();
        }

        public void OnLoadCompleted(LoadOutcome outcome)
        {
            if (outcome == null || IsDisposed)
            {
                return;
            }

            if (InvokeRequired)
            {
                BeginInvoke(new Action<LoadOutcome>(OnLoadCompleted), outcome);
                return;
            }

            SetBusy(false);
            _lastOutcome = outcome;
            RemoveRuntimeDiagnostics();
            AppendLog(string.Empty);
            AppendLog("==== 加载结果 ====");
            AppendLog("模式：" + (outcome.Mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load"));
            AppendLog("文件：" + outcome.FilePath);
            AppendLog("结果：" + outcome.Summary);

            for (int i = 0; i < outcome.Notes.Count; i++)
            {
                AppendLog("说明：" + outcome.Notes[i]);
            }

            if (LispBreakpointRuntime.RuleCount > 0)
            {
                AppendLog("断点命中统计：");
                List<string> rules = LispBreakpointRuntime.DescribeRules();
                for (int i = 0; i < rules.Count; i++)
                {
                    AppendLog("  " + rules[i]);
                }
            }

            if (outcome.Stopped)
            {
                AppendLog("调试会话已在断点处停止。");
            }

            if (!string.IsNullOrEmpty(outcome.LastValue))
            {
                AppendLog("最后一个值：" + TextUtil.Truncate(outcome.LastValue, 1200));
            }
            if (!string.IsNullOrEmpty(outcome.RawMessage))
            {
                AppendLog("原始错误：" + outcome.RawMessage);
            }
            if (!string.IsNullOrEmpty(outcome.Suggestion))
            {
                AppendLog("建议：" + outcome.Suggestion);
            }

            if (outcome.Success)
            {
                SetBanner("加载成功：" + outcome.Summary, BannerKind.Success);
                _statusLabel.Text = outcome.Summary;
                _detailTextBox.Text = "加载成功。\r\n\r\n" + outcome.Summary +
                    "\r\n\r\n语法检查结果仍保留在错误列表中，可继续查看或双击定位。";
                return;
            }

            AddRuntimeDiagnostic(outcome);
            SetBanner("加载失败：" + outcome.Summary, BannerKind.Error);
            _statusLabel.Text = outcome.Summary;
        }

        public void NotifyClosed()
        {
            // 由命令类在 FormClosed 时调用。
        }

        private void OnBrowseClick(object sender, EventArgs e)
        {
            using (OpenFileDialog dialog = new OpenFileDialog())
            {
                dialog.Title = "选择 LISP 文件";
                dialog.Filter = "LISP 文件 (*.lsp;*.fas;*.vlx)|*.lsp;*.fas;*.vlx|AutoLISP 源码 (*.lsp)|*.lsp|FAS 编译文件 (*.fas)|*.fas|VLX 应用程序包 (*.vlx)|*.vlx|所有文件 (*.*)|*.*";
                dialog.CheckFileExists = true;
                dialog.Multiselect = false;
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    _pathTextBox.Text = dialog.FileName;
                    AnalyzeFile();
                }
            }
        }

        private void OnCheckClick(object sender, EventArgs e)
        {
            AnalyzeFile();
        }

        private void OnLoadClick(object sender, EventArgs e)
        {
            if (_busy)
            {
                return;
            }

            string path = _pathTextBox.Text.Trim().Trim('"');
            if (path.Length == 0)
            {
                SetBanner("请先选择文件。", BannerKind.Warning);
                return;
            }

            if (_fileInfo == null || !string.Equals(_fileInfo.Path, SafeGetFullPath(path), StringComparison.OrdinalIgnoreCase))
            {
                if (!AnalyzeFile())
                {
                    return;
                }
            }

            if (_fileInfo == null)
            {
                return;
            }

            bool allowSyntaxErrors = false;
            if (_check != null && _check.HasErrors)
            {
                DialogResult answer = MessageBox.Show(
                    this,
                    "语法检查发现 " + _check.ErrorCount.ToString(CultureInfo.InvariantCulture) +
                    " 个错误。\r\n\r\n继续加载可能会在 AutoCAD 中产生运行时错误，甚至让当前图纸处于不确定状态。\r\n\r\n仍然要加载吗？",
                    "存在语法错误",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button2);
                if (answer != DialogResult.Yes)
                {
                    SetBanner("已取消加载。请先修复语法错误。", BannerKind.Warning);
                    return;
                }
                allowSyntaxErrors = true;
            }

            LoadMode mode = LoadMode.Standard;
            if (_debugModeCheckBox.Checked && _fileInfo.IsText)
            {
                mode = LoadMode.FormByForm;
            }
            else if (_debugModeCheckBox.Checked && !_fileInfo.IsText)
            {
                AppendLog("FAS/VLX 不支持逐表单调试，本次使用标准 load。");
            }

            if (allowSyntaxErrors && mode == LoadMode.FormByForm)
            {
                mode = LoadMode.Standard;
                AppendLog("存在语法错误，逐表单模式不安全，本次改用标准 load。");
            }

            LoadRequest request = new LoadRequest
            {
                FilePath = _fileInfo.Path,
                Mode = mode,
                AllowSyntaxErrors = allowSyntaxErrors,
                FileInfo = _fileInfo,
                Check = _check
            };

            if (mode == LoadMode.FormByForm && _fileInfo.IsText)
            {
                InstrumentRequest(request);
            }

            SetBusy(true);
            AppendLog(string.Empty);
            AppendLog("提交加载：" + Path.GetFileName(_fileInfo.Path) + "（" +
                (mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load") + "）");

            string error;
            try
            {
                error = LispDebuggerCommands.RequestLoad(request);
            }
            catch (Exception ex)
            {
                SetBusy(false);
                SetBanner("无法提交加载：" + ex.Message, BannerKind.Error);
                AppendLog("无法提交加载：" + ex);
                return;
            }

            if (!string.IsNullOrEmpty(error))
            {
                SetBusy(false);
                SetBanner("无法提交加载：" + error, BannerKind.Error);
                AppendLog("无法提交加载：" + error);
                return;
            }

            SetBanner("已提交加载请求，正在 AutoCAD 命令上下文中执行……", BannerKind.Info);
            _statusLabel.Text = "正在加载：" + Path.GetFileName(_fileInfo.Path);
        }

        /// <summary>把当前文件已启用的断点插桩进源码，作为逐表单调试的输入。</summary>
        private void InstrumentRequest(LoadRequest request)
        {
            List<LispBreakpointSpec> specs = EnabledBreakpoints();
            LispInstrumentResult result = LispBreakpointInstrumenter.Instrument(
                _fileInfo.Text, _fileInfo.Path, specs, specs.Count > 0);

            AppendLog("断点：" + (specs.Count == 0
                ? "未设置"
                : specs.Count.ToString(CultureInfo.InvariantCulture) + " 个已启用"));
            AppendLog("插桩：" + result.Summary);
            for (int i = 0; i < result.UnresolvedLines.Count; i++)
            {
                AppendLog("断点行无法插入：" + result.UnresolvedLines[i].ToString(CultureInfo.InvariantCulture));
            }

            if (result.HasBreakpoints || result.TraceLines.Count > 0)
            {
                request.InstrumentedText = result.Text;
                request.BreakpointLines = new List<int>(result.InstrumentedLines);
            }
        }

        private void OnCopyClick(object sender, EventArgs e)
        {
            try
            {
                string text = BuildDiagnosticsText();
                if (string.IsNullOrEmpty(text))
                {
                    text = _detailTextBox.Text;
                }
                if (string.IsNullOrEmpty(text))
                {
                    text = _bannerLabel.Text;
                }
                if (!string.IsNullOrEmpty(text))
                {
                    Clipboard.SetText(text);
                    _statusLabel.Text = "错误信息已复制到剪贴板。";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "复制失败：" + ex.Message, "复制错误", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnPathKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                AnalyzeFile();
            }
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            if (e.Control && e.KeyCode == Keys.O)
            {
                e.SuppressKeyPress = true;
                OnBrowseClick(sender, EventArgs.Empty);
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.SuppressKeyPress = true;
                AnalyzeFile();
            }
            else if (e.KeyCode == Keys.F6)
            {
                e.SuppressKeyPress = true;
                OnLoadClick(sender, EventArgs.Empty);
            }
        }

        private void OnFormDragEnter(object sender, DragEventArgs e)
        {
            if (_busy)
            {
                e.Effect = DragDropEffects.None;
                return;
            }

            if (e.Data != null && e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && IsSupportedFile(files[0]))
                {
                    e.Effect = DragDropEffects.Copy;
                    return;
                }
            }
            e.Effect = DragDropEffects.None;
        }

        private void OnFormDragDrop(object sender, DragEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            if (e.Data == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null || files.Length == 0)
            {
                return;
            }

            _pathTextBox.Text = files[0];
            AnalyzeFile();
        }

        private static bool IsSupportedFile(string path)
        {
            string ext = (Path.GetExtension(path) ?? string.Empty).ToLowerInvariant();
            return ext == ".lsp" || ext == ".fas" || ext == ".vlx" || ext == ".lisp";
        }

        private bool AnalyzeFile()
        {
            if (_busy)
            {
                return false;
            }

            string path = _pathTextBox.Text.Trim().Trim('"');
            if (path.Length == 0)
            {
                SetBanner("请先选择 .lsp / .fas / .vlx 文件。", BannerKind.Warning);
                return false;
            }

            try
            {
                string fullPath = Path.GetFullPath(path);
                if (!File.Exists(fullPath))
                {
                    SetBanner("文件不存在：" + fullPath, BannerKind.Error);
                    return false;
                }

                _pathTextBox.Text = fullPath;
                UseWaitCursor = true;
                try
                {
                    _fileInfo = LispFileInspector.Inspect(fullPath);
                    _check = _fileInfo.Check;
                    _lastOutcome = null;
                    UpdateInfo();
                    UpdatePreview();
                    UpdateDiagnostics();
                    _checkButton.Enabled = true;
                    _loadButton.Enabled = true;
                    SetBreakpointFile(_fileInfo.Path);
                }
                finally
                {
                    UseWaitCursor = false;
                }

                AppendLog(string.Empty);
                AppendLog("检查：" + _fileInfo.Path);
                AppendLog("类型：" + _fileInfo.KindLabel + "，大小：" + _fileInfo.SizeText);
                if (_fileInfo.IsText)
                {
                    AppendLog("编码：" + _fileInfo.EncodingName + "，行数：" + _fileInfo.LineCount.ToString(CultureInfo.InvariantCulture));
                    if (_check != null)
                    {
                        AppendLog(_check.Summary);
                        for (int i = 0; i < _check.Diagnostics.Count; i++)
                        {
                            LispDiagnostic d = _check.Diagnostics[i];
                            AppendLog(d.ToString());
                        }
                    }
                }
                else
                {
                    for (int i = 0; i < _fileInfo.Notes.Count; i++)
                    {
                        AppendLog(_fileInfo.Notes[i]);
                    }
                }

                _statusLabel.Text = _fileInfo.FileName + " | " + _fileInfo.KindLabel + " | " + _fileInfo.SizeText;
                return true;
            }
            catch (Exception ex)
            {
                _fileInfo = null;
                _check = null;
                _lastOutcome = null;
                _loadButton.Enabled = false;
                _checkButton.Enabled = false;
                _problemList.Items.Clear();
                _detailTextBox.Text = ex.ToString();
                _infoList.Items.Clear();
                _moduleList.Items.Clear();
                _previewTextBox.Text = string.Empty;
                SetBanner("读取文件失败：" + ex.Message, BannerKind.Error);
                AppendLog("读取失败：" + ex);
                return false;
            }
        }

        private void UpdateInfo()
        {
            _infoList.BeginUpdate();
            try
            {
                _infoList.Items.Clear();
                if (_fileInfo == null)
                {
                    return;
                }

                AddInfo("文件", _fileInfo.Path);
                AddInfo("实际格式", _fileInfo.KindLabel);
                AddInfo("扩展名", string.IsNullOrEmpty(_fileInfo.Extension) ? "(无)" : _fileInfo.Extension);
                AddInfo("大小", _fileInfo.SizeText + "（" + _fileInfo.Size.ToString(CultureInfo.InvariantCulture) + " 字节）");

                if (_fileInfo.IsText)
                {
                    AddInfo("文本编码", _fileInfo.EncodingName + (_fileInfo.HasBom ? "，带 BOM" : "，无 BOM"));
                    AddInfo("行数", _fileInfo.LineCount.ToString(CultureInfo.InvariantCulture));
                    if (_check != null)
                    {
                        AddInfo("顶层表单", _check.Forms.Count.ToString(CultureInfo.InvariantCulture));
                        AddInfo("函数定义", _check.Functions.Count.ToString(CultureInfo.InvariantCulture));
                        int commands = 0;
                        for (int i = 0; i < _check.Functions.Count; i++)
                        {
                            if (_check.Functions[i].IsCommand) commands++;
                        }
                        AddInfo("命令函数", commands.ToString(CultureInfo.InvariantCulture) + "（defun c:...）");
                        AddInfo("语法错误", _check.ErrorCount.ToString(CultureInfo.InvariantCulture));
                        AddInfo("语法警告", _check.WarningCount.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    if (!string.IsNullOrEmpty(_fileInfo.FasVersion))
                    {
                        AddInfo("FAS 版本", _fileInfo.FasVersion);
                    }
                    if (_fileInfo.FasHeaderValues.Count > 0)
                    {
                        StringBuilder values = new StringBuilder();
                        for (int i = 0; i < _fileInfo.FasHeaderValues.Count; i++)
                        {
                            if (i > 0) values.Append(", ");
                            values.Append(_fileInfo.FasHeaderValues[i].ToString(CultureInfo.InvariantCulture));
                        }
                        AddInfo("FAS 头字段", values.ToString());
                    }
                    if (!string.IsNullOrEmpty(_fileInfo.VlxVersion))
                    {
                        AddInfo("VLX 版本", _fileInfo.VlxVersion);
                    }
                    if (_fileInfo.VlxLoadList.Count > 0)
                    {
                        AddInfo("加载列表", _fileInfo.VlxLoadList.Count.ToString(CultureInfo.InvariantCulture) + " 个名称");
                    }
                    AddInfo("模块数量", _fileInfo.Modules.Count.ToString(CultureInfo.InvariantCulture));
                }

                for (int i = 0; i < _fileInfo.Notes.Count; i++)
                {
                    AddInfo("说明", _fileInfo.Notes[i]);
                }

                _moduleList.BeginUpdate();
                try
                {
                    _moduleList.Items.Clear();
                    for (int i = 0; i < _fileInfo.Modules.Count; i++)
                    {
                        LispModuleInfo module = _fileInfo.Modules[i];
                        ListViewItem item = new ListViewItem((i + 1).ToString(CultureInfo.InvariantCulture));
                        item.SubItems.Add(string.IsNullOrEmpty(module.Name) ? "(未命名)" : module.Name);
                        item.SubItems.Add(module.Offset.ToString(CultureInfo.InvariantCulture));
                        item.SubItems.Add(FormatBytes(module.Size));
                        item.SubItems.Add(module.HasFasHeader ? module.FasVersion : "无 FAS 头");
                        _moduleList.Items.Add(item);
                    }

                    if (_fileInfo.Kind == LispFileKind.Vlx && _fileInfo.VlxLoadList.Count > _fileInfo.Modules.Count)
                    {
                        for (int i = _fileInfo.Modules.Count; i < _fileInfo.VlxLoadList.Count; i++)
                        {
                            ListViewItem item = new ListViewItem((i + 1).ToString(CultureInfo.InvariantCulture));
                            item.SubItems.Add(_fileInfo.VlxLoadList[i]);
                            item.SubItems.Add("-");
                            item.SubItems.Add("-");
                            item.SubItems.Add("加载列表中的名称，未找到对应模块");
                            item.ForeColor = Color.DarkOrange;
                            _moduleList.Items.Add(item);
                        }
                    }
                }
                finally
                {
                    _moduleList.EndUpdate();
                }
            }
            finally
            {
                _infoList.EndUpdate();
            }
        }

        private void UpdatePreview()
        {
            if (_fileInfo == null)
            {
                _previewTextBox.Text = string.Empty;
                return;
            }

            if (!_fileInfo.IsText)
            {
                _previewTextBox.Text =
                    "这是二进制文件，没有可预览的 LISP 源码。\r\n\r\n" +
                    "请查看“文件信息”页中的模块列表。\r\n" +
                    "FAS/VLX 无法做源码级语法检查，只能通过标准 load 查看运行时错误。";
                return;
            }

            const int maxChars = 2000000;
            string text = _fileInfo.Text ?? string.Empty;
            if (text.Length > maxChars)
            {
                text = text.Substring(0, maxChars) +
                    "\r\n\r\n... 文件过大，源码预览只显示前 " + maxChars.ToString(CultureInfo.InvariantCulture) + " 个字符。";
            }
            _previewTextBox.Text = text;
            _previewTextBox.Select(0, 0);
        }

        private void UpdateDiagnostics()
        {
            _problemList.BeginUpdate();
            try
            {
                _problemList.Items.Clear();
                _detailTextBox.Text = string.Empty;

                if (_fileInfo == null)
                {
                    return;
                }

                if (!_fileInfo.IsText)
                {
                    _bannerLabel.Text = _fileInfo.KindLabel + "：二进制文件，无法进行源码级语法检查。";
                    SetBanner(_bannerLabel.Text, BannerKind.Info);
                    _detailTextBox.Text =
                        "FAS/VLX 文件不包含可直接检查的 LISP 源码。\r\n" +
                        "本工具会检查文件头、FAS 模块和 VLX 加载列表；运行时错误请使用“加载”后查看。";
                    return;
                }

                if (_check == null)
                {
                    SetBanner("没有可显示的检查结果。", BannerKind.Warning);
                    return;
                }

                for (int i = 0; i < _check.Diagnostics.Count; i++)
                {
                    AddProblemItem(_check.Diagnostics[i]);
                }

                if (_check.Diagnostics.Count == 0)
                {
                    SetBanner(_check.Summary, BannerKind.Success);
                    _detailTextBox.Text =
                        "未发现语法问题。\r\n\r\n" +
                        "顶层表单：" + _check.Forms.Count.ToString(CultureInfo.InvariantCulture) + "\r\n" +
                        "函数定义：" + _check.Functions.Count.ToString(CultureInfo.InvariantCulture) + "\r\n\r\n" +
                        "注意：语法检查通过不等于运行时一定成功；变量值、命令上下文、依赖文件等仍可能导致错误。";
                }
                else if (_check.HasErrors)
                {
                    SetBanner("发现 " + _check.ErrorCount.ToString(CultureInfo.InvariantCulture) + " 个错误，" +
                        _check.WarningCount.ToString(CultureInfo.InvariantCulture) + " 个警告。", BannerKind.Error);
                    if (_problemList.Items.Count > 0)
                    {
                        _problemList.Items[0].Selected = true;
                    }
                }
                else
                {
                    SetBanner("发现 " + _check.WarningCount.ToString(CultureInfo.InvariantCulture) + " 个警告，没有错误。", BannerKind.Warning);
                    if (_problemList.Items.Count > 0)
                    {
                        _problemList.Items[0].Selected = true;
                    }
                }
            }
            finally
            {
                _problemList.EndUpdate();
            }
        }

        private void AddProblemItem(LispDiagnostic diagnostic)
        {
            ListViewItem item = new ListViewItem(diagnostic.SeverityText);
            item.SubItems.Add(diagnostic.Message);
            item.SubItems.Add(diagnostic.Line > 0 ? diagnostic.Line.ToString(CultureInfo.InvariantCulture) : "-");
            item.SubItems.Add(diagnostic.Column > 0 ? diagnostic.Column.ToString(CultureInfo.InvariantCulture) : "-");
            item.SubItems.Add(diagnostic.Code);
            item.Tag = diagnostic;
            item.ToolTipText = diagnostic.Message;
            if (diagnostic.Severity == DiagnosticSeverity.Error)
            {
                item.ForeColor = Color.Firebrick;
            }
            else if (diagnostic.Severity == DiagnosticSeverity.Warning)
            {
                item.ForeColor = Color.DarkOrange;
            }
            else
            {
                item.ForeColor = Color.DimGray;
            }
            _problemList.Items.Add(item);
        }

        private void AddRuntimeDiagnostic(LoadOutcome outcome)
        {
            RemoveRuntimeDiagnostics();

            LispDiagnostic diagnostic = new LispDiagnostic
            {
                Severity = DiagnosticSeverity.Error,
                Code = "RUN001",
                Message = outcome.FriendlyMessage,
                Line = outcome.Line ?? 0,
                Column = outcome.Column ?? 0,
                EndLine = outcome.Line ?? 0,
                EndColumn = outcome.Column ?? 0,
                Suggestion = outcome.Suggestion
            };
            AddProblemItem(diagnostic);

            if (_problemList.Items.Count > 0)
            {
                ListViewItem item = _problemList.Items[_problemList.Items.Count - 1];
                item.Selected = true;
                item.Focused = true;
                _problemList.EnsureVisible(item.Index);
            }

            _detailTextBox.Text = BuildDiagnosticDetail(diagnostic, outcome);
            if (diagnostic.Line > 0)
            {
                SelectPreviewLine(diagnostic.Line, diagnostic.Column, true);
            }
        }

        private void RemoveRuntimeDiagnostics()
        {
            for (int i = _problemList.Items.Count - 1; i >= 0; i--)
            {
                LispDiagnostic existing = _problemList.Items[i].Tag as LispDiagnostic;
                if (existing != null && string.Equals(existing.Code, "RUN001", StringComparison.Ordinal))
                {
                    _problemList.Items.RemoveAt(i);
                }
            }
        }

        private string BuildDiagnosticDetail(LispDiagnostic diagnostic, LoadOutcome outcome)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("级别：" + diagnostic.SeverityText);
            sb.AppendLine("代码：" + diagnostic.Code);
            sb.AppendLine("位置：" + (diagnostic.Line > 0
                ? "第 " + diagnostic.Line.ToString(CultureInfo.InvariantCulture) + " 行，第 " +
                  Math.Max(1, diagnostic.Column).ToString(CultureInfo.InvariantCulture) + " 列"
                : "未定位（标准 load 不返回行号）"));
            if (outcome != null && outcome.FormIndex.HasValue)
            {
                sb.AppendLine("顶层表单：#" + (outcome.FormIndex.Value + 1).ToString(CultureInfo.InvariantCulture));
            }
            sb.AppendLine();
            sb.AppendLine("说明：");
            sb.AppendLine(diagnostic.Message);
            sb.AppendLine();
            sb.AppendLine("建议：");
            sb.AppendLine(string.IsNullOrEmpty(diagnostic.Suggestion) ? "（无）" : diagnostic.Suggestion);

            if (outcome != null)
            {
                sb.AppendLine();
                sb.AppendLine("加载模式：" + (outcome.Mode == LoadMode.FormByForm ? "逐表单调试" : "标准 load"));
                sb.AppendLine("耗时：" + outcome.ElapsedMs.ToString(CultureInfo.InvariantCulture) + " ms");
                sb.AppendLine("成功执行表单：" + outcome.FormsLoaded.ToString(CultureInfo.InvariantCulture) +
                    " / " + outcome.TotalForms.ToString(CultureInfo.InvariantCulture));
                if (!string.IsNullOrEmpty(outcome.RawMessage))
                {
                    sb.AppendLine();
                    sb.AppendLine("原始错误：");
                    sb.AppendLine(outcome.RawMessage);
                }
                if (outcome.Notes.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("说明：");
                    for (int i = 0; i < outcome.Notes.Count; i++)
                    {
                        sb.AppendLine("- " + outcome.Notes[i]);
                    }
                }
            }
            return sb.ToString();
        }

        private void OnProblemSelected(object sender, EventArgs e)
        {
            if (_problemList.SelectedItems.Count == 0)
            {
                return;
            }

            LispDiagnostic diagnostic = _problemList.SelectedItems[0].Tag as LispDiagnostic;
            if (diagnostic == null)
            {
                return;
            }

            LoadOutcome outcome = string.Equals(diagnostic.Code, "RUN001", StringComparison.Ordinal)
                ? _lastOutcome
                : null;
            _detailTextBox.Text = BuildDiagnosticDetail(diagnostic, outcome);
        }

        private void OnProblemDoubleClick(object sender, EventArgs e)
        {
            if (_problemList.SelectedItems.Count == 0)
            {
                return;
            }

            LispDiagnostic diagnostic = _problemList.SelectedItems[0].Tag as LispDiagnostic;
            if (diagnostic == null || diagnostic.Line <= 0)
            {
                return;
            }

            SelectPreviewLine(diagnostic.Line, diagnostic.Column, true);
        }

        private void SelectPreviewLine(int line, int column, bool switchTab)
        {
            if (_previewTextBox.TextLength == 0 || line <= 0)
            {
                return;
            }

            int index = line - 1;
            if (index >= _previewTextBox.Lines.Length)
            {
                _statusLabel.Text = "第 " + line.ToString(CultureInfo.InvariantCulture) + " 行超出源码预览范围。";
                return;
            }

            int start = _previewTextBox.GetFirstCharIndexFromLine(index);
            if (start < 0)
            {
                return;
            }

            int length = _previewTextBox.Lines[index].Length;
            int columnOffset = 0;
            if (column > 0)
            {
                columnOffset = Math.Min(column - 1, length);
                _previewTextBox.Select(start + columnOffset, 0);
            }
            else
            {
                _previewTextBox.Select(start, length);
            }
            _previewTextBox.ScrollToCaret();
            _previewTextBox.Focus();
            if (switchTab)
            {
                _tabs.SelectedTab = _previewTab;
            }
            _statusLabel.Text = column > 0
                ? "已定位到第 " + line.ToString(CultureInfo.InvariantCulture) + " 行，第 " +
                  Math.Max(1, column).ToString(CultureInfo.InvariantCulture) + " 列。"
                : "已定位到第 " + line.ToString(CultureInfo.InvariantCulture) + " 行。";
        }

        private string BuildDiagnosticsText()
        {
            StringBuilder sb = new StringBuilder();
            if (_fileInfo != null)
            {
                sb.AppendLine("文件：" + _fileInfo.Path);
                sb.AppendLine("格式：" + _fileInfo.KindLabel);
                sb.AppendLine();
            }

            if (_problemList.Items.Count == 0)
            {
                return sb.ToString();
            }

            for (int i = 0; i < _problemList.Items.Count; i++)
            {
                LispDiagnostic diagnostic = _problemList.Items[i].Tag as LispDiagnostic;
                if (diagnostic == null)
                {
                    continue;
                }
                sb.AppendLine("[" + diagnostic.SeverityText + "] " + diagnostic.Code + " " +
                    (diagnostic.Line > 0 ? "行 " + diagnostic.Line.ToString(CultureInfo.InvariantCulture) + " 列 " +
                    Math.Max(1, diagnostic.Column).ToString(CultureInfo.InvariantCulture) : "未定位") +
                    "：" + diagnostic.Message);
                if (!string.IsNullOrEmpty(diagnostic.Suggestion))
                {
                    sb.AppendLine("  建议：" + diagnostic.Suggestion);
                }
            }
            return sb.ToString();
        }

        private void AddInfo(string key, string value)
        {
            ListViewItem item = new ListViewItem(key);
            item.SubItems.Add(value ?? string.Empty);
            _infoList.Items.Add(item);
        }

        private static string FormatBytes(long size)
        {
            if (size < 1024)
            {
                return size.ToString(CultureInfo.InvariantCulture) + " B";
            }
            if (size < 1024L * 1024L)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0:0.0} KB", size / 1024.0);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0:0.00} MB", size / (1024.0 * 1024.0));
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _loadButton.Enabled = !busy && _fileInfo != null;
            _checkButton.Enabled = !busy && _fileInfo != null;
            _browseButton.Enabled = !busy;
            _pathTextBox.Enabled = !busy;
            _debugModeCheckBox.Enabled = !busy;
            UseWaitCursor = busy;
        }

        private void SetBanner(string text, BannerKind kind)
        {
            _bannerLabel.Text = text ?? string.Empty;
            switch (kind)
            {
                case BannerKind.Success:
                    _bannerLabel.BackColor = Color.FromArgb(232, 245, 233);
                    _bannerLabel.ForeColor = Color.FromArgb(27, 94, 32);
                    break;
                case BannerKind.Warning:
                    _bannerLabel.BackColor = Color.FromArgb(255, 248, 225);
                    _bannerLabel.ForeColor = Color.FromArgb(130, 80, 0);
                    break;
                case BannerKind.Error:
                    _bannerLabel.BackColor = Color.FromArgb(253, 235, 236);
                    _bannerLabel.ForeColor = Color.FromArgb(155, 20, 30);
                    break;
                default:
                    _bannerLabel.BackColor = Color.FromArgb(232, 240, 254);
                    _bannerLabel.ForeColor = Color.FromArgb(20, 60, 120);
                    break;
            }
        }

        private void AppendLog(string text)
        {
            string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + (text ?? string.Empty);
            if (_logTextBox.TextLength > 200000)
            {
                _logTextBox.Text = _logTextBox.Text.Substring(_logTextBox.TextLength - 150000);
            }
            _logTextBox.AppendText(line + Environment.NewLine);
        }

        private static string SafeGetFullPath(string path)
        {
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception)
            {
                return path;
            }
        }

        private enum BannerKind
        {
            Info,
            Success,
            Warning,
            Error
        }
    }
}
