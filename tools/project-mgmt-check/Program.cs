using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using FreePressIde.Editing;
using FreePressIde.Project;

namespace ProjectMgmtCheck
{
    /// <summary>
    /// CAD / UG 全类型“项目管理”回归：每种模板都真建一次工程，再核对
    ///   1) 生成的工程文件/源码是否齐全且非空；
    ///   2) 工程文件本身是否合法（XML 可解析、vcxproj 导入属性正确、csproj 有目标框架与 SDK 引用）；
    ///   3) IDE 的工程识别（IdeProjectInfo.Detect）与工程树（ProjectLoader.Open）是否认得出它；
    ///   4) 构建脚本是否能通过 PowerShell 语法解析。
    /// 退出码 = 失败项数（0 表示全绿）。
    /// </summary>
    internal static class Program
    {
        private static int _failed;
        private static readonly List<string> Report = new List<string>();

        private sealed class Expect
        {
            public string Id;
            public string Name;
            public string ProjectFileExt;   // 期望生成的工程文件扩展名（无则 null）
            public string[] MustFiles;      // 期望存在的文件后缀（文件名以 name 开头）
            public bool CadOrUg;            // 是否二次开发模板（不属于这两个分类的模板不参与矩阵）
        }

        private static int Main(string[] args)
        {
            string root = Path.Combine(Path.GetTempPath(), "FreePressProjectMgmtCheck", DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(root);
            Console.WriteLine("模板工地: " + root);
            Console.WriteLine();

            var expects = new List<Expect>
            {
                new Expect { Id = "cad.csharp.multi",     Name = "CAD .NET 插件",        ProjectFileExt = ".csproj",  MustFiles = new[] { ".csproj", ".cs", ".ps1" }, CadOrUg = true },
                new Expect { Id = "cad.arx.cpp.multi",    Name = "ObjectARX C++",        ProjectFileExt = ".vcxproj", MustFiles = new[] { ".cpp", ".def", ".vcxproj", ".ps1" }, CadOrUg = true },
                new Expect { Id = "cad.lsp",              Name = "AutoLISP + DCL",      ProjectFileExt = ".prj",     MustFiles = new[] { ".lsp", ".dcl", ".prj", ".ps1" }, CadOrUg = true },
                new Expect { Id = "cad.dcl",              Name = "DCL 对话框工程",       ProjectFileExt = ".prj",     MustFiles = new[] { ".dcl", ".lsp", ".prj" }, CadOrUg = true },
                new Expect { Id = "cad.opendcl",          Name = "OpenDCL 工程",         ProjectFileExt = ".prj",     MustFiles = new[] { ".lsp", ".prj", ".md" }, CadOrUg = true },
                new Expect { Id = "cad.fdcl",             Name = "FDCL 工程",            ProjectFileExt = ".prj",     MustFiles = new[] { ".fdcl", ".lsp", ".prj" }, CadOrUg = true },
                new Expect { Id = "ug.nxopen.csharp",     Name = "NXOpen C#",            ProjectFileExt = ".csproj",  MustFiles = new[] { ".csproj", ".cs", ".ps1" }, CadOrUg = true },
                new Expect { Id = "ug.nxopen.cpp",        Name = "NXOpen C++ (UFUN)",    ProjectFileExt = ".vcxproj", MustFiles = new[] { ".cpp", ".vcxproj", ".ps1" }, CadOrUg = true },
                new Expect { Id = "ug.grip",              Name = "GRIP / GRX",           ProjectFileExt = null,       MustFiles = new[] { ".grip", ".md", ".ps1" }, CadOrUg = true },
                new Expect { Id = "ug.blockstyler",       Name = "BlockStyler",          ProjectFileExt = ".csproj",  MustFiles = new[] { ".dlx", ".cs", ".csproj" }, CadOrUg = true },
            };

            // 0) 模板目录覆盖：矩阵里每个 id 都必须真实存在
            var actual = DevProjectTemplates.All.Select(t => t.Id).ToList();
            foreach (Expect e in expects)
            {
                if (!actual.Contains(e.Id))
                {
                    Fail(e.Id, "模板缺失");
                }
            }
            foreach (string extra in actual.Where(a => !expects.Any(e => e.Id == a)))
            {
                Note("发现矩阵外模板: " + extra);
            }

            // 1) 逐个模板真实创建
            foreach (Expect e in expects)
            {
                DevProjectTemplate template = DevProjectTemplates.Find(e.Id);
                if (template == null)
                {
                    continue;
                }
                string dir = null;
                List<string> files = null;
                try
                {
                    dir = DevProjectTemplates.Create(e.Id, root, "Pm" + e.Id.Replace('.', '_'), "2024", out files);
                }
                catch (Exception ex)
                {
                    Fail(e.Id, "创建异常: " + ex.Message);
                    continue;
                }

                // 2) 文件齐全且非空
                CheckFiles(e, dir, files);

                // 3) 工程文件合法
                string projectFile = files.FirstOrDefault(f => string.Equals(Path.GetExtension(f), e.ProjectFileExt, StringComparison.OrdinalIgnoreCase));
                if (e.ProjectFileExt != null && projectFile == null)
                {
                    Fail(e.Id, "没有生成工程文件 " + e.ProjectFileExt);
                }
                if (projectFile != null)
                {
                    ValidateProjectFile(e, projectFile);
                }

                // 3.5) FDCL 二进制/加密/内嵌 LSP：设计器产物必须能被运行时同款读取器读回
                if (e.Id == "cad.fdcl")
                {
                    ValidateFdclPackaging(e.Id, files.FirstOrDefault(f => f.EndsWith(".fdcl", StringComparison.OrdinalIgnoreCase)));
                }

                // 4) 工程识别 + 建树
                ValidateDetectAndTree(e, dir, projectFile);

                // 4.5) 工程引用编辑：加文件 -> 改名 -> 移除，工程树必须跟着变
                ValidateSmartManagement(e, dir, projectFile);

                // 5) 构建脚本语法
                foreach (string ps1 in files.Where(f => f.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase)))
                {
                    ValidatePowerShell(e.Id, ps1);
                }

                // 6) 真编译：有对应 SDK 的必须编过；本机没有 SDK 的记 skip
                ValidateBuild(e, dir, projectFile);

                // 7) 多版本构建计划（只验算，不重复编译）
                if (e.Id == "cad.csharp.multi")
                {
                    ValidateCadMultiVersionPlan(projectFile);
                }

                Console.WriteLine(string.Format("[{0,-22}] {1,-24} 文件 {2} 个 -> {3}",
                    e.Id, e.Name, files.Count, Path.GetFileName(dir)));
            }

            Console.WriteLine();
            foreach (string line in Report)
            {
                Console.WriteLine(line);
            }
            Console.WriteLine();
            Console.WriteLine(_failed == 0 ? "PROJECT-MGMT: ALL PASSED" : "PROJECT-MGMT: " + _failed + " FAILED");
            return _failed;
        }

        private static void CheckFiles(Expect e, string dir, List<string> files)
        {
            if (files == null || files.Count == 0)
            {
                Fail(e.Id, "没有生成任何文件");
                return;
            }
            foreach (string ext in e.MustFiles)
            {
                string hit = files.FirstOrDefault(f => f.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
                if (hit == null)
                {
                    Fail(e.Id, "缺少 " + ext + " 文件");
                    continue;
                }
                if (new FileInfo(hit).Length == 0)
                {
                    Fail(e.Id, Path.GetFileName(hit) + " 是空文件");
                }
                if (string.Equals(ext, ".fdcl", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var doc = FreePressIde.Fdcl.FdclSerializer.Load(hit);
                        if (doc == null || doc.Dialogs.Count == 0)
                        {
                            Fail(e.Id, Path.GetFileName(hit) + " 解析不出任何对话框");
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(e.Id, Path.GetFileName(hit) + " 不是合法 FDCL: " + ex.Message);
                    }
                }
                if (string.Equals(ext, ".dcl", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        var doc = FreePressIde.Dcl.DclParser.Parse(File.ReadAllText(hit));
                        if (doc == null || doc.Dialogs.Count == 0)
                        {
                            Fail(e.Id, Path.GetFileName(hit) + " 解析不出任何 DCL 对话框");
                        }
                    }
                    catch (Exception ex)
                    {
                        Fail(e.Id, Path.GetFileName(hit) + " 不是合法 DCL: " + ex.Message);
                    }
                }
            }
            // 不允许出现 0 字节文件
            foreach (string f in files.Where(f => new FileInfo(f).Length == 0))
            {
                Fail(e.Id, "生成空文件: " + Path.GetFileName(f));
            }
        }

        private static void ValidateProjectFile(Expect e, string projectFile)
        {
            string ext = Path.GetExtension(projectFile).ToLowerInvariant();
            if (ext == ".csproj" || ext == ".vcxproj" || ext == ".dlx")
            {
                XDocument doc;
                try
                {
                    doc = XDocument.Load(projectFile);
                }
                catch (Exception ex)
                {
                    Fail(e.Id, Path.GetFileName(projectFile) + " 不是合法 XML: " + ex.Message);
                    return;
                }
                if (ext == ".csproj")
                {
                    string text = File.ReadAllText(projectFile);
                    if (!text.Contains("<TargetFramework>") && !text.Contains("<TargetFrameworks>"))
                    {
                        Fail(e.Id, "csproj 没有 TargetFramework");
                    }
                    if (!text.Contains("<OutputType>"))
                    {
                        Fail(e.Id, "csproj 没有 OutputType");
                    }
                    if (e.Id.StartsWith("cad.", StringComparison.Ordinal) && !text.Contains("AcMgd"))
                    {
                        Fail(e.Id, "CAD csproj 没有 AcMgd 引用");
                    }
                    if (e.Id.StartsWith("ug.", StringComparison.Ordinal) && !text.Contains("NXOpen"))
                    {
                        Fail(e.Id, "UG csproj 没有 NXOpen 引用");
                    }
                }
                if (ext == ".vcxproj")
                {
                    string text = File.ReadAllText(projectFile);
                    if (text.Contains("$(VCToolsPath)"))
                    {
                        Fail(e.Id, "vcxproj 使用了不存在的 $(VCToolsPath)，MSBuild 会 MSB4019；应为 $(VCTargetsPath)");
                    }
                    if (!text.Contains("Microsoft.Cpp.Default.props") && !text.Contains("Microsoft.Cpp.default.props"))
                    {
                        Fail(e.Id, "vcxproj 没有导入 Microsoft.Cpp.Default.props");
                    }
                    if (!text.Contains("Microsoft.Cpp.targets"))
                    {
                        Fail(e.Id, "vcxproj 没有导入 Microsoft.Cpp.targets");
                    }
                    if (!text.Contains("<ClCompile Include="))
                    {
                        Fail(e.Id, "vcxproj 没有 ClCompile 源文件条目");
                    }
                    if (!text.Contains("x64"))
                    {
                        Fail(e.Id, "vcxproj 没有 x64 平台配置");
                    }
                }
            }
            else if (ext == ".prj")
            {
                string error;
                IdeProjectInfo info = IdeProjectInfo.Detect(projectFile, out error);
                if (info == null)
                {
                    Fail(e.Id, ".prj 识别失败: " + error);
                    return;
                }
                if (info.Kind != ProjectKind.Lisp && info.Kind != ProjectKind.Mixed)
                {
                    Fail(e.Id, ".prj 识别成 " + info.Kind + "，应为 Lisp");
                }
                if (info.LispFiles.Count == 0)
                {
                    Fail(e.Id, ".prj 没有解析出任何 LISP 文件（生成的项目文件本身有问题）");
                }
            }
        }

        private static void ValidateDetectAndTree(Expect e, string dir, string projectFile)
        {
            string error;
            IdeProjectInfo folderInfo = IdeProjectInfo.Detect(dir, out error);
            if (folderInfo == null)
            {
                Fail(e.Id, "目录识别失败: " + error);
            }
            else
            {
                Note(e.Id + " 目录识别: " + folderInfo.Kind + " / " + folderInfo.Flavor + " / 文件 " + folderInfo.LispFiles.Count);
                if (e.ProjectFileExt == ".prj" && !folderInfo.HasLisp)
                {
                    Fail(e.Id, "含 .prj 的目录没有识别成 LISP 工程，而是 " + folderInfo.Kind);
                }
                if ((e.Id == "ug.grip" || e.Id == "ug.blockstyler") && folderInfo.Kind == ProjectKind.Lisp && folderInfo.LispFiles.Count == 0)
                {
                    Fail(e.Id, "目录被识别成空的 AutoLISP 工程（工程类型判定缺失）");
                }
                if (e.Id == "ug.grip" && folderInfo.Kind != ProjectKind.Other)
                {
                    Fail(e.Id, "GRIP 目录应为 Other，实际 " + folderInfo.Kind + " / " + folderInfo.Flavor);
                }
            }

            ProjectNode tree = ProjectLoader.Open(string.IsNullOrEmpty(projectFile) ? dir : projectFile, out error);
            if (tree == null)
            {
                Fail(e.Id, "建树失败: " + error);
                return;
            }
            List<string> leaves = Flatten(tree).Where(n => !n.IsFolder).Select(n => n.Name ?? string.Empty).ToList();
            if (leaves.Count == 0)
            {
                Fail(e.Id, "工程树没有任何文件节点");
                return;
            }
            foreach (string ext in e.MustFiles)
            {
                if (!leaves.Any(n => n.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
                {
                    Fail(e.Id, "工程树里看不到 " + ext + " 文件");
                }
            }
        }

        /// <summary>
        /// 工程文件管理智能化回归：不是只看模板生成得对不对，而是模拟开发者日常动作——
        /// 新增文件、重命名文件、删除文件，工程文件(.prj/.csproj/.vcxproj)与工程树都要同步，
        /// 并且任何一步都不能把工程弄成“引用了不存在的文件”。
        /// </summary>
        private static void ValidateSmartManagement(Expect e, string dir, string projectFile)
        {
            if (string.IsNullOrEmpty(projectFile))
            {
                return;
            }

            string ext = Path.GetExtension(projectFile).ToLowerInvariant();
            bool lisp = ext == ".prj" || ext == ".fplisp";
            string newFile = Path.Combine(dir, lisp ? "PmAdded.lsp" : "PmAdded.cs");
            try
            {
                File.WriteAllText(newFile, lisp ? "; added by regression" : "namespace Pm { internal class PmAdded { } }");
                ProjectEditResult add = ProjectFileEditor.AddFiles(projectFile, new[] { newFile });
                if (lisp)
                {
                    if (!add.Changed || !File.ReadAllText(projectFile).Contains("PmAdded.lsp"))
                    {
                        Fail(e.Id, "新增文件没有写进 .prj：" + add.Message);
                    }
                    ProjectNode tree = ProjectLoader.Open(projectFile, out _);
                    if (tree == null || !Flatten(tree).Any(n => n.Name == "PmAdded.lsp"))
                    {
                        Fail(e.Id, "新增的 .lsp 没有出现在工程树里");
                    }
                }
                else if (!add.Changed && !add.Message.Contains("自动包含"))
                {
                    Fail(e.Id, "新增文件既没写进工程也没说明自动包含：" + add.Message);
                }

                // 重命名一个真实存在的源文件，工程文件里的引用必须跟着改
                string source = Directory.GetFiles(dir, lisp ? "*.lsp" : (ext == ".vcxproj" ? "*.cpp" : "*.cs"), SearchOption.AllDirectories)
                    .FirstOrDefault(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")
                                         && !string.Equals(Path.GetFileName(f), "PmAdded.cs", StringComparison.OrdinalIgnoreCase)
                                         && !string.Equals(Path.GetFileName(f), "PmAdded.lsp", StringComparison.OrdinalIgnoreCase));
                if (source == null)
                {
                    Fail(e.Id, "找不到可重命名的源文件");
                    return;
                }
                if (!lisp)
                {
                    // SDK 风格 csproj 是隐式包含，改名不需要改工程文件；老式才需要
                    string text = File.ReadAllText(projectFile);
                    bool implicitInclude = text.Contains("Sdk=\"Microsoft.NET.Sdk\"") || text.Contains("EnableDefaultCompileItems");
                    if (implicitInclude)
                    {
                        Note(e.Id + " 引用编辑: SDK 隐式包含，改名无需改工程文件（符合预期）");
                        return;
                    }
                }
                string renamed = Path.Combine(Path.GetDirectoryName(source),
                    Path.GetFileNameWithoutExtension(source) + "_ren" + Path.GetExtension(source));
                File.Move(source, renamed);
                ProjectEditResult move = ProjectFileEditor.ReplacePath(projectFile, source, renamed);
                if (!move.Changed)
                {
                    Fail(e.Id, "重命名后工程文件没有同步：" + move.Message);
                }
                else
                {
                    string text = File.ReadAllText(projectFile);
                    if (text.Contains(Path.GetFileName(source)) && !text.Contains(Path.GetFileName(renamed)))
                    {
                        Fail(e.Id, "工程文件里仍是旧文件名 " + Path.GetFileName(source));
                    }
                    IdeProjectInfo info = IdeProjectInfo.Detect(projectFile, out string err);
                    if (info == null)
                    {
                        Fail(e.Id, "重命名后工程识别失败: " + err);
                    }
                }
                // 还原，避免影响后面的真编译
                File.Move(renamed, source);
                ProjectFileEditor.ReplacePath(projectFile, renamed, source);

                // 工程体检：不允许出现失效引用
                List<PreflightIssue> issues = ProjectPreflight.Check(projectFile);
                if (issues.Any(i => i.Code == "REFS"))
                {
                    Fail(e.Id, "工程体检报失效引用：" + string.Join("; ", issues.Where(i => i.Code == "REFS").Select(i => i.Detail)));
                }
            }
            catch (Exception ex)
            {
                Fail(e.Id, "引用编辑回归异常: " + ex.Message);
            }
        }

        private static void ValidateFdclPackaging(string id, string fdclPath)
        {
            if (string.IsNullOrEmpty(fdclPath) || !File.Exists(fdclPath))
            {
                Fail(id, "没有 .fdcl 文件，无法验证二进制打包");
                return;
            }
            try
            {
                FreePressIde.Fdcl.FdclDocument doc = FreePressIde.Fdcl.FdclSerializer.Load(fdclPath);
                if (doc.Dialogs.Count == 0)
                {
                    Fail(id, "读取 .fdcl 得到 0 个对话框");
                    return;
                }
                string json = FreePressIde.Fdcl.FdclSerializer.Serialize(doc);
                byte[] plain = FreePressIde.Fdcl.FdclBinary.Compile(json, string.Empty, true);
                byte[] encrypted = FreePressIde.Fdcl.FdclBinary.Compile(json, "pw", true);
                string text, error;
                if (!FreePressIde.Fdcl.FdclBinary.TryRead(plain, string.Empty, out text, out error))
                {
                    Fail(id, "压缩包读取失败: " + error);
                    return;
                }
                if (!FreePressIde.Fdcl.FdclBinary.TryRead(encrypted, "pw", out text, out error))
                {
                    Fail(id, "加密包读取失败: " + error);
                    return;
                }
                string badText;
                if (FreePressIde.Fdcl.FdclBinary.TryRead(encrypted, "wrong", out badText, out error))
                {
                    Fail(id, "错误密码居然解开了加密包");
                    return;
                }
                FreePressIde.Fdcl.FdclDocument decoded = FreePressIde.Fdcl.FdclJsonReader.Parse(text);
                if (decoded.Dialogs.Count != doc.Dialogs.Count)
                {
                    Fail(id, "二进制读回的对话框数量不一致（原 " + doc.Dialogs.Count + "，读回 " + decoded.Dialogs.Count
                        + "，JSON " + text.Length + " 字符）");
                    return;
                }
                FreePressIde.Fdcl.FdclEmbedResult embed = FreePressIde.Fdcl.FdclLispEmbedder.Embed(
                    encrypted, "PmFdcl", "pm", decoded.Dialogs[0].Name, "pw");
                string base64 = FreePressIde.Fdcl.FdclLispEmbedder.ExtractBase64(embed.Code);
                if (!Convert.FromBase64String(base64).SequenceEqual(encrypted))
                {
                    Fail(id, "内嵌 LSP 的 base64 与二进制不一致");
                    return;
                }
                Note(id + " 打包: 压缩/加密往返 " + doc.Dialogs.Count + " 个对话框，内嵌 LSP base64 一致");
            }
            catch (Exception ex)
            {
                Fail(id, "FDCL 打包验证异常: " + ex);
            }
        }

        /// <summary>多版本构建计划：属性里勾了 2 个版本，就必须展开成 2 条带 -p:AcadVersion 的命令。</summary>
        private static void ValidateCadMultiVersionPlan(string csproj)
        {
            if (string.IsNullOrEmpty(csproj) || !File.Exists(csproj))
            {
                return;
            }
            var props = new ProjectProperties();
            props.CadTargets.Add(new CadVersionTarget { CadVersion = "2015", IsEnabled = true });
            props.CadTargets.Add(new CadVersionTarget { CadVersion = "2016", IsEnabled = true });
            props.CadTargets.Add(new CadVersionTarget { CadVersion = "2026", IsEnabled = false });
            List<CadBuildStep> steps = CadBuildPlanner.Plan(csproj, props);
            if (steps.Count != 2)
            {
                Fail("cad.multi-version", "启用 2 个版本却展开了 " + steps.Count + " 条构建");
                return;
            }
            if (!steps[0].Arguments.Contains("AcadVersion=2015") || !steps[1].Arguments.Contains("AcadVersion=2016"))
            {
                Fail("cad.multi-version", "构建参数没有带版本号: " + steps[0].Arguments + " | " + steps[1].Arguments);
                return;
            }
            Note("多版本计划: 2015/2016 各一条 dotnet build，2026 被忽略（SDK 可用性: "
                 + string.Join(", ", steps.Select(s => s.Version + "=" + (s.SdkAvailable ? "有" : "缺")) ) + "）");
        }

        private static IEnumerable<ProjectNode> Flatten(ProjectNode node)
        {
            yield return node;
            foreach (ProjectNode child in node.Children)
            {
                foreach (ProjectNode n in Flatten(child))
                {
                    yield return n;
                }
            }
        }

        private static void ValidateBuild(Expect e, string dir, string projectFile)
        {
            try
            {
                if (e.Id == "cad.csharp.multi" || e.Id == "cad.arx.cpp.multi")
                {
                    BuildCad(e, dir, projectFile);
                }
                else if (e.Id.StartsWith("ug.", StringComparison.Ordinal))
                {
                    BuildUg(e, dir, projectFile);
                }
            }
            catch (Exception ex)
            {
                Fail(e.Id, "构建校验异常: " + ex.Message);
            }
        }

        private static void BuildCad(Expect e, string dir, string projectFile)
        {
            string sdk = FindArxSdk(out int year);
            if (sdk == null)
            {
                Note(e.Id + " 构建: 本机没有 ObjectARX SDK，跳过");
                return;
            }
            if (e.ProjectFileExt == ".csproj")
            {
                string arguments = "build \"" + projectFile + "\" -c Release --nologo -p:AcadSdkRoot=\"" + sdk + "\" -p:AcadVersion=" + year;
                ProcessResult r = Run("dotnet", arguments, 240000);
                if (r.ExitCode != 0)
                {
                    Fail(e.Id, "CAD C# 编译失败（SDK " + year + "）:\n" + Tail(r.Output));
                    return;
                }
                string dll = Path.Combine(Path.GetDirectoryName(projectFile), "bin", "Release", year.ToString(), Path.GetFileNameWithoutExtension(projectFile) + ".dll");
                if (!File.Exists(dll))
                {
                    Fail(e.Id, "编译成功但没有产物: " + dll);
                    return;
                }
                Note(e.Id + " 构建: 通过（ObjectARX " + year + "）");
                return;
            }

            // ARX C++：需要 ac1st<ver>.lib（AcRxClass/acrxSysRegistry）与 accore.lib，缺一个都链接不过
            string libDir = Path.Combine(sdk, "lib-x64");
            string ver = LibVersionOf(year);
            string[] libs = { "rxapi.lib", "ac1st" + ver + ".lib", "acdb" + ver + ".lib", "acge" + ver + ".lib", "acgiapi.lib", "accore.lib" };
            string missing = libs.FirstOrDefault(l => !File.Exists(Path.Combine(libDir, l)));
            if (missing != null)
            {
                Note(e.Id + " 构建: " + sdk + " 缺少 " + missing + "，跳过链接校验");
                return;
            }
            string msbuild = FindMSBuild();
            if (msbuild == null)
            {
                Note(e.Id + " 构建: 没有 MSBuild，跳过");
                return;
            }
            var env = new Dictionary<string, string> { { "AcadLibNames", string.Join(";", libs) } };
            ProcessResult b = Run(msbuild, "\"" + projectFile + "\" /p:Configuration=Release /p:Platform=x64 /p:AcadSdkRoot=\"" + sdk + "\" /v:m /nologo", 300000, env);
            if (b.ExitCode != 0)
            {
                Fail(e.Id, "ARX 编译/链接失败（SDK " + year + "）:\n" + Tail(b.Output));
                return;
            }
            string arx = Path.Combine(Path.GetDirectoryName(projectFile), "x64", "Release", Path.GetFileNameWithoutExtension(projectFile) + ".arx");
            if (!File.Exists(arx))
            {
                Fail(e.Id, "编译成功但没有 .arx 产物: " + arx);
                return;
            }
            Note(e.Id + " 构建: 通过（ObjectARX " + year + "，产出 " + new FileInfo(arx).Length + " 字节 .arx）");
        }

        private static void BuildUg(Expect e, string dir, string projectFile)
        {
            if (string.IsNullOrEmpty(projectFile))
            {
                Note(e.Id + " 构建: 模板没有 .csproj/.vcxproj（GRIP 由 gripnc 编译），跳过");
                return;
            }
            string root = FindNxRoot(out string managed);
            if (root == null)
            {
                Note(e.Id + " 构建: 本机没有 NX（含 NXOpen.dll），跳过");
                return;
            }
            if (e.Id == "ug.nxopen.cpp")
            {
                if (!File.Exists(Path.Combine(root, "UGOPEN", "uf.h")))
                {
                    Note(e.Id + " 构建: " + root + " 未安装 NXOpen C++ 开发包（UGOPEN\\uf.h），跳过");
                    return;
                }
                string msbuild = FindMSBuild();
                if (msbuild == null) { Note(e.Id + " 构建: 没有 MSBuild，跳过"); return; }
                ProcessResult b = Run(msbuild, "\"" + projectFile + "\" /p:Configuration=Release /p:Platform=x64 /p:UgRoot=\"" + root + "\" /v:m /nologo", 300000);
                if (b.ExitCode != 0) { Fail(e.Id, "NXOpen C++ 编译失败:\n" + Tail(b.Output)); return; }
                Note(e.Id + " 构建: 通过（" + root + "）");
                return;
            }
            if (e.Id == "ug.blockstyler" && !HasBlockStylerApi(managed))
            {
                Note(e.Id + " 构建: 本机 NX 未带 BlockStyler .NET API（NXOpenUI.dll 无 StringBlock），跳过");
                return;
            }
            ProcessResult r = Run("dotnet", "build \"" + projectFile + "\" -c Release --nologo -p:UgRoot=\"" + root + "\" -p:NxManagedDir=\"" + managed + "\"", 240000);
            if (r.ExitCode != 0)
            {
                Fail(e.Id, "NXOpen 编译失败（" + root + "）:\n" + Tail(r.Output));
                return;
            }
            Note(e.Id + " 构建: 通过（" + root + "）");
        }

        private static bool HasBlockStylerApi(string managed)
        {
            string ui = Path.Combine(managed, "NXOpenUI.dll");
            if (!File.Exists(ui)) return false;
            string text = Encoding.ASCII.GetString(File.ReadAllBytes(ui));
            return text.Contains("StringBlock") && text.Contains("BlockStyler");
        }

        private static string FindArxSdk(out int year)
        {
            year = 0;
            string best = null;
            string[] dirs = Directory.Exists(@"D:\ObjectARX") ? Directory.GetDirectories(@"D:\ObjectARX") : Array.Empty<string>();
            foreach (string d in dirs)
            {
                string name = Path.GetFileName(d);
                int y;
                if (int.TryParse(new string(name.Where(char.IsDigit).ToArray()), out y) && y >= 2013 && File.Exists(Path.Combine(d, "inc", "AcMgd.dll")))
                {
                    if (y > year) { year = y; best = d; }
                }
            }
            return best;
        }

        private static string LibVersionOf(int year)
        {
            switch (year)
            {
                case 2013: return "19";
                case 2014: return "19";
                case 2015: return "20";
                case 2016: return "20";
                case 2017: return "21";
                case 2018: return "22";
                case 2019: return "23";
                case 2020: return "23";
                case 2021: return "24";
                case 2022: return "24";
                case 2023: return "24";
                case 2024: return "24";
                case 2025: return "25";
                default: return "25";
            }
        }

        private static string FindNxRoot(out string managed)
        {
            managed = null;
            string[] bases = { @"C:\Program Files\Siemens", @"C:\Program Files\Siemens PLM Software", @"D:\Program Files\Siemens" };
            string best = null;
            foreach (string b in bases)
            {
                if (!Directory.Exists(b)) continue;
                foreach (string dir in Directory.GetDirectories(b))
                {
                    foreach (string sub in new[] { @"NXBIN\managed", @"UGII\managed", "UGOPEN" })
                    {
                        string p = Path.Combine(dir, sub);
                        if (File.Exists(Path.Combine(p, "NXOpen.dll")))
                        {
                            if (best == null || string.CompareOrdinal(dir, best) > 0)
                            {
                                best = dir;
                                managed = p;
                            }
                            break;
                        }
                    }
                }
            }
            return best;
        }

        private static string FindMSBuild()
        {
            string vswhere = @"C:\Program Files (x86)\Microsoft Visual Studio\Installer\vswhere.exe";
            if (File.Exists(vswhere))
            {
                ProcessResult r = Run(vswhere, "-latest -products * -requires Microsoft.Component.MSBuild -find \"MSBuild\\**\\Bin\\MSBuild.exe\"", 30000);
                string path = r.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path.Trim())) return path.Trim();
            }
            return null;
        }

        private sealed class ProcessResult
        {
            public int ExitCode;
            public string Output;
        }

        private static ProcessResult Run(string exe, string arguments, int timeoutMs, IDictionary<string, string> env = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            if (env != null)
            {
                foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
            }
            using (Process p = Process.Start(psi))
            {
                var sb = new StringBuilder();
                p.OutputDataReceived += (s, e2) => { if (e2.Data != null) sb.AppendLine(e2.Data); };
                p.ErrorDataReceived += (s, e2) => { if (e2.Data != null) sb.AppendLine(e2.Data); };
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(true); } catch { }
                    return new ProcessResult { ExitCode = -1, Output = sb + "\n(超时 " + timeoutMs + "ms)" };
                }
                p.WaitForExit();
                return new ProcessResult { ExitCode = p.ExitCode, Output = sb.ToString() };
            }
        }

        private static string Tail(string text)
        {
            string[] lines = (text ?? string.Empty).Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            return string.Join("\n", lines.Skip(Math.Max(0, lines.Length - 12)));
        }

        private static void ValidatePowerShell(string id, string script)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "pwsh",
                    Arguments = "-NoProfile -NonInteractive -Command \"$e=$null; [void][System.Management.Automation.Language.Parser]::ParseFile('" + script.Replace("'", "''") + "',[ref]$null,[ref]$e); if ($e -and $e.Count) { $e | ForEach-Object { $_.Message }; exit 1 }\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    p.WaitForExit(20000);
                    if (p.ExitCode != 0)
                    {
                        Fail(id, Path.GetFileName(script) + " PowerShell 语法错误: " + output.Trim());
                    }
                }
            }
            catch (Exception ex)
            {
                Fail(id, "无法调用 pwsh 校验 " + Path.GetFileName(script) + ": " + ex.Message);
            }
        }

        private static void Note(string text)
        {
            Report.Add("       " + text);
        }

        private static void Fail(string id, string message)
        {
            _failed++;
            Report.Add("[FAIL] " + id + " -> " + message);
            Console.WriteLine("[FAIL] " + id + " -> " + message);
        }
    }
}
