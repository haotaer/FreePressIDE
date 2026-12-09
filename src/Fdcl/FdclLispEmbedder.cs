using System;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace FreePressIde.Fdcl
{
    public sealed class FdclEmbedResult
    {
        public string Code = string.Empty;
        public string Base64 = string.Empty;
        public string Command = string.Empty;
        public string Key = string.Empty;
        public string Dialog = string.Empty;
    }

    /// <summary>
    /// 把 FDCL 二进制内嵌进 LSP：生成的 LSP 只依赖运行时的
    ///   (fdcl:embed-load base64 key form [password])
    /// 不再需要单独分发 .fdcl/.fdb 文件。
    ///
    /// 运行时拿到 base64 后解码 → 校验 → 落到 %TEMP%\FreePress\fdcl-embed\*.fdb → 正常加载，
    /// 所以断点、控件取值、事件回调和普通项目加载完全一致。
    /// </summary>
    public static class FdclLispEmbedder
    {
        private const int ChunkSize = 200;

        /// <summary>二进制 → 自包含 LSP。</summary>
        public static FdclEmbedResult Embed(byte[] binary, string commandName, string key,
            string dialog, string password)
        {
            if (binary == null || binary.Length == 0)
            {
                throw new ArgumentException("FDCL 二进制为空", nameof(binary));
            }
            FdclEmbedResult result = new FdclEmbedResult
            {
                Base64 = Convert.ToBase64String(binary),
                Command = SafeCommand(commandName),
                Key = SafeSymbol(string.IsNullOrEmpty(key) ? "FdclEmbed" : key),
                Dialog = dialog ?? string.Empty
            };

            StringBuilder sb = new StringBuilder();
            sb.AppendLine(";;; ============================================================");
            sb.AppendLine(";;; FreePressIDE 生成：FDCL 内嵌 LISP（自包含，无需单独分发 .fdcl/.fdb）");
            sb.AppendLine(";;; 使用前：NETLOAD 部署目录里的 FreePressIde.Fdcl.dll");
            sb.AppendLine(";;; 命令：" + result.Command);
            if (!string.IsNullOrEmpty(password))
            {
                sb.AppendLine(";;; 注意：密码已写进本文件，只适合内部调试；正式分发请改用 FREEPRESS_FDCL_KEY 环境变量。");
            }
            sb.AppendLine(";;; ============================================================");
            sb.AppendLine("(defun c:" + result.Command + " ( / ok )");
            sb.Append("  (setq ok (fdcl:embed-load (strcat");
            for (int i = 0; i < result.Base64.Length; i += ChunkSize)
            {
                int len = Math.Min(ChunkSize, result.Base64.Length - i);
                if (i > 0) sb.Append(" ");
                sb.Append('"').Append(result.Base64.Substring(i, len)).Append('"');
            }
            sb.Append(") \"").Append(Escape(result.Key)).Append("\" \"")
              .Append(Escape(result.Dialog)).Append('"');
            if (!string.IsNullOrEmpty(password))
            {
                sb.Append(" \"").Append(Escape(password)).Append('"');
            }
            sb.AppendLine("))");
            sb.AppendLine("  (if (null ok)");
            sb.AppendLine("    (princ \"\\nFDCL 内嵌对话框加载失败：请确认已 NETLOAD FreePressIde.Fdcl.dll，且密码正确。\")");
            sb.AppendLine("  )");
            sb.AppendLine("  (princ)");
            sb.AppendLine(")");
            result.Code = sb.ToString();
            return result;
        }

        /// <summary>.fdcl 文本 → 编译 → 内嵌 LSP。</summary>
        public static FdclEmbedResult EmbedFile(string fdclPath, string password, bool compress,
            string commandName, string dialog)
        {
            if (!File.Exists(fdclPath))
            {
                throw new FileNotFoundException("FDCL 文件不存在", fdclPath);
            }
            FdclDocument doc = FdclSerializer.Load(fdclPath);
            string json = FdclSerializer.Serialize(doc);
            byte[] binary = FdclBinary.Compile(json, password, compress);

            string key = Path.GetFileNameWithoutExtension(fdclPath);
            string form = dialog;
            if (string.IsNullOrEmpty(form) && doc.Dialogs.Count > 0)
            {
                form = doc.Dialogs[0].Name;
                if (string.IsNullOrEmpty(form))
                {
                    form = doc.Dialogs[0].GetText("Title") ?? doc.Dialogs[0].GetText("label") ?? "Dialog";
                }
            }
            string cmd = string.IsNullOrEmpty(commandName) ? key : commandName;
            return Embed(binary, cmd, key, form, password);
        }

        /// <summary>从生成的 LSP 里把 base64 还原出来（自测/校验用）。</summary>
        public static string ExtractBase64(string lisp)
        {
            if (string.IsNullOrEmpty(lisp)) return string.Empty;
            Match m = Regex.Match(lisp, @"fdcl:embed-load\s*\(strcat([\s\S]*?)\)\s*""", RegexOptions.IgnoreCase);
            if (!m.Success) return string.Empty;
            var sb = new StringBuilder();
            foreach (Match part in Regex.Matches(m.Groups[1].Value, "\"([A-Za-z0-9+/=]+)\""))
            {
                sb.Append(part.Groups[1].Value);
            }
            return sb.ToString();
        }

        private static string SafeCommand(string name)
        {
            string s = SafeSymbol(name);
            if (string.IsNullOrEmpty(s)) s = "FdclDlg";
            return s;
        }

        private static string SafeSymbol(string name)
        {
            if (string.IsNullOrEmpty(name)) return string.Empty;
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ':' || c == '.')
                {
                    sb.Append(c);
                }
                else
                {
                    sb.Append('_');
                }
            }
            string s = sb.ToString();
            if (s.Length > 0 && char.IsDigit(s[0])) s = "_" + s;
            return s;
        }

        private static string Escape(string s)
        {
            return (s ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
