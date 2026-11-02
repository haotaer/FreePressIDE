using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace FreePressIde.Project
{
    /// <summary>
    /// 单个 .cs 文件（不属于任何工程）的运行/编译支持。
    ///
    /// 场景：用户只是从资源管理器双击/拖进来一个 .cs，想"跑一下看看"。
    /// dotnet 本身不支持直接跑单个文件（那是 .NET 10 的 file-based app 才有的），
    /// 所以这里在临时目录生成一个最小 csproj，用 &lt;Compile Include="绝对路径"&gt; 直接引用原文件 ——
    /// 不复制源码，改了立即生效，也不污染用户目录。
    ///
    /// 临时工程按"文件路径 + 最后写入时间"做 key，同一个文件重复运行复用同一个工程目录，
    /// 这样增量编译快，输出目录也稳定。
    /// </summary>
    public static class SingleFileRunner
    {
        /// <summary>临时工程根目录（不放用户工程里，避免污染）。</summary>
        public static string WorkRoot
        {
            get { return Path.Combine(Path.GetTempPath(), "FreePressIde", "singlefile"); }
        }

        /// <summary>生成（或复用）临时工程，返回 csproj 路径；失败返回 null 并给出原因。</summary>
        public static string EnsureProject(string sourceFile, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(sourceFile) || !File.Exists(sourceFile))
            {
                error = "文件不存在：" + sourceFile;
                return null;
            }
            if (!string.Equals(Path.GetExtension(sourceFile), ".cs", StringComparison.OrdinalIgnoreCase))
            {
                error = "只支持单文件 .cs（当前是 " + Path.GetExtension(sourceFile) + "）。";
                return null;
            }

            try
            {
                string key = Hash(sourceFile);
                string dir = Path.Combine(WorkRoot, key);
                Directory.CreateDirectory(dir);
                string csproj = Path.Combine(dir, "SingleFileApp.csproj");
                string text = BuildProjectText(sourceFile);
                // 内容没变就不重写，避免每次都触发一次完整还原
                if (!File.Exists(csproj) || File.ReadAllText(csproj) != text)
                {
                    File.WriteAllText(csproj, text, new UTF8Encoding(false));
                }
                return csproj;
            }
            catch (Exception ex)
            {
                error = "创建临时工程失败：" + ex.Message;
                return null;
            }
        }

        /// <summary>临时工程对应的输出目录（运行失败时方便用户自己去看）。</summary>
        public static string DescribeWorkspace(string csproj)
        {
            return string.IsNullOrEmpty(csproj) ? string.Empty : Path.GetDirectoryName(csproj);
        }

        private static string BuildProjectText(string sourceFile)
        {
            var sb = new StringBuilder();
            sb.AppendLine("<Project Sdk=\"Microsoft.NET.Sdk\">");
            sb.AppendLine("  <!-- 由 FreePress IDE 为单个 .cs 文件生成，可直接删除 -->");
            sb.AppendLine("  <PropertyGroup>");
            sb.AppendLine("    <OutputType>Exe</OutputType>");
            sb.AppendLine("    <TargetFramework>net9.0</TargetFramework>");
            sb.AppendLine("    <ImplicitUsings>disable</ImplicitUsings>");
            sb.AppendLine("    <Nullable>disable</Nullable>");
            sb.AppendLine("    <AssemblyName>SingleFileApp</AssemblyName>");
            sb.AppendLine("    <RootNamespace>SingleFileApp</RootNamespace>");
            sb.AppendLine("    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>");
            sb.AppendLine("    <GenerateDocumentationFile>false</GenerateDocumentationFile>");
            sb.AppendLine("    <NoWarn>CS0168;CS0219;CS0414</NoWarn>");
            sb.AppendLine("  </PropertyGroup>");
            sb.AppendLine("  <ItemGroup>");
            sb.Append("    <Compile Include=\"").Append(Escape(sourceFile)).AppendLine("\" />");
            sb.AppendLine("  </ItemGroup>");
            sb.AppendLine("</Project>");
            return sb.ToString();
        }

        private static string Escape(string value)
        {
            return (value ?? string.Empty)
                .Replace("&", "&amp;")
                .Replace("<", "&lt;")
                .Replace(">", "&gt;")
                .Replace("\"", "&quot;");
        }

        private static string Hash(string path)
        {
            try
            {
                using (var md5 = MD5.Create())
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToLowerInvariant());
                    byte[] hash = md5.ComputeHash(bytes);
                    var sb = new StringBuilder();
                    for (int i = 0; i < 6; i++)
                    {
                        sb.Append(hash[i].ToString("x2"));
                    }
                    // 带上文件名，临时目录里一眼能认出来是哪个文件
                    return sb + "_" + Sanitize(Path.GetFileNameWithoutExtension(path));
                }
            }
            catch
            {
                return "single_" + Sanitize(Path.GetFileNameWithoutExtension(path));
            }
        }

        private static string Sanitize(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "app";
            }
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            }
            string result = sb.ToString();
            return result.Length > 24 ? result.Substring(0, 24) : result;
        }
    }
}
