using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using FreePressIde.Fdcl.AutoCAD;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// 对话框回调的错误账本。
    ///
    /// FDCL 的事件处理是"LISP 函数被 .NET 派发调用"，出错时原来的表现只有命令行一行
    /// [Fdcl] handler failed —— 用户点了个按钮，界面毫无反应，也说不清是哪个控件、
    /// 哪个处理函数、为什么失败。更糟的是：处理函数里的错误如果发生在
    /// "点击 → 校验 → 校验不通过 → 又触发一次点击"这种回环里，会无限刷屏。
    ///
    /// 所以这里记录三件事：
    ///   1. 每次失败的处理函数、消息、所属表单，保留最近若干条；
    ///   2. 每个处理函数的累计失败次数；
    ///   3. 连续失败次数（成功一次就清零）——连续失败超过阈值就先把该回调停掉，
    ///      避免一个坏掉的按钮把 CAD 拖死；用户可用 (fdcl:clear-errors) 复位。
    ///
    /// 常量都用中文注释说明，避免以后有人把阈值当成魔法数字乱改。
    /// </summary>
    public static class FdclErrorLog
    {
        /// <summary>同一处理函数连续失败多少次后暂时停用它。5 次足够排除偶发失败，又不至于让用户等太久。</summary>
        public const int DisableThreshold = 5;

        /// <summary>内存里保留的最近错误条数。</summary>
        public const int KeepRecent = 20;

        /// <summary>一条回调错误记录。</summary>
        public sealed class Entry
        {
            public DateTime Time { get; set; }
            public string Handler { get; set; }
            public string Form { get; set; }
            public string Message { get; set; }

            public Entry()
            {
                Handler = string.Empty;
                Form = string.Empty;
                Message = string.Empty;
            }

            public override string ToString()
            {
                StringBuilder sb = new StringBuilder();
                sb.Append(Time.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append(' ');
                sb.Append(string.IsNullOrEmpty(Handler) ? "(未知处理函数)" : Handler);
                if (!string.IsNullOrEmpty(Form))
                {
                    sb.Append(" @ ").Append(Form);
                }
                sb.Append("：").Append(Message);
                return sb.ToString();
            }
        }

        private static readonly object Gate = new object();
        private static readonly List<Entry> _recent = new List<Entry>();
        private static readonly Dictionary<string, int> _consecutive = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, int> _totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> _disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>本次会话累计的回调失败次数。</summary>
        public static int TotalCount { get; private set; }

        /// <summary>最近一条错误（没有则为 null）。</summary>
        public static Entry Last
        {
            get
            {
                lock (Gate)
                {
                    return _recent.Count == 0 ? null : _recent[_recent.Count - 1];
                }
            }
        }

        /// <summary>该处理函数现在还能不能被调用（连续失败过多会被停用）。</summary>
        public static bool IsEnabled(string handler)
        {
            if (string.IsNullOrEmpty(handler))
            {
                return true;
            }

            lock (Gate)
            {
                return !_disabled.Contains(handler);
            }
        }

        /// <summary>处理函数跑成功了：连续失败计数清零，若之前被停用则恢复。</summary>
        public static void NoteSuccess(string handler)
        {
            if (string.IsNullOrEmpty(handler))
            {
                return;
            }

            lock (Gate)
            {
                _consecutive.Remove(handler);
                if (_disabled.Remove(handler))
                {
                    FdclSession_Log("回调已恢复：" + handler);
                }
            }
        }

        /// <summary>
        /// 记一次失败。返回 true 表示"还可以继续调用该处理函数"，
        /// false 表示本次连续失败已达阈值、该回调已被暂时停用。
        /// </summary>
        public static bool Record(string handler, string message, string form)
        {
            string key = handler ?? string.Empty;
            bool stillEnabled = true;
            int consecutive;

            lock (Gate)
            {
                TotalCount++;

                Entry entry = new Entry();
                entry.Time = DateTime.Now;
                entry.Handler = key;
                entry.Form = form ?? string.Empty;
                entry.Message = message ?? string.Empty;
                _recent.Add(entry);
                if (_recent.Count > KeepRecent)
                {
                    _recent.RemoveRange(0, _recent.Count - KeepRecent);
                }

                int total;
                _totals.TryGetValue(key, out total);
                _totals[key] = total + 1;

                _consecutive.TryGetValue(key, out consecutive);
                consecutive++;
                _consecutive[key] = consecutive;

                if (consecutive >= DisableThreshold && !_disabled.Contains(key))
                {
                    _disabled.Add(key);
                    stillEnabled = false;
                }

                if (_disabled.Contains(key))
                {
                    stillEnabled = false;
                }
            }

            FdclSession_Log("回调失败 " + (key.Length == 0 ? "(未知)" : key)
                + "（连续 " + consecutive.ToString(CultureInfo.InvariantCulture) + " 次）：" + message);
            if (!stillEnabled)
            {
                FdclSession_Log("回调已停用（连续失败 " + DisableThreshold.ToString(CultureInfo.InvariantCulture)
                    + " 次）：" + key + "。修复后执行 (fdcl:clear-errors) 复位。");
            }
            return stillEnabled;
        }

        /// <summary>某个处理函数的累计失败次数（handler 为空表示全部）。</summary>
        public static int CountOf(string handler)
        {
            lock (Gate)
            {
                if (string.IsNullOrEmpty(handler))
                {
                    return TotalCount;
                }

                int total;
                return _totals.TryGetValue(handler, out total) ? total : 0;
            }
        }

        /// <summary>最近若干条错误（按时间顺序）。</summary>
        public static List<Entry> Recent(int count)
        {
            lock (Gate)
            {
                List<Entry> list = new List<Entry>();
                if (count <= 0)
                {
                    return list;
                }
                int from = Math.Max(0, _recent.Count - count);
                for (int i = from; i < _recent.Count; i++)
                {
                    list.Add(_recent[i]);
                }
                return list;
            }
        }

        /// <summary>被暂时停用的处理函数名单。</summary>
        public static List<string> DisabledHandlers()
        {
            lock (Gate)
            {
                return new List<string>(_disabled);
            }
        }

        /// <summary>清空错误账本并恢复所有被停用的回调。</summary>
        public static void Clear()
        {
            lock (Gate)
            {
                _recent.Clear();
                _consecutive.Clear();
                _totals.Clear();
                _disabled.Clear();
                TotalCount = 0;
            }
            FdclSession_Log("错误账本已清空，所有回调恢复。");
        }

        /// <summary>
        /// 一段可直接打到命令行的文字摘要（FDCLINFO / (fdcl:error-report) 用）。
        /// </summary>
        public static string Describe()
        {
            StringBuilder sb = new StringBuilder();
            lock (Gate)
            {
                sb.Append("回调错误：累计 ").Append(TotalCount.ToString(CultureInfo.InvariantCulture)).Append(" 次");
                if (_disabled.Count > 0)
                {
                    sb.Append("，已停用回调 ").Append(_disabled.Count.ToString(CultureInfo.InvariantCulture)).Append(" 个：");
                    bool first = true;
                    foreach (string name in _disabled)
                    {
                        if (!first) sb.Append('、');
                        sb.Append(name);
                        first = false;
                    }
                }
                sb.AppendLine();

                if (_recent.Count > 0)
                {
                    sb.AppendLine("最近的错误：");
                    int from = Math.Max(0, _recent.Count - 5);
                    for (int i = from; i < _recent.Count; i++)
                    {
                        sb.Append("  ").AppendLine(_recent[i].ToString());
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 写主日志。这里不走 FdclSession.Log 的直接调用，是为了让本类不依赖 CAD 类型，
        /// 单测/自检里也能直接用。
        /// </summary>
        private static void FdclSession_Log(string message)
        {
            try
            {
                FdclSession.Log(message);
            }
            catch (Exception)
            {
                // 记日志失败不能影响调用方。
            }
        }
    }
}
