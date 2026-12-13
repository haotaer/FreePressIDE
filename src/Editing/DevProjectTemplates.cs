using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════════
    //  CAD / UG 二次开发工程模板库
    //  · CAD：C#.NET（AutoCAD/中望/浩辰风格）、ObjectARX C++（一次开发多版本编译）、AutoLISP
    //  · UG：NXOpen C#、NXOpen C++、GRIP(.grx)、BlockStyler(.dlx + .cs)
    //  生成的是可直接编译的工程骨架 + 多版本构建脚本。
    // ════════════════════════════════════════════════════════════════════

    /// <summary>一个二次开发工程模板。</summary>
    public sealed class DevProjectTemplate
    {
        public string Id;
        public string Category;       // CAD / UG(NX)
        public string Name;
        public string Description;
        public string Language;       // C# / C++ / AutoLISP / GRIP
        public bool NeedsCadVersion;
        public string DefaultProjectName;
        public List<string> Files = new List<string>();

        public override string ToString()
        {
            return "[" + Category + "] " + Name + "  (" + Language + ")";
        }
    }

    /// <summary>CAD/UG 工程模板目录与落地生成。</summary>
    public static class DevProjectTemplates
    {
        private static readonly List<DevProjectTemplate> _all = BuildCatalog();

        public static IList<DevProjectTemplate> All { get { return _all; } }

        public static IList<string> Categories
        {
            get
            {
                List<string> list = new List<string>();
                foreach (DevProjectTemplate t in _all)
                {
                    if (!list.Contains(t.Category)) list.Add(t.Category);
                }
                return list;
            }
        }

        public static IList<DevProjectTemplate> ByCategory(string category)
        {
            List<DevProjectTemplate> list = new List<DevProjectTemplate>();
            foreach (DevProjectTemplate t in _all)
            {
                if (string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase)) list.Add(t);
            }
            return list;
        }

        public static DevProjectTemplate Find(string id)
        {
            foreach (DevProjectTemplate t in _all)
            {
                if (string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase)) return t;
            }
            return null;
        }

        /// <summary>
        /// 在 directory 下创建工程目录并写入模板文件，返回工程目录。
        /// </summary>
        public static string Create(string templateId, string directory, string projectName, string cadVersion, out List<string> createdFiles)
        {
            DevProjectTemplate template = Find(templateId);
            if (template == null) throw new ArgumentException("未知模板: " + templateId);
            if (string.IsNullOrWhiteSpace(directory)) throw new ArgumentException("请选择保存目录。");

            string safeDir = ToFileName(projectName);
            string root = Path.Combine(directory, safeDir);
            Directory.CreateDirectory(root);

            string cls = ToIdentifier(projectName);
            string file = ToFileName(projectName);
            if (string.IsNullOrWhiteSpace(cadVersion)) cadVersion = "2024";

            createdFiles = new List<string>();
            switch (template.Id)
            {
                case "cad.csharp.multi":
                    Write(root, file + ".csproj", CadCSharpProject(file, cls, cadVersion), createdFiles);
                    Write(root, "Command.cs", CadCSharpCommand(cls, file), createdFiles);
                    Write(root, "build-multi.ps1", CadCSharpBuildScript(file), createdFiles);
                    break;

                case "cad.arx.cpp.multi":
                    Write(root, file + ".cpp", ArxCppSource(cls, file), createdFiles);
                    Write(root, file + ".def", ArxDef(file), createdFiles);
                    Write(root, file + ".vcxproj", ArxVcxproj(file, cls, cadVersion), createdFiles);
                    Write(root, "build-multi.ps1", ArxBuildScript(file), createdFiles);
                    break;

                case "cad.lsp":
                    Write(root, file + ".lsp", LspMain(file), createdFiles);
                    Write(root, file + ".prj", LspProject(file), createdFiles);
                    Write(root, file + ".dcl", LspDcl(file), createdFiles);
                    Write(root, "build-vlx.ps1", LspBuildScript(file), createdFiles);
                    break;

                case "cad.dcl":
                    Write(root, file + ".dcl", DclDialog(file), createdFiles);
                    Write(root, file + ".lsp", DclLoader(file), createdFiles);
                    Write(root, file + ".prj", LispProjectWith(file, file + ".lsp"), createdFiles);
                    Write(root, "build-vlx.ps1", LspBuildScript(file), createdFiles);
                    break;

                case "cad.opendcl":
                    Write(root, file + ".lsp", OdclLoader(file), createdFiles);
                    Write(root, file + ".prj", LispProjectWith(file, file + ".lsp"), createdFiles);
                    Write(root, "README.md", OdclReadme(file), createdFiles);
                    Write(root, "build-vlx.ps1", LspBuildScript(file), createdFiles);
                    break;

                case "cad.fdcl":
                    Write(root, file + ".fdcl", FdclDocument(file), createdFiles);
                    Write(root, file + ".lsp", FdclLoader(file), createdFiles);
                    Write(root, file + ".prj", LispProjectWith(file, file + ".lsp"), createdFiles);
                    Write(root, "build-vlx.ps1", LspBuildScript(file), createdFiles);
                    break;

                case "ug.nxopen.csharp":
                    Write(root, file + ".csproj", UgCSharpProject(file, cls), createdFiles);
                    Write(root, "Program.cs", UgCSharpProgram(cls, file), createdFiles);
                    Write(root, "build.ps1", UgCSharpBuildScript(file), createdFiles);
                    break;

                case "ug.nxopen.cpp":
                    Write(root, file + ".cpp", UgCppSource(file), createdFiles);
                    Write(root, file + ".vcxproj", UgCppVcxproj(file, cls), createdFiles);
                    Write(root, "build.ps1", UgCppBuildScript(file), createdFiles);
                    break;

                case "ug.grip":
                    Write(root, file + ".grip", UgGripSource(file), createdFiles);
                    Write(root, "README.md", UgGripReadme(file), createdFiles);
                    Write(root, "build-grip.ps1", UgGripBuildScript(file), createdFiles);
                    break;

                case "ug.blockstyler":
                    Write(root, file + ".dlx", UgDlx(file, cls), createdFiles);
                    Write(root, file + ".cs", UgDlxCode(cls, file), createdFiles);
                    Write(root, file + ".csproj", UgCSharpProject(file, cls), createdFiles);
                    Write(root, "build.ps1", UgDlxBuildScript(file), createdFiles);
                    break;

                default:
                    throw new ArgumentException("模板未实现: " + template.Id);
            }

            return root;
        }

        // ────────────────────────────────────────────────────────────
        //  CAD · C# .NET（一次开发多版本）
        // ────────────────────────────────────────────────────────────

        private static string CadCSharpProject(string file, string cls, string cadVersion)
        {
            return
"<Project Sdk=\"Microsoft.NET.Sdk\">\n" +
"  <PropertyGroup>\n" +
"    <TargetFramework>net48</TargetFramework>\n" +
"    <OutputType>Library</OutputType>\n" +
"    <AssemblyName>" + file + "</AssemblyName>\n" +
"    <RootNamespace>" + cls + "</RootNamespace>\n" +
"    <Platforms>x64</Platforms>\n" +
"    <PlatformTarget>x64</PlatformTarget>\n" +
"    <LangVersion>latest</LangVersion>\n" +
"    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>\n" +
"    <!-- 多版本：build-multi.ps1 会按 CAD 版本覆盖这两个属性 -->\n" +
"    <AcadVersion Condition=\"'$(AcadVersion)' == ''\">" + cadVersion + "</AcadVersion>\n" +
"    <AcadSdkRoot Condition=\"'$(AcadSdkRoot)' == ''\">D:\\ObjectARX\\ObjectARX " + cadVersion + "</AcadSdkRoot>\n" +
"    <OutputPath>bin\\$(Configuration)\\$(AcadVersion)</OutputPath>\n" +
"  </PropertyGroup>\n" +
"  <ItemGroup Condition=\"Exists('$(AcadSdkRoot)\\inc\\AcMgd.dll')\">\n" +
"    <Reference Include=\"AcMgd\">\n" +
"      <HintPath>$(AcadSdkRoot)\\inc\\AcMgd.dll</HintPath>\n" +
"      <Private>false</Private>\n" +
"    </Reference>\n" +
"    <Reference Include=\"AcDbMgd\">\n" +
"      <HintPath>$(AcadSdkRoot)\\inc\\AcDbMgd.dll</HintPath>\n" +
"      <Private>false</Private>\n" +
"    </Reference>\n" +
"    <Reference Include=\"AcCoreMgd\">\n" +
"      <HintPath>$(AcadSdkRoot)\\inc\\AcCoreMgd.dll</HintPath>\n" +
"      <Private>false</Private>\n" +
"    </Reference>\n" +
"  </ItemGroup>\n" +
"</Project>\n";
        }

        private static string CadCSharpCommand(string cls, string file)
        {
            return
"using System;\n" +
"using Autodesk.AutoCAD.ApplicationServices;\n" +
"using Autodesk.AutoCAD.EditorInput;\n" +
"using Autodesk.AutoCAD.Runtime;\n" +
"\n" +
"// " + file + " —— AutoCAD .NET 命令（可被 build-multi.ps1 按版本重复编译）\n" +
"// 中望/浩辰版本请把 using 换成对应 SDK 命名空间，并调整 csproj 的 HintPath。\n" +
"namespace " + cls + "\n" +
"{\n" +
"    public sealed class Commands\n" +
"    {\n" +
"        [CommandMethod(\"FORGE\")]\n" +
"        public void Forge()\n" +
"        {\n" +
"            Document doc = Application.DocumentManager.MdiActiveDocument;\n" +
"            if (doc == null) return;\n" +
"            Editor ed = doc.Editor;\n" +
"            PromptPointResult p = ed.GetPoint(\"\\n指定点: \");\n" +
"            if (p.Status != PromptStatus.OK) return;\n" +
"            ed.WriteMessage(\"\\n点: {0:F2}, {1:F2}\", p.Value.X, p.Value.Y);\n" +
"        }\n" +
"    }\n" +
"}\n";
        }

        private static string CadCSharpBuildScript(string file)
        {
            return
"# " + file + " —— 一次开发多版本编译（AutoCAD .NET）\n" +
"param([string[]]$Versions = @('2015','2016','2017','2018','2020','2022','2024','2025','2026'),\n" +
"      [string]$SdkRoot = 'D:\\ObjectARX',\n" +
"      [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"$here = $PSScriptRoot\n" +
"$failed = @()\n" +
"foreach ($v in $Versions) {\n" +
"    $sdk = Join-Path $SdkRoot ('ObjectARX ' + $v)\n" +
"    if (-not (Test-Path $sdk)) { Write-Warning \"跳过 $v：未找到 $sdk\"; continue }\n" +
"    Write-Host \"== 编译 AutoCAD $v ==\" -ForegroundColor Cyan\n" +
"    & dotnet build (Join-Path $here '" + file + ".csproj') -c Release --nologo `\n" +
"        -p:AcadVersion=$v -p:AcadSdkRoot=\"$sdk\"\n" +
"    if ($LASTEXITCODE -ne 0) { $failed += $v }\n" +
"}\n" +
"if ($failed.Count -gt 0) { Write-Host (\"失败版本: \" + ($failed -join ', ')) -ForegroundColor Red }\n" +
"else { Write-Host '全部版本编译完成。' -ForegroundColor Green }\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  CAD · ObjectARX C++（一次开发多版本）
        // ────────────────────────────────────────────────────────────

        private static string ArxCppSource(string cls, string file)
        {
            string upper = file.ToUpperInvariant().Replace('-', '_').Replace('.', '_');
            return
"#include \"aced.h\"\n" +
"#include \"rxregsvc.h\"\n" +
"#include <acutads.h>\n" +
"\n" +
"// " + file + " —— ObjectARX 多版本入口（同一份源码适配 AutoCAD 2013+）\n" +
"// 用 ACRX_T 而不是 _T：不依赖工程的 UNICODE 宏，和 ACHAR 宽度始终一致\n" +
"static void " + cls + "_command()\n" +
"{\n" +
"    acutPrintf(ACRX_T(\"\\n" + file + " 已加载。\"));\n" +
"}\n" +
"\n" +
"extern \"C\" AcRx::AppRetCode\n" +
"acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)\n" +
"{\n" +
"    switch (msg)\n" +
"    {\n" +
"    case AcRx::kInitAppMsg:\n" +
"        acrxUnlockApplication(pkt);\n" +
"        acrxRegisterAppMDIAware(pkt);\n" +
"        acedRegCmds->addCommand(ACRX_T(\"" + upper + "\"), ACRX_T(\"" + upper + "\"), ACRX_T(\"" + upper + "\"),\n" +
"            ACRX_CMD_MODAL, " + cls + "_command);\n" +
"        break;\n" +
"    case AcRx::kUnloadAppMsg:\n" +
"        acedRegCmds->removeGroup(ACRX_T(\"" + upper + "\"));\n" +
"        break;\n" +
"    }\n" +
"    return AcRx::kRetOK;\n" +
"}\n";
        }

        private static string ArxDef(string file)
        {
            return
"LIBRARY " + file + "\n" +
"EXPORTS\n" +
"    acrxEntryPoint\n";
        }

        private static string ArxVcxproj(string file, string cls, string cadVersion)
        {
            string libSuffix = ArxLibSuffix(cadVersion);
            // 库后缀在工程里按 AcadVersion 推导：构建脚本只传 /p:AcadVersion=2024 这类单值参数，
            // 不用在命令行上传 "acdb24.lib;acge24.lib" 这种带分号的值（MSBuild 会把分号当分隔符，
            // 结果整个字符串被当成一个文件名，链接时报 LNK1104）。
            var suffixLines = new StringBuilder();
            foreach (string version in new[] { "2013", "2014", "2015", "2016", "2017", "2018", "2019", "2020", "2021", "2022", "2023", "2024", "2025", "2026" })
            {
                suffixLines.Append("    <AcadLibSuffix Condition=\"'$(AcadLibSuffix)' == '' and '$(AcadVersion)' == '" + version + "'\">"
                                   + ArxLibSuffix(version) + "</AcadLibSuffix>\n");
            }
            suffixLines.Append("    <AcadLibSuffix Condition=\"'$(AcadLibSuffix)' == ''\">" + libSuffix + "</AcadLibSuffix>\n");

            return
"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
"<Project DefaultTargets=\"Build\" ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
"  <ItemGroup Label=\"ProjectConfigurations\">\n" +
"    <ProjectConfiguration Include=\"Debug|x64\">\n" +
"      <Configuration>Debug</Configuration><Platform>x64</Platform>\n" +
"    </ProjectConfiguration>\n" +
"    <ProjectConfiguration Include=\"Release|x64\">\n" +
"      <Configuration>Release</Configuration><Platform>x64</Platform>\n" +
"    </ProjectConfiguration>\n" +
"  </ItemGroup>\n" +
"  <PropertyGroup Label=\"Globals\">\n" +
"    <ProjectGuid>{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}</ProjectGuid>\n" +
"    <RootNamespace>" + cls + "</RootNamespace>\n" +
"    <Keyword>Win32Proj</Keyword>\n" +
"    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>\n" +
"    <PlatformToolset>$(DefaultPlatformToolset)</PlatformToolset>\n" +
"    <!-- 多版本：build-multi.ps1 只改 AcadVersion / AcadSdkRoot 两个单值属性 -->\n" +
"    <AcadVersion Condition=\"'$(AcadVersion)' == ''\">" + cadVersion + "</AcadVersion>\n" +
"    <AcadSdkRoot Condition=\"'$(AcadSdkRoot)' == ''\">D:\\ObjectARX\\ObjectARX $(AcadVersion)</AcadSdkRoot>\n" +
"    <AcadIncDir Condition=\"'$(AcadIncDir)' == ''\">$(AcadSdkRoot)\\inc</AcadIncDir>\n" +
"    <AcadLibDir Condition=\"'$(AcadLibDir)' == ''\">$(AcadSdkRoot)\\lib-x64</AcadLibDir>\n" +
suffixLines.ToString() +
"    <AcadLibNames Condition=\"'$(AcadLibNames)' == ''\">rxapi.lib;ac1st$(AcadLibSuffix).lib;acdb$(AcadLibSuffix).lib;acge$(AcadLibSuffix).lib;acgiapi.lib;accore.lib</AcadLibNames>\n" +
"  </PropertyGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.Default.props\" />\n" +
"  <PropertyGroup Label=\"Configuration\">\n" +
"    <ConfigurationType>DynamicLibrary</ConfigurationType>\n" +
"    <UseDebugLibraries Condition=\"'$(Configuration)'=='Debug'\">true</UseDebugLibraries>\n" +
"    <PlatformToolset>$(DefaultPlatformToolset)</PlatformToolset>\n" +
"  </PropertyGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.props\" />\n" +
"  <ItemDefinitionGroup>\n" +
"    <ClCompile>\n" +
"      <AdditionalIncludeDirectories>$(AcadIncDir);%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories>\n" +
"      <PreprocessorDefinitions>_WIN64;_ARXAPP;%(PreprocessorDefinitions)</PreprocessorDefinitions>\n" +
"      <LanguageStandard>stdcpp17</LanguageStandard>\n" +
"      <AdditionalOptions>/utf-8 %(AdditionalOptions)</AdditionalOptions>\n" +
"    </ClCompile>\n" +
"    <Link>\n" +
"      <AdditionalLibraryDirectories>$(AcadLibDir);%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>\n" +
"      <AdditionalDependencies>$(AcadLibNames);%(AdditionalDependencies)</AdditionalDependencies>\n" +
"      <SubSystem>Windows</SubSystem>\n" +
"      <GenerateDebugInformation>true</GenerateDebugInformation>\n" +
"    </Link>\n" +
"    <PostBuildEvent><Command>copy /Y \"$(TargetPath)\" \"$(OutDir)" + file + ".arx\"</Command></PostBuildEvent>\n" +
"  </ItemDefinitionGroup>\n" +
"  <ItemGroup>\n" +
"    <ClCompile Include=\"" + file + ".cpp\" />\n" +
"    <None Include=\"" + file + ".def\" />\n" +
"  </ItemGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.targets\" />\n" +
"</Project>\n";
        }

        private static string ArxBuildScript(string file)
        {
            return
"# " + file + " —— ObjectARX 一次开发多版本编译\n" +
"param([string[]]$Versions = @('2015','2016','2017','2018','2020','2022','2024','2025','2026'),\n" +
"      [string]$SdkRoot = 'D:\\ObjectARX', [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"$here = $PSScriptRoot\n" +
"$vswhere = \"${env:ProgramFiles(x86)}\\Microsoft Visual Studio\\Installer\\vswhere.exe\"\n" +
"$msbuild = if (Test-Path $vswhere) { & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\\**\\Bin\\MSBuild.exe' | Select-Object -First 1 } else { 'msbuild' }\n" +
"if (-not $msbuild) { throw '未找到 MSBuild，请安装 Visual Studio。' }\n" +
"foreach ($v in $Versions) {\n" +
"    $sdk = Join-Path $SdkRoot ('ObjectARX ' + $v)\n" +
"    if (-not (Test-Path $sdk)) { Write-Warning \"跳过 $v：未找到 $sdk\"; continue }\n" +
"    # 只传单值属性：库名（acdb24.lib 之类）由 vcxproj 按 AcadVersion 自己推导。\n" +
"    # 在命令行上传带分号的属性值会被 MSBuild 当成分隔符，链接阶段报 LNK1104。\n" +
"    Write-Host \"== ARX $v ==\" -ForegroundColor Cyan\n" +
"    & $msbuild (Join-Path $here '" + file + ".vcxproj') /p:Configuration=Release /p:Platform=x64 `\n" +
"        /p:AcadVersion=$v /p:AcadSdkRoot=\"$sdk\" `\n" +
"        /p:OutDir=\"$here\\bin\\$v\\\" /v:minimal /nologo\n" +
"    if ($LASTEXITCODE -ne 0) { Write-Host \"$v 编译失败\" -ForegroundColor Red }\n" +
"}\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  CAD · AutoLISP
        // ────────────────────────────────────────────────────────────

        private static string LspMain(string file)
        {
            string cmd = ToIdentifier(file);
            return
";;; " + file + ".lsp —— FreePress IDE 生成\n" +
"(vl-load-com)\n" +
"\n" +
"(defun c:" + cmd + " ( / dcl id )\n" +
"  (setq dcl (load_dialog \"" + file + ".dcl\"))\n" +
"  (if (< dcl 0) (progn (princ \"\\n找不到 " + file + ".dcl\") (exit)))\n" +
"  (if (not (new_dialog \"main\" dcl)) (progn (unload_dialog dcl) (exit)))\n" +
"  (action_tile \"cancel\" \"(done_dialog 0)\")\n" +
"  (action_tile \"ok\" \"(done_dialog 1)\")\n" +
"  (start_dialog)\n" +
"  (unload_dialog dcl)\n" +
"  (princ)\n" +
")\n" +
"\n" +
"(princ \"\\n" + file + ".lsp 已加载。命令: " + cmd + "\")\n" +
"(princ)\n";
        }

        private static string LspProject(string file)
        {
            return
";; Visual LISP 工程文件\n" +
"(defun-project " + file + ")\n" +
"\n" +
":OWN-LIST \"" + file + "\"\n" +
"\n" +
"file=" + file + ".lsp\n";
        }

        private static string LspDcl(string file)
        {
            return
"// " + file + ".dcl —— 对话框定义\n" +
"main : dialog {\n" +
"  label = \"" + file + "\";\n" +
"  : row {\n" +
"    : button { key = \"ok\"; label = \"确定\"; }\n" +
"    : button { key = \"cancel\"; label = \"取消\"; is_cancel = true; }\n" +
"  }\n" +
"}\n";
        }

        private static string LspBuildScript(string file)
        {
            return
"# " + file + " —— 编译为 VLX（优先找 IDE 自带 vlforge / CAD）\n" +
"param([switch]$NoPause)\n" +
"$here = $PSScriptRoot\n" +
"$vlforge = Get-ChildItem -Path (Split-Path $here -Parent) -Filter vlforge.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1\n" +
"if (-not $vlforge) { $vlforge = Get-ChildItem \"D:\\FreePressIDE\\packages\" -Filter vlforge.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1 }\n" +
"if ($vlforge) {\n" +
"    & $vlforge.FullName --in (Join-Path $here '" + file + ".lsp') --out (Join-Path $here '" + file + ".vlx')\n" +
"} else {\n" +
"    Write-Host '未找到 vlforge.exe：请用 IDE 的「编译为 VLX」或 VLISP 的 Make Application。' -ForegroundColor Yellow\n" +
"}\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  UG · NXOpen C#
        // ────────────────────────────────────────────────────────────

        private static string UgCSharpProject(string file, string cls)
        {
            return
"<Project Sdk=\"Microsoft.NET.Sdk\">\n" +
"  <PropertyGroup>\n" +
"    <TargetFramework>net48</TargetFramework>\n" +
"    <OutputType>Library</OutputType>\n" +
"    <AssemblyName>" + file + "</AssemblyName>\n" +
"    <RootNamespace>" + cls + "</RootNamespace>\n" +
"    <PlatformTarget>x64</PlatformTarget>\n" +
"    <LangVersion>latest</LangVersion>\n" +
"    <AppendTargetFrameworkToOutputPath>false</AppendTargetFrameworkToOutputPath>\n" +
"    <UgRoot Condition=\"'$(UgRoot)' == ''\">C:\\Program Files\\Siemens\\NX 2306</UgRoot>\n" +
"    <!-- NX 各版本托管程序集位置不同：NX2306+ 在 NXBIN\\managed，NX12 及更早在 UGII\\managed，\n" +
"         老开发包也可能放在 UGOPEN。按存在性自动选，也可用 -p:NxManagedDir 覆盖。 -->\n" +
"    <NxManagedDir Condition=\"'$(NxManagedDir)' == '' and Exists('$(UgRoot)\\NXBIN\\managed\\NXOpen.dll')\">$(UgRoot)\\NXBIN\\managed</NxManagedDir>\n" +
"    <NxManagedDir Condition=\"'$(NxManagedDir)' == '' and Exists('$(UgRoot)\\UGII\\managed\\NXOpen.dll')\">$(UgRoot)\\UGII\\managed</NxManagedDir>\n" +
"    <NxManagedDir Condition=\"'$(NxManagedDir)' == '' and Exists('$(UgRoot)\\UGOPEN\\NXOpen.dll')\">$(UgRoot)\\UGOPEN</NxManagedDir>\n" +
"  </PropertyGroup>\n" +
"  <ItemGroup Condition=\"Exists('$(NxManagedDir)\\NXOpen.dll')\">\n" +
"    <Reference Include=\"NXOpen\"><HintPath>$(NxManagedDir)\\NXOpen.dll</HintPath><Private>false</Private></Reference>\n" +
"    <Reference Include=\"NXOpen.UF\"><HintPath>$(NxManagedDir)\\NXOpen.UF.dll</HintPath><Private>false</Private></Reference>\n" +
"    <Reference Include=\"NXOpen.Utilities\"><HintPath>$(NxManagedDir)\\NXOpen.Utilities.dll</HintPath><Private>false</Private></Reference>\n" +
"  </ItemGroup>\n" +
"  <!-- BlockStyler / NXMessageBox 在 NXOpenUI.dll，普通 NXOpen 工程没有也能编译 -->\n" +
"  <ItemGroup Condition=\"Exists('$(NxManagedDir)\\NXOpenUI.dll')\">\n" +
"    <Reference Include=\"NXOpenUI\"><HintPath>$(NxManagedDir)\\NXOpenUI.dll</HintPath><Private>false</Private></Reference>\n" +
"  </ItemGroup>\n" +
"</Project>\n";
        }

        private static string UgCSharpProgram(string cls, string file)
        {
            return
"using System;\n" +
"using NXOpen;\n" +
"using NXOpen.UF;\n" +
"\n" +
"namespace " + cls + "\n" +
"{\n" +
"    // " + file + " —— NXOpen C# 入口（NX 用 File→Execute→NX Open 或 Startup 调用）\n" +
"    // 只用 NXOpen + NXOpen.UF：不依赖 NXOpenUI.dll，NX8 ~ NX2306 都能直接编译。\n" +
"    // 需要消息框时再引用 NXOpenUI.dll，用 NXOpen.UI.GetUI().NXMessageBox.Show(...)。\n" +
"    public class Program\n" +
"    {\n" +
"        public static int Main(string[] args)\n" +
"        {\n" +
"            Session session = Session.GetSession();\n" +
"            try\n" +
"            {\n" +
"                session.ListingWindow.Open();\n" +
"                Part work = session.Parts.Work;\n" +
"                if (work == null)\n" +
"                {\n" +
"                    session.ListingWindow.WriteLine(\"" + file + ": 没有打开的零件。\");\n" +
"                    return 1;\n" +
"                }\n" +
"\n" +
"                // TODO: 在这里写你的 NXOpen 逻辑\n" +
"                session.ListingWindow.WriteLine(\"" + file + " 执行完成：\" + work.Name);\n" +
"                return 0;\n" +
"            }\n" +
"            catch (Exception ex)\n" +
"            {\n" +
"                session.ListingWindow.WriteLine(\"错误: \" + ex.Message);\n" +
"                return 1;\n" +
"            }\n" +
"        }\n" +
"    }\n" +
"}\n";
        }

        private static string UgCSharpBuildScript(string file)
        {
            return
"# " + file + " —— NXOpen C# 编译并复制到 NX startup\n" +
"param([string]$UgRoot, [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"function Find-NxRoot {\n" +
"    param([string]$Given)\n" +
"    if ($Given -and (Test-Path $Given)) { return $Given }\n" +
"    $bases = @('C:\\Program Files\\Siemens', 'C:\\Program Files\\Siemens PLM Software', 'D:\\Program Files\\Siemens')\n" +
"    $candidates = @()\n" +
"    foreach ($b in $bases) { if (Test-Path $b) { $candidates += Get-ChildItem $b -Directory -ErrorAction SilentlyContinue } }\n" +
"    foreach ($c in ($candidates | Sort-Object Name -Descending)) {\n" +
"        foreach ($m in @('NXBIN\\managed', 'UGII\\managed', 'UGOPEN')) {\n" +
"            if (Test-Path (Join-Path $c.FullName ($m + '\\NXOpen.dll'))) { return $c.FullName }\n" +
"        }\n" +
"    }\n" +
"    return $null\n" +
"}\n" +
"function Find-NxManaged {\n" +
"    param([string]$Root)\n" +
"    foreach ($m in @('NXBIN\\managed', 'UGII\\managed', 'UGOPEN')) {\n" +
"        $p = Join-Path $Root $m\n" +
"        if (Test-Path (Join-Path $p 'NXOpen.dll')) { return $p }\n" +
"    }\n" +
"    return $null\n" +
"}\n" +
"$UgRoot = Find-NxRoot $UgRoot\n" +
"if (-not $UgRoot) { throw '未找到 NX 安装目录（需含 NXBIN\\managed 或 UGII\\managed\\NXOpen.dll）。请用 -UgRoot 指定。' }\n" +
"$NxManaged = Find-NxManaged $UgRoot\n" +
"if (-not $NxManaged) { throw \"在 $UgRoot 下找不到 NXOpen.dll（NX 可能是精简安装）。\" }\n" +
"Write-Host \"NX 根目录: $UgRoot\" -ForegroundColor Cyan\n" +
"Write-Host \"NXOpen 程序集: $NxManaged\"\n" +
"& dotnet build (Join-Path $PSScriptRoot '" + file + ".csproj') -c Release --nologo -p:UgRoot=\"$UgRoot\" -p:NxManagedDir=\"$NxManaged\"\n" +
"if ($LASTEXITCODE -ne 0) { throw 'NXOpen C# 编译失败' }\n" +
"$dll = Join-Path $PSScriptRoot ('bin\\Release\\" + file + ".dll')\n" +
"$startup = Join-Path $UgRoot 'startup'\n" +
"if ((Test-Path $dll) -and (Test-Path $startup)) { Copy-Item $dll $startup -Force; Write-Host \"已复制到 $startup\" -ForegroundColor Green }\n" +
"else { Write-Host \"未复制：$dll 或 $startup 不存在（NX 未建 startup 目录时可忽略）\" -ForegroundColor Yellow }\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  UG · NXOpen C++
        // ────────────────────────────────────────────────────────────

        private static string UgCppSource(string file)
        {
            return
"#include <uf.h>\n" +
"#include <uf_ui.h>\n" +
"\n" +
"// " + file + " —— NXOpen / UFUNC C++ 入口\n" +
"extern \"C\" DllExport void ufusr(char* param, int* retCode, int paramLen)\n" +
"{\n" +
"    if (!UF_initialize()) return;\n" +
"    try\n" +
"    {\n" +
"        UF_UI_open_listing_window();\n" +
"        UF_UI_write_listing_window(\"" + file + " 运行完成\\n\");\n" +
"        *retCode = 0;\n" +
"    }\n" +
"    catch (...)\n" +
"    {\n" +
"        *retCode = 1;\n" +
"    }\n" +
"    UF_terminate();\n" +
"}\n" +
"\n" +
"extern \"C\" int ufusr_ask_unload(void)\n" +
"{\n" +
"    return UF_UNLOAD_IMMEDIATELY;\n" +
"}\n";
        }

        private static string UgCppVcxproj(string file, string cls)
        {
            return
"<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" +
"<Project DefaultTargets=\"Build\" ToolsVersion=\"15.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n" +
"  <ItemGroup Label=\"ProjectConfigurations\">\n" +
"    <ProjectConfiguration Include=\"Debug|x64\"><Configuration>Debug</Configuration><Platform>x64</Platform></ProjectConfiguration>\n" +
"    <ProjectConfiguration Include=\"Release|x64\"><Configuration>Release</Configuration><Platform>x64</Platform></ProjectConfiguration>\n" +
"  </ItemGroup>\n" +
"  <PropertyGroup Label=\"Globals\">\n" +
"    <ProjectGuid>{" + Guid.NewGuid().ToString().ToUpperInvariant() + "}</ProjectGuid>\n" +
"    <RootNamespace>" + cls + "</RootNamespace>\n" +
"    <WindowsTargetPlatformVersion>10.0</WindowsTargetPlatformVersion>\n" +
"    <UgRoot Condition=\"'$(UgRoot)' == ''\">C:\\Program Files\\Siemens\\NX 2306</UgRoot>\n" +
"  </PropertyGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.Default.props\" />\n" +
"  <PropertyGroup Label=\"Configuration\">\n" +
"    <ConfigurationType>DynamicLibrary</ConfigurationType>\n" +
"    <PlatformToolset>v143</PlatformToolset>\n" +
"  </PropertyGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.props\" />\n" +
"  <ItemDefinitionGroup>\n" +
"    <ClCompile>\n" +
"      <AdditionalIncludeDirectories>$(UgRoot)\\UGOPEN;$(UgRoot)\\UGOPEN\\cpp;%(AdditionalIncludeDirectories)</AdditionalIncludeDirectories>\n" +
"      <PreprocessorDefinitions>_WIN64;_USRDLL;%(PreprocessorDefinitions)</PreprocessorDefinitions>\n" +
"      <LanguageStandard>stdcpp17</LanguageStandard>\n" +
"      <AdditionalOptions>/utf-8 %(AdditionalOptions)</AdditionalOptions>\n" +
"    </ClCompile>\n" +
"    <Link>\n" +
"      <AdditionalLibraryDirectories>$(UgRoot)\\UGOPEN;%(AdditionalLibraryDirectories)</AdditionalLibraryDirectories>\n" +
"      <AdditionalDependencies>libufun.lib;libnxopencpp.lib;libugopenint.lib;%(AdditionalDependencies)</AdditionalDependencies>\n" +
"      <SubSystem>Windows</SubSystem>\n" +
"    </Link>\n" +
"  </ItemDefinitionGroup>\n" +
"  <ItemGroup><ClCompile Include=\"" + file + ".cpp\" /></ItemGroup>\n" +
"  <Import Project=\"$(VCTargetsPath)\\Microsoft.Cpp.targets\" />\n" +
"</Project>\n";
        }

        private static string UgCppBuildScript(string file)
        {
            return
"# " + file + " —— NXOpen C++ 编译\n" +
"param([string]$UgRoot, [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"if (-not $UgRoot) {\n" +
"    # 多盘符、多版本各装一份 NX 很常见：只认“带 UGOPEN\\uf.h”的那份，按版本号取最新。\n" +
"    $bases = @('C:\\Program Files\\Siemens', 'C:\\Program Files\\Siemens PLM Software', 'D:\\Program Files\\Siemens', 'D:\\Program Files\\Siemens PLM Software')\n" +
"    $cands = @()\n" +
"    foreach ($b in $bases) {\n" +
"        if (Test-Path $b) {\n" +
"            $cands += Get-ChildItem $b -Directory -ErrorAction SilentlyContinue |\n" +
"                Where-Object { $_.Name -like 'NX*' -and (Test-Path (Join-Path $_.FullName 'UGOPEN\\uf.h')) }\n" +
"        }\n" +
"    }\n" +
"    if ($cands) {\n" +
"        $UgRoot = ($cands | Sort-Object { [int](([regex]::Match($_.Name, '\\d+')).Value) } -Descending | Select-Object -First 1).FullName\n" +
"    }\n" +
"}\n" +
"if (-not $UgRoot -or -not (Test-Path (Join-Path $UgRoot 'UGOPEN\\uf.h'))) {\n" +
"    throw '未找到 NXOpen C++ 开发包（UGOPEN\\uf.h）。请安装 NX Open C++ 或传 -UgRoot 指向带 UGOPEN 的 NX 根目录。'\n" +
"}\n" +
"$vswhere = \"${env:ProgramFiles(x86)}\\Microsoft Visual Studio\\Installer\\vswhere.exe\"\n" +
"$msbuild = if (Test-Path $vswhere) { & $vswhere -latest -requires Microsoft.Component.MSBuild -find 'MSBuild\\**\\Bin\\MSBuild.exe' | Select-Object -First 1 } else { 'msbuild' }\n" +
"& $msbuild (Join-Path $PSScriptRoot '" + file + ".vcxproj') /p:Configuration=Release /p:Platform=x64 /p:UgRoot=\"$UgRoot\" /v:minimal /nologo\n" +
"if ($LASTEXITCODE -ne 0) { throw 'NXOpen C++ 编译失败' }\n" +
"Write-Host '编译完成，产物在 x64\\Release 下。' -ForegroundColor Green\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  UG · GRIP / GRX
        // ────────────────────────────────────────────────────────────

        private static string UgGripSource(string file)
        {
            return
"$$ " + file + ".grip —— GRIP 程序（编译后生成 .grx）\n" +
"$$ 说明：GRIP 是 NX 的经典二次开发语言；NX 2306 之后建议迁移到 NXOpen。\n" +
"NUMBER/CNT\n" +
"MESSG/'GRIP: " + file + " 开始'\n" +
"CNT=1\n" +
"DO/10:,CNT,1,5\n" +
"  MESSG/'循环次数 = '\n" +
"  PRINT/CNT\n" +
"10: \n" +
"MESSG/'完成'\n" +
"HALT\n";
        }

        private static string UgGripBuildScript(string file)
        {
            return
"# " + file + " —— GRIP 编译为 .grx\n" +
"param([string]$UgRoot, [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"if (-not $UgRoot) {\n" +
"    # 多盘符、多版本各装一份 NX 很常见：只认“带 UGOPEN\\uf.h”的那份，按版本号取最新。\n" +
"    $bases = @('C:\\Program Files\\Siemens', 'C:\\Program Files\\Siemens PLM Software', 'D:\\Program Files\\Siemens', 'D:\\Program Files\\Siemens PLM Software')\n" +
"    $cands = @()\n" +
"    foreach ($b in $bases) {\n" +
"        if (Test-Path $b) {\n" +
"            $cands += Get-ChildItem $b -Directory -ErrorAction SilentlyContinue |\n" +
"                Where-Object { $_.Name -like 'NX*' -and (Test-Path (Join-Path $_.FullName 'UGOPEN\\uf.h')) }\n" +
"        }\n" +
"    }\n" +
"    if ($cands) {\n" +
"        $UgRoot = ($cands | Sort-Object { [int](([regex]::Match($_.Name, '\\d+')).Value) } -Descending | Select-Object -First 1).FullName\n" +
"    }\n" +
"}\n" +
"$gripnc = $null\n" +
"foreach ($sub in @('NXBIN', 'UGII', '')) {\n" +
"    $dir = if ($sub) { Join-Path $UgRoot $sub } else { $UgRoot }\n" +
"    if (Test-Path $dir) {\n" +
"        $hit = Get-ChildItem $dir -Filter gripnc.exe -Recurse -ErrorAction SilentlyContinue | Select-Object -First 1\n" +
"        if ($hit) { $gripnc = $hit; break }\n" +
"    }\n" +
"}\n" +
"if (-not $gripnc) { throw '未找到 gripnc.exe：该 NX 未安装 GRIP 编译器（NX 2306 起已移除 GRIP）。旧项目请改用 NXOpen。' }\n" +
"& $gripnc.FullName (Join-Path $PSScriptRoot '" + file + ".grip')\n" +
"if ($LASTEXITCODE -ne 0) { throw 'GRIP 编译失败' }\n" +
"Get-ChildItem $PSScriptRoot -Filter '*.grx' | ForEach-Object { Write-Host (\"生成: \" + $_.FullName) -ForegroundColor Green }\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  UG · BlockStyler
        // ────────────────────────────────────────────────────────────

        private static string UgDlx(string file, string cls)
        {
            // 不再是自造的 <dlx><block .../>：按真实 NX 对话框的结构生成（块来自真实模板库）
            return FreePressIde.Dlx.DlxStarter.Create(file, file + ".dlx");
        }

        private static string UgDlxCode(string cls, string file)
        {
            return
"using System;\n" +
"using NXOpen;\n" +
"using NXOpen.BlockStyler;\n" +
"\n" +
"// " + file + " —— NX BlockStyler 回调骨架（由 FreePress IDE 模板生成）\n" +
"// 块 id 与同目录 " + file + ".dlx 一一对应：group1 / text1 / toggle1\n" +
"// 使用 BlockStyler API（BlockDialog.TopBlock.FindBlock / Show），NX 8 ~ 2312 通用。\n" +
"public class " + cls + "Dialog\n" +
"{\n" +
"    private static Session theSession = Session.GetSession();\n" +
"    private static UI theUI = UI.GetUI();\n" +
"\n" +
"    private BlockDialog _dialog;\n" +
"    private NXOpen.BlockStyler.Group _group1;\n" +
"    private StringBlock _text1;\n" +
"    private Toggle _toggle1;\n" +
"\n" +
"    public " + cls + "Dialog()\n" +
"    {\n" +
"        _dialog = theUI.CreateDialog(\"" + file + ".dlx\");\n" +
"        if (_dialog == null)\n" +
"        {\n" +
"            throw new Exception(\"打不开对话框：\" + \"" + file + ".dlx\");\n" +
"        }\n" +
"        _dialog.AddInitializeHandler(new BlockDialog.Initialize(Initialize_cb));\n" +
"        _dialog.AddUpdateHandler(new BlockDialog.Update(Update_cb));\n" +
"        _dialog.AddOkHandler(new BlockDialog.Ok(OK_cb));\n" +
"    }\n" +
"\n" +
"    public static int Main(string[] args)\n" +
"    {\n" +
"        " + cls + "Dialog dlg = new " + cls + "Dialog();\n" +
"        try\n" +
"        {\n" +
"            dlg._dialog.Show();\n" +
"        }\n" +
"        catch (Exception ex)\n" +
"        {\n" +
"            theUI.NXMessageBox.Show(\"" + file + "\", NXMessageBox.DialogType.Error, ex.Message);\n" +
"            return 1;\n" +
"        }\n" +
"        return 0;\n" +
"    }\n" +
"\n" +
"    public static int GetUnloadOption(string dummy)\n" +
"    {\n" +
"        return (int)Session.LibraryUnloadOption.Immediately;\n" +
"    }\n" +
"\n" +
"    private void Initialize_cb()\n" +
"    {\n" +
"        _group1 = (NXOpen.BlockStyler.Group)_dialog.TopBlock.FindBlock(\"group1\");\n" +
"        _text1 = (StringBlock)_dialog.TopBlock.FindBlock(\"text1\");\n" +
"        _toggle1 = (Toggle)_dialog.TopBlock.FindBlock(\"toggle1\");\n" +
"        // 需要实时响应输入时，用 StringBlock 的 Keystroke/ValueChanged 回调（各版本 API 略有差异）\n" +
"    }\n" +
"\n" +
"    private int Update_cb(UIBlock block)\n" +
"    {\n" +
"        return 0;\n" +
"    }\n" +
"\n" +
"    private int OK_cb()\n" +
"    {\n" +
"        // TODO: 在这里读控件值并执行建模\n" +
"        return 0;\n" +
"    }\n" +
"}\n";
        }

        private static string UgDlxBuildScript(string file)
        {
            return
"# " + file + " —— BlockStyler 工程编译（.dlx + .cs）并部署到 NX application\n" +
"param([string]$UgRoot, [switch]$NoPause)\n" +
"$ErrorActionPreference = 'Stop'\n" +
"function Find-NxRoot {\n" +
"    param([string]$Given)\n" +
"    if ($Given -and (Test-Path $Given)) { return $Given }\n" +
"    $bases = @('C:\\Program Files\\Siemens', 'C:\\Program Files\\Siemens PLM Software', 'D:\\Program Files\\Siemens')\n" +
"    $candidates = @()\n" +
"    foreach ($b in $bases) { if (Test-Path $b) { $candidates += Get-ChildItem $b -Directory -ErrorAction SilentlyContinue } }\n" +
"    foreach ($c in ($candidates | Sort-Object Name -Descending)) {\n" +
"        foreach ($m in @('NXBIN\\managed', 'UGII\\managed', 'UGOPEN')) {\n" +
"            if (Test-Path (Join-Path $c.FullName ($m + '\\NXOpen.dll'))) { return $c.FullName }\n" +
"        }\n" +
"    }\n" +
"    return $null\n" +
"}\n" +
"function Find-NxManaged {\n" +
"    param([string]$Root)\n" +
"    foreach ($m in @('NXBIN\\managed', 'UGII\\managed', 'UGOPEN')) {\n" +
"        $p = Join-Path $Root $m\n" +
"        if (Test-Path (Join-Path $p 'NXOpen.dll')) { return $p }\n" +
"    }\n" +
"    return $null\n" +
"}\n" +
"$UgRoot = Find-NxRoot $UgRoot\n" +
"if (-not $UgRoot) { throw '未找到 NX 安装目录。请用 -UgRoot 指定。' }\n" +
"$NxManaged = Find-NxManaged $UgRoot\n" +
"if (-not $NxManaged) { throw \"在 $UgRoot 下找不到 NXOpen.dll。\" }\n" +
"& dotnet build (Join-Path $PSScriptRoot '" + file + ".csproj') -c Release --nologo -p:UgRoot=\"$UgRoot\" -p:NxManagedDir=\"$NxManaged\"\n" +
"if ($LASTEXITCODE -ne 0) { throw 'BlockStyler 回调编译失败' }\n" +
"$app = Join-Path $UgRoot 'application'\n" +
"New-Item -ItemType Directory -Force -Path $app | Out-Null\n" +
"Copy-Item (Join-Path $PSScriptRoot '" + file + ".dlx') $app -Force\n" +
"$dll = Join-Path $PSScriptRoot ('bin\\Release\\" + file + ".dll')\n" +
"if (Test-Path $dll) { Copy-Item $dll $app -Force }\n" +
"Write-Host \"已部署到 $app（dll + dlx 必须同名同目录，CreateDialog 才找得到）\" -ForegroundColor Green\n" +
"if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 退出' }\n";
        }

        // ────────────────────────────────────────────────────────────
        //  CAD · DCL / OpenDCL / FDCL
        // ────────────────────────────────────────────────────────────

        private static string DclDialog(string file)
        {
            string dlg = ToIdentifier(file) + "_dlg";
            return
"// " + file + ".dcl —— 独立 DCL 对话框（FreePress IDE 生成）\n" +
dlg + " : dialog {\n" +
"  label = \"" + file + "\";\n" +
"  : column {\n" +
"    : text { label = \"请输入参数：\"; }\n" +
"    : edit_box { key = \"txtValue\"; edit_width = 28; }\n" +
"    : row {\n" +
"      : button { key = \"btnOk\"; label = \"确定\"; is_default = true; }\n" +
"      : button { key = \"btnCancel\"; label = \"取消\"; is_cancel = true; }\n" +
"    }\n" +
"  }\n" +
"}\n";
        }

        private static string DclLoader(string file)
        {
            string cmd = ToIdentifier(file);
            string dlg = cmd + "_dlg";
            return
";;; " + file + ".lsp —— 加载 " + file + ".dcl 并处理回调\n" +
";;; 命令: " + cmd + "\n" +
"(vl-load-com)\n" +
"\n" +
"(defun c:" + cmd + " ( / dcl result)\n" +
"  (setq dcl (load_dialog (findfile \"" + file + ".dcl\")))\n" +
"  (if (< dcl 0)\n" +
"    (princ \"\\n找不到 " + file + ".dcl（应与本文件同目录）\")\n" +
"    (progn\n" +
"      (if (new_dialog \"" + dlg + "\" dcl)\n" +
"        (progn\n" +
"          (set_tile \"txtValue\" \"Hello DCL\")\n" +
"          (action_tile \"btnOk\" \"(done_dialog 1)\")\n" +
"          (action_tile \"btnCancel\" \"(done_dialog 0)\")\n" +
"          (setq result (start_dialog))\n" +
"          (if (= result 1)\n" +
"            (princ (strcat \"\\n输入: \" (get_tile \"txtValue\"))))\n" +
"        )\n" +
"        (princ \"\\nDCL 中没有名为 " + dlg + " 的对话框\")\n" +
"      )\n" +
"      (unload_dialog dcl)\n" +
"    )\n" +
"  )\n" +
"  (princ)\n" +
")\n" +
"\n" +
"(princ \"\\n" + file + ".lsp 已加载。命令: " + cmd + "\")\n" +
"(princ)\n";
        }

        private static string LispProjectWith(string file, string source)
        {
            return
";; Visual LISP 工程文件（FreePress IDE 按声明顺序加载/检查）\n" +
"(defun-project " + file + ")\n" +
"\n" +
":OWN-LIST \"" + file + "\"\n" +
"\n" +
"file=" + source + "\n";
        }

        private static string OdclLoader(string file)
        {
            string cmd = ToIdentifier(file);
            return
";;; " + file + ".lsp —— OpenDCL 工程调用骨架\n" +
";;; 1) 用 OpenDCL Studio 新建工程并另存为 " + file + ".odcl，放到本目录；\n" +
";;; 2) 把下面的 \"MyProject/Form1\" 改成 Studio 里的 项目名/表单名。\n" +
"(vl-load-com)\n" +
"\n" +
"(defun c:" + cmd + " ( / dclId)\n" +
"  (setq dclId (dcl-Project-Load (findfile \"" + file + ".odcl\")))\n" +
"  (if dclId\n" +
"    (progn\n" +
"      (if (not (dcl-Form-Show \"MyProject/Form1\"))\n" +
"        (princ \"\\n表单名不对：请把 dcl-Form-Show 的参数改成 项目名/表单名\"))\n" +
"    )\n" +
"    (princ \"\\n找不到 " + file + ".odcl：请先用 OpenDCL Studio 建工程并另存到本目录\")\n" +
"  )\n" +
"  (princ)\n" +
")\n" +
"\n" +
"(princ \"\\n" + file + ".lsp 已加载。命令: " + cmd + "\")\n" +
"(princ)\n";
        }

        private static string OdclReadme(string file)
        {
            return
"# " + file + " —— OpenDCL 工程\n" +
"\n" +
"`.odcl` 是 OpenDCL Studio 的私有二进制工程文件（`akz` 头 + XOR/zlib 压缩），无法由文本模板生成。\n" +
"本模板只生成调用骨架、工程文件和打包脚本，不伪造 .odcl。\n" +
"\n" +
"## 用法\n" +
"\n" +
"1. 用 OpenDCL Studio 新建工程，保存为 `" + file + ".odcl`，放到本目录。\n" +
"2. 打开 `" + file + ".lsp`，把 `(dcl-Form-Show \"MyProject/Form1\")` 里的 `MyProject/Form1`\n" +
"   改成 Studio 里的「项目名/表单名」。\n" +
"3. IDE 里可以直接双击 `.odcl` 预览（转成 FDCL 文档）；要真正运行，CAD 里需要加载\n" +
"   OpenDCL 运行时，或 `FreePressIde.Fdcl.dll` 兼容层（命令 `FDCLINFO` / `FDCLTEST` 可诊断）。\n" +
"4. `build-vlx.ps1` 只打包 `.lsp`，**不包含** `.odcl`；部署时把 `.odcl` 一起复制过去。\n" +
"\n" +
"## 替代方案\n" +
"\n" +
"新项目建议直接用「FDCL 界面工程」模板：`.fdcl` 是 JSON 文本，IDE 可视化编辑、运行时由\n" +
"`FreePressIde.Fdcl.dll` 渲染，不需要 OpenDCL Studio。\n";
        }

        private static string FdclDocument(string file)
        {
            // FdclSerializer 的 DTO 形状：camelCase、dialogs 数组、properties/children 递归。
            // 对话框 Name 必须等于 (fdcl:show ...) 的第二个参数，否则运行时会退回第一个对话框。
            string json =
@"{
  ""sourcePath"": """",
  ""dialogs"": [
    {
      ""type"": ""Dialog"",
      ""key"": ""main"",
      ""name"": """ + file + @""",
      ""properties"": [
        { ""name"": ""Text"", ""value"": """ + file + @""", ""category"": ""常用"" },
        { ""name"": ""Width"", ""value"": ""440"", ""category"": ""布局"" },
        { ""name"": ""Height"", ""value"": ""240"", ""category"": ""布局"" }
      ],
      ""children"": [
        {
          ""type"": ""Label"",
          ""key"": ""lblTip"",
          ""name"": """",
          ""properties"": [
            { ""name"": ""Text"", ""value"": ""FDCL 对话框：可在 IDE 里可视化编辑/预览"", ""category"": ""常用"" }
          ],
          ""children"": []
        },
        {
          ""type"": ""TextBox"",
          ""key"": ""txtValue"",
          ""name"": """",
          ""properties"": [
            { ""name"": ""Text"", ""value"": ""Hello FDCL"", ""category"": ""常用"" }
          ],
          ""children"": []
        },
        {
          ""type"": ""OkCancel"",
          ""key"": ""btns"",
          ""name"": """",
          ""properties"": [],
          ""children"": []
        }
      ]
    }
  ]
}
";
            return json;
        }

        private static string FdclLoader(string file)
        {
            string cmd = ToIdentifier(file);
            return
";;; " + file + ".lsp —— 显示 " + file + ".fdcl（FreePressIde.Fdcl.dll 运行时）\n" +
";;; 命令: " + cmd + "\n" +
"(vl-load-com)\n" +
"\n" +
";;; 控件事件回调：key 是控件 key，value 是控件当前值\n" +
"(defun " + cmd + ":on-action (key value / )\n" +
"  (princ (strcat \"\\n[\" key \"] = \" (vl-princ-to-string value)))\n" +
"  (cond\n" +
"    ((= key \"btnOk\") (princ \"\\n用户点了确定\"))\n" +
"    ((= key \"btnCancel\") (princ \"\\n用户点了取消\"))\n" +
"  )\n" +
"  (princ)\n" +
")\n" +
"\n" +
"(defun c:" + cmd + " ( / f)\n" +
"  (setq f (findfile \"" + file + ".fdcl\"))\n" +
"  (if f\n" +
"    (fdcl:show f \"" + file + "\" '" + cmd + ":on-action)\n" +
"    (princ \"\\n找不到 " + file + ".fdcl（应与本文件同目录；运行时需 FreePressIde.Fdcl.dll）\")\n" +
"  )\n" +
"  (princ)\n" +
")\n" +
"\n" +
"(princ \"\\n" + file + ".lsp 已加载。命令: " + cmd + "\")\n" +
"(princ)\n";
        }

        private static string UgGripReadme(string file)
        {
            return
"# " + file + " —— GRIP / GRX 工程\n" +
"\n" +
"GRIP 是 NX 的经典二次开发语言，源码 `.grip` 由 `gripnc.exe` 编译成 `.grx`。\n" +
"\n" +
"## 编译与部署\n" +
"\n" +
"```powershell\n" +
"powershell -File build-grip.ps1 -UgRoot \"C:\\Program Files\\Siemens\\NX 12.0\"\n" +
"```\n" +
"\n" +
"- 编译器默认从 `NXBIN` / `UGII` 下查找 `gripnc.exe`；\n" +
"- 生成的 `.grx` 复制到 NX 的 `application` 目录，NX 启动时自动加载；\n" +
"- **NX 2306 起 GRIP 编译器已从安装包移除**，新项目请改用 NXOpen（C# / C++）模板。\n";
        }


        private static List<DevProjectTemplate> BuildCatalog()
        {
            var list = new List<DevProjectTemplate>();

            list.Add(new DevProjectTemplate
            {
                Id = "cad.csharp.multi", Category = "CAD", Language = "C# .NET",
                Name = "CAD .NET 插件（一次开发多版本）",
                Description = "csproj 按 AutoCAD 版本切换 ObjectARX 引用，build-multi.ps1 一次编译 2018~2026 多个版本。",
                NeedsCadVersion = true, DefaultProjectName = "MyCadPlugin",
                Files = new List<string> { "MyCadPlugin.csproj", "Command.cs", "build-multi.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "cad.arx.cpp.multi", Category = "CAD", Language = "C++ / ObjectARX",
                Name = "ObjectARX C++（一次开发多版本）",
                Description = "同一份 C++ 源码用 MSBuild 循环编译到各版本 ARX，build-multi.ps1 自动匹配 acdb 库后缀。",
                NeedsCadVersion = true, DefaultProjectName = "MyArx",
                Files = new List<string> { "MyArx.cpp", "MyArx.def", "MyArx.vcxproj", "build-multi.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "cad.lsp", Category = "CAD", Language = "AutoLISP",
                Name = "AutoLISP 对话框工程",
                Description = "lsp + dcl + prj + VLX 构建脚本，含 DCL 交互示例。",
                DefaultProjectName = "MyLispTool",
                Files = new List<string> { "MyLispTool.lsp", "MyLispTool.dcl", "MyLispTool.prj", "build-vlx.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "cad.dcl", Category = "CAD", Language = "DCL + AutoLISP",
                Name = "DCL 对话框工程（纯 DCL）",
                Description = "独立 .dcl 对话框 + 加载/回调 LSP + .prj 工程文件；不依赖 OpenDCL。",
                DefaultProjectName = "MyDclDialog",
                Files = new List<string> { "MyDclDialog.dcl", "MyDclDialog.lsp", "MyDclDialog.prj", "build-vlx.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "cad.opendcl", Category = "CAD", Language = "OpenDCL + AutoLISP",
                Name = "OpenDCL 工程（导入现有 .odcl）",
                Description = "dcl-Project-Load / dcl-Form-Show 调用骨架 + 说明。.odcl 是 OpenDCL Studio 的二进制工程，需由 Studio 生成后放进目录。",
                DefaultProjectName = "MyOdclTool",
                Files = new List<string> { "MyOdclTool.lsp", "MyOdclTool.prj", "README.md", "build-vlx.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "cad.fdcl", Category = "CAD", Language = "FDCL + AutoLISP",
                Name = "FDCL 界面工程（JSON 对话框）",
                Description = ".fdcl（JSON）对话框 + (fdcl:show) 调用 + .prj；由 FreePressIde.Fdcl.dll 渲染，无需 DCL/OpenDCL。",
                DefaultProjectName = "MyFdclTool",
                Files = new List<string> { "MyFdclTool.fdcl", "MyFdclTool.lsp", "MyFdclTool.prj", "build-vlx.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "ug.nxopen.csharp", Category = "UG(NX)", Language = "C# .NET",
                Name = "NXOpen C# 程序",
                Description = "引用 NXOpen / NXOpen.UF，编译并复制 dll 到 NX startup。",
                DefaultProjectName = "MyNxTool",
                Files = new List<string> { "MyNxTool.csproj", "Program.cs", "build.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "ug.nxopen.cpp", Category = "UG(NX)", Language = "C++ / NXOpen",
                Name = "NXOpen C++ (UFUNC)",
                Description = "ufusr / ufusr_ask_unload 入口，MSBuild x64 编译。",
                DefaultProjectName = "MyNxUf",
                Files = new List<string> { "MyNxUf.cpp", "MyNxUf.vcxproj", "build.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "ug.grip", Category = "UG(NX)", Language = "GRIP / GRX",
                Name = "GRIP 程序（编译为 .grx）",
                Description = "GRIP 源码 + gripnc 编译脚本，兼容 NX 旧版二次开发。",
                DefaultProjectName = "MyGrip",
                Files = new List<string> { "MyGrip.grip", "README.md", "build-grip.ps1" }
            });

            list.Add(new DevProjectTemplate
            {
                Id = "ug.blockstyler", Category = "UG(NX)", Language = "BlockStyler",
                Name = "BlockStyler 对话框（.dlx + C#）",
                Description = "生成可被 UG BlockStyler 设计器打开的 .dlx、回调代码骨架，以及可编译的 csproj。",
                DefaultProjectName = "MyDialog",
                Files = new List<string> { "MyDialog.dlx", "MyDialog.cs", "MyDialog.csproj", "build.ps1" }
            });

            return list;
        }

        /// <summary>工程名 → 目录/文件安全名（新建工程对话框预览与实际创建共用）。</summary>
        public static string DirectoryNameFor(string projectName)
        {
            return ToFileName(projectName);
        }

        /// <summary>AutoCAD 年份 → ObjectARX 库后缀（acdbXX.lib），与 build-multi.ps1 的 libMap 保持一致。</summary>
        internal static string ArxLibSuffix(string year)
        {
            switch ((year ?? string.Empty).Trim())
            {
                case "2013":
                case "2014": return "19";
                case "2015":
                case "2016": return "20";
                case "2017": return "21";
                case "2018": return "22";
                case "2019":
                case "2020": return "23";
                case "2021":
                case "2022":
                case "2023":
                case "2024": return "24";
                case "2025":
                case "2026": return "25";
                default: return "24";
            }
        }

        private static void Write(string root, string name, string text, List<string> created)
        {
            string path = Path.Combine(root, name);
            // NX 的 .dlx 是 UTF-16LE + BOM，文件头也写着 encoding="utf-16"；
            // 用 UTF-8 写会得到"声明 utf-16 却没有 BOM"的坏文件，NX/设计器都打不开。
            //
            // .ps1 必须带 UTF-8 BOM：Windows PowerShell 5.1 在无 BOM 时按 ANSI 读，
            // 模板里的中文注释被读成乱码后会把引号/括号一起吃掉，脚本直接语法错误。
            Encoding encoding = name.EndsWith(".dlx", StringComparison.OrdinalIgnoreCase)
                ? new UnicodeEncoding(false, true)
                : name.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)
                    ? new UTF8Encoding(true)
                    : new UTF8Encoding(false);
            File.WriteAllText(path, text, encoding);
            created.Add(path);
        }

        private static string ToFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Untitled";
            var sb = new StringBuilder();
            foreach (char c in name.Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == '.') sb.Append(c);
                else if (c == ' ') sb.Append('_');
            }
            string s = sb.ToString().Trim('_', '.', '-');
            return s.Length == 0 ? "Untitled" : s;
        }

        private static string ToIdentifier(string name)
        {
            string s = ToFileName(name).Replace('-', '_').Replace('.', '_');
            if (s.Length == 0) return "FreePress";
            if (char.IsDigit(s[0])) s = "_" + s;
            return s;
        }
    }
}
