using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Editing;
using ICSharpCode.AvalonEdit.Rendering;

namespace FreePressIde.Editing
{
    // ── CodeAction Lightbulb ──────────────────────────────────────────
    // 对应 VS Code: editor/contrib/codeAction/browser/codeActionUi.ts

    public sealed class CodeActionItem
    {
        public string Title { get; set; }
        public string Kind { get; set; }      // quickfix, refactor, source
        public string Category { get; set; }  // Quick Fix, Refactor, Source Action
        public bool IsPreferred { get; set; }
        public bool IsDisabled { get; set; }
        public string DisabledReason { get; set; }
        public Action Execute { get; set; }
    }

    public sealed class CodeActionSet
    {
        public List<CodeActionItem> Actions { get; set; } = new List<CodeActionItem>();
        public bool HasActions => Actions.Count > 0;
    }

    /// <summary>
    /// Lightbulb indicator that shows in the editor gutter/margin when code actions
    /// are available at the current cursor position.
    /// </summary>
    public sealed class LightbulbWidget : UserControl
    {
        private TextBlock _icon;
        private Popup _menuPopup;
        private ListBox _menuList;
        private List<CodeActionItem> _actions = new List<CodeActionItem>();

        public event Action<CodeActionItem> ActionExecuted;

        public LightbulbWidget()
        {
            BuildUi();
            IsHitTestVisible = true;
            Cursor = Cursors.Hand;
            Visibility = Visibility.Collapsed;
            Width = 20;
            Height = 20;
        }

        private void BuildUi()
        {
            _icon = new TextBlock
            {
                Text = "\u1F4A1", // lightbulb emoji
                FontSize = 14,
                Foreground = new SolidColorBrush(Color.FromRgb(255, 204, 0)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Content = _icon;

            _menuPopup = new Popup
            {
                PlacementTarget = this,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true
            };

            _menuList = new ListBox
            {
                MinWidth = 200,
                MaxWidth = 400,
                Background = new SolidColorBrush(Color.FromRgb(37, 37, 38)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(60, 60, 60)),
                BorderThickness = new Thickness(1)
            };
            _menuList.MouseDoubleClick += OnMenuItemDoubleClick;
            _menuPopup.Child = _menuList;

            MouseLeftButtonDown += OnLightbulbClick;
        }

        public void Show(IEnumerable<CodeActionItem> actions)
        {
            _actions = actions.Where(a => !a.IsDisabled).ToList();
            if (_actions.Count == 0)
            {
                Hide();
                return;
            }
            Visibility = Visibility.Visible;
            // If only one preferred action, auto-show with a glow
            if (_actions.Count == 1 && _actions[0].IsPreferred)
            {
                _icon.Foreground = new SolidColorBrush(Color.FromRgb(255, 204, 0));
            }
            else
            {
                _icon.Foreground = new SolidColorBrush(Color.FromRgb(200, 200, 0));
            }
        }

        public void Hide()
        {
            Visibility = Visibility.Collapsed;
            _menuPopup.IsOpen = false;
        }

        private void OnLightbulbClick(object sender, MouseButtonEventArgs e)
        {
            if (_actions.Count == 0) return;
            if (_actions.Count == 1 && _actions[0].IsPreferred)
            {
                // Auto-execute the single preferred action
                _actions[0].Execute?.Invoke();
                ActionExecuted?.Invoke(_actions[0]);
                Hide();
                return;
            }

            // Show menu
            _menuList.Items.Clear();
            string lastCategory = null;
            foreach (var action in _actions)
            {
                if (action.Category != lastCategory && lastCategory != null)
                {
                    _menuList.Items.Add(new Separator());
                }
                lastCategory = action.Category;

                var stack = new StackPanel { Orientation = Orientation.Horizontal };
                var title = new TextBlock
                {
                    Text = action.Title,
                    Foreground = action.IsDisabled ? Brushes.Gray : Brushes.White
                };
                stack.Children.Add(title);

                if (action.IsPreferred)
                {
                    var badge = new TextBlock
                    {
                        Text = " \u2605",
                        Foreground = new SolidColorBrush(Color.FromRgb(255, 204, 0))
                    };
                    stack.Children.Add(badge);
                }

                _menuList.Items.Add(stack);
            }
            _menuPopup.IsOpen = true;
        }

        private void OnMenuItemDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var index = _menuList.SelectedIndex;
            if (index >= 0 && index < _actions.Count)
            {
                var action = _actions[index];
                action.Execute?.Invoke();
                ActionExecuted?.Invoke(action);
                _menuPopup.IsOpen = false;
                Hide();
            }
        }
    }

    // ── CodeActionLightbulbController ─────────────────────────────────
    // 对应 VS Code: editor/contrib/codeAction/browser/codeActionController.ts
    // (重命名避免与 EditorLanguageFeatures.cs 中已有的 CodeActionController 冲突)

    public sealed class CodeActionLightbulbController
    {
        private readonly TextEditor _editor;
        private LightbulbWidget _lightbulb;
        private readonly DispatcherTimer _timer;
        private Func<int, CodeActionSet> _provider;
        private CodeActionSet _currentSet;

        public LightbulbWidget Lightbulb => _lightbulb;
        public bool HasActions => _currentSet != null && _currentSet.HasActions;

        public CodeActionLightbulbController(TextEditor editor)
        {
            _editor = editor;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _timer.Tick += OnTimerTick;
            _editor.TextArea.Caret.PositionChanged += OnCaretMoved;
        }

        public void SetProvider(Func<int, CodeActionSet> provider)
        {
            _provider = provider;
        }

        public void Attach(Panel container)
        {
            _lightbulb = new LightbulbWidget();
            container.Children.Add(_lightbulb);
        }

        private void OnCaretMoved(object sender, EventArgs e)
        {
            _timer.Stop();
            _timer.Start();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            _timer.Stop();
            if (_provider == null || _lightbulb == null) return;
            var offset = _editor.CaretOffset;
            _currentSet = _provider(offset) ?? new CodeActionSet();
            if (_currentSet.HasActions)
            {
                _lightbulb.Show(_currentSet.Actions);
                PositionLightbulb();
            }
            else
            {
                _lightbulb.Hide();
            }
        }

        private void PositionLightbulb()
        {
            if (_lightbulb == null) return;
            var pos = _editor.TextArea.Caret.Position;
            var visualPos = _editor.TextArea.TextView.GetVisualPosition(pos, VisualYPosition.LineTop);
            _lightbulb.Margin = new Thickness(0, visualPos.Y, 0, 0);
        }

        public void Trigger()
        {
            if (_lightbulb != null && _lightbulb.Visibility == Visibility.Visible)
            {
                _lightbulb.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = UIElement.MouseLeftButtonDownEvent
                });
            }
        }
    }
}
