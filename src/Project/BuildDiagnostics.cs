using System;

namespace FreePressIde.Project
{
    /// <summary>
    /// 构建失败诊断：把 MSBuild / 编译器 / 链接器的常见错误码翻译成"为什么 + 怎么办"。
    ///
    /// 原始日志仍完整保留，只是在该行后面补一条 💡 建议，避免用户只看到
    /// "MSB4019 / LNK1104 / C2664" 不知道从哪改。
    /// </summary>
    public static class BuildDiagnostics
    {
        /// <summary>返回建议文本；没有规则时返回 null。</summary>
        public static string Advice(BuildIssue issue)
        {
            if (issue == null || string.IsNullOrEmpty(issue.Code))
            {
                return null;
            }
            string code = issue.Code.ToUpperInvariant();
            string message = issue.Message ?? string.Empty;

            switch (code)
            {
                case "MSB4019":
                    return "工程导入的 props/targets 路径不存在。老模板常用 $(VCToolsPath)，应改为 $(VCTargetsPath)；"
                        + "也可以直接用「工程 → 从 CAD / UG 模板新建工程」重新生成。";
                case "MSB1009":
                    return "工程文件不存在或路径写错。检查 .csproj/.vcxproj 是否被移动/改名。";
                case "MSB1006":
                    return "属性值里含分号被当成了参数分隔符。库列表请用环境变量 AcadLibNames 传，"
                        + "不要写成 /p:AcadLibNames=a;b。";
                case "MSB3073":
                    return "构建后执行的命令失败（常见于复制到 CAD/NX 目录时没有权限或目录不存在）。";
                case "LNK1104":
                    if (message.IndexOf(".lib", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        return "链接器找不到库。先确认 ObjectARX/NX 版本对应的库名："
                            + "ARX 2015 需要 ac1st20/acdb20/acge20/accore，NX 2306+ 需要 libnxopencpp/libufun/libugopenint。";
                    }
                    return "链接器打不开输出文件：目标 dll/arx 可能正被 CAD/NX 占用，关掉宿主再编。";
                case "LNK2019":
                    return "有符号没实现：多为缺少对应的 .lib（ac1st<版本>.lib、accore.lib、libnxopencpp.lib），"
                        + "或源码里只声明没实现。";
                case "C2664":
                    return "参数类型不匹配。ObjectARX 2015 的 ACHAR 是 wchar_t，字符串字面量请用 ACRX_T(\"...\")，不要用 _T。";
                case "C4819":
                    return "源文件编码与当前代码页不一致。工程需要加 /utf-8（模板已加），或把文件另存为 UTF-8。";
                case "CS0246":
                    return "找不到类型/命名空间：检查是否缺 NuGet 包或程序集引用（CAD 工程需引用 AcMgd/AcDbMgd/AcCoreMgd）。";
                case "CS0234":
                    return "命名空间下没有这个成员：多为引用了错误版本的 ObjectARX/NXOpen 程序集。";
                case "NETSDK1005":
                    return "目标框架与项目资产文件不一致：删掉 obj/ 后重试，或检查 TargetFramework 拼写。";
                case "NU1101":
                case "NU1102":
                    return "NuGet 包找不到（离线或源不可用）。检查 nuget.config 源，或改用本地包目录。";
            }

            if (message.IndexOf("VCToolsPath", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "工程用了 $(VCToolsPath)（不存在），改成 $(VCTargetsPath)。";
            }
            if (message.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0
                && message.IndexOf("could not be found", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "NXOpen 程序集没找到：NX 8~11 在 UGII\\managed，NX 12+ 在 NXBIN\\managed，"
                    + "在工程属性里指定 NX 安装目录后重新构建。";
            }
            return null;
        }

        /// <summary>把建议格式化成一行（用于构建输出面板）。</summary>
        public static string Format(BuildIssue issue)
        {
            string advice = Advice(issue);
            return string.IsNullOrEmpty(advice) ? null : "💡 " + advice;
        }
    }
}
