using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using FreePressIde.Editing;

namespace FreePressIde.Debug
{
    /// <summary>CAD / UG 宿主进程与加载方式。</summary>
    public sealed class CadDebugHost
    {
        public CadVendor Vendor;
        public string Product;
        public string Version;
        public string[] ProcessNames;
        public string LoadCommand;
        public string ManagedType;
        public string Notes;

        public string DisplayName
        {
            get { return Product + " " + Version; }
        }
    }

    /// <summary>
    /// CAD / UG 二次开发调试辅助：
    ///  · 生成附加到 acad.exe / ZWCAD.exe / gCAD.exe / ugraf.exe 的调试配置；
    ///  · 在断点命中 / 设置断点时检查该行 API 是否存在于当前目标版本；
    ///  · 给出各产品加载插件的方式（NETLOAD / ZRXLOAD / GRXLOAD / NX Open）。
    /// </summary>
    public static class CadDebugSupport
    {
        public static CadDebugHost ResolveHost(CadApiProfile profile)
        {
            CadApiProfile current = profile ?? CadApiProfile.Current;
            switch (current.Vendor)
            {
                case CadVendor.ZwCAD:
                    return new CadDebugHost
                    {
                        Vendor = CadVendor.ZwCAD,
                        Product = "ZWCAD",
                        Version = current.Version,
                        ProcessNames = new[] { "ZWCAD", "zwcad" },
                        LoadCommand = "NETLOAD（.NET） / ZRXLOAD（ZRX）",
                        ManagedType = "clr",
                        Notes = "ZRX 调试需要与 ZWCAD 位数一致（x64），并关闭“仅我的代码”。"
                    };
                case CadVendor.GstarCAD:
                    return new CadDebugHost
                    {
                        Vendor = CadVendor.GstarCAD,
                        Product = "GstarCAD",
                        Version = current.Version,
                        ProcessNames = new[] { "gCAD", "gcad", "GstarCAD" },
                        LoadCommand = "NETLOAD（.NET） / GRXLOAD（GRX）",
                        ManagedType = "clr",
                        Notes = "GRX 调试需要与 GstarCAD 位数一致（x64）。"
                    };
                case CadVendor.NX:
                    return new CadDebugHost
                    {
                        Vendor = CadVendor.NX,
                        Product = "Siemens NX",
                        Version = current.Version,
                        ProcessNames = new[] { "ugraf", "ugs_router", "nx" },
                        LoadCommand = "NX Open：文件 → 执行 → NX Open，或放入 application 目录",
                        ManagedType = "clr",
                        Notes = "NX Open C# 插件通常由 ugraf.exe 承载；调试前把 DLL 注册到 NX 的 application 目录。"
                    };
                default:
                    return new CadDebugHost
                    {
                        Vendor = CadVendor.AutoCAD,
                        Product = "AutoCAD",
                        Version = current.Version,
                        ProcessNames = new[] { "acad", "acadlt" },
                        LoadCommand = "NETLOAD（.NET） / APPLOAD（LISP/FAS） / ARXLOAD（ARX）",
                        ManagedType = current.Version != null &&
                                      CadVersionOrder.Compare(CadVendor.AutoCAD, current.Version, "2025") >= 0
                            ? "coreclr"
                            : "clr",
                        Notes = "AutoCAD 2025+ 的 .NET 插件使用 .NET 8 运行时；2024 及更早为 .NET Framework 4.8。"
                    };
            }
        }

        /// <summary>生成 VS Code / 兼容 DAP 的附加调试配置（launch.json 片段）。</summary>
        public static string BuildAttachConfiguration(CadApiProfile profile, string programDll)
        {
            CadDebugHost host = ResolveHost(profile);
            string processes = string.Join(",", Array.ConvertAll(host.ProcessNames, p => "\"" + p + "\""));
            var builder = new StringBuilder();
            builder.AppendLine("{");
            builder.AppendLine("  // " + host.DisplayName + " 附加调试配置（由 FreePress IDE 生成）");
            builder.AppendLine("  \"name\": \"附加到 " + host.DisplayName + "\",");
            builder.AppendLine("  \"type\": \"" + host.ManagedType + "\",");
            builder.AppendLine("  \"request\": \"attach\",");
            builder.AppendLine("  \"processName\": [" + processes + "],");
            builder.AppendLine("  \"justMyCode\": false,");
            builder.AppendLine("  \"symbolOptions\": { \"searchMicrosoftSymbolServer\": false },");
            if (!string.IsNullOrEmpty(programDll))
            {
                builder.AppendLine("  \"program\": \"" + Escape(programDll) + "\",");
            }
            builder.AppendLine("  \"_loadCommand\": \"" + Escape(host.LoadCommand) + "\",");
            builder.AppendLine("  \"_notes\": \"" + Escape(host.Notes) + "\"");
            builder.AppendLine("}");
            return builder.ToString();
        }

        public static string DescribeAttach(CadApiProfile profile)
        {
            CadDebugHost host = ResolveHost(profile);
            return host.DisplayName + "：附加进程 " + string.Join(" / ", host.ProcessNames) +
                   "；加载方式 " + host.LoadCommand + "。" + host.Notes;
        }

        /// <summary>检查断点所在行引用的 API 在当前目标版本中是否可用。</summary>
        public static List<string> CheckPauseLine(string file, int line, CadApiProfile profile)
        {
            var warnings = new List<string>();
            if (string.IsNullOrEmpty(file) || line <= 0) return warnings;
            string text;
            try
            {
                FileInfo info = new FileInfo(file);
                if (!info.Exists || info.Length > 1024 * 1024) return warnings;
                text = File.ReadAllText(file);
            }
            catch
            {
                return warnings;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            if (line > lines.Length) return warnings;

            CadApiLanguage language = CadApiCatalog.DetectLanguage(file);
            List<CadApiDiagnostic> diagnostics =
                CadApiCatalog.Instance.AnalyzeLine(lines[line - 1], line, language, profile);
            foreach (CadApiDiagnostic diagnostic in diagnostics)
            {
                warnings.Add("第 " + line + " 行：" + diagnostic.Message);
            }
            return warnings;
        }

        /// <summary>对断点集合做一次版本检查，返回给调试输出面板的文本。</summary>
        public static List<string> CheckBreakpoints(string file, IEnumerable<int> lines, CadApiProfile profile)
        {
            var warnings = new List<string>();
            if (lines == null) return warnings;
            HashSet<int> seen = new HashSet<int>();
            foreach (int line in lines)
            {
                if (!seen.Add(line)) continue;
                warnings.AddRange(CheckPauseLine(file, line, profile));
            }
            return warnings;
        }

        private static string Escape(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");
        }
    }
}
