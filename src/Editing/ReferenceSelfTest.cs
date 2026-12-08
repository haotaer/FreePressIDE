using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FreePressIde.Editing
{
    /// <summary>
    /// `--reftest`：验证 Roslyn 的引用装配是真的"按工程装"，而不是靠宿主恰好加载了什么。
    ///
    /// 以前 C# 编辑器对 Autodesk.* / NXOpen.* 全报 CS0246（实测），
    /// 这个回归把那条结论固化成可复跑的证据：造一个临时工程 → 引用 AutoCAD 托管程序集 →
    /// 检查同样的代码不再报"找不到类型或命名空间"。
    /// </summary>
    public static class ReferenceSelfTest
    {
        private const string CadSample = @"using System;
using Autodesk.AutoCAD.ApplicationServices;
using Autodesk.AutoCAD.DatabaseServices;
using Autodesk.AutoCAD.EditorInput;
using Autodesk.AutoCAD.Runtime;

namespace CadPlugin
{
    public class Commands
    {
        [CommandMethod(""FPTEST"")]
        public void Run()
        {
            Document doc = Application.DocumentManager.MdiActiveDocument;
            Editor ed = doc.Editor;
            using (Transaction tr = doc.Database.TransactionManager.StartTransaction())
            {
                ed.WriteMessage(""\nFreePress"");
                tr.Commit();
            }
        }
    }
}
";

        private const string NxSample = @"using System;
using NXOpen;
using NXOpen.UF;

namespace NxPlugin
{
    public class Entry
    {
        public static void Main(string[] args)
        {
            Session session = Session.GetSession();
            UFSession uf = UFSession.GetUFSession();
            Part work = session.Parts.Work;
        }
    }
}
";

        public static int Run(string logPath)
        {
            var log = new StringBuilder();
            int fail = 0;
            Action<bool, string> check = (ok, text) =>
            {
                if (!ok) { fail++; }
                log.AppendLine((ok ? "[PASS] " : "[FAIL] ") + text);
            };

            log.AppendLine("REFTEST  Roslyn 引用装配");
            log.AppendLine("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            log.AppendLine("TPA 核心库: " + RoslynReferences.Core.Count + " 个");
            log.AppendLine(new string('-', 62));

            check(RoslynReferences.Core.Count > 50, "核心库引用 " + RoslynReferences.Core.Count + " 个（期望 > 50）");

            // ---- 1. 裸片段（无工程）只该有核心库 ----
            try
            {
                List<CompileIssue> bare = RoslynDiagnostics.GetDiagnostics("class A { void M() { var x = 1; } }");
                int bareErrors = bare.Count(i => i.Severity == DiagnosticSeverity.Error);
                check(bareErrors == 0, "无工程片段编译错误 " + bareErrors + " 条");
            }
            catch (Exception ex)
            {
                check(false, "无工程片段抛异常: " + ex.Message);
            }

            // ---- 2. CAD 程序集 + 临时工程 ----
            List<Microsoft.CodeAnalysis.MetadataReference> cad = RoslynReferences.CadAssemblies();
            if (cad.Count == 0)
            {
                log.AppendLine("[SKIP] 本机没找到 AutoCAD 托管程序集（AcMgd/AcDbMgd），跳过 CAD 用例");
            }
            else
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "freepress_reftest_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tempDir);
                    string acMgd = CadHostPath("AcMgd.dll", cad);
                    string projectFile = Path.Combine(tempDir, "CadPlugin.csproj");
                    File.WriteAllText(projectFile,
                        "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <TargetFramework>net48</TargetFramework>\r\n  </PropertyGroup>\r\n  <ItemGroup>\r\n" +
                        "    <Reference Include=\"AcMgd\">\r\n      <HintPath>" + acMgd + "</HintPath>\r\n    </Reference>\r\n  </ItemGroup>\r\n</Project>\r\n",
                        new UTF8Encoding(false));
                    string codeFile = Path.Combine(tempDir, "Commands.cs");
                    File.WriteAllText(codeFile, CadSample, new UTF8Encoding(false));

                    List<CompileIssue> issues = RoslynDiagnostics.GetDiagnostics(CadSample, codeFile);
                    int unresolved = issues.Count(i => i.Severity == DiagnosticSeverity.Error &&
                        (i.Message.IndexOf("Autodesk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         i.Id == "CS0246" || i.Id == "CS0234"));
                    check(unresolved == 0, "CAD 代码（工程引用 AcMgd）未解析符号 " + unresolved + " 条");
                    check(issues.Count(i => i.Severity == DiagnosticSeverity.Error) == 0,
                        "CAD 代码编译错误 " + issues.Count(i => i.Severity == DiagnosticSeverity.Error) + " 条");
                    log.AppendLine("       " + RoslynReferences.Describe(codeFile));
                }
                catch (Exception ex)
                {
                    check(false, "CAD 用例抛异常: " + ex.Message);
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            }

            // ---- 3. NX 程序集 ----
            List<Microsoft.CodeAnalysis.MetadataReference> nx = RoslynReferences.NxAssemblies();
            if (nx.Count == 0)
            {
                log.AppendLine("[SKIP] 本机没找到 NXOpen（UGII_BASE_DIR / Program Files\\Siemens\\NX*），跳过 NX 用例");
            }
            else
            {
                string tempDir = Path.Combine(Path.GetTempPath(), "freepress_reftest_nx_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tempDir);
                    string projectFile = Path.Combine(tempDir, "NxPlugin.csproj");
                    var refs = new StringBuilder();
                    foreach (Microsoft.CodeAnalysis.MetadataReference r in nx)
                    {
                        var portable = r as Microsoft.CodeAnalysis.PortableExecutableReference;
                        if (portable == null || portable.FilePath == null)
                        {
                            continue;
                        }
                        string name = Path.GetFileNameWithoutExtension(portable.FilePath);
                        refs.Append("    <Reference Include=\"").Append(name).Append("\">\r\n      <HintPath>")
                            .Append(portable.FilePath).Append("</HintPath>\r\n    </Reference>\r\n");
                    }
                    File.WriteAllText(projectFile,
                        "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n  <PropertyGroup>\r\n    <TargetFramework>net48</TargetFramework>\r\n  </PropertyGroup>\r\n  <ItemGroup>\r\n" +
                        refs + "  </ItemGroup>\r\n</Project>\r\n",
                        new UTF8Encoding(false));
                    string codeFile = Path.Combine(tempDir, "Entry.cs");
                    File.WriteAllText(codeFile, NxSample, new UTF8Encoding(false));
                    List<CompileIssue> issues = RoslynDiagnostics.GetDiagnostics(NxSample, codeFile);
                    int unresolved = issues.Count(i => i.Severity == DiagnosticSeverity.Error &&
                        (i.Message.IndexOf("NXOpen", StringComparison.OrdinalIgnoreCase) >= 0 ||
                         i.Id == "CS0246" || i.Id == "CS0234"));
                    check(unresolved == 0, "NX 代码（工程引用 NXOpen.*）未解析符号 " + unresolved + " 条");
                    check(issues.Count(i => i.Severity == DiagnosticSeverity.Error) == 0,
                        "NX 代码编译错误 " + issues.Count(i => i.Severity == DiagnosticSeverity.Error) + " 条");
                    log.AppendLine("       " + RoslynReferences.Describe(codeFile));
                }
                catch (Exception ex)
                {
                    check(false, "NX 用例抛异常: " + ex.Message);
                }
                finally
                {
                    try { Directory.Delete(tempDir, true); } catch { }
                }
            }

            log.AppendLine(new string('-', 62));
            log.AppendLine(fail == 0 ? "REFTEST: ALL PASSED" : "REFTEST: " + fail + " 项失败");
            try
            {
                File.WriteAllText(logPath, log.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
            Console.WriteLine(log.ToString());
            return fail;
        }

        private static string CadHostPath(string fileName, IEnumerable<Microsoft.CodeAnalysis.MetadataReference> references)
        {
            foreach (Microsoft.CodeAnalysis.MetadataReference reference in references)
            {
                var portable = reference as Microsoft.CodeAnalysis.PortableExecutableReference;
                if (portable != null && portable.FilePath != null &&
                    string.Equals(Path.GetFileName(portable.FilePath), fileName, StringComparison.OrdinalIgnoreCase))
                {
                    return portable.FilePath;
                }
            }
            return string.Empty;
        }
    }
}
