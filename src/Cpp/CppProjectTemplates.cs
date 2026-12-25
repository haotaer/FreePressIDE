using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Cpp
{
    /// <summary>
    /// C++ 二次开发工程模板：ObjectARX（AutoCAD）与 NX Open（Siemens NX）。
    /// 生成的 .vcxproj 直接指向本机 SDK 的真实路径，能在 VS2022/VS2026 里打开，
    /// 也能被 IDE 自己的 MSBuild 链路直接编译。
    /// </summary>
    public static class CppProjectTemplates
    {
        public sealed class CreateResult
        {
            public bool Success;
            public string Message;
            public string ProjectPath;
            public string SdkWarning;
        }

        /// <summary>
        /// 取本机实际安装的 Windows 10/11 SDK 具体版本（如 10.0.26100.0）。
        /// 旧工具集（v141）无法解析占位值 "10.0"，必须给出具体版本号才能编译。
        /// </summary>
        public static string DetectWindowsSdkVersion()
        {
            var roots = new List<string>();
            string env = Environment.GetEnvironmentVariable("WindowsSdkDir");
            if (!string.IsNullOrWhiteSpace(env))
            {
                roots.Add(Path.Combine(env.Trim().Trim('"'), "Include"));
            }
            roots.Add(@"C:\Program Files (x86)\Windows Kits\10\Include");
            roots.Add(@"C:\Program Files\Windows Kits\10\Include");
            string best = null;
            Version bestVer = null;
            foreach (string root in roots)
            {
                if (!Directory.Exists(root))
                {
                    continue;
                }
                try
                {
                    foreach (string dir in Directory.GetDirectories(root))
                    {
                        string name = Path.GetFileName(dir.TrimEnd('\\'));
                        Version v;
                        if (!Version.TryParse(name, out v))
                        {
                            continue;
                        }
                        if (bestVer == null || v > bestVer)
                        {
                            bestVer = v;
                            best = name;
                        }
                    }
                }
                catch
                {
                }
            }
            return best ?? "10.0";
        }

        // ---------------- ObjectARX ----------------

        public static CreateResult CreateObjectArx(string dir, string name, string toolset = null)
        {
            CreateResult result = new CreateResult();
            string sdk = CppApiCatalog.DetectObjectArxRoot();
            if (string.IsNullOrEmpty(sdk))
            {
                result.Message = "没有找到 ObjectARX SDK。请安装 ObjectARX 并设置环境变量 ObjectArxRoot，或解压到 D:\\ObjectARX\\ObjectARX <版本>。";
                return result;
            }
            try
            {
                Directory.CreateDirectory(dir);
                string proj = Path.Combine(dir, name + ".vcxproj");
                if (File.Exists(proj))
                {
                    result.Message = "工程已存在：" + proj;
                    return result;
                }
                int arxVer = CppProjectInfo.DetectArxVersion(sdk);
                string vcx = BuildArxVcxproj(name, sdk, toolset ?? "v143", arxVer);
                File.WriteAllText(proj, vcx, new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(dir, name + ".def"),
                    "EXPORTS\n    acrxEntryPoint\n", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, name + ".cpp"),
                    ArxSourceTemplate(name, arxVer), new UTF8Encoding(true));

                int cadYear = CppProjectInfo.DetectInstalledAcadVersion();
                int sdkYear = arxVer >= 25 ? 2024 : arxVer == 24 ? 2023 : 2015;
                if (cadYear > 0 && Math.Abs(cadYear - sdkYear) > 1)
                {
                    result.SdkWarning = string.Format(
                        "SDK 版本不匹配：ObjectARX {0}（acdb{1}.lib）vs 本机 AutoCAD {2}。编译可以过，但 .arx 在 {2} 里加载会失败。",
                        sdkYear, arxVer, cadYear);
                }
                result.Success = true;
                result.ProjectPath = proj;
                result.Message = "已创建 ObjectARX 工程：" + proj;
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "创建失败：" + ex.Message;
                return result;
            }
        }

        /// <summary>按 SDK 里真实存在的 lib 生成依赖，避免硬编码 acdb20/acdb24 之类版本号。</summary>
        public static List<string> DetectArxLibs(string sdkRoot)
        {
            List<string> libs = new List<string>();
            string libDir = Path.Combine(sdkRoot, "lib-x64");
            if (!Directory.Exists(libDir))
            {
                libDir = Path.Combine(sdkRoot, "lib-win-x64");
            }
            if (!Directory.Exists(libDir))
            {
                libs.Add("acad.lib");
                libs.Add("acdb20.lib");
                return libs;
            }
            List<string> all = Directory.GetFiles(libDir, "*.lib")
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .ToList();
            string acdb = all.FirstOrDefault(n => Regex.IsMatch(n, @"^acdb\d+$"));
            foreach (string cand in new[] { "acad", "accore", "acapp", "rxapi", acdb })
            {
                if (!string.IsNullOrEmpty(cand) && all.Any(n => string.Equals(n, cand, StringComparison.OrdinalIgnoreCase)))
                {
                    libs.Add(cand + ".lib");
                }
            }
            // acad.lib 一般已经带出 acdb，但链接顺序上显式列出更稳
            if (!libs.Any(l => l.StartsWith("acdb", StringComparison.OrdinalIgnoreCase)) &&
                all.Any(n => n.StartsWith("acdb", StringComparison.OrdinalIgnoreCase)))
            {
                libs.Add(all.First(n => n.StartsWith("acdb", StringComparison.OrdinalIgnoreCase)) + ".lib");
            }
            return libs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// 生成可按 ObjectARX 版本 / C++ 工具集参数化构建的 .vcxproj：
        /// 默认值来自本机 SDK 与所选工具集，多版本编译时只需在 MSBuild 命令行覆盖
        /// ArxSdkDir / ArxMajor / PlatformToolset / TargetName / OutDir / IntDir 即可，
        /// 同一份工程与源码可同时产出 R20.0 ~ R25.0 各版本 ARX。
        /// </summary>
        private static string BuildArxVcxproj(string name, string sdkRoot, string toolset, int arxVer)
        {
            string def = name + ".def";
            int defaultMajor = arxVer > 0 ? arxVer : 20;
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""utf-8""?>");
            sb.AppendLine(@"<Project DefaultTargets=""Build"" ToolsVersion=""Current"" xmlns=""http://schemas.microsoft.com/developer/msbuild/2003"">");
            sb.AppendLine(@"  <ItemGroup Label=""ProjectConfigurations"">");
            sb.AppendLine(@"    <ProjectConfiguration Include=""Debug|x64""><Configuration>Debug</Configuration><Platform>x64</Platform></ProjectConfiguration>");
            sb.AppendLine(@"    <ProjectConfiguration Include=""Release|x64""><Configuration>Release</Configuration><Platform>x64</Platform></ProjectConfiguration>");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <PropertyGroup Label=""Globals"">");
            sb.AppendLine(@"    <ProjectGuid>" + Guid.NewGuid().ToString("B").ToUpperInvariant() + @"</ProjectGuid>");
            sb.AppendLine(@"    <RootNamespace>" + name + @"</RootNamespace>");
            sb.AppendLine(@"    <WindowsTargetPlatformVersion>" + DetectWindowsSdkVersion() + @"</WindowsTargetPlatformVersion>");
            sb.AppendLine(@"    <ArxSdkDir Condition=""'$(ArxSdkDir)'==''"">" + Xml(sdkRoot) + @"</ArxSdkDir>");
            sb.AppendLine(@"    <ObjectArxRoot Condition=""'$(ObjectArxRoot)'==''"">$(ArxSdkDir)</ObjectArxRoot>");
            sb.AppendLine(@"    <ArxMajor Condition=""'$(ArxMajor)'==''"">" + defaultMajor + @"</ArxMajor>");
            // R20（AutoCAD 2015/2016）SDK 不链接 acpal.lib / rxapi.lib，和 FreeCustomEntity 保持一致。
            sb.AppendLine(@"    <ArxRxapiLib Condition=""'$(ArxMajor)'=='20'""></ArxRxapiLib>");
            sb.AppendLine(@"    <ArxRxapiLib Condition=""'$(ArxMajor)'!='20'"">rxapi.lib</ArxRxapiLib>");
            sb.AppendLine(@"    <ArxPalLib Condition=""'$(ArxMajor)'=='20'""></ArxPalLib>");
            sb.AppendLine(@"    <ArxPalLib Condition=""'$(ArxMajor)'!='20'"">acpal.lib</ArxPalLib>");
            sb.AppendLine(@"  </PropertyGroup>");
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.Default.props"" />");
            foreach (string cfg in new[] { "Debug", "Release" })
            {
                sb.AppendLine(@"  <PropertyGroup Condition=""'$(Configuration)|$(Platform)'=='" + cfg + @"|x64'"" Label=""Configuration"">");
                sb.AppendLine(@"    <ConfigurationType>DynamicLibrary</ConfigurationType>");
                sb.AppendLine(@"    <PlatformToolset Condition=""'$(PlatformToolset)'==''"">" + toolset + @"</PlatformToolset>");
                sb.AppendLine(@"    <CharacterSet>Unicode</CharacterSet>");
                sb.AppendLine(@"    <TargetName Condition=""'$(TargetName)'==''"">" + name + @"</TargetName>");
                sb.AppendLine(@"  </PropertyGroup>");
            }
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.props"" />");
            // TargetExt 必须写在 Microsoft.Cpp.props 之后，否则会被 .props 按 DynamicLibrary 重置成 .dll。
            sb.AppendLine(@"  <PropertyGroup>");
            sb.AppendLine(@"    <TargetExt>.arx</TargetExt>");
            sb.AppendLine(@"  </PropertyGroup>");
            foreach (string cfg in new[] { "Debug", "Release" })
            {
                sb.AppendLine(@"  <ItemDefinitionGroup Condition=""'$(Configuration)|$(Platform)'=='" + cfg + @"|x64'"">");
                sb.AppendLine(@"    <ClCompile>");
                sb.AppendLine(@"      <WarningLevel>Level3</WarningLevel>");
                sb.AppendLine(@"      <SDLCheck>true</SDLCheck>");
                sb.AppendLine(@"      <LanguageStandard>stdcpp17</LanguageStandard>");
                sb.AppendLine(@"      <AdditionalIncludeDirectories>$(ArxSdkDir)\inc;$(ArxSdkDir)\inc-x64;%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories>");
                sb.AppendLine(@"      <PreprocessorDefinitions>WIN32;_WINDOWS;_USRDLL;ACRXAPP;FP_ARX_R_MAJOR=$(ArxMajor);%(PreprocessorDefinitions)</PreprocessorDefinitions>");
                sb.AppendLine(@"      <RuntimeLibrary>" + (cfg == "Debug" ? "MultiThreadedDebugDLL" : "MultiThreadedDLL") + @"</RuntimeLibrary>");
                sb.AppendLine(@"    </ClCompile>");
                sb.AppendLine(@"    <Link>");
                sb.AppendLine(@"      <SubSystem>Windows</SubSystem>");
                sb.AppendLine(@"      <ModuleDefinitionFile>" + def + @"</ModuleDefinitionFile>");
                sb.AppendLine(@"      <AdditionalLibraryDirectories>$(ArxSdkDir)\lib-x64;$(ArxSdkDir)\lib-win-x64;%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>");
                // 版本相关库名全部用 $(ArxMajor) 派生：换 SDK 时无需改工程文件。
                sb.AppendLine(@"      <AdditionalDependencies>acad.lib;accore.lib;acdb$(ArxMajor).lib;acge$(ArxMajor).lib;acgiapi.lib;ac1st$(ArxMajor).lib;acismobj$(ArxMajor).lib;acui$(ArxMajor).lib;adui$(ArxMajor).lib;$(ArxPalLib);$(ArxRxapiLib);%(AdditionalDependencies)</AdditionalDependencies>");
                sb.AppendLine(@"      <GenerateDebugInformation>true</GenerateDebugInformation>");
                sb.AppendLine(@"    </Link>");
                sb.AppendLine(@"  </ItemDefinitionGroup>");
            }
            sb.AppendLine(@"  <ItemGroup>");
            sb.AppendLine(@"    <ClCompile Include=""" + name + @".cpp"" />");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <ItemGroup>");
            sb.AppendLine(@"    <None Include=""" + def + @""" />");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.targets"" />");
            sb.AppendLine(@"</Project>");
            return sb.ToString();
        }

        private static string ArxSourceTemplate(string name, int arxVer)
        {
            return string.Join("\r\n", new[]
            {
                "// " + name + " — ObjectARX 工程（FreePress IDE 生成）",
                "// SDK: acdb" + arxVer + "  ·  编译后在 AutoCAD 里用 (arxload \".../" + name + ".arx\") 加载",
                "",
                "#include <aced.h>",
                "#include <rxregsvc.h>",
                "#include <acdb.h>",
                "",
                "static void fpCommand();",
                "static void initApp();",
                "static void unloadApp();",
                "",
                "extern \"C\" AcRx::AppRetCode __declspec(dllexport)",
                "acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)",
                "{",
                "    switch (msg)",
                "    {",
                "    case AcRx::kInitAppMsg:",
                "        acrxDynamicLinker->unlockApplication(pkt);",
                "        acrxDynamicLinker->registerAppMDIAware(pkt);",
                "        initApp();",
                "        break;",
                "    case AcRx::kUnloadAppMsg:",
                "        unloadApp();",
                "        break;",
                "    default:",
                "        break;",
                "    }",
                "    return AcRx::kRetOK;",
                "}",
                "",
                "static void initApp()",
                "{",
                "    acedRegCmds->addCommand(L\"FREEPRESS_CMD\", L\"FPHELLO\", L\"FPHELLO\",",
                "        ACRX_CMD_MODAL, fpCommand);",
                "}",
                "",
                "static void unloadApp()",
                "{",
                "    acedRegCmds->removeGroup(L\"FREEPRESS_CMD\");",
                "}",
                "",
                "static void fpCommand()",
                "{",
                "    acutPrintf(L\"\\nFreePress ARX: hello.\\n\");",
                "}",
                ""
            });
        }

        // ---------------- NX Open ----------------

        public static CreateResult CreateNxOpen(string dir, string name, string toolset = null)
        {
            CreateResult result = new CreateResult();
            string nx = CppApiCatalog.DetectNxRoot();
            if (string.IsNullOrEmpty(nx))
            {
                result.Message = "没有找到 NX 安装目录。请设置环境变量 UGII_BASE_DIR 指向 NX 根目录（含 UGOPEN）。";
                return result;
            }
            try
            {
                Directory.CreateDirectory(dir);
                string proj = Path.Combine(dir, name + ".vcxproj");
                if (File.Exists(proj))
                {
                    result.Message = "工程已存在：" + proj;
                    return result;
                }
                File.WriteAllText(proj, BuildNxVcxproj(name, nx, toolset ?? "v143"), new UTF8Encoding(true));
                File.WriteAllText(Path.Combine(dir, name + ".def"),
                    "EXPORTS\n    ufusr\n    ufusr_ask_unload\n", new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, name + ".cpp"), NxSourceTemplate(name), new UTF8Encoding(true));
                result.Success = true;
                result.ProjectPath = proj;
                result.Message = "已创建 NX Open 工程：" + proj;
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "创建失败：" + ex.Message;
                return result;
            }
        }

        private static string BuildNxVcxproj(string name, string nxRoot, string toolset)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(@"<?xml version=""1.0"" encoding=""utf-8""?>");
            sb.AppendLine(@"<Project DefaultTargets=""Build"" ToolsVersion=""Current"" xmlns=""http://schemas.microsoft.com/developer/msbuild/2003"">");
            sb.AppendLine(@"  <ItemGroup Label=""ProjectConfigurations"">");
            sb.AppendLine(@"    <ProjectConfiguration Include=""Debug|x64""><Configuration>Debug</Configuration><Platform>x64</Platform></ProjectConfiguration>");
            sb.AppendLine(@"    <ProjectConfiguration Include=""Release|x64""><Configuration>Release</Configuration><Platform>x64</Platform></ProjectConfiguration>");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <PropertyGroup Label=""Globals"">");
            sb.AppendLine(@"    <ProjectGuid>" + Guid.NewGuid().ToString("B").ToUpperInvariant() + @"</ProjectGuid>");
            sb.AppendLine(@"    <RootNamespace>" + name + @"</RootNamespace>");
            sb.AppendLine(@"    <WindowsTargetPlatformVersion>" + DetectWindowsSdkVersion() + @"</WindowsTargetPlatformVersion>");
            sb.AppendLine(@"    <UgiBaseDir>" + Xml(nxRoot) + @"</UgiBaseDir>");
            sb.AppendLine(@"  </PropertyGroup>");
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.Default.props"" />");
            foreach (string cfg in new[] { "Debug", "Release" })
            {
                sb.AppendLine(@"  <PropertyGroup Condition=""'$(Configuration)|$(Platform)'=='" + cfg + @"|x64'"" Label=""Configuration"">");
                sb.AppendLine(@"    <ConfigurationType>DynamicLibrary</ConfigurationType>");
                sb.AppendLine(@"    <PlatformToolset>" + toolset + @"</PlatformToolset>");
                sb.AppendLine(@"    <CharacterSet>Unicode</CharacterSet>");
                sb.AppendLine(@"    <TargetName>" + name + @"</TargetName>");
                sb.AppendLine(@"  </PropertyGroup>");
            }
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.props"" />");
            foreach (string cfg in new[] { "Debug", "Release" })
            {
                sb.AppendLine(@"  <ItemDefinitionGroup Condition=""'$(Configuration)|$(Platform)'=='" + cfg + @"|x64'"">");
                sb.AppendLine(@"    <ClCompile>");
                sb.AppendLine(@"      <WarningLevel>Level3</WarningLevel>");
                sb.AppendLine(@"      <LanguageStandard>stdcpp17</LanguageStandard>");
                sb.AppendLine(@"      <AdditionalIncludeDirectories>$(UgiBaseDir)\UGOPEN;$(UgiBaseDir)\UGOPEN\NXOpen;%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories>");
                sb.AppendLine(@"      <PreprocessorDefinitions>WIN32;_WINDOWS;_USRDLL;%(PreprocessorDefinitions)</PreprocessorDefinitions>");
                sb.AppendLine(@"      <RuntimeLibrary>" + (cfg == "Debug" ? "MultiThreadedDebugDLL" : "MultiThreadedDLL") + @"</RuntimeLibrary>");
                sb.AppendLine(@"      <ExceptionHandling>Sync</ExceptionHandling>");
                sb.AppendLine(@"    </ClCompile>");
                sb.AppendLine(@"    <Link>");
                sb.AppendLine(@"      <SubSystem>Windows</SubSystem>");
                sb.AppendLine(@"      <ModuleDefinitionFile>" + name + @".def</ModuleDefinitionFile>");
                sb.AppendLine(@"      <AdditionalLibraryDirectories>$(UgiBaseDir)\UGOPEN;%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>");
                sb.AppendLine(@"      <AdditionalDependencies>libufun.lib;libnxopencpp.lib;%(AdditionalDependencies)</AdditionalDependencies>");
                sb.AppendLine(@"      <GenerateDebugInformation>true</GenerateDebugInformation>");
                sb.AppendLine(@"    </Link>");
                sb.AppendLine(@"  </ItemDefinitionGroup>");
            }
            sb.AppendLine(@"  <ItemGroup>");
            sb.AppendLine(@"    <ClCompile Include=""" + name + @".cpp"" />");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <ItemGroup>");
            sb.AppendLine(@"    <None Include=""" + name + @".def"" />");
            sb.AppendLine(@"  </ItemGroup>");
            sb.AppendLine(@"  <Import Project=""$(VCTargetsPath)\Microsoft.Cpp.targets"" />");
            sb.AppendLine(@"</Project>");
            return sb.ToString();
        }

        private static string NxSourceTemplate(string name)
        {
            return string.Join("\r\n", new[]
            {
                "// " + name + " — NX Open 工程（FreePress IDE 生成）",
                "// 编译后把 .dll 放到 %UGII_USER_DIR%\\startup\\ 或 application\\ 并重启 NX",
                "",
                "#include <uf.h>",
                "#include <uf_modl.h>",
                "#include <uf_ui.h>",
                "",
                "#define DllExport extern \"C\" __declspec(dllexport)",
                "",
                "DllExport void ufusr(char* parm, int* returnCode, int rlen)",
                "{",
                "    UF_initialize();",
                "",
                "    UF_UI_open_listing_window();",
                "    UF_UI_write_listing_window(\"FreePress NX Open: hello.\\n\");",
                "",
                "    UF_terminate();",
                "}",
                "",
                "DllExport int ufusr_ask_unload(void)",
                "{",
                "    return UF_UNLOAD_IMMEDIATELY;",
                "}",
                ""
            });
        }

        private static string Xml(string s)
        {
            return string.IsNullOrEmpty(s) ? s : s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
