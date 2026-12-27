using System;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// IDE 进程（无 CAD）里的 FdclSession 替身：
    /// 显示层（FdclFormHost / FdclUiBuilder）与 CAD 运行时是同一份源码，
    /// 这里只补上它引用的会话静态入口 —— 日志走调试输出，事件交给 DispatchHook。
    /// </summary>
    internal static class FdclSession
    {
        /// <summary>进程内事件出口：FdclRuntime 预览运行在这里挂回调；无人挂时事件直接丢弃。</summary>
        public static Action<string, string, string> DispatchHook;

        public static void Log(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            try { System.Diagnostics.Debug.WriteLine("[Fdcl] " + message); }
            catch { }
        }

        public static void DispatchEvent(string handler, string formPath, string closeReason)
        {
            if (string.IsNullOrEmpty(handler)) return;
            Action<string, string, string> hook = DispatchHook;
            if (hook == null) return;
            try { hook(handler, formPath, closeReason); }
            catch (Exception ex) { Log("事件钩子失败 " + handler + "：" + ex.Message); }
        }

        public static void RemoveForm(FdclFormHost host)
        {
            // 设计器/预览没有 CAD 侧的表单登记表
        }

        /// <summary>最近聚焦的控件（预览模式下只记录，不参与 CAD 侧 dcl-GetFocus）。</summary>
        public static string LastFocusKey;

        public static void SetFocus(string formPath, string key)
        {
            LastFocusKey = string.IsNullOrEmpty(key) ? null : ((formPath ?? string.Empty) + "#" + key);
        }
    }
}
