using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using FreePressIde.Themes;

namespace FreePressIde.Views
{
    // ════════════════════════════════════════════════════════════════════
    //  参考: src/vs/platform/progress/common/progress.ts
    //  和 src/vs/workbench/services/activity/common/activity.ts
    //
    //  VS Code 的进度机制：
    //    - withProgress() 启动一个进度任务
    //    - 进度可以显示在活动栏角标、视图标题、状态栏、通知中心
    //    - 活动栏角标是 NumberBadge / IconBadge / ProgressBarBadge
    //
    //  本实现提供：
    //    ProgressService → 进度任务管理 + 活动栏角标渲染
    // ════════════════════════════════════════════════════════════════════

    /// <summary>
    /// 进度任务。对应 VS Code 的 IProgressRunner。
    /// </summary>
    public sealed class ProgressTask
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public double Progress { get; set; }  // 0~1, -1 表示不确定
        public string ContainerId { get; set; }  // 关联的视图容器 ID（活动栏角标显示在这个容器上）
        public bool IsActive { get; set; }
        public DateTime StartTime { get; set; }
        public Action OnCancel { get; set; }
    }

    /// <summary>
    /// 活动栏角标。对应 VS Code 的 IActivity / NumberBadge / IconBadge。
    /// </summary>
    public sealed class ActivityBadge
    {
        public string ContainerId { get; set; }
        public string Text { get; set; }  // 数字或短文字
        public string Icon { get; set; }  // 图标字符
        public string ColorKey { get; set; }  // 颜色键
        public bool IsProgress { get; set; }  // 是否为进度条角标
        public double Progress { get; set; }  // 进度值 0~1
    }

    /// <summary>
    /// 进度服务。对应 VS Code 的 IProgressService + IActivityService。
    /// 管理进度任务和活动栏角标。
    /// </summary>
    public sealed class ProgressService
    {
        private static readonly ProgressService _instance = new ProgressService();
        public static ProgressService Instance => _instance;

        private readonly Dictionary<string, ProgressTask> _tasks =
            new Dictionary<string, ProgressTask>(StringComparer.OrdinalIgnoreCase);

        private readonly Dictionary<string, ActivityBadge> _badges =
            new Dictionary<string, ActivityBadge>(StringComparer.OrdinalIgnoreCase);

        /// <summary>角标变更事件。</summary>
        public event Action<string, ActivityBadge> OnBadgeChanged;

        /// <summary>进度更新事件。</summary>
        public event Action<ProgressTask> OnProgressChanged;

        /// <summary>启动一个进度任务。</summary>
        public ProgressTask StartProgress(string id, string title, string containerId = null)
        {
            var task = new ProgressTask
            {
                Id = id,
                Title = title,
                Progress = -1,  // 不确定
                ContainerId = containerId,
                IsActive = true,
                StartTime = DateTime.Now
            };
            _tasks[id] = task;

            // 在关联容器上显示进度角标
            if (!string.IsNullOrEmpty(containerId))
            {
                SetBadge(containerId, new ActivityBadge
                {
                    ContainerId = containerId,
                    IsProgress = true,
                    Progress = 0
                });
            }

            OnProgressChanged?.Invoke(task);
            return task;
        }

        /// <summary>更新进度。</summary>
        public void ReportProgress(string taskId, double progress)
        {
            if (!_tasks.TryGetValue(taskId, out ProgressTask task)) return;
            task.Progress = progress;

            if (!string.IsNullOrEmpty(task.ContainerId))
            {
                SetBadge(task.ContainerId, new ActivityBadge
                {
                    ContainerId = task.ContainerId,
                    IsProgress = true,
                    Progress = progress
                });
            }

            OnProgressChanged?.Invoke(task);
        }

        /// <summary>完成进度任务。</summary>
        public void CompleteProgress(string taskId)
        {
            if (!_tasks.TryGetValue(taskId, out ProgressTask task)) return;
            task.IsActive = false;
            _tasks.Remove(taskId);

            // 移除角标
            if (!string.IsNullOrEmpty(task.ContainerId))
            {
                RemoveBadge(task.ContainerId);
            }

            OnProgressChanged?.Invoke(task);
        }

        /// <summary>设置活动栏角标。</summary>
        public void SetBadge(string containerId, ActivityBadge badge)
        {
            if (string.IsNullOrEmpty(containerId) || badge == null) return;
            _badges[containerId] = badge;
            OnBadgeChanged?.Invoke(containerId, badge);
        }

        /// <summary>设置数字角标。</summary>
        public void SetNumberBadge(string containerId, int count, string colorKey = null)
        {
            if (count <= 0)
            {
                RemoveBadge(containerId);
                return;
            }
            SetBadge(containerId, new ActivityBadge
            {
                ContainerId = containerId,
                Text = count > 99 ? "99+" : count.ToString(),
                ColorKey = colorKey ?? IdeTheme.AccentKey
            });
        }

        /// <summary>设置图标角标。</summary>
        public void SetIconBadge(string containerId, string icon, string colorKey = null)
        {
            SetBadge(containerId, new ActivityBadge
            {
                ContainerId = containerId,
                Icon = icon,
                ColorKey = colorKey ?? IdeTheme.AccentKey
            });
        }

        /// <summary>移除角标。</summary>
        public void RemoveBadge(string containerId)
        {
            if (string.IsNullOrEmpty(containerId)) return;
            _badges.Remove(containerId);
            OnBadgeChanged?.Invoke(containerId, null);
        }

        /// <summary>获取容器的角标。</summary>
        public ActivityBadge GetBadge(string containerId)
        {
            if (string.IsNullOrEmpty(containerId)) return null;
            _badges.TryGetValue(containerId, out ActivityBadge badge);
            return badge;
        }

        /// <summary>获取所有活跃进度任务。</summary>
        public List<ProgressTask> GetActiveTasks()
        {
            return _tasks.Values.Where(t => t.IsActive).ToList();
        }
    }

    /// <summary>
    /// 进度指示器控件。在视图标题栏或状态栏中显示进度条。
    /// 对应 VS Code 的 ProgressBar。
    /// </summary>
    public class ProgressBarControl : UserControl
    {
        private readonly Border _track;
        private readonly Border _fill;
        private readonly DispatcherTimer _indeterminateTimer;
        private double _progress = -1;

        /// <summary>创建进度指示器。</summary>
        public ProgressBarControl()
        {
            Height = 3;
            HorizontalAlignment = HorizontalAlignment.Stretch;

            _track = new Border
            {
                Height = 3,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            IdeTheme.Bind(_track, Border.BackgroundProperty, IdeTheme.BorderKey);

            _fill = new Border
            {
                Height = 3,
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 0
            };
            IdeTheme.Bind(_fill, Border.BackgroundProperty, IdeTheme.AccentKey);

            var grid = new Grid();
            grid.Children.Add(_track);
            grid.Children.Add(_fill);
            Content = grid;

            // 不确定模式动画
            _indeterminateTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _indeterminateTimer.Tick += OnIndeterminateTick;
        }

        /// <summary>设置进度（0~1，-1 为不确定）。</summary>
        public void SetProgress(double progress)
        {
            _progress = progress;
            if (progress < 0)
            {
                // 不确定模式
                _indeterminateTimer.Start();
            }
            else
            {
                _indeterminateTimer.Stop();
                _fill.Width = ActualWidth * Math.Max(0, Math.Min(1, progress));
            }
        }

        private double _indeterminatePos;
        private void OnIndeterminateTick(object sender, EventArgs e)
        {
            _indeterminatePos += 0.02;
            if (_indeterminatePos > 1.5) _indeterminatePos = -0.5;

            double w = ActualWidth;
            double fillW = w * 0.3;
            _fill.Width = fillW;
            _fill.HorizontalAlignment = HorizontalAlignment.Left;
            _fill.RenderTransform = new TranslateTransform(_indeterminatePos * w - fillW / 2, 0);
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (_progress >= 0)
            {
                _fill.Width = ActualWidth * Math.Max(0, Math.Min(1, _progress));
            }
        }
    }
}
