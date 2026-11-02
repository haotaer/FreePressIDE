using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/performance/browser/
    //  参考: src/vs/platform/profiling/
    //  参考: src/vs/workbench/contrib/processExplorer/browser/
    //
    //  Performance & Diagnostics: 性能分析器 + 内存监控 +
    //  火焰图数据 + 启动性能 + 进程资源跟踪
    // ════════════════════════════════════════════════════════════════

    /// <summary>性能事件。对应 VS Code 的 PerformanceEntry。</summary>
    public sealed class PerformanceEntry
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public DateTime StartTime { get; set; }
        public TimeSpan Duration { get; set; }
        public long MemoryBytes { get; set; }
        public Dictionary<string, object> Data { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>性能标记。</summary>
    public sealed class PerformanceMark
    {
        public string Name { get; set; }
        public DateTime Timestamp { get; set; }
        public long MemoryAtMark { get; set; }
    }

    /// <summary>
    /// 性能分析服务。对应 VS Code 的 PerformanceService。
    /// 支持：性能标记、耗时测量、内存基线、启动分析。
    /// </summary>
    public sealed class PerformanceService
    {
        private static readonly Lazy<PerformanceService> _instance = new Lazy<PerformanceService>(() => new PerformanceService());
        public static PerformanceService Instance => _instance.Value;

        private readonly List<PerformanceEntry> _entries = new List<PerformanceEntry>();
        private readonly Dictionary<string, PerformanceMark> _marks = new Dictionary<string, PerformanceMark>();
        private readonly DateTime _startTime;
        private readonly List<StartupPhase> _startupPhases = new List<StartupPhase>();

        public IReadOnlyList<PerformanceEntry> Entries => _entries.ToList();
        public IReadOnlyList<StartupPhase> StartupPhases => _startupPhases.ToList();
        public TimeSpan TotalUptime => DateTime.Now - _startTime;

        private PerformanceService()
        {
            _startTime = DateTime.Now;
            Mark("startup.begin");
        }

        /// <summary>标记性能点。</summary>
        public void Mark(string name)
        {
            var mark = new PerformanceMark
            {
                Name = name,
                Timestamp = DateTime.Now,
                MemoryAtMark = GC.GetTotalMemory(false)
            };
            _marks[name] = mark;
        }

        /// <summary>测量两个标记之间的时间。</summary>
        public PerformanceEntry Measure(string name, string startMark, string endMark)
        {
            if (!_marks.TryGetValue(startMark, out var start) || !_marks.TryGetValue(endMark, out var end))
                return null;

            var entry = new PerformanceEntry
            {
                Name = name,
                Category = "measure",
                StartTime = start.Timestamp,
                Duration = end.Timestamp - start.Timestamp,
                MemoryBytes = end.MemoryAtMark - start.MemoryAtMark
            };
            _entries.Add(entry);
            return entry;
        }

        /// <summary>测量操作耗时。</summary>
        public PerformanceEntry MeasureAction(string name, Action action)
        {
            var sw = Stopwatch.StartNew();
            var beforeMem = GC.GetTotalMemory(false);
            PerformanceEntry resultEntry = null;
            try { action(); }
            finally
            {
                sw.Stop();
                var afterMem = GC.GetTotalMemory(false);
                resultEntry = new PerformanceEntry
                {
                    Name = name,
                    Category = "action",
                    StartTime = DateTime.Now - sw.Elapsed,
                    Duration = sw.Elapsed,
                    MemoryBytes = afterMem - beforeMem
                };
                _entries.Add(resultEntry);
            }
            return resultEntry;
        }

        /// <summary>记录启动阶段。</summary>
        public void RecordStartupPhase(string name)
        {
            _startupPhases.Add(new StartupPhase
            {
                Name = name,
                Timestamp = DateTime.Now,
                ElapsedSinceStart = DateTime.Now - _startTime
            });
        }

        /// <summary>生成性能报告。</summary>
        public string GenerateReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("═══════════════════════════════════════════════════");
            sb.AppendLine("  FreePress IDE 性能报告");
            sb.AppendLine($"  生成时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine($"  总运行时长: {TotalUptime.TotalHours:F1} 小时");
            sb.AppendLine($"  当前内存: {FormatBytes(GC.GetTotalMemory(false))}");
            sb.AppendLine($"  GC 代数: Gen0={GC.CollectionCount(0)} Gen1={GC.CollectionCount(1)} Gen2={GC.CollectionCount(2)}");
            sb.AppendLine("═══════════════════════════════════════════════════");
            sb.AppendLine();

            if (_startupPhases.Count > 0)
            {
                sb.AppendLine("  启动阶段:");
                foreach (var phase in _startupPhases)
                    sb.AppendLine($"    {phase.ElapsedSinceStart.TotalMilliseconds:F0}ms  {phase.Name}");
                sb.AppendLine();
            }

            if (_entries.Count > 0)
            {
                sb.AppendLine("  性能测量:");
                foreach (var entry in _entries.OrderBy(e => e.StartTime))
                    sb.AppendLine($"    {entry.Name}: {entry.Duration.TotalMilliseconds:F1}ms (内存: {FormatBytes(entry.MemoryBytes)})");
                sb.AppendLine();
            }

            sb.AppendLine("═══════════════════════════════════════════════════");
            return sb.ToString();
        }

        /// <summary>导出性能数据为 JSON。</summary>
        public string ExportToJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"startTime\":\"" + _startTime.ToString("O") + "\",");
            sb.Append("\"uptime\":\"" + TotalUptime.ToString() + "\",");
            sb.Append("\"totalMemory\":" + GC.GetTotalMemory(false) + ",");
            sb.Append("\"gcCounts\":[" + GC.CollectionCount(0) + "," + GC.CollectionCount(1) + "," + GC.CollectionCount(2) + "],");
            sb.Append("\"entries\":[");
            for (int i = 0; i < _entries.Count; i++)
            {
                if (i > 0) sb.Append(",");
                var e = _entries[i];
                sb.Append($"{{\"name\":\"{e.Name}\",\"duration\":{e.Duration.TotalMilliseconds},\"memory\":{e.MemoryBytes}}}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        /// <summary>清除历史。</summary>
        public void Clear()
        {
            _entries.Clear();
            _marks.Clear();
            _startupPhases.Clear();
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return $"{bytes} B";
            if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
            if (bytes < 1024 * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
            return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
        }
    }

    /// <summary>启动阶段。</summary>
    public sealed class StartupPhase
    {
        public string Name { get; set; }
        public DateTime Timestamp { get; set; }
        public TimeSpan ElapsedSinceStart { get; set; }
    }

    // ── 内存监控 ──

    /// <summary>内存快照。</summary>
    public sealed class MemorySnapshot
    {
        public DateTime Timestamp { get; set; } = DateTime.Now;
        public long TotalManagedMemory { get; set; }
        public long ProcessWorkingSet { get; set; }
        public long ProcessPrivateMemory { get; set; }
        public int GcGen0Count { get; set; }
        public int GcGen1Count { get; set; }
        public int GcGen2Count { get; set; }
        public long ThreadCount { get; set; }
    }

    /// <summary>
    /// 内存监控服务。对应 VS Code 的 processExplorer + MemoryMonitor。
    /// </summary>
    public sealed class MemoryMonitorService
    {
        private static readonly Lazy<MemoryMonitorService> _instance = new Lazy<MemoryMonitorService>(() => new MemoryMonitorService());
        public static MemoryMonitorService Instance => _instance.Value;

        private readonly List<MemorySnapshot> _snapshots = new List<MemorySnapshot>();
        private readonly Timer _monitorTimer;
        private readonly int _maxSnapshots = 360; // 1 小时（每 10 秒一次）
        private readonly Process _currentProcess = Process.GetCurrentProcess();

        public event Action<MemorySnapshot> OnSnapshot;
        public bool IsMonitoring { get; private set; }

        private MemoryMonitorService()
        {
            _monitorTimer = new Timer(_ => TakeSnapshot(), null, Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>开始监控。</summary>
        public void StartMonitoring(int intervalMs = 10000)
        {
            IsMonitoring = true;
            _monitorTimer.Change(0, intervalMs);
        }

        /// <summary>停止监控。</summary>
        public void StopMonitoring()
        {
            IsMonitoring = false;
            _monitorTimer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>获取当前内存快照。</summary>
        public MemorySnapshot TakeSnapshot()
        {
            try
            {
                _currentProcess.Refresh();
                var snapshot = new MemorySnapshot
                {
                    TotalManagedMemory = GC.GetTotalMemory(false),
                    ProcessWorkingSet = _currentProcess.WorkingSet64,
                    ProcessPrivateMemory = _currentProcess.PrivateMemorySize64,
                    GcGen0Count = GC.CollectionCount(0),
                    GcGen1Count = GC.CollectionCount(1),
                    GcGen2Count = GC.CollectionCount(2),
                    ThreadCount = _currentProcess.Threads.Count
                };

                _snapshots.Add(snapshot);
                if (_snapshots.Count > _maxSnapshots)
                    _snapshots.RemoveAt(0);

                OnSnapshot?.Invoke(snapshot);
                return snapshot;
            }
            catch { return null; }
        }

        /// <summary>获取历史快照。</summary>
        public IReadOnlyList<MemorySnapshot> GetHistory() => _snapshots.ToList();

        /// <summary>获取内存趋势。</summary>
        public (long minBytes, long maxBytes, long avgBytes) GetMemoryTrend()
        {
            if (_snapshots.Count == 0) return (0, 0, 0);
            var ws = _snapshots.Select(s => s.ProcessWorkingSet).ToList();
            return (ws.Min(), ws.Max(), (long)ws.Average());
        }

        /// <summary>触发 GC。</summary>
        public void ForceGc(int generation = 2)
        {
            var before = GC.GetTotalMemory(false);
            GC.Collect(generation, GCCollectionMode.Forced, true, true);
            var after = GC.GetTotalMemory(true);
            var freed = before - after;
            TakeSnapshot();
        }
    }

    // ── 火焰图数据 ──

    /// <summary>火焰图节点。对应 VS Code 的 ProfileNode。</summary>
    public sealed class FlameGraphNode
    {
        public string Name { get; set; }
        public string Category { get; set; }
        public long SelfTime { get; set; } // 自身耗时
        public long TotalTime { get; set; } // 总耗时（含子节点）
        public int HitCount { get; set; }
        public List<FlameGraphNode> Children { get; set; } = new List<FlameGraphNode>();
        public int Depth { get; set; }
        public double Percentage { get; set; }
    }

    /// <summary>
    /// 火焰图数据收集器。对应 VS Code 的 ProfilingService。
    /// 采集调用栈数据用于火焰图可视化。
    /// </summary>
    public sealed class FlameGraphCollector
    {
        private static readonly Lazy<FlameGraphCollector> _instance = new Lazy<FlameGraphCollector>(() => new FlameGraphCollector());
        public static FlameGraphCollector Instance => _instance.Value;

        private readonly FlameGraphNode _root = new FlameGraphNode { Name = "root", Category = "root" };
        private readonly List<StackSample> _samples = new List<StackSample>();
        private Stopwatch _profilingTimer;
        private bool _isProfiling;

        public bool IsProfiling => _isProfiling;
        public IReadOnlyList<StackSample> Samples => _samples.ToList();
        public event Action<StackSample> OnSample;

        private FlameGraphCollector() { }

        /// <summary>开始性能采样。</summary>
        public void StartProfiling()
        {
            if (_isProfiling) return;
            _isProfiling = true;
            _samples.Clear();
            _profilingTimer = Stopwatch.StartNew();
        }

        /// <summary>停止采样并构建火焰图。</summary>
        public FlameGraphNode StopProfiling()
        {
            if (!_isProfiling) return _root;
            _isProfiling = false;
            _profilingTimer.Stop();
            return BuildFlameGraph();
        }

        /// <summary>采集一个调用栈样本。</summary>
        public void AddSample(StackFrame[] stack)
        {
            if (!_isProfiling || stack == null) return;
            var sample = new StackSample
            {
                Timestamp = _profilingTimer.ElapsedTicks,
                Frames = stack.Select(f => $"{f.Name}@{f.SourcePath}:{f.Line}").ToArray()
            };
            _samples.Add(sample);
            OnSample?.Invoke(sample);
        }

        /// <summary>构建火焰图。</summary>
        public FlameGraphNode BuildFlameGraph()
        {
            foreach (var sample in _samples)
            {
                var current = _root;
                for (int i = 0; i < sample.Frames.Length; i++)
                {
                    var frameName = sample.Frames[i];
                    var child = current.Children.FirstOrDefault(c => c.Name == frameName);
                    if (child == null)
                    {
                        child = new FlameGraphNode
                        {
                            Name = frameName,
                            Depth = i,
                            Category = i == 0 ? "entry" : "inner"
                        };
                        current.Children.Add(child);
                    }
                    child.HitCount++;
                    child.TotalTime++;
                    current = child;
                }
                current.SelfTime++;
            }

            // 计算百分比
            if (_root.Children.Count > 0)
            {
                var total = _root.Children.Sum(c => c.HitCount);
                if (total > 0)
                    foreach (var node in _root.Children)
                        node.Percentage = (double)node.HitCount / total * 100;
            }

            return _root;
        }

        /// <summary>生成火焰图 JSON（用于可视化）。</summary>
        public string ExportFlameGraphJson()
        {
            return SerializeNode(_root);
        }

        private string SerializeNode(FlameGraphNode node)
        {
            var sb = new StringBuilder();
            sb.Append($"{{\"name\":{JsonSerializer.Serialize(node.Name)},\"value\":{node.HitCount},\"depth\":{node.Depth}");
            if (node.Children.Count > 0)
            {
                sb.Append(",\"children\":[");
                for (int i = 0; i < node.Children.Count; i++)
                {
                    if (i > 0) sb.Append(",");
                    sb.Append(SerializeNode(node.Children[i]));
                }
                sb.Append("]");
            }
            sb.Append("}");
            return sb.ToString();
        }
    }

    /// <summary>调用栈样本。</summary>
    public sealed class StackSample
    {
        public long Timestamp { get; set; }
        public string[] Frames { get; set; } = Array.Empty<string>();
    }
}
