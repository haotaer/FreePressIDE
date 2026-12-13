using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 把本程序集里「COM 可见」的对象注册进运行对象表（Running Object Table, ROT）。
    ///
    /// 注册后，任何支持 COM 的语言（VBA / VBScript / Python(pywin32) / C++ / C# 互操作 …）
    /// 都能用：
    ///     GetObject(, "FreePressIde.Fdcl")
    /// 直接拿到正在 CAD 进程里运行的 FDCL 实例——无需 regasm、无需 comhost、无需管理员，
    /// net48 与 net8.0-windows 都可用，AutoCAD / 中望 ZWCAD / 浩辰 GstarCAD 三端一致。
    ///
    /// 这是「FDCL 被任意语言调用」的零配置主路径；想早期绑定（带代码提示）时再对 net48
    /// 产物跑一次 regasm /tlb，把 FreePressIde.Fdcl.tlb 加到 VBA 工程引用里即可。
    /// </summary>
    internal static class FdclComRot
    {
        // ROTFLAGS_REGISTRATIONKEEPSALIVE：只要 ROT 里还在，就不被 GC 回收。
        private const int ROTFLAGS_REGISTRATIONKEEPSALIVE = 1;

        private static uint _cookie;
        private static string _displayName;

        [DllImport("ole32.dll")]
        private static extern int CreateItemMoniker(
            [MarshalAs(UnmanagedType.LPWStr)] string lpszDelim,
            [MarshalAs(UnmanagedType.LPWStr)] string lpszItem,
            out IMoniker ppmk);

        [DllImport("ole32.dll")]
        private static extern int GetRunningObjectTable(uint reserved, out IRunningObjectTable pprot);

        /// <summary>注册对象到 ROT。重复调用会先撤销旧的。成功返回 true。</summary>
        public static bool Register(string displayName, object comVisibleObject)
        {
            Revoke();
            if (comVisibleObject == null) return false;
            try
            {
                IRunningObjectTable rot;
                if (GetRunningObjectTable(0, out rot) != 0 || rot == null) return false;

                IMoniker moniker;
                if (CreateItemMoniker(null, displayName, out moniker) != 0 || moniker == null) return false;

                _cookie = rot.Register(ROTFLAGS_REGISTRATIONKEEPSALIVE, comVisibleObject, moniker);
                if (_cookie == 0) return false;
                _displayName = displayName;
                return true;
            }
            catch (Exception ex)
            {
                FdclSession.Log("ROT 注册失败：" + ex.Message);
                _cookie = 0;
                _displayName = null;
                return false;
            }
        }

        /// <summary>从 ROT 撤销注册（CAD 关闭 / 插件卸载时调用）。</summary>
        public static void Revoke()
        {
            if (_cookie == 0) return;
            try
            {
                IRunningObjectTable rot;
                if (GetRunningObjectTable(0, out rot) == 0 && rot != null)
                    rot.Revoke(_cookie);
            }
            catch (Exception ex) { FdclSession.Log("ROT 撤销异常：" + ex.Message); }
            _cookie = 0;
            _displayName = null;
        }

        public static string DisplayName => _displayName;
        public static bool IsRegistered => _cookie != 0;
    }
}
