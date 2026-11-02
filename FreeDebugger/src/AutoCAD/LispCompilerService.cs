using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using FreePress.LispDebugger.Core;

namespace FreePress.LispDebugger.AutoCAD
{
    /// <summary>
    /// 使用 AutoCAD 自带的 vlisp-compile 把 .lsp 编译成 .fas，无需外部编译器。
    /// 必须在命令上下文中调用（acedInvoke 可用时）。
    /// </summary>
    public static class LispCompilerService
    {
        /// <summary>默认输出路径：同目录下同名 .fas。</summary>
        public static string GetDefaultOutputPath(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return string.Empty;
            }

            try
            {
                string directory = Path.GetDirectoryName(sourcePath) ?? string.Empty;
                string name = Path.GetFileNameWithoutExtension(sourcePath);
                return Path.Combine(directory, name + ".fas");
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        public static LispCompileResult Compile(string sourcePath, string outputPath)
        {
            LispCompileResult result = new LispCompileResult
            {
                SourcePath = sourcePath ?? string.Empty,
                OutputPath = outputPath ?? string.Empty
            };

            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                result.FriendlyMessage = "源文件不存在：" + sourcePath;
                return result;
            }

            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = GetDefaultOutputPath(sourcePath);
                result.OutputPath = outputPath;
            }

            if (string.IsNullOrEmpty(outputPath))
            {
                result.FriendlyMessage = "无法确定输出路径。";
                return result;
            }

            if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(outputPath),
                StringComparison.OrdinalIgnoreCase))
            {
                result.FriendlyMessage = "输出文件不能与源文件相同。";
                return result;
            }

            if (!AcedInvoker.IsAvailable)
            {
                result.FriendlyMessage = "无法调用 AutoLISP：" + AcedInvoker.UnavailableReason;
                return result;
            }

            try
            {
                string directory = Path.GetDirectoryName(outputPath);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            catch (Exception ex)
            {
                result.FriendlyMessage = "创建输出目录失败：" + ex.Message;
                return result;
            }

            bool existedBefore = File.Exists(outputPath);
            long previousSize = existedBefore ? new FileInfo(outputPath).Length : -1;

            Stopwatch stopwatch = Stopwatch.StartNew();
            string response;
            try
            {
                // vlisp-compile 的 'st 模式 = 标准编译（生成可被 load 的 .fas）。
                string code = "(progn (vl-load-com) (vlisp-compile 'st "
                    + AcedInvoker.ToLispString(sourcePath) + " "
                    + AcedInvoker.ToLispString(outputPath) + "))";
                response = AcedInvoker.EvalCatch(code);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                result.ElapsedMs = stopwatch.ElapsedMilliseconds;
                result.RawMessage = ex.Message;
                result.FriendlyMessage = "调用 vlisp-compile 失败：" + ex.Message;
                return result;
            }
            finally
            {
                stopwatch.Stop();
                result.ElapsedMs = stopwatch.ElapsedMilliseconds;
            }

            result.RawMessage = response ?? string.Empty;
            bool ok = response != null && response.StartsWith("OK|", StringComparison.Ordinal);
            string payload = ok ? response.Substring(3) : (response ?? string.Empty);

            if (!ok)
            {
                result.Success = false;
                result.FriendlyMessage = "vlisp-compile 返回错误：" + payload;
                return result;
            }

            bool created = File.Exists(outputPath);
            result.OutputCreated = created;
            result.OutputSize = created ? new FileInfo(outputPath).Length : 0;

            if (!created)
            {
                result.Success = false;
                result.FriendlyMessage = "vlisp-compile 已执行，但没有生成输出文件。返回值：" + payload;
                return result;
            }

            if (existedBefore && previousSize == result.OutputSize)
            {
                result.Success = false;
                result.FriendlyMessage = "输出文件没有被更新（大小与编译前相同），编译可能失败。返回值：" + payload;
                return result;
            }

            result.Success = true;
            result.FriendlyMessage = "编译完成。";
            return result;
        }

        /// <summary>VLX 默认输出路径：同目录下同名 .vlx。</summary>
        public static string GetDefaultVlxOutputPath(string sourcePath)
        {
            if (string.IsNullOrEmpty(sourcePath))
            {
                return string.Empty;
            }

            try
            {
                string directory = Path.GetDirectoryName(sourcePath) ?? string.Empty;
                string name = Path.GetFileNameWithoutExtension(sourcePath);
                return Path.Combine(directory, name + ".vlx");
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }

        /// <summary>
        /// 把 LSP 编译并打包成 VLX（Visual LISP 应用程序）。
        /// 做法：生成标准 .prj 工程文件，再调用 (vlisp-compile 'vl prj vlx)。
        /// 必须在命令上下文中调用。
        /// </summary>
        public static LispCompileResult CompileVlx(string sourcePath, string outputPath)
        {
            LispCompileResult result = new LispCompileResult
            {
                SourcePath = sourcePath ?? string.Empty,
                OutputPath = outputPath ?? string.Empty
            };

            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
            {
                result.FriendlyMessage = "源文件不存在：" + sourcePath;
                return result;
            }

            if (string.IsNullOrEmpty(outputPath))
            {
                outputPath = GetDefaultVlxOutputPath(sourcePath);
                result.OutputPath = outputPath;
            }

            if (string.IsNullOrEmpty(outputPath))
            {
                result.FriendlyMessage = "无法确定 VLX 输出路径。";
                return result;
            }

            if (!AcedInvoker.IsAvailable)
            {
                result.FriendlyMessage = "无法调用 AutoLISP：" + AcedInvoker.UnavailableReason;
                return result;
            }

            string tempDirectory;
            string projectPath;
            try
            {
                string outputDirectory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
                if (!string.IsNullOrEmpty(outputDirectory) && !Directory.Exists(outputDirectory))
                {
                    Directory.CreateDirectory(outputDirectory);
                }

                tempDirectory = Path.Combine(Path.GetTempPath(),
                    "FreeLispVlx_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(tempDirectory);
                projectPath = Path.Combine(tempDirectory, "project.prj");

                WriteProjectFile(projectPath, sourcePath, tempDirectory);
            }
            catch (Exception ex)
            {
                result.FriendlyMessage = "准备 VLX 工程文件失败：" + ex.Message;
                return result;
            }

            bool existedBefore = File.Exists(outputPath);
            long previousSize = existedBefore ? new FileInfo(outputPath).Length : -1;

            Stopwatch stopwatch = Stopwatch.StartNew();
            string response;
            try
            {
                string code = "(progn (vl-load-com) (vlisp-compile 'vl "
                    + AcedInvoker.ToLispString(projectPath) + " "
                    + AcedInvoker.ToLispString(outputPath) + "))";
                response = AcedInvoker.EvalCatch(code);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                result.ElapsedMs = stopwatch.ElapsedMilliseconds;
                result.RawMessage = ex.Message;
                result.FriendlyMessage = "调用 vlisp-compile 'vl 失败：" + ex.Message;
                return result;
            }
            finally
            {
                stopwatch.Stop();
                result.ElapsedMs = stopwatch.ElapsedMilliseconds;
                CleanupDirectory(tempDirectory);
            }

            result.RawMessage = response ?? string.Empty;
            bool ok = response != null && response.StartsWith("OK|", StringComparison.Ordinal);
            string payload = ok ? response.Substring(3) : (response ?? string.Empty);

            if (!ok)
            {
                result.Success = false;
                result.FriendlyMessage = "VLX 编译返回错误：" + payload;
                return result;
            }

            bool created = File.Exists(outputPath);
            result.OutputCreated = created;
            result.OutputSize = created ? new FileInfo(outputPath).Length : 0;

            if (!created)
            {
                result.Success = false;
                result.FriendlyMessage = "VLX 编译已执行，但没有生成输出文件。返回值：" + payload;
                return result;
            }

            if (existedBefore && previousSize == result.OutputSize)
            {
                result.Success = false;
                result.FriendlyMessage = "VLX 输出文件没有被更新，编译可能失败。返回值：" + payload;
                return result;
            }

            result.Success = true;
            result.FriendlyMessage = "VLX 编译完成。";
            return result;
        }

        private static void WriteProjectFile(string projectPath, string sourcePath, string tempDirectory)
        {
            string baseName = Path.GetFileNameWithoutExtension(sourcePath);
            string sourceEntry = Path.ChangeExtension(Path.GetFullPath(sourcePath), null);
            sourceEntry = sourceEntry.Replace('\\', '/');

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(";;; VLisp project file [V2.0] " + baseName.ToUpperInvariant());
            sb.AppendLine(";;; AUTO-GENERATED by FreeLispDebugger - DO NOT EDIT MANUALLY");
            sb.AppendLine("(VLISP-PROJECT-LIST");
            sb.AppendLine("  :NAME");
            sb.AppendLine("  " + baseName.ToUpperInvariant());
            sb.AppendLine("  :OWN-LIST");
            sb.AppendLine("  (");
            sb.AppendLine("   \"" + sourceEntry + "\"");
            sb.AppendLine("  )");
            sb.AppendLine("  :FAS-DIRECTORY");
            sb.AppendLine("  \"" + EscapeLispPath(tempDirectory) + "\"");
            sb.AppendLine("  :TMP-DIRECTORY");
            sb.AppendLine("  \"" + EscapeLispPath(tempDirectory) + "\"");
            sb.AppendLine("  :PROJECT-KEYS");
            sb.AppendLine("  (:BUILD (:standard) :MERGED T :SAFE-MODE T :MSGLEVEL 1)");
            sb.AppendLine("  :CONTEXT-ID");
            sb.AppendLine("  :AUTOLISP");
            sb.AppendLine(")");
            sb.AppendLine(";;; EOF");

            File.WriteAllText(projectPath, sb.ToString(), Encoding.Default);
        }

        private static string EscapeLispPath(string path)
        {
            return (path ?? string.Empty).Replace("\\", "\\\\");
        }

        private static void CleanupDirectory(string directory)
        {
            try
            {
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch (Exception)
            {
                // 临时文件清理失败不影响编译结果。
            }
        }
    }
}
