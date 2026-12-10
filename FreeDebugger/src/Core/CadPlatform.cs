using System;

namespace FreePress.Debugger.Core
{
    /// <summary>CAD 产品家族。</summary>
    public enum CadProductKind
    {
        AutoCAD = 0,
        GstarCAD = 1,
        ZWCAD = 2
    }

    /// <summary>
    /// 当前这份 FreeDebugger.dll 面向哪个 CAD。
    ///
    /// FreeDebugger 是「CAD 侧」程序集，同一个工程按平台分别编译（见 Platforms\*\*.csproj）：
    ///   CAD_AUTOCAD  →  AutoCAD       进程 acad.exe
    ///   CAD_ZWCAD    →  中望 ZWCAD    进程 ZWCAD.exe
    ///   CAD_GSTARCAD →  浩辰 GstarCAD 进程 gcad.exe / gstarcad.exe
    /// 平台在编译期就已确定，所以这里用条件编译而不是运行时探测；
    /// 但仍然接受运行时纠偏（见 EnsureRuntimeKind），防止有人把某个平台的 DLL
    /// 误 NETLOAD 进另一个 CAD，导致后面按错的进程名 / 注册表键去找东西。
    /// </summary>
    public static class CadPlatform
    {
#if CAD_ZWCAD
        private static CadProductKind _kind = CadProductKind.ZWCAD;
#elif CAD_GSTARCAD
        private static CadProductKind _kind = CadProductKind.GstarCAD;
#else
        private static CadProductKind _kind = CadProductKind.AutoCAD;
#endif

        private static bool _runtimeChecked;

        /// <summary>当前 CAD 家族（编译期平台，必要时按已加载的托管程序集纠偏）。</summary>
        public static CadProductKind Kind
        {
            get
            {
                EnsureRuntimeKind();
                return _kind;
            }
        }

        /// <summary>给命令行 / 日志用的显示名，例如 "AutoCAD" / "ZWCAD" / "GstarCAD"。</summary>
        public static string DisplayName
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD: return "ZWCAD";
                    case CadProductKind.GstarCAD: return "GstarCAD";
                    default: return "AutoCAD";
                }
            }
        }

        /// <summary>CAD 主进程名（Process.GetProcessesByName 用，不带 .exe）。</summary>
        public static string[] ProcessNames
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { "ZWCAD", "zwcad" };
                    case CadProductKind.GstarCAD:
                        return new[] { "gcad", "gstarcad", "GstarCAD" };
                    default:
                        return new[] { "acad" };
                }
            }
        }

        /// <summary>可执行文件名（按优先级）。</summary>
        public static string[] ExeNames
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { "ZWCAD.exe" };
                    case CadProductKind.GstarCAD:
                        return new[] { "gcad.exe", "gstarcad.exe" };
                    default:
                        return new[] { "acad.exe" };
                }
            }
        }

        /// <summary>
        /// 注册表里登记安装位置的根键。
        /// ★ 中望 / 浩辰的根键下还有一层产品名，而且不同版本不一样
        ///   （实测中望机械版是 SOFTWARE\ZWSOFT\ZWCADM\2026\zh-CN\Location，
        ///    标准版则是 SOFTWARE\ZWSOFT\ZWCAD\…），所以这里只给到厂商这一级，
        ///   由 CadLauncher 逐层往下找 Location / InstallPath 一族的值。
        /// </summary>
        public static string[] RegistryRoots
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { @"SOFTWARE\ZWSOFT", @"SOFTWARE\WOW6432Node\ZWSOFT" };
                    case CadProductKind.GstarCAD:
                        return new[] { @"SOFTWARE\Gstarsoft", @"SOFTWARE\WOW6432Node\Gstarsoft", @"SOFTWARE\GstarSoft", @"SOFTWARE\WOW6432Node\GstarSoft" };
                    default:
                        return new[] { @"SOFTWARE\Autodesk\AutoCAD", @"SOFTWARE\WOW6432Node\Autodesk\AutoCAD" };
                }
            }
        }

        /// <summary>Program Files 下的厂商目录名（扫盘时先定位到这一层）。</summary>
        public static string[] ProgramDirs
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { "ZWSOFT", "ZWCAD" };
                    case CadProductKind.GstarCAD:
                        return new[] { "Gstarsoft", "GstarCAD" };
                    default:
                        return new[] { "Autodesk" };
                }
            }
        }

        /// <summary>
        /// 可能导出 acedInvoke 的原生模块（按优先级）。
        /// AutoCAD 内核在 accore.dll（2021+）或 acad.exe 里；
        /// 中望 / 浩辰沿用同一套 ARX 接口，导出通常在各自的 ARX 内核模块上，
        /// 名称不完全固定，所以这里给候选表，AcedInvoker 还会兜底枚举全部已加载模块。
        /// </summary>
        public static string[] InvokeModules
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { "ZWCAD.exe", "ZwRx.dll", "ZwDatabase.dll" };
                    case CadProductKind.GstarCAD:
                        return new[] { "gcad.exe", "gstarcad.exe", "GrxCAD.dll", "GcRx.dll" };
                    default:
                        return new[] { "accore.dll", "acad.exe" };
                }
            }
        }

        /// <summary>
        /// LISP 求值入口的导出名候选（按优先级）。
        /// 实测：中望 ZWCAD 2026 的 ZWCAD.exe 里没有 acedInvoke，只有
        /// zcedInvoke 的 C++ 修饰名；浩辰同族命名习惯接近，因此两家都列上，
        /// 找不到就走 AcedInvoker 的命令行回退通道。
        /// </summary>
        public static string[] InvokeExports
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD:
                        return new[] { "zcedInvoke", "_zcedInvoke", "acedInvoke", "_acedInvoke" };
                    case CadProductKind.GstarCAD:
                        return new[] { "acedInvoke", "_acedInvoke", "gcedInvoke", "_gcedInvoke" };
                    default:
                        return new[] { "acedInvoke", "_acedInvoke" };
                }
            }
        }

        /// <summary>CAD 的 COM ProgID（例如给 CAD 启动器 / 后期绑定用）。</summary>
        public static string ProgId
        {
            get
            {
                switch (Kind)
                {
                    case CadProductKind.ZWCAD: return "ZWCAD.Application";
                    case CadProductKind.GstarCAD: return "GstarCAD.Application";
                    default: return "AutoCAD.Application";
                }
            }
        }

        /// <summary>
        /// 用「当前进程实际加载了哪家的托管程序集」纠正编译期平台。
        /// 只认一次：第一次调用时判断，之后沿用结果（CAD 里再加载别家的程序集没有意义）。
        /// </summary>
        public static void EnsureRuntimeKind()
        {
            if (_runtimeChecked)
            {
                return;
            }
            _runtimeChecked = true;

            try
            {
                bool hasZw = false;
                bool hasGs = false;
                bool hasAc = false;

                foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    string name;
                    try { name = assembly.GetName().Name ?? string.Empty; }
                    catch { continue; }

                    if (name.Equals("ZwManaged", StringComparison.OrdinalIgnoreCase)
                        || name.Equals("ZwDatabaseMgd", StringComparison.OrdinalIgnoreCase))
                    {
                        hasZw = true;
                    }
                    else if (name.Equals("GcMgd", StringComparison.OrdinalIgnoreCase)
                             || name.Equals("GcCoreMgd", StringComparison.OrdinalIgnoreCase)
                             || name.Equals("GcDbMgd", StringComparison.OrdinalIgnoreCase))
                    {
                        hasGs = true;
                    }
                    else if (name.Equals("AcMgd", StringComparison.OrdinalIgnoreCase)
                             || name.Equals("AcCoreMgd", StringComparison.OrdinalIgnoreCase))
                    {
                        hasAc = true;
                    }
                }

                // 只在一个方向纠偏：本 DLL 已经加载说明宿主就是编译期那家，正常不会冲突；
                // 万一宿主和自己编的平台不一致，以上实际加载的为准。
                if (hasZw && !hasGs && !hasAc)
                {
                    _kind = CadProductKind.ZWCAD;
                }
                else if (hasGs && !hasZw && !hasAc)
                {
                    _kind = CadProductKind.GstarCAD;
                }
                else if (hasAc && !hasZw && !hasGs)
                {
                    _kind = CadProductKind.AutoCAD;
                }
            }
            catch
            {
                // 探测失败就沿用编译期平台。
            }
        }
    }
}
