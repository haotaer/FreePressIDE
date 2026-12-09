using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Project
{
    /// <summary>构建诊断条目（错误/警告，含源文件与行列，可跳转）。</summary>
    public sealed class BuildIssue
    {
        public string File;
        public int Line;
        public int Column;
        public bool IsError;
        public string Code;
        public string Message;
    }

    /// <summary>dotnet build 服务：启动进程、捕获输出、解析诊断。</summary>
    public static class BuildService
    {
        private static readonly Regex IssueRegex = new Regex(
            @"^(.*?)(?:\((\d+)(?:,(\d+))?\))?:\s*(error|warning)\s+([A-Za-z]+\d+):\s*(.*)$",
            RegexOptions.Compiled);

        /// <summary>启动 dotnet build，输出逐行回调。返回进程。</summary>
        public static Process StartBuild(string projectOrSln, Action<string> onLine)
        {
            return StartBuild(projectOrSln, onLine, BuildConfiguration.Debug, null);
        }

        /// <summary>启动 dotnet build，支持配置（Debug/Release）和额外参数。返回进程。</summary>
        public static Process StartBuild(string projectOrSln, Action<string> onLine,
            BuildConfiguration config, string extraArgs)
        {
            string args = "build \"" + projectOrSln + "\"";
            if (config == BuildConfiguration.Release)
                args += " -c Release";
            else
                args += " -c Debug";
            if (!string.IsNullOrEmpty(extraArgs))
                args += " " + extraArgs.Trim();
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = args,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = System.IO.Path.GetDirectoryName(projectOrSln) ?? Environment.CurrentDirectory
            };
            Process p = new Process { StartInfo = psi };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return p;
        }

        /// <summary>
        /// 异步执行一个进程并等待退出（多版本构建逐条跑，避免多个 dotnet 争同一份 obj/）。
        /// 输出逐行回调，返回退出码。
        /// </summary>
        public static System.Threading.Tasks.Task<int> RunAsync(string fileName, string arguments,
            string workingDirectory, Action<string> onLine)
        {
            System.Threading.Tasks.TaskCompletionSource<int> tcs =
                new System.Threading.Tasks.TaskCompletionSource<int>();
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = string.IsNullOrEmpty(workingDirectory) ? Environment.CurrentDirectory : workingDirectory
            };
            Process p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) { try { onLine?.Invoke(e.Data); } catch { } } };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) { try { onLine?.Invoke(e.Data); } catch { } } };
            p.Exited += (s, e) =>
            {
                try
                {
                    p.WaitForExit();
                    tcs.TrySetResult(p.ExitCode);
                }
                catch (Exception ex)
                {
                    tcs.TrySetException(ex);
                }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            };
            try
            {
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
            }
            catch (Exception ex)
            {
                try { p.Dispose(); } catch { }
                tcs.TrySetException(ex);
            }
            return tcs.Task;
        }

        /// <summary>解析一行 dotnet 输出为诊断（非诊断行返回 null）。</summary>
        public static BuildIssue ParseLine(string line)
        {
            if (string.IsNullOrEmpty(line))
            {
                return null;
            }
            Match m = IssueRegex.Match(line.Trim());
            if (!m.Success)
            {
                return null;
            }
            BuildIssue issue = new BuildIssue
            {
                File = m.Groups[1].Value.Trim(),
                Line = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0,
                Column = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0,
                IsError = string.Equals(m.Groups[4].Value, "error", StringComparison.OrdinalIgnoreCase),
                Code = m.Groups[5].Value,
                Message = m.Groups[6].Value.Trim()
            };
            return issue;
        }
    }

    /// <summary>dotnet run 服务：以子进程运行项目，实时捕获输出，解析异常源码定位。</summary>
    public static class RunService
    {
        private static readonly Regex StackRegex = new Regex(
            @"\s+at\s+.+?\(.+?\)\s+in\s+(?<file>.+?\.cs):line\s+(?<line>\d+)",
            RegexOptions.Compiled);

        public static Process StartRun(string projectPath, Action<string> onLine)
        {
            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = "run --project \"" + projectPath + "\"",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = System.IO.Path.GetDirectoryName(projectPath) ?? Environment.CurrentDirectory
            };
            Process p = new Process { StartInfo = psi };
            p.OutputDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.ErrorDataReceived += (s, e) => { if (e.Data != null) onLine(e.Data); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            return p;
        }

        /// <summary>从异常堆栈文本中提取第一处源码定位（file:line），用于跳转。</summary>
        public static Tuple<string, int> ExtractLocation(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            Match m = StackRegex.Match(text);
            if (m.Success)
            {
                return Tuple.Create(m.Groups["file"].Value.Trim(), int.Parse(m.Groups["line"].Value));
            }
            return null;
        }
    }
}
