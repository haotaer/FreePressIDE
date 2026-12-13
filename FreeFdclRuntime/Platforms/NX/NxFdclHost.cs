using System;
using System.Diagnostics;
using System.Reflection;
using FreePressIde.Fdcl;
using NXOpen;

namespace FreePressIde.Fdcl.Nx
{
    // ====================================================================================
    //  在 NX / UG 中直接调用 FDCL 显示界面的宿主示例。
    //  ----------------------------------------------------------------------------------
    //  关键点：
    //    1. Owner 用 Process.MainWindowHandle，各 NX 版本通用，不依赖 NXOpen 暴露 HWND。
    //    2. 弹窗期间的 NX UI 锁用反射做：NXOpen.UI 只在较新版本存在（NX 8 没有），
    //       反射到就锁、反射不到就跳过，保证同一份代码在 NX 8 ~ 2406 上都能加载。
    //    3. 门面 Fdcl.* 内部把 FdclFormHost.UseCadOwner / 事件派发置为 false，
    //       所以 FreePressIde.Fdcl.dll 虽引用了 AutoCAD 互操作程序集，在 NX 里永不解析。
    //    4. NX 的托管入口线程是 STA，可直接进 WPF 模态循环；若从非 STA 线程调用，
    //       请先切到 NX 主线程再调 ShowDemo。
    // ====================================================================================

    /// <summary>NX 中显示 FDCL 对话框的入口。</summary>
    public static class NxFdcl
    {
        /// <summary>NXOpen 托管入口（外部调用 / Journal 调用此方法）。</summary>
        public static void ShowDemo()
        {
            object ui = null;
            bool locked = TryLockUi(out ui);
            try
            {
                FdclResult r = BuildDemoForm(GetMainWindowHandle()).ShowDialog();
                WriteLine("[NxFdcl] reason=" + r.Reason
                          + " name=" + r["name"]
                          + " count=" + r["count"]
                          + " layer=" + r["layer"]);
            }
            finally
            {
                if (locked) UnlockUi(ui);
            }
        }

        /// <summary>便捷重载：传入已构建好的 FdclForm，在 NX 中模态显示。</summary>
        public static FdclResult Show(FdclForm form)
        {
            if (form == null) throw new ArgumentNullException("form");
            if (form.OwnerHandle == IntPtr.Zero) form.OwnerHandle = GetMainWindowHandle();

            object ui = null;
            bool locked = TryLockUi(out ui);
            try
            {
                return form.ShowDialog();
            }
            finally
            {
                if (locked) UnlockUi(ui);
            }
        }

        /// <summary>演示用表单：名称 / 数量 / 图层 + 确定取消。</summary>
        public static FdclForm BuildDemoForm(IntPtr owner)
        {
            var form = Fdcl.Dialog("NX 中的 FDCL 对话框", 380, 200);
            form.Add(FdclControlType.Label, "l1", 16, 18, 90, 24, "名称：");
            form.Add(FdclControlType.TextBox, "name", 110, 18, 240, 24);
            form.Add(FdclControlType.Label, "l2", 16, 58, 90, 24, "数量：");
            form.Add(FdclControlType.TextBox, "count", 110, 58, 240, 24, null, "value=1");
            form.Add(FdclControlType.Label, "l3", 16, 98, 90, 24, "图层：");
            form.Add(FdclControlType.ComboBox, "layer", 110, 98, 240, 24);
            form.Set("layer", "Items", "1|2|3");
            form.Add(FdclControlType.Button, "ok", 250, 146, 100, 30, "确定");
            form.Add(FdclControlType.Button, "cancel", 140, 146, 100, 30, "取消");
            // ok / cancel 的点击由门面自动映射为关闭原因（CloseButtons）
            form.Shortcuts("escape=cancel;enter=ok");
            form.OwnerHandle = owner;
            return form;
        }

        private static IntPtr GetMainWindowHandle()
        {
            try
            {
                IntPtr h = Process.GetCurrentProcess().MainWindowHandle;
                if (h != IntPtr.Zero) return h;
            }
            catch { }
            return IntPtr.Zero;
        }

        /// <summary>反射锁 NX UI：NXOpen.UI.GetUI() + LockAccess()/Lock()。失败返回 false。</summary>
        private static bool TryLockUi(out object ui)
        {
            ui = null;
            try
            {
                Type t = typeof(Session).Assembly.GetType("NXOpen.UI");
                if (t == null) return false;
                MethodInfo get = t.GetMethod("GetUI", BindingFlags.Public | BindingFlags.Static,
                                             null, Type.EmptyTypes, null);
                if (get == null) return false;
                object instance = get.Invoke(null, null);
                if (instance == null) return false;
                MethodInfo lockMethod = t.GetMethod("LockAccess") ?? t.GetMethod("Lock");
                if (lockMethod == null) return false;
                lockMethod.Invoke(instance, null);
                ui = instance;
                return true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[NxFdcl] 锁 NX UI 失败（忽略，继续弹窗）：" + ex.Message);
                return false;
            }
        }

        private static void UnlockUi(object ui)
        {
            if (ui == null) return;
            try
            {
                Type t = ui.GetType();
                MethodInfo unlock = t.GetMethod("UnlockAccess") ?? t.GetMethod("Unlock");
                if (unlock != null) unlock.Invoke(ui, null);
            }
            catch (Exception ex) { Debug.WriteLine("[NxFdcl] 解锁 NX UI 失败：" + ex.Message); }
        }

        private static void WriteLine(string text)
        {
            try { Session.GetSession().ListingWindow.WriteLine(text); }
            catch { Debug.WriteLine(text); }
        }
    }
}
