using System;
using System.Collections.Generic;
using System.IO;

namespace FreePressIde.Editing
{
    /// <summary>模板的能力清单与下一步（创建前能看，创建后照着做）。</summary>
    public sealed class DevTemplateGuide
    {
        public string Requires = string.Empty;
        public string Outputs = string.Empty;
        public string LoadHint = string.Empty;
        public List<string> Steps = new List<string>();

        public string Describe()
        {
            return "需要：" + Requires + "\n产物：" + Outputs + "\n加载：" + LoadHint;
        }
    }

    /// <summary>
    /// 10 个二次开发模板的"依赖 / 产物 / 怎么加载"。
    ///
    /// 模板只生成文件是不够的：用户还得知道本机要装什么 SDK、产物落在哪、
    /// 怎么进 CAD/NX。这里把这些从模板实现里抽出来，选择器与创建后都能显示。
    /// </summary>
    public static class DevTemplateGuides
    {
        public static DevTemplateGuide For(string templateId, string projectName)
        {
            string name = string.IsNullOrWhiteSpace(projectName) ? "工程" : projectName;
            switch ((templateId ?? string.Empty).ToLowerInvariant())
            {
                case "cad.csharp.multi":
                    return Make(
                        "ObjectARX SDK（含 inc\\AcMgd.dll）+ .NET Framework 4.8 开发包",
                        "bin\\Release\\<AutoCAD 版本>\\" + name + ".dll",
                        "CAD 里 NETLOAD 该 dll，再执行命令",
                        "在「工程属性」勾选要编译的 CAD 版本（可多选）",
                        "构建（Ctrl+B）：逐版本产出，输出按版本分组",
                        "NETLOAD 到对应 AutoCAD，执行命令验证");

                case "cad.arx.cpp.multi":
                    return Make(
                        "ObjectARX SDK（inc + lib-x64）+ Visual Studio C++ 工作负载",
                        "x64\\Release\\" + name + ".arx",
                        "CAD 里 APPLOAD/NETLOAD 该 arx，再执行命令",
                        "确认 ObjectARX 版本与本机 CAD 一致",
                        "构建（Ctrl+B）或运行 build-multi.ps1 编多个版本",
                        "APPLOAD 产物，执行注册的命令");

                case "cad.lsp":
                    return Make(
                        "AutoCAD（用于运行）；IDE 内可直接语法检查",
                        "*.lsp / *.dcl / *.prj",
                        "APPLOAD 加载 .lsp，或 IDE「在 CAD 中打开」",
                        "编辑 .lsp 与对话框",
                        "Ctrl+B 全工程语法检查",
                        "F5 调试 / 送 CAD 执行");

                case "cad.dcl":
                    return Make(
                        "AutoCAD（DCL 由 CAD 运行时加载，不需要编译）",
                        "*.dcl + 加载/回调 .lsp + .prj",
                        "APPLOAD 加载 .lsp 后执行命令弹出对话框",
                        "在 DCL 设计器里调整控件",
                        "工程树里确认 .dcl 与 .lsp 都在",
                        "送 CAD 执行，检查对话框显示与回调");

                case "cad.opendcl":
                    return Make(
                        "OpenDCL Studio（生成 .odcl）+ AutoCAD + OpenDCL Runtime",
                        "*.lsp + .prj（.odcl 由 Studio 生成）",
                        "先加载 OpenDCL Runtime，再 APPLOAD .lsp，执行命令弹窗",
                        "用 OpenDCL Studio 新建窗体并保存为 .odcl 到工程目录",
                        "在 .lsp 里补 dcl-Project-Load / dcl-Form-Show 的窗体名",
                        "加载 Runtime 与 .lsp，执行命令验证");

                case "cad.fdcl":
                    return Make(
                        "FreePress FDCL 运行时（IDE 自带）；AutoCAD 用于最终运行",
                        "*.fdcl + *.lsp + .prj",
                        "IDE 内可视化编辑 .fdcl；CAD 侧加载 .lsp 用 (fdcl:show ...) 弹窗",
                        "在 FDCL 设计器里改界面",
                        "确认 .lsp 里的 (fdcl:show \"窗体\") 名称一致",
                        "IDE 预览，再送 CAD 验证");

                case "ug.nxopen.csharp":
                    return Make(
                        "NX（含 NXBIN\\managed 或 UGII\\managed 的 NXOpen.dll）+ .NET Framework 4.8",
                        "bin\\Release\\" + name + ".dll",
                        "复制到 NX 的 application 目录，或 NX 里「文件 → 执行 → NX Open」",
                        "工程属性里确认 NX 安装目录",
                        "构建（Ctrl+B）",
                        "启动 NX 执行该程序，或用 Journal 调它");

                case "ug.nxopen.cpp":
                    return Make(
                        "NX + UGOPEN（uf.h、libufun/libnxopencpp/libugopenint）+ VS C++ 工作负载",
                        "x64\\Release\\" + name + ".dll",
                        "复制到 NX application 目录后启动 NX",
                        "确认 NX 根目录与 UGOPEN 存在",
                        "构建（Ctrl+B）",
                        "启动 NX 验证命令/对话框");

                case "ug.grip":
                    return Make(
                        "含 gripnc.exe 的 NX（NX 2306 起已移除 GRIP 编译器）",
                        "*.grx（由 gripnc 生成）",
                        "复制 .grx 到 NX 的 application 目录",
                        "编辑 .grip 源码",
                        "运行工程目录里的 build-grip.ps1（本机无编译器会明确提示）",
                        "把 .grx 放进 NX application 目录验证");

                case "ug.blockstyler":
                    return Make(
                        "NX 2306+（BlockStyler 托管 API 完整）+ .NET Framework 4.8",
                        name + ".dll + " + name + ".dlx（复制到 <NX>\\application）",
                        "启动 NX，通过按钮/菜单调出对话框",
                        "在 BlockStyler 设计器里调整 .dlx",
                        "构建（Ctrl+B，dll 与 dlx 一起部署）",
                        "重启 NX，打开对话框验证回调");
            }
            return Make("未知模板", "—", "—");
        }

        private static DevTemplateGuide Make(string requires, string outputs, string loadHint, params string[] steps)
        {
            DevTemplateGuide guide = new DevTemplateGuide
            {
                Requires = requires,
                Outputs = outputs,
                LoadHint = loadHint
            };
            if (steps != null)
            {
                guide.Steps.AddRange(steps);
            }
            return guide;
        }
    }
}
