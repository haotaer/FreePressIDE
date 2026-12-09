using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace FreePressIde.Project
{
    /// <summary>一次多版本构建中的单个版本步骤。</summary>
    public sealed class CadBuildStep
    {
        public string Version = string.Empty;
        public string SdkRoot = string.Empty;
        /// <summary>传给 dotnet build 的额外参数（已包含版本与 SDK）。</summary>
        public string Arguments = string.Empty;

        public bool SdkAvailable
        {
            get { return !string.IsNullOrEmpty(SdkRoot) && Directory.Exists(SdkRoot); }
        }

        public override string ToString()
        {
            return "AutoCAD " + Version + (SdkAvailable ? string.Empty : "（SDK 缺失）");
        }
    }

    /// <summary>
    /// CAD 多版本构建计划：把"工程属性里勾的 CAD 版本"翻译成一条条 dotnet build 命令。
    ///
    /// 之所以单独抽出来：`ProjectProperties.CadTargets` 早就存在，
    /// `ProjectToolchainService.BatchBuildForMultipleCadVersions` 也写好了，
    /// 但从来没人调用 —— 构建永远只发一次 `dotnet build`，用 csproj 里写死的默认版本。
    /// </summary>
    public static class CadBuildPlanner
    {
        public static bool IsCadCsproj(string csproj)
        {
            try
            {
                if (!File.Exists(csproj))
                {
                    return false;
                }
                string text = File.ReadAllText(csproj);
                return text.IndexOf("AcMgd", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("AcDbMgd", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("AcadSdkRoot", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("ObjectARX", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 生成构建计划。单版本时返回 1 条；勾了多个版本按属性里的顺序逐条返回。
        /// 没有任何配置时退回 csproj 的默认 AcadVersion，保证"至少能按原样编"。
        /// </summary>
        public static List<CadBuildStep> Plan(string csproj, ProjectProperties props)
        {
            List<CadBuildStep> steps = new List<CadBuildStep>();
            if (!IsCadCsproj(csproj))
            {
                return steps;
            }
            string defaultVersion = ProjectPreflight.ReadProperty(csproj, "AcadVersion");
            if (string.IsNullOrWhiteSpace(defaultVersion))
            {
                defaultVersion = "2024";
            }
            string declaredSdk = ProjectPreflight.ReadProperty(csproj, "AcadSdkRoot");

            List<CadVersionTarget> targets = props != null
                ? props.CadTargets.Where(t => t.IsEnabled).ToList()
                : new List<CadVersionTarget>();
            if (targets.Count == 0)
            {
                targets.Add(new CadVersionTarget { CadVersion = defaultVersion, IsEnabled = true });
            }

            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (CadVersionTarget target in targets)
            {
                string version = string.IsNullOrWhiteSpace(target.CadVersion) ? defaultVersion : target.CadVersion.Trim();
                string key = version + "|" + (target.TargetFramework ?? string.Empty);
                if (!seen.Add(key))
                {
                    continue;
                }
                string sdk = ProjectPreflight.ResolveCadSdk(target, props);
                if (string.IsNullOrEmpty(sdk) && string.Equals(version, defaultVersion, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrEmpty(declaredSdk) && Directory.Exists(declaredSdk))
                {
                    sdk = declaredSdk;
                }
                CadBuildStep step = new CadBuildStep
                {
                    Version = version,
                    SdkRoot = sdk ?? string.Empty
                };
                List<string> args = new List<string>();
                args.Add("-p:AcadVersion=" + version);
                if (!string.IsNullOrEmpty(sdk))
                {
                    args.Add("-p:AcadSdkRoot=\"" + sdk + "\"");
                }
                step.Arguments = string.Join(" ", args);
                steps.Add(step);
            }
            return steps;
        }

        /// <summary>把计划参数与用户的额外参数合并。</summary>
        public static string MergeArguments(CadBuildStep step, string extraArgs)
        {
            string args = step != null ? step.Arguments ?? string.Empty : string.Empty;
            if (!string.IsNullOrWhiteSpace(extraArgs))
            {
                args = (args + " " + extraArgs.Trim()).Trim();
            }
            return args;
        }
    }
}
