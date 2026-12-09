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
            if (string.Equals(template.Extension, ".dlx", StringComparison.OrdinalIgnoreCase))
            {
                // .dlx 不是普通文本模板：结构必须和 NX 自己保存的一致，交给 Dlx 模块生成
                return FreePressIde.Dlx.DlxStarter.Create(baseName, baseName + ".dlx");
            }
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

            // ---------- C++ (ObjectARX) ----------
            list.Add(new FileTemplate
            {
                Category = "C++ (ObjectARX)",
                Name = "ObjectARX C++ 命令入口 (acrxEntryPoint)",
                Extension = ".cpp",
                CodeLanguage = "C++",
                Body =
@"// {name}.cpp —— ObjectARX 命令入口（创建于 {date}）
// 编译：同一份源码可用 build-multi.ps1 循环编译到各 AutoCAD 版本
#include ""arxHeaders.h""

// 命令实现：在 AutoCAD 命令行输入 {symbol} 触发
static void ForgeCommand()
{
    AcGePoint3d pt;
    if (acedGetPoint(NULL, _T(""\n指定插入点: ""), asDblArray(pt)) != RTNORM)
    {
        return;
    }
    acutPrintf(_T(""\n插入点: %.2f, %.2f""), pt.x, pt.y);
}

// ARX 模块入口：加载/卸载时注册命令
extern ""C"" ACXPORT int acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt)
{
    switch (msg)
    {
    case AcRx::kInitAppMsg:
        acrxDynamicLinker->unlockApplication(pkt);
        acrxRegisterAppMDIAware(pkt);
        acedRegCmds->addCommand(_T(""FREEPRESS""), _T(""{symbol}""), _T(""{symbol}""),
            ACRX_CMD_MODAL, ForgeCommand);
        break;

    case AcRx::kUnloadAppMsg:
        acedRegCmds->removeGroup(_T(""FREEPRESS""));
        break;

    default:
        break;
    }
    return AcRx::kRetOK;
}
"
            });

            list.Add(new FileTemplate
            {
                Category = "C++ (ObjectARX)",
                Name = "ObjectARX 导出定义 (.def)",
                Extension = ".def",
                CodeLanguage = "Text",
                Body =
@"; {name}.def —— ARX 模块导出（没有它 AutoCAD 找不到 acrxEntryPoint）
LIBRARY {symbol}
EXPORTS
    acrxEntryPoint
    acrxGetApiVersion
"
            });

            list.Add(new FileTemplate
            {
                Category = "C++ (ObjectARX)",
                Name = "CAD 多版本构建脚本 (build-multi.ps1)",
                Extension = ".ps1",
                CodeLanguage = "Text",
                Body =
@"# {name} —— 一次编译多个 AutoCAD 版本（{date}）
# 用法：powershell -File build-multi.ps1 [-NoPause]
param([switch]$NoPause)
$ErrorActionPreference = 'Stop'
$Proj = Join-Path $PSScriptRoot '{name}.vcxproj'
$Versions = @('2018', '2020', '2022', '2024', '2025', '2026')
$Failed = @()

foreach ($v in $Versions) {
    Write-Host ""==== 编译 AutoCAD $v ===="" -ForegroundColor Cyan
    & msbuild $Proj /p:Configuration=Release /p:Platform=x64 /p:AcadVersion=$v /m /nologo
    if ($LASTEXITCODE -ne 0) { $Failed += $v }
}

if ($Failed.Count -gt 0) {
    Write-Host (""失败版本: "" + ($Failed -join ', ')) -ForegroundColor Red
} else {
    Write-Host '全部版本编译完成' -ForegroundColor Green
}
if (-not $NoPause -and -not [Console]::IsInputRedirected) { Read-Host '按 Enter 关闭窗口' }
"
            });

            // ---------- UG / NX ----------
            list.Add(new FileTemplate
            {
                Category = "UG / NX",
                Name = "NXOpen C# 程序入口",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
@"using System;
using NXOpen;
using NXOpen.UF;

namespace {ns}
{
    /// <summary>{name}：NXOpen C# 入口（{date}）。</summary>
    public class Program
    {
        private static Session _session;

        public static void Main(string[] args)
        {
            _session = Session.GetSession();
            try
            {
                UFSession uf = UFSession.GetUFSession();
                Part workPart = _session.Parts.Work;
                if (workPart == null)
                {
                    NXMessageBox.Show(""没有打开的部件。"", ""{name}"",
                        NXMessageBox.DialogType.Error, NXMessageBox.ButtonType.Ok);
                    return;
                }

                NXMessageBox.Show(""当前部件: "" + workPart.Name, ""{name}"",
                    NXMessageBox.DialogType.Information, NXMessageBox.ButtonType.Ok);
            }
            catch (Exception ex)
            {
                NXMessageBox.Show(ex.Message, ""{name} 出错"",
                    NXMessageBox.DialogType.Error, NXMessageBox.ButtonType.Ok);
            }
            finally
            {
                _session.Dispose();
            }
        }

        public static int GetUnloadOption(string arg)
        {
            // 立即卸载：重新编译后再次运行即可，不必重启 NX
            return (int)Session.LibraryUnloadOption.Immediately;
        }
    }
}
"
            });

            list.Add(new FileTemplate
            {
                Category = "UG / NX",
                Name = "NXOpen C++ 入口 (ufusr)",
                Extension = ".cpp",
                CodeLanguage = "C++",
                Body =
@"// {name}.cpp —— NXOpen C++ (UFUNC) 入口（创建于 {date}）
// 编译成 dll 后放到 NX 的 startup 目录，NX 启动时自动加载
#include <uf.h>
#include <uf_ui.h>
#include <uf_part.h>

extern ""C"" DllExport void ufusr(char* param, int* retCode, int paramLen)
{
    *retCode = 0;
    UF_initialize();

    tag_t workPart = UF_NULL;
    UF_PART_ask_display_part(&workPart);
    if (workPart == UF_NULL)
    {
        UF_UI_write_listing_window(""{name}: 当前没有打开的部件\n"");
    }
    else
    {
        char name[133] = """";
        UF_PART_ask_part_name(workPart, name);
        UF_UI_write_listing_window(""{name}: 当前部件 "");
        UF_UI_write_listing_window(name);
        UF_UI_write_listing_window(""\n"");
    }

    UF_terminate();
}

extern ""C"" DllExport int ufusr_ask_unload(void)
{
    // 退出 NX 时卸载
    return (int)UF_UNLOAD_UG_TERMINATE;
}
"
            });

            list.Add(new FileTemplate
            {
                Category = "UG / NX",
                Name = "GRIP 程序 (.grip)",
                Extension = ".grip",
                CodeLanguage = "Text",
                Body =
@"$$ {name}.grip —— GRIP 源文件（创建于 {date}）
$$ 编译：gripnc.exe {name}.grip 生成 {name}.grx，放到 NX 的 application 目录
NUMBER/NUM,1
MESSG/'{name}: GRIP 已运行'
DO/0,NUM,1
   MESSG/'计数器 = ',^NUM
ENDDO
HALT
"
            });

            list.Add(new FileTemplate
            {
                Category = "UG / NX",
                Name = "BlockStyler 对话框 (.dlx)",
                Extension = ".dlx",
                CodeLanguage = "XAML",
                // 正文由 DlxStarter 现场生成（真实 NX 结构，块来自真实模板库），这里不再手写 XML
                Body = string.Empty
            });

            list.Add(new FileTemplate
            {
                Category = "UG / NX",
                Name = "BlockStyler C# 回调",
                Extension = ".cs",
                CodeLanguage = "C#",
                Body =
@"using System;
using NXOpen;
using NXOpen.BlockStyler;

namespace {ns}
{
    /// <summary>{name}：与同名 .dlx 配套的 BlockStyler 回调（创建于 {date}）。</summary>
    public class {ns}Dialog
    {
        private BlockDialog _dialog;
        private BlockControl _text1;
        private BlockControl _button1;
        private BlockControl _button2;

        public {ns}Dialog()
        {
            _dialog = Session.GetSession().UI.CreateDialog(""{name}.dlx"");
            _text1 = _dialog.GetBlock(""text1"");
            _button1 = _dialog.GetBlock(""button1"");
            _button2 = _dialog.GetBlock(""button2"");
        }

        public int Show()
        {
            _dialog.Show();
            return _dialog.DialogResponse;
        }

        public void OnValueChanged(BlockControl block)
        {
            if (block == _text1)
            {
                // 文本变化时联动其它控件
            }
        }

        public void OnButtonPressed(BlockControl block)
        {
            if (block == _button1) _dialog.Close(0);
            else if (block == _button2) _dialog.Close(1);
        }
    }
}
"
            });

            // ---------- DCL ----------
            list.Add(new FileTemplate
            {
                Category = "DCL",
                Name = "DCL 对话框",
                Extension = ".dcl",
                CodeLanguage = "DCL",
                Body =
";; {name}.dcl —— DCL 对话框（创建于 {date}）\n" +
"{name}_dialog : dialog {\n" +
"  label = \"{name}\";\n" +
"  : column {\n" +
"    : text { label = \"请输入参数：\"; }\n" +
"    : edit_box { key = \"txtValue\"; edit_width = 24; }\n" +
"    : row {\n" +
"      : button { key = \"btnOk\"; label = \"确定\"; is_default = true; }\n" +
"      : button { key = \"btnCancel\"; label = \"取消\"; is_cancel = true; }\n" +
"    }\n" +
"  }\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "DCL",
                Name = "FDCL 对话框（JSON）",
                Extension = ".fdcl",
                CodeLanguage = "JSON",
                Body =
"{\n" +
"  \"sourcePath\": \"\",\n" +
"  \"dialogs\": [\n" +
"    {\n" +
"      \"type\": \"Dialog\",\n" +
"      \"key\": \"main\",\n" +
"      \"name\": \"{name}\",\n" +
"      \"properties\": [\n" +
"        { \"name\": \"Text\", \"value\": \"{name}\", \"category\": \"常用\" },\n" +
"        { \"name\": \"Width\", \"value\": \"420\", \"category\": \"布局\" },\n" +
"        { \"name\": \"Height\", \"value\": \"220\", \"category\": \"布局\" }\n" +
"      ],\n" +
"      \"children\": [\n" +
"        {\n" +
"          \"type\": \"Label\", \"key\": \"lblTip\", \"name\": \"\",\n" +
"          \"properties\": [ { \"name\": \"Text\", \"value\": \"FDCL 对话框\", \"category\": \"常用\" } ],\n" +
"          \"children\": []\n" +
"        },\n" +
"        {\n" +
"          \"type\": \"OkCancel\", \"key\": \"btns\", \"name\": \"\",\n" +
"          \"properties\": [], \"children\": []\n" +
"        }\n" +
"      ]\n" +
"    }\n" +
"  ]\n" +
"}\n"
            });

            list.Add(new FileTemplate
            {
                Category = "DCL",
                Name = "OpenDCL 调用骨架 (.lsp)",
                Extension = ".lsp",
                CodeLanguage = "Lisp",
                Body =
";;; {name}.lsp —— OpenDCL 调用骨架（需要同目录 {name}.odcl）\n" +
"(vl-load-com)\n" +
"\n" +
"(defun c:{symbol} ( / dclId)\n" +
"  (setq dclId (dcl-Project-Load (findfile \"{name}.odcl\")))\n" +
"  (if dclId\n" +
"    (dcl-Form-Show \"MyProject/Form1\")\n" +
"    (princ \"\\n找不到 {name}.odcl：请用 OpenDCL Studio 生成后放到本目录\")\n" +
"  )\n" +
"  (princ)\n" +
")\n" +
"(princ)\n"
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
