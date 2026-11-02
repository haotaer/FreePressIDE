using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FreePressIde.Debug
{
    public partial class CSharpDebugWindow : Window
    {
        private readonly CSharpDebugger _dbg;
        private int _currentFrameId = -1;
        private bool _refreshing;

        public CSharpDebugWindow(CSharpDebugger dbg)
        {
            InitializeComponent();
            Themes.IdeTheme.Apply(this);
            Themes.IdeTheme.Whole(this);
            _dbg = dbg;
            _dbg.ConsoleOutput += (s, txt) => SafeUi(() => dbgOutput.AppendText(txt));
            _dbg.Exited += (s, e) => SafeUi(() => { sbStatus.Content = "程序已退出"; });
            _dbg.LogMessage += (s, msg) => SafeUi(() => { sbStatus.Content = msg; dbgOutput.AppendText("[" + msg + "]" + Environment.NewLine); });

            btnContinue.Click += (s, e) => RunCmd(() => _dbg.Continue());
            btnPause.Click += (s, e) => RunCmd(() => _dbg.Pause());
            btnStepIn.Click += (s, e) => RunCmd(() => _dbg.StepIn());
            btnStepOver.Click += (s, e) => RunCmd(() => _dbg.Next());
            btnStepOut.Click += (s, e) => RunCmd(() => _dbg.StepOut());
            btnStop.Click += (s, e) => RunCmd(() => _dbg.Stop());

            // 异常断点开关：WPF CheckBox 的 Checked/Unchecked 是 RoutedEventHandler
            RoutedEventHandler toggleException = (s, e) =>
            {
                bool breakOnException = chkBreakOnException.IsChecked == true;
                _dbg.SetExceptionBreakpoints(breakOnException);
            };
            chkBreakOnException.Checked += toggleException;
            chkBreakOnException.Unchecked += toggleException;

            // 即时求值：按钮 + 回车
            btnEval.Click += (s, e) => DoEvaluate();
            evalBox.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    DoEvaluate();
                    e.Handled = true;
                }
            };

            Closing += (s, e) => { /* 调试器生命周期由 MainWindow 管理 */ };
        }

        /// <summary>在当前栈帧上下文求值表达式并输出到调试输出面板。</summary>
        private void DoEvaluate()
        {
            string expr = evalBox.Text.Trim();
            if (string.IsNullOrEmpty(expr))
            {
                return;
            }
            if (_currentFrameId < 0)
            {
                dbgOutput.AppendText("（没有当前栈帧，无法求值。请在断点暂停后操作。）" + Environment.NewLine);
                return;
            }
            Task.Run(() =>
            {
                try
                {
                    string result = _dbg.Evaluate(expr, _currentFrameId);
                    SafeUi(() =>
                    {
                        dbgOutput.AppendText("> " + expr + Environment.NewLine);
                        dbgOutput.AppendText(result + Environment.NewLine);
                        dbgOutput.ScrollToEnd();
                        sbStatus.Content = "求值完成";
                    });
                }
                catch (Exception ex)
                {
                    SafeUi(() => sbStatus.Content = "求值失败: " + ex.Message);
                }
            });
        }

        private void RunCmd(Action action)
        {
            try
            {
                action();
                sbStatus.Content = "已发送调试命令";
                RefreshState();
            }
            catch (Exception ex)
            {
                SafeUi(() => { sbStatus.Content = "命令失败: " + ex.Message; });
            }
        }

        /// <summary>刷新调用栈 + 局部变量（后台执行，UI 安全更新）。</summary>
        public void RefreshState()
        {
            if (_refreshing) return;
            _refreshing = true;
            Task.Run(() =>
            {
                try
                {
                    var stack = _dbg.GetStack();
                    SafeUi(() =>
                    {
                        stackList.Items.Clear();
                        foreach (var f in stack) stackList.Items.Add(f);
                        if (stack.Count > 0)
                        {
                            stackList.SelectedIndex = 0;
                        }
                        else
                        {
                            varsTree.Items.Clear();
                            sbStatus.Content = "程序未在断点。";
                        }
                    });
                }
                catch (Exception ex)
                {
                    SafeUi(() => sbStatus.Content = "刷新失败: " + ex.Message);
                }
                finally { _refreshing = false; }
            });
        }

        private void StackList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (stackList.SelectedItem is StackFrameInfo f)
            {
                _currentFrameId = f.Id;
                Task.Run(() => RefreshVars(f.Id));
            }
        }

        private void RefreshVars(int frameId)
        {
            try
            {
                var vars = _dbg.GetVariables(frameId);
                SafeUi(() =>
                {
                    varsTree.Items.Clear();
                    foreach (var v in vars)
                    {
                        varsTree.Items.Add(BuildVarItem(v));
                    }
                    if (vars.Count == 0) sbStatus.Content = "该帧无局部变量。";
                });
            }
            catch (Exception ex)
            {
                SafeUi(() => sbStatus.Content = "读取变量失败: " + ex.Message);
            }
        }

        private TreeViewItem BuildVarItem(VariableInfo v)
        {
            var item = new TreeViewItem { Header = v.Name + " = " + v.Value + "  (" + v.Type + ")" };
            if (v.HasChildren)
            {
                item.Expanded += (s, e) =>
                {
                    if (item.Items.Count == 0)
                    {
                        var children = SafeGetChildren(v.VariablesReference);
                        foreach (var c in children) item.Items.Add(BuildVarItem(c));
                    }
                };
            }
            return item;
        }

        private List<VariableInfo> SafeGetChildren(int vref)
        {
            try
            {
                return _dbg.GetVariables(vref);
            }
            catch
            {
                return new List<VariableInfo>();
            }
        }

        private void SafeUi(Action action)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
    }
}
