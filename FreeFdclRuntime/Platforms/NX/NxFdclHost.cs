using System;
using System.Diagnostics;
using FreePressIde.Fdcl;
using NXOpen;

namespace FreePressIde.Fdcl.Nx
{
    // ====================================================================================
    //  在 NX / UG 中直接调用 FDCL 显示界面的最小宿主示例。
    //  ----------------------------------------------------------------------------------
    //  关键点：
    //    1. 用 Process.GetCurrentProcess().MainWindowHandle 取 NX 主窗口句柄做 Owner
    //       （不依赖 NXOpen 暴露 HWND，各版本通用）。
    //    2. 模态 WPF 对话框弹出期间锁住 NX UI 访问，避免与 NX 消息循环抢输入。
    //    3. 门面 Fdcl.* 内部已把 FdclFormHost.UseCadOwner / DispatchEvents 置 false，
    //       所以 FreePressIde.Fdcl.dll 虽然引用了 accoremgd，但在 NX 里永不解析——
    //       无需安装 AutoCAD。
    //
    //  ★ 所有 NXOpen 调用都标注了 VERIFY：请对照本机 NXOpen.dll 的实际签名确认
    //    （NX 大版本间成员可能漂移，经验：以本地引用的程序集为准，不要猜）。
    // ====================================================================================

    /// <summary>NX 中显示 FDCL 对话框的入口。</summary>
    public static class NxFdcl
    {
        /// <summary>
        /// NXOpen 托管入口（外部调用 / Journal 调用此方法）。
        /// </summary>
        public static void ShowDemo()
        {
            // 取 NX 主窗口句柄做对话框 Owner，让对话框压在 NX 窗口之上、模态归属正确。
            IntPtr nxHwnd = IntPtr.Zero;
            try { nxHwnd = Process.GetCurrentProcess().MainWindowHandle; }
            catch { }

            // 模态弹窗前锁 NX UI；失败也继续（纯 WPF 仍能弹）。
            UI theUI = null;
            bool locked = false;
            try
            {
                theUI = UI.GetUI();                // VERIFY: NXOpen.UI.GetUI()
                theUI.LockAccess();                // VERIFY: 方法名，部分版本为 Lock
                locked = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine("[NxFdcl] 锁 NX UI 失败（忽略，继续弹窗）：" + ex.Message);
            }

            try
            {
                var result = Fdcl.Dialog("NX 中的 FDCL 对话框", 380, 0)
                    .Add("name", FdclControlType.TextBox, "名称：")
                    .Add("count", FdclControlType.TextBox, "数量：", "1")
                    .Add("layer", FdclControlType.ComboBox, "图层：")
                    .Set("layer", "list", "1|2|3")
                    .AddOkCancel()
                    .ShowDialog(nxHwnd);

                if (result.Ok)
                {
                    string name = result.Text("name");
                    int count = result.Int("count");
                    int layer = result.Int("layer", 1);

                    // TODO: 在此用 NXOpen 处理结果（创建对象等）。示例：
                    //   Session theSession = Session.GetSession();           // VERIFY
                    //   theUI.NXMessageBox.Show("结果", NXMessageBox.DialogType.Information,  // VERIFY
                    //       $"name={name}, count={count}, layer={layer}");
                    Debug.WriteLine($"[NxFdcl] name={name}, count={count}, layer={layer}");
                }
            }
            finally
            {
                if (locked && theUI != null)
                {
                    try { theUI.UnlockAccess(); }     // VERIFY: 方法名，部分版本为 Unlock
                    catch { }
                }
            }
        }

        /// <summary>
        /// 便捷重载：传入一个已构建好的 FdclForm 在 NX 中模态显示。
        /// </summary>
        public static FdclResult Show(FdclForm form)
        {
            if (form == null) throw new ArgumentNullException(nameof(form));

            IntPtr nxHwnd = IntPtr.Zero;
            try { nxHwnd = Process.GetCurrentProcess().MainWindowHandle; } catch { }
            if (form.OwnerHandle == IntPtr.Zero && nxHwnd != IntPtr.Zero)
                form.OwnerHandle = nxHwnd;

            UI theUI = null;
            bool locked = false;
            try
            {
                theUI = UI.GetUI();                 // VERIFY
                theUI.LockAccess();                 // VERIFY
                locked = true;
            }
            catch { }

            try
            {
                return form.ShowDialog();
            }
            finally
            {
                if (locked && theUI != null) { try { theUI.UnlockAccess(); } catch { } }  // VERIFY
            }
        }
    }
}
