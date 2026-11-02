using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FreePressIde.Editing
{
    /// <summary>一个新建文件模板：语言 + 默认扩展名 + 正文（含占位符）。</summary>
    public sealed class FileTemplate
    {
        public string Category;     // AutoLISP / C# / XAML / 其他
        public string Name;         // 模板名（显示在列表里）
        public string Extension;    // 建议扩展名（.lsp）
        public string CodeLanguage; // CodeEditor.ApplyLanguage 用
        public string Body;         // 正文，含 {name} {date} {user} {project} {ns}

        public override string ToString()
        {
            return Name + "   (" + Extension + ")";
        }
    }

    /// <summary>
    /// 新建文件模板库。新建入口按这里出菜单，不再只给 .cs。
    /// 模板里的占位符在 <see cref="Render"/> 里替换，避免到处拼字符串。
    /// </summary>
    public static class FileTemplates
    {
        private static readonly List<FileTemplate> _all = Build();

        public static IList<FileTemplate> All
        {
            get { return _all; }
        }

        public static IList<string> Categories
        {
            get
            {
                List<string> list = new List<string>();
                foreach (FileTemplate t in _all)
                {
                    if (!list.Contains(t.Category))
                    {
                        list.Add(t.Category);
                    }
                }
                return list;
            }
        }

        public static IList<FileTemplate> ByCategory(string category)
        {
            List<FileTemplate> list = new List<FileTemplate>();
            foreach (FileTemplate t in _all)
            {
                if (string.Equals(t.Category, category, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(t);
                }
            }
            return list;
        }

        /// <summary>按扩展名找最贴近的模板（用于"新建同名文件"与保存时推断）。</summary>
        public static FileTemplate ForExtension(string ext)
        {
            if (string.IsNullOrEmpty(ext))
            {
                return null;
            }
            if (!ext.StartsWith("."))
            {
                ext = "." + ext;
            }
            foreach (FileTemplate t in _all)
            {
                if (string.Equals(t.Extension, ext, StringComparison.OrdinalIgnoreCase))
                {
                    return t;
                }
            }
            return null;
        }

        /// <summary>替换占位符，生成最终文本。</summary>
        public static string Render(FileTemplate template, string fileName, string projectName)
        {
            if (template == null)
            {
                return string.Empty;
            }
            string baseName = string.IsNullOrEmpty(fileName) ? "untitled" : Path.GetFileNameWithoutExtension(fileName);
            string safeName = SanitizeSymbol(baseName);
            string text = template.Body ?? string.Empty;
            text = text.Replace("{name}", baseName)
                       .Replace("{symbol}", safeName)
                       .Replace("{date}", DateTime.Now.ToString("yyyy-MM-dd"))
                       .Replace("{time}", DateTime.Now.ToString("HH:mm:ss"))
                       .Replace("{user}", Environment.UserName)
                       .Replace("{project}", string.IsNullOrEmpty(projectName) ? "FreePress" : projectName)
                       .Replace("{ns}", SanitizeNamespace(baseName));
            return text;
        }

        /// <summary>文件名 → 合法 LISP 符号（去空格与括号，保留 - _ :）。</summary>
        public static string SanitizeSymbol(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return "untitled";
            }
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_' || c == ':')
                {
                    sb.Append(c);
                }
                else if (c == ' ' || c == '.')
                {
                    sb.Append('-');
                }
            }
            string s = sb.ToString().Trim('-');
            return s.Length == 0 ? "untitled" : s;
        }

        public static string SanitizeNamespace(string name)
        {
            string s = SanitizeSymbol(name).Replace('-', '_');
            if (s.Length == 0)
            {
                return "FreePress";
            }
            if (char.IsDigit(s[0]))
            {
                s = "_" + s;
            }
            return s;
        }

        // ------------------------------------------------------------------

        private static List<FileTemplate> Build()
        {
            List<FileTemplate> list = new List<FileTemplate>();

            // ---------- AutoLISP ----------
            list.Add(new FileTemplate
            {
                Category = "AutoLISP",
                Name = "AutoLISP 命令 (defun c:xxx)",
                Extension = ".lsp",
                CodeLanguage = "Lisp",
                Body =
";;; {name}.lsp —— 由 FreePress IDE 于 {date} 创建\n" +
";;; 说明：\n" +
"\n" +
"(vl-load-com)\n" +
"\n" +
";;; ---------------------------------------------------------------\n" +
";;; 命令：{symbol}\n" +
";;; ---------------------------------------------------------------\n" +
"(defun c:{symbol} ( / *error* oldosmode pt)\n" +
"  ;; 错误处理：命令异常时恢复系统变量，避免把用户环境留在半途\n" +
"  (defun *error* (msg)\n" +
"    (if oldosmode (setvar \"OSMODE\" oldosmode))\n" +
"    (if (not (member msg '(\"Function cancelled\" \"quit / exit abort\")))\n" +
"      (princ (strcat \"\\n错误: \" msg))\n" +
"    )\n" +
"    (princ)\n" +
"  )\n" +
"\n" +
"  (setq oldosmode (getvar \"OSMODE\"))\n" +
"  (setvar \"OSMODE\" 0)\n" +
"\n" +
"  (if (setq pt (getpoint \"\\n指定插入点: \"))\n" +
"    (progn\n" +
"      (princ (strcat \"\\n插入点: \" (rtos (car pt) 2 2) \", \" (rtos (cadr pt) 2 2)))\n" +
"    )\n" +
"  )\n" +
"\n" +
"  (setvar \"OSMODE\" oldosmode)\n" +
"  (princ)\n" +
")\n" +
"\n" +
";;; 未定义 c: 前缀的普通函数，可在其它文件里调用\n" +
"(defun {symbol}-main (pt / )\n" +
"  pt\n" +
")\n" +
"\n" +
"(princ \"\\n{name}.lsp 已加载。命令: {symbol}\")\n" +
"(princ)\n"
            });

            list.Add(new FileTemplate
            {
                Category = "AutoLISP",
                Name = "AutoLISP 函数库文件",
                Extension = ".lsp",
                CodeLanguage = "Lisp",
                Body =
";;; {name}.lsp —— 通用函数库（无命令，供其它文件 load 后调用）\n" +
";;; 创建于 {date}\n" +
"\n" +
"(defun {symbol}:list->string (lst sep / s)\n" +
"  (setq s \"\")\n" +
"  (foreach x lst\n" +
"    (setq s (if (= s \"\") (vl-princ-to-string x)\n" +
"              (strcat s sep (vl-princ-to-string x))))\n" +
"  )\n" +
"  s\n" +
")\n" +
"\n" +
"(defun {symbol}:ensure-layer (name color / )\n" +
"  (if (not (tblsearch \"LAYER\" name))\n" +
"    (entmake (list '(0 . \"LAYER\") (cons 2 name) '(70 . 0) (cons 62 color)))\n" +
"  )\n" +
"  name\n" +
")\n" +
"\n" +
"(princ \"\\n{name}.lsp 函数库已加载\")\n" +
"(princ)\n"
            });

            list.Add(new FileTemplate
            {
                Category = "AutoLISP",
                Name = "AutoLISP 菜单加载 (MNL)",
                Extension = ".mnl",
                CodeLanguage = "Lisp",
                Body =
";;; {name}.mnl —— 菜单加载时自动执行的 AutoLISP\n" +
";;; AutoCAD 在加载同名 .mnu/.mns/.cuix 时会自动 load 本文件\n" +
"\n" +
"(defun {symbol}:load (/ path)\n" +
"  (setq path (findfile \"{name}.lsp\"))\n" +
"  (if path (load path))\n" +
")\n" +
"\n" +
"({symbol}:load)\n" +
"(princ)\n"
            });

            list.Add(new FileTemplate
            {
                Category = "AutoLISP",
                Name = "LISP 工程文件 (.prj)",
                Extension = ".prj",
                CodeLanguage = "Text",
                Body =
";; Visual LISP 工程文件（FreePress IDE 也按此顺序加载/检查）\n" +
";; {name}.prj 创建于 {date}\n" +
"\n" +
"(defun-project {name})\n" +
"\n" +
":OWN-LIST \"{name}\"\n" +
"\n" +
";; 依赖顺序：被依赖的文件写在前面\n" +
";; file=D:\\path\\a.lsp\n"
            });

            // ---------- C# ----------
            list.Add(new FileTemplate
            {
                Category = "C#",
                Name = "C# 类",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
"using System;\n" +
"using System.Collections.Generic;\n" +
"\n" +
"namespace {ns}\n" +
"{\n" +
"    /// <summary>{name}：{date} 创建。</summary>\n" +
"    public sealed class {ns}\n" +
"    {\n" +
"        public void Run()\n" +
"        {\n" +
"            throw new NotImplementedException();\n" +
"        }\n" +
"    }\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "C#",
                Name = "C# AutoCAD 命令 (CommandMethod)",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
"using System;\n" +
"using Autodesk.AutoCAD.ApplicationServices;\n" +
"using Autodesk.AutoCAD.EditorInput;\n" +
"using Autodesk.AutoCAD.Runtime;\n" +
"\n" +
"namespace {ns}\n" +
"{\n" +
"    /// <summary>AutoCAD 命令入口：命令行输入 {symbol} 触发。</summary>\n" +
"    public sealed class {ns}Commands\n" +
"    {\n" +
"        [CommandMethod(\"{symbol}\")]\n" +
"        public void Run()\n" +
"        {\n" +
"            Document doc = Application.DocumentManager.MdiActiveDocument;\n" +
"            if (doc == null) return;\n" +
"            Editor ed = doc.Editor;\n" +
"\n" +
"            var opt = new PromptPointOptions(\"\\n指定插入点: \");\n" +
"            PromptPointResult res = ed.GetPoint(opt);\n" +
"            if (res.Status != PromptStatus.OK) return;\n" +
"\n" +
"            ed.WriteMessage(\"\\n插入点: {0}, {1}\", res.Value.X, res.Value.Y);\n" +
"        }\n" +
"    }\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "C#",
                Name = "C# 控制台入口",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
"using System;\n" +
"\n" +
"namespace {ns}\n" +
"{\n" +
"    internal static class Program\n" +
"    {\n" +
"        private static int Main(string[] args)\n" +
"        {\n" +
"            Console.WriteLine(\"{name} 启动，参数 {0} 个\", args.Length);\n" +
"            return 0;\n" +
"        }\n" +
"    }\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "C#",
                Name = "C# 单元测试 (MSTest)",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
"using Microsoft.VisualStudio.TestTools.UnitTesting;\n" +
"\n" +
"namespace {ns}\n" +
"{\n" +
"    [TestClass]\n" +
"    public class {ns}Tests\n" +
"    {\n" +
"        [TestMethod]\n" +
"        public void 应当通过()\n" +
"        {\n" +
"            Assert.IsTrue(true);\n" +
"        }\n" +
"    }\n" +
"}\n"
            });

            // ---------- XAML ----------
            list.Add(new FileTemplate
            {
                Category = "XAML",
                Name = "WPF 窗口 (Window)",
                Extension = ".xaml",
                CodeLanguage = "XAML",
                Body =
"<Window x:Class=\"{ns}.{ns}Window\"\n" +
"        xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
"        xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"\n" +
"        Title=\"{name}\" Height=\"600\" Width=\"900\"\n" +
"        WindowStartupLocation=\"CenterScreen\">\n" +
"    <Grid Margin=\"12\">\n" +
"        <Grid.RowDefinitions>\n" +
"            <RowDefinition Height=\"Auto\"/>\n" +
"            <RowDefinition Height=\"*\"/>\n" +
"            <RowDefinition Height=\"Auto\"/>\n" +
"        </Grid.RowDefinitions>\n" +
"\n" +
"        <TextBlock Grid.Row=\"0\" Text=\"{name}\" FontSize=\"18\" FontWeight=\"Bold\" Margin=\"0,0,0,8\"/>\n" +
"\n" +
"        <Border Grid.Row=\"1\" BorderBrush=\"#DDD\" BorderThickness=\"1\" Padding=\"8\">\n" +
"            <TextBlock Text=\"内容区\" Foreground=\"#666\"/>\n" +
"        </Border>\n" +
"\n" +
"        <StackPanel Grid.Row=\"2\" Orientation=\"Horizontal\" HorizontalAlignment=\"Right\" Margin=\"0,8,0,0\">\n" +
"            <Button Content=\"确定\" Width=\"88\" Height=\"28\" Margin=\"0,0,8,0\" IsDefault=\"True\"/>\n" +
"            <Button Content=\"取消\" Width=\"88\" Height=\"28\" IsCancel=\"True\"/>\n" +
"        </StackPanel>\n" +
"    </Grid>\n" +
"</Window>\n"
            });

            list.Add(new FileTemplate
            {
                Category = "XAML",
                Name = "WPF 用户控件 (UserControl)",
                Extension = ".xaml",
                CodeLanguage = "XAML",
                Body =
"<UserControl x:Class=\"{ns}.{ns}Control\"\n" +
"             xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
"             xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n" +
"    <Grid>\n" +
"        <TextBlock Text=\"{name}\" HorizontalAlignment=\"Center\" VerticalAlignment=\"Center\"/>\n" +
"    </Grid>\n" +
"</UserControl>\n"
            });

            list.Add(new FileTemplate
            {
                Category = "XAML",
                Name = "WPF 资源字典 (ResourceDictionary)",
                Extension = ".xaml",
                CodeLanguage = "XAML",
                Body =
"<ResourceDictionary xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"\n" +
"                    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">\n" +
"    <SolidColorBrush x:Key=\"AccentBrush\" Color=\"#0A84FF\"/>\n" +
"    <Style x:Key=\"TitleText\" TargetType=\"TextBlock\">\n" +
"        <Setter Property=\"FontSize\" Value=\"18\"/>\n" +
"        <Setter Property=\"FontWeight\" Value=\"Bold\"/>\n" +
"    </Style>\n" +
"</ResourceDictionary>\n"
            });

            // ---------- 其他 ----------
            list.Add(new FileTemplate
            {
                Category = "其他",
                Name = "JSON 配置",
                Extension = ".json",
                CodeLanguage = "JSON",
                Body =
"{\n" +
"  \"name\": \"{name}\",\n" +
"  \"version\": \"1.0.0\",\n" +
"  \"created\": \"{date}\"\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "其他",
                Name = "Markdown 文档",
                Extension = ".md",
                CodeLanguage = "Markdown",
                Body =
"# {name}\n" +
"\n" +
"> 创建于 {date}\n" +
"\n" +
"## 说明\n" +
"\n" +
"## 用法\n" +
"\n" +
"```lisp\n" +
";; 示例\n" +
"```\n"
            });

            list.Add(new FileTemplate
            {
                Category = "其他",
                Name = "纯文本",
                Extension = ".txt",
                CodeLanguage = "Text",
                Body = ""
            });

            return list;
        }
    }
}
