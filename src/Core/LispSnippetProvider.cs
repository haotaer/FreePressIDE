using System;
using System.Collections.Generic;
using System.Text;
using System.IO;

namespace FreePress.LispDebugger.Core
{
    /// <summary>
    /// AutoLISP 代码片段（Snippet）提供者。
    ///
    /// 为补全列表补充常用结构骨架（defun / cond / foreach / while / 错误处理等），
    /// 选中后一次性插入整段模板，并用占位符支持 Tab 跳转：
    ///   · 模板中用 $1、$2、$3 … 标记“待填写”位置（插入时清空、光标逐次跳入）
    ///   · $0 标记最终停靠点（全部填完后的落点）
    ///
    /// 这类片段骨架是本编辑器相对纯函数名补全额外补上的“现代 IDE 智能提示”能力，
    /// 让用户少敲一半样板代码。数据全部静态内建，无需网络与磁盘 IO。
    /// </summary>
    public static class LispSnippetProvider
    {
        private sealed class Snippet
        {
            public string Name;
            public string Description;
            public string Template;
        }

        private static readonly List<Snippet> Snippets;

        static LispSnippetProvider()
        {
            Snippets = new List<Snippet>();
            BuildSnippets();
            LoadCustomSnippets();
        }

        /// <summary>返回前缀匹配的片段补全项（kind = Snippet）。</summary>
        public static IList<LispCompletionItem> GetSnippets(string prefix)
        {
            List<LispCompletionItem> items = new List<LispCompletionItem>();
            string normalized = (prefix ?? string.Empty).Trim();

            for (int i = 0; i < Snippets.Count; i++)
            {
                Snippet snippet = Snippets[i];
                if (normalized.Length > 0
                    && !snippet.Name.StartsWith(normalized, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                items.Add(new LispCompletionItem(
                    snippet.Name, LispCompletionKind.Snippet, "代码片段 · " + snippet.Description)
                {
                    IsSnippet = true,
                    SnippetTemplate = snippet.Template
                });
            }
            return items;
        }

        private static void Add(string name, string description, string template)
        {
            Snippets.Add(new Snippet { Name = name, Description = description, Template = template });
        }

        /// <summary>用户可编辑的片段库文件（AppData\FreePressLispDebugger\snippets.txt）。</summary>
        public static string SnippetLibraryPath
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FreePressLispDebugger");
                return Path.Combine(dir, "snippets.txt");
            }
        }

        /// <summary>从片段库文件加载自定义片段：每行 名称|描述|模板（模板内换行用 \n 字面表示），同名覆盖内置。</summary>
        private static void LoadCustomSnippets()
        {
            try
            {
                string path = SnippetLibraryPath;
                if (!File.Exists(path))
                {
                    return;
                }
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("//") || line.StartsWith("#"))
                    {
                        continue;
                    }
                    int p1 = line.IndexOf('|');
                    if (p1 <= 0)
                    {
                        continue;
                    }
                    int p2 = line.IndexOf('|', p1 + 1);
                    if (p2 <= p1 + 1)
                    {
                        continue;
                    }
                    string name = line.Substring(0, p1).Trim();
                    string desc = line.Substring(p1 + 1, p2 - p1 - 1).Trim();
                    string template = line.Substring(p2 + 1).Replace("\\n", "\n");
                    ReplaceOrAdd(name, desc, template);
                }
            }
            catch
            {
            }
        }

        private static void ReplaceOrAdd(string name, string description, string template)
        {
            for (int i = 0; i < Snippets.Count; i++)
            {
                if (string.Equals(Snippets[i].Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    Snippets[i].Description = description;
                    Snippets[i].Template = template;
                    return;
                }
            }
            Snippets.Add(new Snippet { Name = name, Description = description, Template = template });
        }

        /// <summary>清空并重建（内置 + 自定义），供“重新加载片段库”命令调用。</summary>
        public static void ReloadSnippets()
        {
            Snippets.Clear();
            BuildSnippets();
            LoadCustomSnippets();
        }

        private static void BuildSnippets()
        {
            // —— 定义骨架 ——
            Add("defun", "定义函数",
                "(defun $1 ( $2 )\r\n  $3\r\n)");

            Add("defun-c", "定义 CAD 命令函数 (defun c:)",
                "(defun c:$1 ( / $2 )\r\n  $3\r\n  (princ)\r\n)");

            Add("defun-local", "定义带局部变量的函数",
                "(defun $1 ( $2 / $3 )\r\n  $4\r\n)");

            Add("error-handler", "带错误捕获的函数骨架",
                "(defun $1 ( $2 )\r\n  (if (not (vl-catch-all-error-p (vl-catch-all-apply\r\n          'princ (list $3))))\r\n    $4\r\n  )\r\n  (princ)\r\n)");

            // —— 流程控制 ——
            Add("if", "条件分支",
                "(if $1\r\n  $2\r\n  $3\r\n)");

            Add("cond", "多条件分支",
                "(cond\r\n  ((= $1 $2)\r\n    $3\r\n  )\r\n  (t\r\n    $4\r\n  )\r\n)");

            Add("while", "条件循环",
                "(while $1\r\n  $2\r\n)");

            Add("foreach", "遍历列表",
                "(foreach $1 $2\r\n  $3\r\n)");

            Add("repeat", "固定次数循环",
                "(repeat $1\r\n  $2\r\n)");

            Add("progn", "顺序执行多句",
                "(progn\r\n  $1\r\n)");

            Add("setq", "赋值",
                "(setq $1 $2)");

            // —— CAD 常用 ——
            Add("princ", "静默退出（避免打印最后一个表达式）",
                "(princ)");

            Add("getpoint", "交互取点",
                "(setq $1 (getpoint \"\\n指定点: \"))");

            Add("ssget", "选择集",
                "(setq $1 (ssget))");

            Add("command", "调用 CAD 命令",
                "(command \"$1\" $2)");

            Add("entmake-line", "用 entmake 创建直线",
                "(entmake (list (cons 0 \"LINE\")\r\n               (cons 10 $1)\r\n               (cons 11 $2)))");

            Add("entmake-text", "用 entmake 创建单行文字",
                "(entmake (list (cons 0 \"TEXT\")\r\n               (cons 10 $1)\r\n               (cons 40 $2)\r\n               (cons 1 \"$3\")))");

            Add("vl-load-com", "加载 ActiveX 支持",
                "(vl-load-com)");

            Add("vlax-get", "读取 ActiveX 对象属性",
                "(setq $1 (vlax-get-property $2 '$3))");
        }
    }
}
