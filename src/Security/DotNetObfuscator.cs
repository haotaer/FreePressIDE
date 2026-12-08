using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Security
{
    /// <summary>.NET 混淆强度。对应 ConfuserEx 的保护组合，预设按"能不能安全跑起来"排序。</summary>
    public enum DotNetProtectionLevel
    {
        /// <summary>轻：只重命名（公共成员不动）。兼容性最好，适合要给别人引用的库。</summary>
        Light = 1,

        /// <summary>标准：重命名（含公共）+ 控制流 + 常量加密。</summary>
        Normal = 2,

        /// <summary>强：再叠加引用代理 + 反调试 + 防篡改。启动会慢一点。</summary>
        Strong = 3
    }

    public sealed class DotNetObfuscateResult
    {
        public bool Success;
        public string Message;
        public string OutputPath;
        public string ProjectPath;
        public string RawOutput;
    }

    /// <summary>
    /// 用 ConfuserEx 给 .NET 程序集做混淆（界面在 ObfuscationWindow）。
    ///
    /// 为什么是"生成 crproj 再调 CLI"而不是自己实现混淆：
    /// 仓库里本来就用 ConfuserEx（C#net4.8LispDebugger/ConfuserEx、C#net4.8FreeInstall/ConfuserEx
    /// 都有 .crproj），踩过的坑（baseDir/outputDir 语义、probePath 要覆盖依赖、UI 命名空间
    /// 必须排除改名）都写在那些模板的注释里。直接复用同一套语义，产物行为才一致。
    /// </summary>
    public static class DotNetObfuscator
    {
        /// <summary>
        /// 这版 ConfuserEx 上被主动跳过的保护项及原因。界面和日志都会展示，
        /// 免得用户以为"等级拉满就什么都开了"。
        /// </summary>
        public const string SkippedProtectionsNote =
            "已跳过 constants / resources 两项常量加密：本机 ConfuserEx 1.7.0-alpha 在 .NET 5+ 模块上"
            + "启用它们会写出无法加载的程序集（BadImageFormatException: Enclosing type(s) not found），"
            + "实测必现，故不启用。改名 / 控制流 / 引用代理 / 反调试 / 防篡改均正常可用。";
        /// <summary>ConfuserEx 可用性缓存。</summary>
        private static string _cliPath;

        /// <summary>
        /// 找 Confuser.CLI.exe。查找顺序：
        ///   1) 环境变量 FREEPRESS_CONFUSER
        ///   2) &lt;程序目录&gt;\tools\ConfuserEx\Confuser.CLI.exe（部署后的位置）
        ///   3) D:\FreePressProjects\packages\ConfuserEx\Confuser.CLI.exe（开发机）
        /// </summary>
        public static string FindCli()
        {
            if (_cliPath != null)
            {
                return _cliPath.Length == 0 ? null : _cliPath;
            }
            var candidates = new List<string>();
            string fromEnv = Environment.GetEnvironmentVariable("FREEPRESS_CONFUSER");
            if (!string.IsNullOrEmpty(fromEnv))
            {
                candidates.Add(fromEnv);
            }
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "tools", "ConfuserEx", "Confuser.CLI.exe"));
            candidates.Add(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Confuser.CLI.exe"));
            candidates.Add(@"D:\FreePressProjects\packages\ConfuserEx\Confuser.CLI.exe");
            candidates.Add(@"D:\FreePressProjects\C#net4.8LispDebugger\ConfuserEx\Confuser.CLI.exe");

            foreach (string candidate in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(candidate) && File.Exists(candidate))
                    {
                        _cliPath = candidate;
                        return _cliPath;
                    }
                }
                catch
                {
                }
            }
            _cliPath = string.Empty;
            return null;
        }

        /// <summary>按等级生成 ConfuserEx 工程 XML。</summary>
        public static string BuildProjectXml(string modulePath, string outputDir,
            DotNetProtectionLevel level, IEnumerable<string> excludeNamespaces)
        {
            string baseDir = Path.GetDirectoryName(Path.GetFullPath(modulePath));
            string moduleName = Path.GetFileName(modulePath);

            var xml = new StringBuilder();
            xml.AppendLine("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            xml.AppendLine("<!-- 由 FreePress IDE 生成：防护等级 " + level + " -->");
            // 元素顺序不能乱。ConfuserEx 的 ConfuserPrj.xsd 规定：
            //   rule* -> packer? -> module* -> probePath* -> plugin*
            // 顺序写反会直接报 "Failed to load project: 元素 rule 无效"。
            xml.AppendLine("<project baseDir=\"" + Escape(baseDir) + "\" outputDir=\"" + Escape(outputDir) + "\">");
            xml.AppendLine("  <module path=\"" + Escape(moduleName) + "\">");

            xml.Append("    <rule pattern=\"true\" inherit=\"false\">");
            xml.AppendLine();
            // 不写 preset！ConfuserEx 的 minimum/normal 预设里含 constants（normal 还含
            // resources），而这两个保护在 .NET 5/6/8/9 上会把模块写坏：运行时直接抛
            //   BadImageFormatException: Enclosing type(s) not found for type '???' ...
            // 实测 1.7.0-alpha.0 + net9.0 必然复现（rename / ctrl flow / ref proxy /
            // anti debug / anti tamper 单独开都正常）。所以这里逐个列举实测可用的项。

            if (level >= DotNetProtectionLevel.Normal)
            {
                xml.AppendLine("      <protection id=\"ctrl flow\" />");
            }
            if (level >= DotNetProtectionLevel.Strong)
            {
                xml.AppendLine("      <protection id=\"ref proxy\" />");
                xml.AppendLine("      <protection id=\"anti debug\" />");
                xml.AppendLine("      <protection id=\"anti tamper\" />");
            }
            xml.AppendLine("      <protection id=\"rename\">");
            xml.AppendLine("        <argument name=\"mode\" value=\"letters\" />");
            xml.AppendLine("        <argument name=\"renPublic\" value=\""
                + (level == DotNetProtectionLevel.Light ? "false" : "true") + "\" />");
            xml.AppendLine("        <argument name=\"renFields\" value=\"true\" />");
            xml.AppendLine("      </protection>");
            xml.AppendLine("    </rule>");

            if (excludeNamespaces != null)
            {
                foreach (string ns in excludeNamespaces)
                {
                    if (string.IsNullOrWhiteSpace(ns))
                    {
                        continue;
                    }
                    string trimmed = ns.Trim();
                    if (trimmed.EndsWith(".*", StringComparison.Ordinal))
                    {
                        trimmed = trimmed.Substring(0, trimmed.Length - 2);
                    }
                    xml.AppendLine("    <!-- 用户指定：不改这个命名空间（反射/序列化/绑定会用到名字） -->");
                    xml.AppendLine("    <rule pattern=\"namespace('" + Escape(trimmed) + ".*')\" inherit=\"false\">");
                    xml.AppendLine("      <protection id=\"rename\" action=\"remove\" />");
                    xml.AppendLine("    </rule>");
                }
            }

            xml.AppendLine("  </module>");

            // probePath 必须在 module 之后（XSD 顺序），否则工程加载时就失败。
            // 先挂自身目录与常见依赖目录，再挂 .NET 运行时/参考程序集目录 ——
            // 少了后者，net5+ 的程序集会在 "Name analysis" 阶段因为解析不到
            // System.Runtime 9.0 里的 RefSafetyRulesAttribute 而整批失败。
            xml.AppendLine("  <probePath>" + Escape(baseDir) + "</probePath>");
            foreach (string probe in DefaultProbePaths(baseDir))
            {
                xml.AppendLine("  <probePath>" + Escape(probe) + "</probePath>");
            }
            foreach (string probe in TargetFrameworkProbePaths(modulePath))
            {
                xml.AppendLine("  <probePath>" + Escape(probe) + "</probePath>");
            }
            xml.AppendLine("</project>");
            return xml.ToString();
        }

        /// <summary>
        /// 找 dotnet 安装根目录（用于定位 .NET Core / .NET 5+ 的运行时与参考程序集）。
        /// </summary>
        public static string FindDotnetRoot()
        {
            var candidates = new List<string>();
            string fromEnv = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (!string.IsNullOrEmpty(fromEnv))
            {
                candidates.Add(fromEnv);
            }
            string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            if (!string.IsNullOrEmpty(programFiles))
            {
                candidates.Add(Path.Combine(programFiles, "dotnet"));
            }
            string programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(programFilesX86))
            {
                candidates.Add(Path.Combine(programFilesX86, "dotnet"));
            }
            candidates.Add(@"C:\Program Files\dotnet");
            candidates.Add(@"D:\Program Files\dotnet");

            foreach (string candidate in candidates)
            {
                try
                {
                    if (!string.IsNullOrEmpty(candidate)
                        && Directory.Exists(Path.Combine(candidate, "shared", "Microsoft.NETCore.App")))
                    {
                        return candidate;
                    }
                }
                catch
                {
                }
            }
            return null;
        }

        /// <summary>
        /// 按模块的目标框架，给出 .NET 运行时/参考程序集目录，作为 probePath 交给 ConfuserEx。
        ///
        /// 为什么必须做：ConfuserEx 默认只往 GAC 里找依赖，而 net5+ 的 System.Runtime
        /// 根本不在 GAC 里。结果是它在 Name analysis 阶段抛 TypeResolveException
        /// （典型报错："Could not resolve type: ...RefSafetyRulesAttribute (System.Runtime, Version=9.0.0.0)"），
        /// 一个产物都不出。手工把这两个目录挂上去之后就正常产出了。
        /// </summary>
        public static IEnumerable<string> TargetFrameworkProbePaths(string modulePath)
        {
            var list = new List<string>();
            string root = FindDotnetRoot();
            if (root == null)
            {
                return list;
            }

            string sharedRoot = Path.Combine(root, "shared", "Microsoft.NETCore.App");
            string refRoot = Path.Combine(root, "packs", "Microsoft.NETCore.App.Ref");

            List<string> frameworks = ReadTargetFrameworks(modulePath);
            foreach (string majorMinor in frameworks)
            {
                string shared = PickVersionedDir(sharedRoot, majorMinor);
                if (shared != null && !list.Contains(shared))
                {
                    list.Add(shared);
                }
                string refDir = PickRefDir(refRoot, majorMinor);
                if (refDir != null && !list.Contains(refDir))
                {
                    list.Add(refDir);
                }
            }

            if (list.Count == 0)
            {
                // 类库通常没有 runtimeconfig.json，猜不到目标框架，
                // 就把最新两个版本的运行时 + 参考程序集都挂上，让解析器自己挑。
                foreach (string dir in NewestDirs(sharedRoot, 2))
                {
                    if (!list.Contains(dir)) { list.Add(dir); }
                }
                foreach (string dir in NewestRefDirs(refRoot, 2))
                {
                    if (!list.Contains(dir)) { list.Add(dir); }
                }
            }
            return list;
        }

        /// <summary>
        /// 读模块的目标框架（形如 "9.0"）。
        /// 两个来源：同目录的 *.runtimeconfig.json，以及程序集里的 TargetFrameworkAttribute。
        /// </summary>
        private static List<string> ReadTargetFrameworks(string modulePath)
        {
            var result = new List<string>();
            try
            {
                string dir = Path.GetDirectoryName(Path.GetFullPath(modulePath));
                string baseName = Path.GetFileNameWithoutExtension(modulePath);
                string config = Path.Combine(dir, baseName + ".runtimeconfig.json");
                if (!File.Exists(config))
                {
                    string[] any = Directory.GetFiles(dir, "*.runtimeconfig.json");
                    config = any.Length > 0 ? any[0] : null;
                }
                if (config != null)
                {
                    string text = File.ReadAllText(config);
                    foreach (Match match in Regex.Matches(text, "\"version\"\\s*:\\s*\"(\\d+\\.\\d+)"))
                    {
                        AddUnique(result, match.Groups[1].Value);
                    }
                    // framework.name 有时带 "Microsoft.NETCore.App/9.0.1"
                    foreach (Match match in Regex.Matches(text, "/\\s*(\\d+\\.\\d+)"))
                    {
                        AddUnique(result, match.Groups[1].Value);
                    }
                }
            }
            catch
            {
            }

            if (result.Count == 0)
            {
                try
                {
                    // TargetFrameworkAttribute 的值以 UTF-8 存在 #Blob 里，直接扫字节即可。
                    // 不用 Assembly.Load：那会把目标程序集加载进 IDE 进程（锁文件、
                    // 且目标框架/位数可能和 IDE 不同），纯粹为了读一个字符串不值当。
                    byte[] bytes = File.ReadAllBytes(modulePath);
                    string ascii = Encoding.ASCII.GetString(bytes);
                    foreach (Match match in Regex.Matches(ascii, "\\.NET(?:CoreApp|Standard),Version=v(\\d+\\.\\d+)"))
                    {
                        AddUnique(result, match.Groups[1].Value);
                    }
                }
                catch
                {
                }
            }
            return result;
        }

        private static void AddUnique(List<string> list, string value)
        {
            if (!string.IsNullOrEmpty(value) && !list.Contains(value))
            {
                list.Add(value);
            }
        }

        private static string PickVersionedDir(string root, string majorMinor)
        {
            try
            {
                if (!Directory.Exists(root))
                {
                    return null;
                }
                Version best = null;
                string bestPath = null;
                foreach (string dir in Directory.GetDirectories(root))
                {
                    string name = Path.GetFileName(dir);
                    if (!name.StartsWith(majorMinor + ".", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    Version version;
                    if (!Version.TryParse(NormalizeVersion(name), out version))
                    {
                        continue;
                    }
                    if (best == null || version > best)
                    {
                        best = version;
                        bestPath = dir;
                    }
                }
                return bestPath;
            }
            catch
            {
                return null;
            }
        }

        private static string PickRefDir(string refRoot, string majorMinor)
        {
            string versionDir = PickVersionedDir(refRoot, majorMinor);
            if (versionDir == null)
            {
                return null;
            }
            try
            {
                string refParent = Path.Combine(versionDir, "ref");
                if (!Directory.Exists(refParent))
                {
                    return null;
                }
                string expected = Path.Combine(refParent, "net" + majorMinor);
                if (Directory.Exists(expected))
                {
                    return expected;
                }
                string[] dirs = Directory.GetDirectories(refParent);
                return dirs.Length > 0 ? dirs[0] : null;
            }
            catch
            {
                return null;
            }
        }

        private static IEnumerable<string> NewestDirs(string root, int count)
        {
            var list = new List<string>();
            try
            {
                if (!Directory.Exists(root))
                {
                    return list;
                }
                var found = new List<KeyValuePair<Version, string>>();
                foreach (string dir in Directory.GetDirectories(root))
                {
                    Version version;
                    if (Version.TryParse(NormalizeVersion(Path.GetFileName(dir)), out version))
                    {
                        found.Add(new KeyValuePair<Version, string>(version, dir));
                    }
                }
                found.Sort((a, b) => b.Key.CompareTo(a.Key));
                for (int i = 0; i < Math.Min(count, found.Count); i++)
                {
                    list.Add(found[i].Value);
                }
            }
            catch
            {
            }
            return list;
        }

        private static IEnumerable<string> NewestRefDirs(string refRoot, int count)
        {
            var list = new List<string>();
            foreach (string versionDir in NewestDirs(refRoot, count))
            {
                try
                {
                    string refParent = Path.Combine(versionDir, "ref");
                    if (Directory.Exists(refParent))
                    {
                        string[] dirs = Directory.GetDirectories(refParent);
                        if (dirs.Length > 0)
                        {
                            list.Add(dirs[0]);
                        }
                    }
                }
                catch
                {
                }
            }
            return list;
        }

        /// <summary>"9.0.10" -> "9.0.10"；"10.0.10-preview" 这类带后缀的先截掉再解析。</summary>
        private static string NormalizeVersion(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return name;
            }
            int dash = name.IndexOf('-');
            if (dash > 0)
            {
                return name.Substring(0, dash);
            }
            return name;
        }

        private static IEnumerable<string> DefaultProbePaths(string baseDir)
        {
            var list = new List<string>();
            string[] relative =
            {
                "..", "bin", "bin\\Release", "bin\\Debug",
                "lib", "libs", "dependencies", "runtimes"
            };
            foreach (string rel in relative)
            {
                try
                {
                    string full = Path.GetFullPath(Path.Combine(baseDir, rel));
                    if (Directory.Exists(full))
                    {
                        list.Add(full);
                    }
                }
                catch
                {
                }
            }
            // 项目里放第三方 DLL 的位置
            foreach (string absolute in new[] { @"D:\FreePress\DLL", @"D:\FreePressProjects\packages" })
            {
                if (Directory.Exists(absolute))
                {
                    list.Add(absolute);
                }
            }
            return list;
        }

        /// <summary>执行混淆。log 回调实时输出 ConfuserEx 的 stdout/stderr。</summary>
        public static DotNetObfuscateResult Run(string modulePath, string outputDir,
            DotNetProtectionLevel level, IEnumerable<string> excludeNamespaces,
            Action<string> log, int timeoutSeconds = 600)
        {
            var result = new DotNetObfuscateResult();
            string cli = FindCli();
            if (cli == null)
            {
                result.Message = "找不到 Confuser.CLI.exe。把 ConfuserEx 放到 <程序目录>\\tools\\ConfuserEx\\，"
                    + "或设置环境变量 FREEPRESS_CONFUSER 指向它。";
                return result;
            }
            if (string.IsNullOrEmpty(modulePath) || !File.Exists(modulePath))
            {
                result.Message = "程序集不存在：" + modulePath;
                return result;
            }
            try
            {
                if (string.IsNullOrEmpty(outputDir))
                {
                    outputDir = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(modulePath)),
                        "protected");
                }
                Directory.CreateDirectory(outputDir);

                string projectPath = Path.Combine(Path.GetTempPath(),
                    "freepress_obf_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".crproj");
                File.WriteAllText(projectPath, BuildProjectXml(modulePath, outputDir, level, excludeNamespaces),
                    new UTF8Encoding(false));
                result.ProjectPath = projectPath;

                if (log != null)
                {
                    log("ConfuserEx: " + cli);
                    log("工程文件: " + projectPath);
                    log("输出目录: " + outputDir);
                }

                var info = new ProcessStartInfo
                {
                    FileName = cli,
                    Arguments = "-n \"" + projectPath + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Path.GetDirectoryName(cli)
                };
                var output = new StringBuilder();
                int exitCode = 0;
                using (var process = new Process { StartInfo = info })
                {
                    process.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            output.AppendLine(e.Data);
                            if (log != null) { log(e.Data); }
                        }
                    };
                    process.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data != null)
                        {
                            output.AppendLine(e.Data);
                            if (log != null) { log("[err] " + e.Data); }
                        }
                    };
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    if (!process.WaitForExit(timeoutSeconds * 1000))
                    {
                        try { process.Kill(); } catch { }
                        result.Message = "ConfuserEx 超时（" + timeoutSeconds + " 秒）已终止。";
                        result.RawOutput = output.ToString();
                        return result;
                    }
                    try { exitCode = process.ExitCode; } catch { }
                }

                if (log != null)
                {
                    log("ConfuserEx 退出码: " + exitCode);
                }

                result.RawOutput = output.ToString();
                string produced = Path.Combine(outputDir, Path.GetFileName(modulePath));
                if (File.Exists(produced))
                {
                    // ConfuserEx 只负责程序集本身，不会搬 runtimeconfig.json / deps.json。
                    // 少了这两个文件，net5+ 的产物双击是跑不起来的（"找不到 runtimeconfig"），
                    // 所以顺手拷过去，保证"混淆后功能可用"。
                    CopyRuntimeCompanions(Path.GetDirectoryName(Path.GetFullPath(modulePath)), outputDir, log);

                    result.Success = true;
                    result.OutputPath = produced;
                    result.Message = "混淆完成：" + produced + "（"
                        + new FileInfo(produced).Length + " 字节）";
                }
                else
                {
                    result.Message = "ConfuserEx 没有产出文件。" + Diagnose(result.RawOutput)
                        + "\n" + FirstLines(result.RawOutput, 12);
                }
            }
            catch (Exception ex)
            {
                result.Message = ex.GetType().Name + ": " + ex.Message;
            }
            return result;
        }

        /// <summary>把 runtimeconfig.json / deps.json 一起搬到输出目录，产物才能直接跑。</summary>
        private static void CopyRuntimeCompanions(string sourceDir, string outputDir, Action<string> log)
        {
            if (string.IsNullOrEmpty(sourceDir) || !Directory.Exists(sourceDir))
            {
                return;
            }
            try
            {
                foreach (string file in Directory.GetFiles(sourceDir, "*.json"))
                {
                    string name = Path.GetFileName(file);
                    if (!name.EndsWith(".runtimeconfig.json", StringComparison.OrdinalIgnoreCase)
                        && !name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    string target = Path.Combine(outputDir, name);
                    if (File.Exists(target))
                    {
                        continue;
                    }
                    File.Copy(file, target);
                    if (log != null) { log("附带拷贝: " + name); }
                }
            }
            catch (Exception ex)
            {
                if (log != null) { log("[warn] 附带文件拷贝失败: " + ex.Message); }
            }
        }

        /// <summary>把 ConfuserEx 的典型报错翻译成能直接动手的提示。</summary>
        private static string Diagnose(string rawOutput)
        {
            if (string.IsNullOrEmpty(rawOutput))
            {
                return string.Empty;
            }
            if (rawOutput.IndexOf("Failed to load project", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "\n提示：工程文件没通过校验。多半是 crproj 里元素顺序不对"
                    + "（正确顺序 rule -> module -> probePath -> plugin）。";
            }
            if (rawOutput.IndexOf("Could not resolve type", StringComparison.OrdinalIgnoreCase) >= 0
                || rawOutput.IndexOf("Failed to resolve a type", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                string root = FindDotnetRoot();
                return "\n提示：解析不到 .NET Core/.NET 5+ 的框架程序集。"
                    + (root == null
                        ? "本机没找到 dotnet 安装目录，请先安装对应版本的 .NET 运行时。"
                        : "已自动挂载 " + root + " 下的运行时目录；如果目标框架版本没装，请补装该版本运行时。");
            }
            if (rawOutput.IndexOf("Could not resolve assembly", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return "\n提示：缺依赖 DLL。把依赖放到程序集同目录，或在「排除命名空间」旁的依赖目录里补齐。";
            }
            return string.Empty;
        }

        private static string FirstLines(string text, int count)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            var builder = new StringBuilder();
            for (int i = 0; i < Math.Min(count, lines.Length); i++)
            {
                builder.AppendLine(lines[i]);
            }
            return builder.ToString();
        }

        private static string Escape(string value)
        {
            if (value == null)
            {
                return string.Empty;
            }
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }
    }
}
