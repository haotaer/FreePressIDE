using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Win32;

namespace FreePressIde.Cpp
{
    /// <summary>一个 .vcxproj 的编译配置（Configuration|Platform）。</summary>
    public sealed class CppProjectConfig
    {
        public string Name;       // Debug / Release
        public string Platform;   // x64 / Win32
        public List<string> IncludeDirs = new List<string>();
        public List<string> LibDirs = new List<string>();
        public List<string> Libs = new List<string>();
        public List<string> Defines = new List<string>();
        public string OutDir;
        public string ModuleDefFile;
        public string LanguageStandard;
        public string RuntimeLibrary;

        public string Key
        {
            get { return Name + "|" + Platform; }
        }

        public string ToText()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("配置：" + Name + " | " + Platform);
            if (IncludeDirs.Count > 0) sb.AppendLine("  Include：" + string.Join("; ", IncludeDirs));
            if (LibDirs.Count > 0) sb.AppendLine("  LibDir ：" + string.Join("; ", LibDirs));
            if (Libs.Count > 0) sb.AppendLine("  依赖库 ：" + string.Join("; ", Libs));
            if (Defines.Count > 0) sb.AppendLine("  宏定义 ：" + string.Join("; ", Defines));
            if (!string.IsNullOrEmpty(OutDir)) sb.AppendLine("  输出   ：" + OutDir);
            if (!string.IsNullOrEmpty(ModuleDefFile)) sb.AppendLine("  .def   ：" + ModuleDefFile);
            return sb.ToString().TrimEnd();
        }
    }

    /// <summary>
    /// .vcxproj 读取模型：把 MSBuild 工程里跟"编译 CAD 插件"有关的信息抽出来，
    /// 并把 $(Var) 尽量展开成真实路径，供 IDE 直接展示/编译/排查。
    /// </summary>
    public sealed class CppProjectInfo
    {
        public string Path;
        public string Dir;
        public string Name;
        public string ConfigurationType;
        public string TargetName;
        public string PlatformToolset;
        public string WindowsTargetPlatformVersion;
        public List<CppProjectConfig> Configs = new List<CppProjectConfig>();
        public List<string> SourceFiles = new List<string>();
        public List<string> HeaderFiles = new List<string>();
        public string Kind = "Generic C++";

        public static bool IsCppProjectFile(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }
            string ext = System.IO.Path.GetExtension(path);
            return string.Equals(ext, ".vcxproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".vcproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".fpcpp", StringComparison.OrdinalIgnoreCase);
        }

        public static CppProjectInfo Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }
            CppProjectInfo info = new CppProjectInfo
            {
                Path = path,
                Dir = System.IO.Path.GetDirectoryName(path),
                Name = System.IO.Path.GetFileNameWithoutExtension(path)
            };
            try
            {
                XDocument doc = XDocument.Load(path);
                XElement root = doc.Root;
                if (root == null)
                {
                    return info;
                }
                info.Name = Value(root, "PropertyGroup", "ProjectName") ?? info.Name;
                info.TargetName = Value(root, "PropertyGroup", "TargetName");
                info.ConfigurationType = Value(root, "PropertyGroup", "ConfigurationType");
                info.PlatformToolset = Value(root, "PropertyGroup", "PlatformToolset");
                info.WindowsTargetPlatformVersion = Value(root, "PropertyGroup", "WindowsTargetPlatformVersion");

                foreach (XElement def in root.Descendants().Where(e => e.Name.LocalName == "ItemDefinitionGroup"))
                {
                    string cond = (string)def.Attribute("Condition") ?? string.Empty;
                    CppProjectConfig cfg = new CppProjectConfig
                    {
                        Name = ExtractToken(cond, "Configuration") ?? "Debug",
                        Platform = ExtractToken(cond, "Platform") ?? "x64"
                    };
                    foreach (XElement cl in def.Descendants().Where(e => e.Name.LocalName == "ClCompile"))
                    {
                        cfg.IncludeDirs = Split(Child(cl, "AdditionalIncludeDirectories"));
                        cfg.Defines = Split(Child(cl, "PreprocessorDefinitions"));
                        cfg.LanguageStandard = Child(cl, "LanguageStandard");
                        cfg.RuntimeLibrary = Child(cl, "RuntimeLibrary");
                    }
                    foreach (XElement lk in def.Descendants().Where(e => e.Name.LocalName == "Link"))
                    {
                        cfg.LibDirs = Split(Child(lk, "AdditionalLibraryDirectories"));
                        cfg.Libs = Split(Child(lk, "AdditionalDependencies"));
                        cfg.ModuleDefFile = Child(lk, "ModuleDefinitionFile");
                        cfg.OutDir = Child(lk, "OutputFile");
                    }
                    if (string.IsNullOrEmpty(cfg.OutDir))
                    {
                        foreach (XElement pg in root.Descendants().Where(e => e.Name.LocalName == "PropertyGroup"))
                        {
                            string c = (string)pg.Attribute("Condition") ?? string.Empty;
                            if (c.IndexOf("Configuration", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                c.IndexOf(cfg.Name, StringComparison.OrdinalIgnoreCase) >= 0 &&
                                c.IndexOf(cfg.Platform, StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                cfg.OutDir = Child(pg, "OutDir");
                            }
                        }
                    }
                    cfg.IncludeDirs = cfg.IncludeDirs.Select(x => Expand(x, info.Dir, cfg.Name, cfg.Platform)).ToList();
                    cfg.LibDirs = cfg.LibDirs.Select(x => Expand(x, info.Dir, cfg.Name, cfg.Platform)).ToList();
                    cfg.OutDir = Expand(cfg.OutDir, info.Dir, cfg.Name, cfg.Platform);
                    info.Configs.Add(cfg);
                }

                foreach (XElement item in root.Descendants())
                {
                    string ln = item.Name.LocalName;
                    if (ln != "ClCompile" && ln != "ClInclude") continue;
                    string include = (string)item.Attribute("Include");
                    if (string.IsNullOrEmpty(include) || include.Contains("*"))
                    {
                        continue;
                    }
                    string full = System.IO.Path.IsPathRooted(include)
                        ? include
                        : System.IO.Path.GetFullPath(System.IO.Path.Combine(info.Dir, include.Replace('\\', System.IO.Path.DirectorySeparatorChar)));
                    if (ln == "ClCompile") info.SourceFiles.Add(full);
                    else info.HeaderFiles.Add(full);
                }

                info.Kind = DetectKind(info);
            }
            catch
            {
                // 读不动就当普通工程
            }
            return info;
        }

        private static string DetectKind(CppProjectInfo info)
        {
            string libs = string.Join(";", info.Configs.SelectMany(c => c.Libs)).ToLowerInvariant();
            if (libs.Contains("acdb") || libs.Contains("accore") || libs.Contains("acad.lib"))
            {
                return "ObjectARX";
            }
            if (libs.Contains("libufun") || libs.Contains("libnxopencpp"))
            {
                return "NX Open";
            }
            foreach (string f in info.SourceFiles.Take(20))
            {
                try
                {
                    string text = File.ReadAllText(f);
                    if (text.IndexOf("acrxEntryPoint", StringComparison.Ordinal) >= 0) return "ObjectARX";
                    if (text.IndexOf("ufusr", StringComparison.Ordinal) >= 0) return "NX Open";
                }
                catch
                {
                }
            }
            return "Generic C++";
        }

        public CppProjectConfig GetConfig(string name, string platform)
        {
            if (Configs.Count == 0)
            {
                return new CppProjectConfig { Name = name ?? "Debug", Platform = platform ?? "x64" };
            }
            CppProjectConfig hit = Configs.FirstOrDefault(c =>
                string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(c.Platform, platform, StringComparison.OrdinalIgnoreCase));
            if (hit != null)
            {
                return hit;
            }
            hit = Configs.FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            return hit ?? Configs[0];
        }

        public string Summary()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("C++ 工程：" + Name + "  [" + Kind + "]");
            sb.AppendLine("文件：" + Path);
            sb.AppendLine("类型：" + (ConfigurationType ?? "?") + "   目标名：" + (TargetName ?? Name));
            sb.AppendLine("工具集：" + (PlatformToolset ?? "默认") + "   平台 SDK：" + (WindowsTargetPlatformVersion ?? "默认"));
            sb.AppendLine("源文件：" + SourceFiles.Count + "   头文件：" + HeaderFiles.Count + "   配置：" + Configs.Count);
            foreach (CppProjectConfig c in Configs)
            {
                sb.AppendLine();
                sb.AppendLine(c.ToText());
            }
            string warn;
            if (CheckArxCompatibility(out warn))
            {
                sb.AppendLine();
                sb.AppendLine("⚠ " + warn);
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>ARX SDK 版本与已安装 AutoCAD 主版本是否对得上。</summary>
        public bool CheckArxCompatibility(out string warning)
        {
            warning = null;
            if (Kind != "ObjectARX")
            {
                return false;
            }
            string sdkRoot = CppApiCatalog.DetectObjectArxRoot();
            if (string.IsNullOrEmpty(sdkRoot))
            {
                return false;
            }
            int sdkVer = DetectArxVersion(sdkRoot);
            int cadVer = DetectInstalledAcadVersion();
            if (sdkVer <= 0 || cadVer <= 0)
            {
                return false;
            }
            // acdbNN 的 NN 就是 ARX 的二进制主版本号：24 → 2021..2024 通用，25 → 2025 起。
            // 判等只比主号，再拿年份说人话，别再猜"24≈2023"。
            if (!ArxCompatible(sdkVer, cadVer))
            {
                int sdkFrom = 0, sdkTo = 0;
                for (int y = 2013; y <= 2030; y++)
                {
                    if (AcadArxMajorOfYear(y) != sdkVer) continue;
                    if (sdkFrom == 0) sdkFrom = y;
                    sdkTo = y;
                }
                string sdkYears = sdkFrom > 0
                    ? (sdkFrom == sdkTo ? sdkFrom.ToString() : sdkFrom + "–" + sdkTo)
                    : "未知年份";
                warning = string.Format(
                    "ObjectARX SDK 是 acdb{0}.lib（对应 AutoCAD {1}），本机 AutoCAD 是 {2}（内部版本 R{3}）；ARX 必须与 CAD 主版本一致，编出来的 .arx 在 {2} 里加载会失败。请换成 {2} 对应的 ObjectARX SDK。",
                    sdkVer, sdkYears, cadVer,
                    AcadVersionOfYear(cadVer).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                return true;
            }
            return false;
        }

        public static int DetectArxVersion(string sdkRoot)
        {
            try
            {
                string libDir = System.IO.Path.Combine(sdkRoot, "lib-x64");
                if (!Directory.Exists(libDir))
                {
                    libDir = System.IO.Path.Combine(sdkRoot, "lib-win-x64");
                }
                if (!Directory.Exists(libDir))
                {
                    return 0;
                }
                foreach (string f in Directory.GetFiles(libDir, "acdb*.lib"))
                {
                    Match m = Regex.Match(System.IO.Path.GetFileNameWithoutExtension(f), @"acdb(\d+)");
                    if (m.Success)
                    {
                        int v;
                        if (int.TryParse(m.Groups[1].Value, out v)) return v;
                    }
                }
            }
            catch
            {
            }
            return 0;
        }

        /// <summary>
        /// AutoCAD 内部版本号 ↔ 年份（ARX 必须与"主版本"对齐）。
        /// 名场面：R24.3 是 2024 而不是 2025，R25.0 才是 2025。
        /// </summary>
        private static readonly Dictionary<string, int> AcadYearTable = new Dictionary<string, int>
        {
            { "20.0", 2015 }, { "20.1", 2016 }, { "21.0", 2017 }, { "22.0", 2018 },
            { "23.0", 2019 }, { "23.1", 2020 }, { "24.0", 2021 }, { "24.1", 2022 },
            { "24.2", 2023 }, { "24.3", 2024 }, { "25.0", 2025 }, { "25.1", 2026 }
        };

        /// <summary>"R24.3" / "24.3" / "24" → 年份；认不出返回 0。</summary>
        public static int AcadYearOfVersion(string version)
        {
            if (string.IsNullOrEmpty(version))
            {
                return 0;
            }
            string v = version.Trim();
            if (v.StartsWith("R", StringComparison.OrdinalIgnoreCase))
            {
                v = v.Substring(1);
            }
            int year;
            if (AcadYearTable.TryGetValue(v, out year))
            {
                return year;
            }
            double d;
            if (double.TryParse(v, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out d))
            {
                return AcadYearOfVersion(d.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            }
            return 0;
        }

        /// <summary>年份 → 内部版本号（2024 → 24.3）；认不出返回 0。</summary>
        public static double AcadVersionOfYear(int year)
        {
            foreach (KeyValuePair<string, int> pair in AcadYearTable)
            {
                if (pair.Value == year)
                {
                    double d;
                    if (double.TryParse(pair.Key, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out d))
                    {
                        return d;
                    }
                }
            }
            return 0;
        }

        /// <summary>年份 → ARX 的 acdbNN 主号（2024 → 24，2025 → 25）。</summary>
        public static int AcadArxMajorOfYear(int year)
        {
            double v = AcadVersionOfYear(year);
            return v <= 0 ? 0 : (int)Math.Floor(v);
        }

        /// <summary>ARX SDK 的 acdbNN 主号是否与某年份的 CAD 兼容（同主号即可）。</summary>
        public static bool ArxCompatible(int arxMajor, int cadYear)
        {
            int cadMajor = AcadArxMajorOfYear(cadYear);
            return arxMajor > 0 && cadMajor > 0 && arxMajor == cadMajor;
        }

        public static int DetectInstalledAcadVersion()
        {
            try
            {
                int best = 0;
                RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
                foreach (RegistryHive hive in hives)
                {
                    using (Microsoft.Win32.RegistryKey root = Microsoft.Win32.RegistryKey.OpenBaseKey(
                        hive, Microsoft.Win32.RegistryView.Registry64).OpenSubKey(@"SOFTWARE\Autodesk\AutoCAD"))
                    {
                        if (root == null) continue;
                        foreach (string sub in root.GetSubKeyNames())
                        {
                            if (!Regex.IsMatch(sub, @"^R\d+\.\d+$")) continue;
                            int year = AcadYearOfVersion(sub);
                            if (year > best) best = year;
                        }
                    }
                }
                return best;
            }
            catch
            {
                return 0;
            }
        }

        private static string Child(XElement parent, string localName)
        {
            XElement e = parent.Elements().FirstOrDefault(x => x.Name.LocalName == localName);
            return e == null ? null : e.Value;
        }

        private static string Value(XElement root, string parentName, string childName)
        {
            foreach (XElement pg in root.Descendants().Where(e => e.Name.LocalName == parentName))
            {
                string v = Child(pg, childName);
                if (!string.IsNullOrEmpty(v))
                {
                    return v.Trim();
                }
            }
            return null;
        }

        private static string ExtractToken(string condition, string key)
        {
            if (string.IsNullOrEmpty(condition))
            {
                return null;
            }
            Match m = Regex.Match(condition, @"'\$\(Configuration\)\|\$\(Platform\)'\s*==\s*'(?<c>[^|']+)\|(?<p>[^']+)'");
            if (m.Success && key == "Configuration") return m.Groups["c"].Value;
            if (m.Success && key == "Platform") return m.Groups["p"].Value;
            Match m2 = Regex.Match(condition, @"\$\(Configuration\)\s*==\s*'(?<c>[^']+)'");
            if (m2.Success && key == "Configuration") return m2.Groups["c"].Value;
            Match m3 = Regex.Match(condition, @"\$\(Platform\)\s*==\s*'(?<p>[^']+)'");
            if (m3.Success && key == "Platform") return m3.Groups["p"].Value;
            return null;
        }

        private static List<string> Split(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new List<string>();
            }
            return raw.Split(';')
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();
        }

        /// <summary>
        /// 展开常见的 MSBuild 变量；认不出的原样保留（方便用户看到问题）。
        /// config/platform 必须是当前正在编译的那一套：以前固定写成 Debug|x64，
        /// 于是 Release 配置下 include 目录、OutDir 全按 Debug 展开，编出来的东西放错地方、
        /// 甚至链接到 Debug 的库。
        /// </summary>
        public static string Expand(string value, string projectDir, string configuration = null, string platform = null)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }
            string cfg = string.IsNullOrEmpty(configuration) ? "Debug" : configuration;
            string plat = string.IsNullOrEmpty(platform) ? "x64" : platform;
            string s = value;
            s = s.Replace("$(ProjectDir)", EnsureSlash(projectDir));
            s = s.Replace("$(MSBuildThisFileDirectory)", EnsureSlash(projectDir));
            s = s.Replace("$(MSBuildProjectDirectory)", projectDir);
            s = s.Replace("$(SolutionDir)", EnsureSlash(projectDir));
            string arx = CppApiCatalog.DetectObjectArxRoot();
            string nx = CppApiCatalog.DetectNxRoot();
            if (!string.IsNullOrEmpty(arx))
            {
                s = s.Replace("$(ObjectArxRoot)", arx);
                s = s.Replace("$(ArxSdkDir)", arx);
                int arxMajor = DetectArxVersion(arx);
                if (arxMajor > 0)
                {
                    s = s.Replace("$(ArxMajor)", arxMajor.ToString());
                }
            }
            if (!string.IsNullOrEmpty(nx))
            {
                s = s.Replace("$(UGII_BASE_DIR)", nx);
                s = s.Replace("$(NxRoot)", nx);
                s = s.Replace("$(UgiBaseDir)", nx);
            }
            s = s.Replace("$(PlatformShortName)", string.Equals(plat, "x64", StringComparison.OrdinalIgnoreCase) ? "x64" : "x86");
            s = s.Replace("$(ConfigurationName)", cfg);
            s = s.Replace("$(Configuration)", cfg);
            s = s.Replace("$(PlatformName)", plat);
            s = s.Replace("$(Platform)", plat);
            s = s.Replace("$(IntDir)", EnsureSlash(System.IO.Path.Combine(cfg, plat)));
            s = Environment.ExpandEnvironmentVariables(s);
            return s;
        }

        private static string EnsureSlash(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return dir;
            return dir.EndsWith("\\", StringComparison.Ordinal) ? dir : dir + "\\";
        }
    }
}
