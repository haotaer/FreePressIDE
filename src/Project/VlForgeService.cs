using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using FreePressIde.Editing;

namespace FreePressIde.Project
{
    // ════════════════════════════════════════════════════════════════
    //  VLForge 集成：无 AutoCAD 的 AutoLISP → FAS/VLX 编译器
    //  
    //  VLForge 是 100% 独立、无头（Headless）、干净室（Clean-Room）实现的
    //  AutoLISP 到 FAS4 字节码编译器与 VLX 应用程序打包器。
    //  使用 Rust 编写，无需安装 AutoCAD、无需依赖任何 Windows COM / DDE 组件。
    //
    //  参考: https://github.com/HexTTX/VLForge
    //  二进制位置: packages/vlforge-v0.3.0-windows-x86_64/vlforge.exe
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// VLForge 编译优化等级。
    /// 对应 VLForge 的三档优化编译流水线。
    /// </summary>
    public enum VlForgeOptimization
    {
        /// <summary>标准编译（Standard / st）：保留全部符号结构，快速编译</summary>
        Standard,
        /// <summary>局部化优化（LSM / lsm）：推断与内联局部变量作用域</summary>
        Localize,
        /// <summary>全量链接优化（LSA / lsa）：深度死代码消除、跨文件链接</summary>
        FullOptimize
    }

    /// <summary>
    /// VLForge 编译目标格式。
    /// </summary>
    public enum VlForgeTargetFormat
    {
        /// <summary>仅生成 .fas 字节码文件</summary>
        Fas,
        /// <summary>打包为 .vlx 应用程序容器</summary>
        Vlx,
        /// <summary>生成可重定位目标模块 .ob</summary>
        ObjectFile
    }

    /// <summary>
    /// VLForge 编译选项。
    /// </summary>
    public sealed class VlForgeBuildOptions
    {
        /// <summary>输入文件列表（.lsp / .prj / .prv / 目录 / 通配符）</summary>
        public List<string> InputFiles { get; set; } = new List<string>();

        /// <summary>输出目录；如果以 .vlx 结尾则直接打包成该文件</summary>
        public string OutputPath { get; set; }

        /// <summary>编译目标格式</summary>
        public VlForgeTargetFormat TargetFormat { get; set; } = VlForgeTargetFormat.Fas;

        /// <summary>优化等级</summary>
        public VlForgeOptimization Optimization { get; set; } = VlForgeOptimization.Standard;

        /// <summary>强制全量重新编译（忽略 .ob 缓存）</summary>
        public bool ForceRebuild { get; set; }

        /// <summary>不生成 .ob 中间文件</summary>
        public bool NoObjectFile { get; set; }

        /// <summary>不生成 .pdb 调试符号数据库</summary>
        public bool NoPdb { get; set; }

        /// <summary>不写入保护包装</summary>
        public bool NoProtect { get; set; }

        /// <summary>不启用 ActiveX 支持</summary>
        public bool NoActiveX { get; set; }

        /// <summary>声明独立名称空间</summary>
        public bool SeparateNamespace { get; set; }

        /// <summary>全局声明文件路径（.gld）</summary>
        public string GldFile { get; set; }

        /// <summary>消息输出级别：0=仅致命 / 1=错误+警告 / 2=全部</summary>
        public int MessageLevel { get; set; } = 1;

        /// <summary>输出语言：zh-Hans / zh-Hant / ja / en</summary>
        public string Language { get; set; } = "zh-Hans";

        /// <summary>日志文件路径</summary>
        public string LogFile { get; set; }

        /// <summary>确定性构建模式：factory / deterministic / factory:seed</summary>
        public string SaltMode { get; set; }

        /// <summary>锁定构建日期戳（m/d/yy 格式）</summary>
        public string PinnedDate { get; set; }

        /// <summary>超时秒数</summary>
        public int TimeoutSeconds { get; set; } = 120;
    }

    /// <summary>
    /// VLForge 编译结果。
    /// </summary>
    public sealed class VlForgeBuildResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = string.Empty;
        public string OutputDirectory { get; set; }
        public List<string> ProducedFiles { get; set; } = new List<string>();
        public string StdOutput { get; set; } = string.Empty;
        public string StdError { get; set; } = string.Empty;
        public int ExitCode { get; set; }
        public TimeSpan Duration { get; set; }
    }

    /// <summary>
    /// VLForge 编译器服务。封装 vlforge.exe 命令行调用。
    /// 
    /// 核心能力：
    /// - 编译单个 .lsp → .fas
    /// - 编译 .prj 工程（增量/全量）
    /// - 打包 .prv → .vlx
    /// - 目录通配符批量编译
    /// - 确定性构建
    /// - 多语言诊断输出
    /// </summary>
    public sealed class VlForgeService
    {
        private static readonly Lazy<VlForgeService> _instance =
            new Lazy<VlForgeService>(() => new VlForgeService());
        public static VlForgeService Instance => _instance.Value;

        /// <summary>
        /// VLForge 可执行文件路径。
        /// 优先使用 IDE packages 目录下的版本，实现项目独立。
        /// </summary>
        public string VlForgePath { get; set; }

        private VlForgeService()
        {
            // 在输出目录或项目根目录下查找 packages/vlforge
            var candidates = new[]
            {
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "packages", "vlforge-v0.3.0-windows-x86_64", "vlforge.exe"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "vlforge-v0.3.0-windows-x86_64", "vlforge.exe"),
                Path.Combine(
                    Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory) ?? ".",
                    "packages", "vlforge-v0.3.0-windows-x86_64", "vlforge.exe"),
            };

            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    VlForgePath = path;
                    return;
                }
            }
        }

        /// <summary>
        /// 检查 VLForge 是否可用。
        /// </summary>
        public bool IsAvailable => !string.IsNullOrEmpty(VlForgePath) && File.Exists(VlForgePath);

        /// <summary>
        /// 构建命令行参数。
        /// </summary>
        public string BuildArguments(VlForgeBuildOptions options)
        {
            var args = new List<string>();

            // 输入文件
            foreach (var input in options.InputFiles)
            {
                if (!string.IsNullOrWhiteSpace(input))
                    args.Add($"\"{input}\"");
            }

            // 输出
            if (!string.IsNullOrEmpty(options.OutputPath))
                args.Add($"-o \"{options.OutputPath}\"");

            // 中间文件控制
            if (options.NoObjectFile) args.Add("--no-ob");
            if (options.NoPdb) args.Add("--no-pdb");

            // 构建控制
            if (options.ForceRebuild) args.Add("-f");

            // 全局声明文件
            if (!string.IsNullOrEmpty(options.GldFile))
                args.Add($"--gld \"{options.GldFile}\"");

            // 保护与命名空间
            if (options.NoProtect) args.Add("--no-protect");
            if (options.NoActiveX) args.Add("--no-active-x");
            if (options.SeparateNamespace) args.Add("--separate-namespace");

            // 消息级别与语言
            args.Add($"-m {options.MessageLevel}");
            if (!string.IsNullOrEmpty(options.Language))
                args.Add($"--lang {options.Language}");

            // 日志文件
            if (!string.IsNullOrEmpty(options.LogFile))
                args.Add($"--log \"{options.LogFile}\"");

            // 确定性构建
            if (!string.IsNullOrEmpty(options.SaltMode))
                args.Add($"--salt {options.SaltMode}");
            if (!string.IsNullOrEmpty(options.PinnedDate))
                args.Add($"--date \"{options.PinnedDate}\"");

            // 优化等级通过 .prj 的 :BUILD 控制，这里不直接传命令行参数
            // （VLForge 读取 .prj 中的 :BUILD 配置决定优化级别）

            return string.Join(" ", args);
        }

        /// <summary>
        /// 执行编译。
        /// </summary>
        public VlForgeBuildResult Build(VlForgeBuildOptions options, Action<string> log = null)
        {
            var result = new VlForgeBuildResult();
            var sw = Stopwatch.StartNew();

            if (!IsAvailable)
            {
                result.Success = false;
                result.Message = "VLForge 不可用。请确保 packages/vlforge-v0.3.0-windows-x86_64/vlforge.exe 存在。";
                sw.Stop();
                result.Duration = sw.Elapsed;
                return result;
            }

            if (options == null || options.InputFiles == null || options.InputFiles.Count == 0)
            {
                result.Success = false;
                result.Message = "没有输入文件。";
                sw.Stop();
                result.Duration = sw.Elapsed;
                return result;
            }

            try
            {
                // 确定输出目录
                string outputDir = null;
                if (!string.IsNullOrEmpty(options.OutputPath))
                {
                    if (options.OutputPath.EndsWith(".vlx", StringComparison.OrdinalIgnoreCase) ||
                        options.OutputPath.EndsWith(".fas", StringComparison.OrdinalIgnoreCase))
                        outputDir = Path.GetDirectoryName(options.OutputPath);
                    else
                        outputDir = options.OutputPath;
                }
                else
                {
                    outputDir = Path.GetDirectoryName(options.InputFiles[0]) ?? ".";
                }
                result.OutputDirectory = outputDir;

                // 生成 .prj 工程文件（如果输入是 .lsp 文件且需要优化）
                var prjPath = GeneratePrjIfNeeded(options, outputDir);
                if (prjPath != null)
                {
                    log?.Invoke($"已生成工程文件: {prjPath}");
                    // 用 .prj 替代直接传 .lsp
                    options.InputFiles = new List<string> { prjPath };
                }

                // 构建命令行
                string arguments = BuildArguments(options);
                log?.Invoke($"执行: {VlForgePath} {arguments}");

                var psi = new ProcessStartInfo
                {
                    FileName = VlForgePath,
                    Arguments = arguments,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = outputDir
                };

                var stdout = new StringBuilder();
                var stderr = new StringBuilder();

                using (var process = new Process { StartInfo = psi })
                {
                    process.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stdout.AppendLine(e.Data);
                            log?.Invoke(e.Data);
                        }
                    };
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            stderr.AppendLine(e.Data);
                            log?.Invoke("[ERROR] " + e.Data);
                        }
                    };

                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();

                    if (!process.WaitForExit(Math.Max(30, options.TimeoutSeconds) * 1000))
                    {
                        try { process.Kill(entireProcessTree: true); } catch { }
                        result.Success = false;
                        result.Message = $"VLForge 编译超时（{options.TimeoutSeconds} 秒）。";
                        result.StdOutput = stdout.ToString();
                        result.StdError = stderr.ToString();
                        result.ExitCode = -1;
                        sw.Stop();
                        result.Duration = sw.Elapsed;
                        return result;
                    }

                    result.ExitCode = process.ExitCode;
                }

                result.StdOutput = stdout.ToString();
                result.StdError = stderr.ToString();

                // 收集产出文件
                CollectProducedFiles(result, options, outputDir);

                result.Success = result.ExitCode == 0 && result.ProducedFiles.Count > 0;
                result.Message = result.Success
                    ? $"编译成功：{result.ProducedFiles.Count} 个文件（{sw.Elapsed.TotalSeconds:F1}s）"
                    : result.ExitCode != 0
                        ? $"编译失败（退出码 {result.ExitCode}）"
                        : "编译完成但未找到产出文件";
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.Message = $"{ex.GetType().Name}: {ex.Message}";
            }

            sw.Stop();
            result.Duration = sw.Elapsed;
            return result;
        }

        /// <summary>
        /// 异步编译。
        /// </summary>
        public async Task<VlForgeBuildResult> BuildAsync(VlForgeBuildOptions options, Action<string> log = null)
        {
            return await Task.Run(() => Build(options, log));
        }

        /// <summary>
        /// 编译单个 .lsp 文件为 .fas。
        /// </summary>
        public VlForgeBuildResult CompileSingleFile(string lspFile, string outputDir = null,
            VlForgeOptimization optimization = VlForgeOptimization.Standard,
            Action<string> log = null)
        {
            var options = new VlForgeBuildOptions
            {
                InputFiles = new List<string> { lspFile },
                OutputPath = outputDir ?? Path.GetDirectoryName(lspFile),
                TargetFormat = VlForgeTargetFormat.Fas,
                Optimization = optimization,
                NoObjectFile = true,
                NoPdb = true
            };
            return Build(options, log);
        }

        /// <summary>
        /// 编译并打包为 .vlx。
        /// </summary>
        public VlForgeBuildResult BuildVlx(List<string> sources, string outputVlxPath,
            VlForgeOptimization optimization = VlForgeOptimization.FullOptimize,
            bool separateNamespace = false,
            bool protect = true,
            Action<string> log = null)
        {
            var options = new VlForgeBuildOptions
            {
                InputFiles = sources,
                OutputPath = outputVlxPath,
                TargetFormat = VlForgeTargetFormat.Vlx,
                Optimization = optimization,
                SeparateNamespace = separateNamespace,
                NoProtect = !protect,
                ForceRebuild = true
            };
            return Build(options, log);
        }

        /// <summary>
        /// 编译 .prj 工程文件。
        /// </summary>
        public VlForgeBuildResult BuildProject(string prjFile, bool forceRebuild = false,
            string outputDir = null, Action<string> log = null)
        {
            var options = new VlForgeBuildOptions
            {
                InputFiles = new List<string> { prjFile },
                OutputPath = outputDir,
                ForceRebuild = forceRebuild
            };
            return Build(options, log);
        }

        /// <summary>
        /// 编译 .prv 应用程序文件为 .vlx。
        /// </summary>
        public VlForgeBuildResult BuildApplication(string prvFile, bool noBuild = false,
            Action<string> log = null)
        {
            var options = new VlForgeBuildOptions
            {
                InputFiles = new List<string> { prvFile },
                TargetFormat = VlForgeTargetFormat.Vlx
            };
            return Build(options, log);
        }

        /// <summary>
        /// 根据需要生成 .prj 工程文件（控制优化等级）。
        /// </summary>
        private string GeneratePrjIfNeeded(VlForgeBuildOptions options, string outputDir)
        {
            // 仅当有多个 .lsp 输入且需要优化时生成 .prj
            var lspFiles = options.InputFiles
                .Where(f => f.EndsWith(".lsp", StringComparison.OrdinalIgnoreCase) ||
                            f.EndsWith(".lisp", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (lspFiles.Count <= 1 || options.Optimization == VlForgeOptimization.Standard)
                return null;

            string projectName = "vlforge_build";
            string prjPath = Path.Combine(outputDir, projectName + ".prj");

            var sb = new StringBuilder();
            sb.AppendLine(";;; VLForge project file - auto-generated by FreePress IDE");
            sb.AppendLine("(VLISP-PROJECT-LIST");
            sb.AppendLine("  :NAME");
            sb.AppendLine($"  \"{projectName}\"");
            sb.AppendLine("  :OWN-LIST");
            sb.AppendLine("  (");

            foreach (var file in lspFiles)
            {
                // 获取相对路径，不带扩展名
                string rel = Path.IsPathRooted(file)
                    ? Path.GetRelativePath(outputDir, file)
                    : file;
                // 去掉 .lsp 扩展名
                rel = Path.ChangeExtension(rel, null);
                sb.AppendLine($"   \"{rel.Replace('\\', '/')}\"");
            }

            sb.AppendLine("  )");
            sb.AppendLine("  :FAS-DIRECTORY");
            sb.AppendLine($"  \"{EscapePath(Path.Combine(outputDir, "fas"))}\"");
            sb.AppendLine("  :TMP-DIRECTORY");
            sb.AppendLine($"  \"{EscapePath(Path.Combine(outputDir, "tmp"))}\"");
            sb.AppendLine("  :PROJECT-KEYS");

            // 优化等级映射
            string buildSpec = options.Optimization switch
            {
                VlForgeOptimization.Localize => "(:OPTIMIZE :LOCALIZE)",
                VlForgeOptimization.FullOptimize => "(:OPTIMIZE :LINK :LOCALIZE)",
                _ => "(:standard)"
            };
            sb.AppendLine($"  (:BUILD {buildSpec} :MERGED T :SAFE-MODE T :MSGLEVEL {options.MessageLevel})");
            sb.AppendLine("  :CONTEXT-ID");
            sb.AppendLine("  :AUTOLISP");
            sb.AppendLine(")");

            Directory.CreateDirectory(Path.Combine(outputDir, "fas"));
            Directory.CreateDirectory(Path.Combine(outputDir, "tmp"));
            File.WriteAllText(prjPath, sb.ToString(), Encoding.UTF8);

            return prjPath;
        }

        private static string EscapePath(string path) =>
            (path ?? "").Replace("/", "\\").Replace("\\", "\\\\");

        /// <summary>
        /// 收集编译产出文件。
        /// </summary>
        private void CollectProducedFiles(VlForgeBuildResult result,
            VlForgeBuildOptions options, string outputDir)
        {
            try
            {
                // 检查输出目录中的 .fas / .vlx 文件
                if (!Directory.Exists(outputDir)) return;

                var extensions = options.TargetFormat switch
                {
                    VlForgeTargetFormat.Vlx => new[] { ".vlx" },
                    VlForgeTargetFormat.Fas => new[] { ".fas" },
                    _ => new[] { ".fas", ".vlx", ".ob" }
                };

                foreach (var ext in extensions)
                {
                    foreach (var file in Directory.GetFiles(outputDir, "*" + ext,
                        SearchOption.AllDirectories))
                    {
                        // 排除 tmp 目录中的中间文件
                        if (file.Contains("\\tmp\\") || file.Contains("/tmp/")) continue;
                        if (!result.ProducedFiles.Contains(file))
                            result.ProducedFiles.Add(file);
                    }
                }

                // 如果指定了输出 .vlx 路径
                if (!string.IsNullOrEmpty(options.OutputPath) &&
                    options.OutputPath.EndsWith(".vlx", StringComparison.OrdinalIgnoreCase) &&
                    File.Exists(options.OutputPath))
                {
                    if (!result.ProducedFiles.Contains(options.OutputPath))
                        result.ProducedFiles.Add(options.OutputPath);
                }
            }
            catch { /* 忽略文件收集错误 */ }
        }

        /// <summary>
        /// 获取 VLForge 版本信息。
        /// </summary>
        public string GetVersion()
        {
            if (!IsAvailable) return "VLForge 不可用";

            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = VlForgePath,
                    Arguments = "--version",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };

                using var proc = Process.Start(psi);
                if (proc == null) return "Unknown";
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit(5000);
                return output.Trim();
            }
            catch
            {
                return "Unknown";
            }
        }

        /// <summary>
        /// 生成 Shell Integration 初始化脚本。
        /// 用于在 shell 启动时注入 OSC 序列支持。
        /// </summary>
        public static string GetShellInitScript(string shellType)
        {
            return shellType?.ToLower() switch
            {
                "bash" or "git bash" => @"
# VLForge shell integration
export VLFORGE_AUTO_COMPILE=1
vlforge_compile() {
    if [ -f ""$1"" ]; then
        vlforge ""$1"" --no-ob --no-pdb 2>/dev/null
    fi
}
",
                "powershell" or "pwsh" => @"
# VLForge shell integration
function Invoke-VlForgeCompile {
    param([string]$File)
    if (Test-Path $File) {
        & vlforge $File --no-ob --no-pdb 2>$null
    }
}
",
                _ => ""
            };
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  VLForge 编译诊断信息解析
    // ════════════════════════════════════════════════════════════════

    /// <summary>
    /// VLForge 编译诊断信息。
    /// </summary>
    public sealed class VlForgeDiagnostic
    {
        public VlForgeDiagnosticSeverity Severity { get; set; }
        public string Code { get; set; }
        public string Message { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public int Column { get; set; }
    }

    /// <summary>
    /// 诊断严重级别。
    /// </summary>
    public enum VlForgeDiagnosticSeverity
    {
        Info,
        Warning,
        Error,
        Fatal
    }

    /// <summary>
    /// VLForge 输出解析器，从编译器输出中提取诊断信息。
    /// </summary>
    public static class VlForgeOutputParser
    {
        // 匹配: error[E001]: message at file.lsp:42:10
        private static readonly Regex DiagRegex = new Regex(
            @"(error|warning|info|fatal)\s*(?:\[(\w+)\])?\s*:\s*(.+?)(?:\s+at\s+(.+?):(\d+)(?::(\d+))?)?\s*$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// 从 VLForge 标准输出中解析诊断信息。
        /// </summary>
        public static List<VlForgeDiagnostic> ParseDiagnostics(string output)
        {
            var diags = new List<VlForgeDiagnostic>();
            if (string.IsNullOrEmpty(output)) return diags;

            foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                var m = DiagRegex.Match(line.Trim());
                if (!m.Success) continue;

                var severity = m.Groups[1].Value.ToLower() switch
                {
                    "error" => VlForgeDiagnosticSeverity.Error,
                    "warning" => VlForgeDiagnosticSeverity.Warning,
                    "info" => VlForgeDiagnosticSeverity.Info,
                    "fatal" => VlForgeDiagnosticSeverity.Fatal,
                    _ => VlForgeDiagnosticSeverity.Info
                };

                diags.Add(new VlForgeDiagnostic
                {
                    Severity = severity,
                    Code = m.Groups[2].Success ? m.Groups[2].Value : null,
                    Message = m.Groups[3].Value.Trim(),
                    FilePath = m.Groups[4].Success ? m.Groups[4].Value : null,
                    Line = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 0,
                    Column = m.Groups[6].Success ? int.Parse(m.Groups[6].Value) : 0
                });
            }

            return diags;
        }

        /// <summary>
        /// 将 VLForge 诊断转换为 IDE ProblemItem。
        /// </summary>
        public static List<ProblemItem> ToProblemItems(List<VlForgeDiagnostic> diagnostics)
        {
            return diagnostics.Select(d => new ProblemItem
            {
                File = d.FilePath ?? "",
                Line = d.Line,
                Severity = d.Severity switch
                {
                    VlForgeDiagnosticSeverity.Error => "error",
                    VlForgeDiagnosticSeverity.Fatal => "error",
                    VlForgeDiagnosticSeverity.Warning => "warning",
                    _ => "info"
                },
                Message = string.IsNullOrEmpty(d.Code)
                    ? d.Message
                    : $"[{d.Code}] {d.Message}",
                Source = "VLForge"
            }).ToList();
        }
    }
}
