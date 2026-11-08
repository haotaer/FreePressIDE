using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace FreePressIde.Project
{
    /// <summary>
    /// 读 csproj 判断"这个工程到底能不能运行"。
    ///
    /// 起因：以前「运行」和「调试」对任何 .csproj 都直接 dotnet run，
    /// 遇到类库（本例 FreePresstools.csproj，OutputType=Library、.NET Framework 4.8 的 CAD 插件）
    /// 就把 SDK 的原始报错甩给用户：
    ///   「无法继续进行项目…可运行的项目应面向可运行的 TFM (例如 net10.0) 且其 OutputType 为 'Exe'。
    ///     当前 OutputType 为 'Library'。」
    /// 用户既不知道这是"类库本来就不能运行"，也不知道下一步该干什么。
    /// 这里在真正启动进程**之前**把结论算出来，由调用方给出可操作的中文提示。
    /// </summary>
    public sealed class ProjectTargetInfo
    {
        /// <summary>csproj 绝对路径（或 sln 路径，此时 IsSolution = true）。</summary>
        public string Path = string.Empty;

        /// <summary>OutputType 原值：Exe / WinExe / Library / Module；老式 csproj 常缺省（等同 Library）。</summary>
        public string OutputType = string.Empty;

        /// <summary>目标框架：SDK 风格取 TargetFramework(s)，老式取 TargetFrameworkVersion（v4.8）。</summary>
        public string TargetFramework = string.Empty;

        /// <summary>程序集名（找 bin 下产物用）。老式 csproj 可能带平台条件的多个值，取第一个。</summary>
        public string AssemblyName = string.Empty;

        /// <summary>是否 SDK 风格项目（&lt;Project Sdk="..."&gt;，或声明了 TargetFrameworks）。</summary>
        public bool SdkStyle;

        /// <summary>是否解决方案文件（解决方案本身不能 run/debug）。</summary>
        public bool IsSolution;

        /// <summary>引用里是否出现 ObjectARX / 中望 / 浩辰的托管库 —— 判定"这是 CAD 插件"。</summary>
        public bool IsCadPlugin;

        /// <summary>CAD / UG 宿主产品（AutoCAD / ZWCAD / GstarCAD / NX），用于加载与调试提示。</summary>
        public string CadProduct;

        public bool IsLibrary
        {
            get
            {
                if (string.Equals(OutputType, "Library", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(OutputType, "Module", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
                // 老式 csproj 不写 OutputType 时，MSBuild 默认就是 Library
                return string.IsNullOrEmpty(OutputType) && !SdkStyle;
            }
        }

        public bool IsExecutable
        {
            get
            {
                return string.Equals(OutputType, "Exe", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(OutputType, "WinExe", StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>.NET Framework（v4.x / net48 这类），dotnet run 不支持。</summary>
        public bool IsNetFramework
        {
            get
            {
                string tfm = TargetFramework ?? string.Empty;
                if (tfm.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                {
                    return true;   // v4.8
                }
                if (tfm.StartsWith("net4", StringComparison.OrdinalIgnoreCase)
                    || tfm.StartsWith("net3", StringComparison.OrdinalIgnoreCase)
                    || tfm.StartsWith("net2", StringComparison.OrdinalIgnoreCase))
                {
                    return true;   // net48 / net472
                }
                return false;
            }
        }

        /// <summary>可以直接 dotnet run：SDK 风格 + 有入口点 + 不是 .NET Framework。</summary>
        public bool CanRun
        {
            get { return !IsSolution && SdkStyle && IsExecutable && !IsNetFramework; }
        }

        /// <summary>类库（或者没有入口点），需要构建后由别的宿主加载。</summary>
        public bool NeedsHost
        {
            get { return IsLibrary || (!IsExecutable && !IsSolution); }
        }

        public string DisplayKind
        {
            get
            {
                if (IsSolution) return "解决方案";
                if (IsLibrary) return "类库";
                if (string.Equals(OutputType, "WinExe", StringComparison.OrdinalIgnoreCase)) return "窗口程序";
                if (IsExecutable) return "控制台程序";
                return "工程";
            }
        }

        /// <summary>一句话说明为什么点「运行」跑不起来（能跑则返回 null）。</summary>
        public string WhyNotRunnable()
        {
            if (CanRun)
            {
                return null;
            }
            if (IsSolution)
            {
                return "解决方案（.sln）本身不是程序，dotnet 不能直接运行或调试它。";
            }
            if (IsLibrary)
            {
                return "这是一个类库（OutputType 为 Library），没有程序入口点，所以不能运行。"
                    + "「构建」按钮仍然有效，产物是 bin 下的 DLL。";
            }
            if (!IsExecutable)
            {
                return "工程没有声明 OutputType=Exe/WinExe，没有程序入口点。";
            }
            if (IsNetFramework)
            {
                return "目标是 .NET Framework（" + TargetFramework + "），dotnet run 只支持 SDK 风格的 .NET Core/.NET 5+ 项目。";
            }
            return "工程类型无法直接运行。";
        }

        /// <summary>接下来该做什么（按工程类型给不同建议）。</summary>
        public string Advice()
        {
            if (IsCadPlugin)
            {
                string product = string.IsNullOrEmpty(CadProduct) ? "AutoCAD" : CadProduct;
                return "这是 " + product + " 二次开发工程：先点「构建」（或跑工程自带的 BuildAndCopy 脚本），"
                    + "然后用" + LoadCommandFor(product) + "把 DLL 加载进 " + product + "，"
                    + "在命令行执行插件命令验证；调试时附加到 " + AttachProcessFor(product) + " 进程。"
                    + "CAD 里的行为才是真实结果。";
            }
            if (IsLibrary)
            {
                return "点「构建」编译这个类库；它没有界面也没有输出，需要由别的程序（或测试工程）引用后才会被执行。";
            }
            if (IsNetFramework && IsExecutable)
            {
                return "点「构建」后，直接运行 bin\\<配置>\\ 下生成的那个 .exe。";
            }
            if (IsSolution)
            {
                return "在解决方案里双击一个可启动的项目（OutputType=Exe），或者直接打开那个 .csproj。";
            }
            return "点「构建」检查能否编译通过。";
        }

        private static string LoadCommandFor(string product)
        {
            if (string.Equals(product, "NX", StringComparison.OrdinalIgnoreCase))
            {
                return " NX Open 执行功能（或放入 application 目录）";
            }
            if (string.Equals(product, "ZWCAD", StringComparison.OrdinalIgnoreCase))
            {
                return " NETLOAD / ZRXLOAD 命令";
            }
            if (string.Equals(product, "GstarCAD", StringComparison.OrdinalIgnoreCase))
            {
                return " NETLOAD / GRXLOAD 命令";
            }
            return " NETLOAD / ARXLOAD 命令";
        }

        private static string AttachProcessFor(string product)
        {
            if (string.Equals(product, "NX", StringComparison.OrdinalIgnoreCase)) return "ugraf.exe";
            if (string.Equals(product, "ZWCAD", StringComparison.OrdinalIgnoreCase)) return "ZWCAD.exe";
            if (string.Equals(product, "GstarCAD", StringComparison.OrdinalIgnoreCase)) return "gCAD.exe";
            return "acad.exe";
        }

        /// <summary>解析 csproj / sln。文件不存在或不是工程文件时返回 null。</summary>
        public static ProjectTargetInfo Read(string projectPath)
        {
            if (string.IsNullOrEmpty(projectPath) || !File.Exists(projectPath))
            {
                return null;
            }
            string ext = System.IO.Path.GetExtension(projectPath);
            if (string.Equals(ext, ".sln", StringComparison.OrdinalIgnoreCase))
            {
                return new ProjectTargetInfo
                {
                    Path = projectPath,
                    IsSolution = true,
                    SdkStyle = true,
                    OutputType = string.Empty,
                    TargetFramework = string.Empty
                };
            }
            if (!IdeProjectInfo.IsCSharpProjectFile(projectPath))
            {
                return null;
            }

            ProjectTargetInfo info = new ProjectTargetInfo { Path = projectPath };
            string text = string.Empty;
            try
            {
                text = File.ReadAllText(projectPath);
            }
            catch
            {
                return info;
            }

            info.SdkStyle = Regex.IsMatch(text, @"<Project\b[^>]*\bSdk\s*=", RegexOptions.IgnoreCase)
                || Regex.IsMatch(text, @"<TargetFrameworks?\s*>", RegexOptions.IgnoreCase);

            try
            {
                XDocument doc = XDocument.Parse(text);
                foreach (XElement element in doc.Descendants())
                {
                    string name = element.Name.LocalName;
                    if (string.Equals(name, "OutputType", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrEmpty(info.OutputType))
                    {
                        info.OutputType = (element.Value ?? string.Empty).Trim();
                    }
                    else if (string.Equals(name, "TargetFramework", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrEmpty(info.TargetFramework))
                    {
                        info.TargetFramework = (element.Value ?? string.Empty).Trim();
                    }
                    else if (string.Equals(name, "TargetFrameworks", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrEmpty(info.TargetFramework))
                    {
                        // 多目标时取第一个，够用来判断"是不是 .NET Framework"
                        info.TargetFramework = (element.Value ?? string.Empty).Split(';')[0].Trim();
                    }
                    else if (string.Equals(name, "TargetFrameworkVersion", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrEmpty(info.TargetFramework))
                    {
                        info.TargetFramework = (element.Value ?? string.Empty).Trim();
                    }
                    else if (string.Equals(name, "AssemblyName", StringComparison.OrdinalIgnoreCase)
                        && string.IsNullOrEmpty(info.AssemblyName))
                    {
                        info.AssemblyName = (element.Value ?? string.Empty).Trim();
                    }
                }
            }
            catch
            {
                // XML 有怪字符时退回正则，宁可少一个字段也不要让"运行"直接崩
                if (string.IsNullOrEmpty(info.OutputType))
                {
                    Match m = Regex.Match(text, @"<OutputType>\s*([^<]+?)\s*</OutputType>", RegexOptions.IgnoreCase);
                    if (m.Success) info.OutputType = m.Groups[1].Value.Trim();
                }
                if (string.IsNullOrEmpty(info.TargetFramework))
                {
                    Match m = Regex.Match(text, @"<TargetFrameworkVersion>\s*([^<]+?)\s*</TargetFrameworkVersion>", RegexOptions.IgnoreCase);
                    if (m.Success) info.TargetFramework = m.Groups[1].Value.Trim();
                }
            }

            info.IsCadPlugin = DetectCadPlugin(text);
            info.CadProduct = DetectCadProduct(text);
            return info;
        }

        /// <summary>按引用名判断具体宿主产品。</summary>
        private static string DetectCadProduct(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            if (text.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("NXOpenUI", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "NX";
            }
            if (text.IndexOf("ZwSoft", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("zcad", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("ZWCAD", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "ZWCAD";
            }
            if (text.IndexOf("GstarCAD", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("gcad", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "GstarCAD";
            }
            if (text.IndexOf("acdbmgd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("acmgd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("accoremgd", StringComparison.OrdinalIgnoreCase) >= 0 ||
                text.IndexOf("ObjectARX", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "AutoCAD";
            }
            return null;
        }

        /// <summary>引用里出现这些名字，基本就是 CAD 二次开发插件。</summary>
        private static bool DetectCadPlugin(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }
            string[] markers =
            {
                "acdbmgd", "acmgd", "accoremgd", "AcCui", "AcWindows",
                "ZwSoft", "zcad", "gcad", "GstarCAD", "ObjectARX"
            };
            foreach (string marker in markers)
            {
                if (text.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>给状态栏/ToolTip 用的短描述，例如「类库 · FreePresstools · net48」。</summary>
        public string ShortDesc()
        {
            if (IsSolution)
            {
                return "解决方案";
            }
            var parts = new List<string> { DisplayKind };
            if (!string.IsNullOrEmpty(TargetFramework))
            {
                parts.Add(TargetFramework);
            }
            if (IsCadPlugin)
            {
                parts.Add("CAD 插件");
            }
            return string.Join(" · ", parts.ToArray());
        }
    }
}
