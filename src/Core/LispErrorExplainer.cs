using System;
using System.Collections.Generic;
using System.Text;

namespace FreePress.LispDebugger.Core
{
    public sealed class ErrorExplanation
    {
        public string Category { get; set; }
        public string FriendlyMessage { get; set; }
        public string Suggestion { get; set; }

        public ErrorExplanation()
        {
            Category = "运行时错误";
            FriendlyMessage = string.Empty;
            Suggestion = string.Empty;
        }
    }

    /// <summary>
    /// 把 AutoLISP / AutoCAD 的英文错误消息翻译成更容易理解的中文说明。
    /// 只做消息解释，不改变原始错误。
    /// </summary>
    public static class LispErrorExplainer
    {
        public static ErrorExplanation Explain(string rawMessage)
        {
            string raw = TextUtil.OneLine(rawMessage ?? string.Empty).Trim();
            if (raw.StartsWith("ERR|", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(4).Trim();
            }
            if (raw.StartsWith("; error:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(8).Trim();
            }
            if (raw.StartsWith("; 错误:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(5).Trim();
            }
            if (raw.StartsWith("错误:", StringComparison.OrdinalIgnoreCase))
            {
                raw = raw.Substring(3).Trim();
            }

            ErrorExplanation result = new ErrorExplanation
            {
                FriendlyMessage = raw.Length == 0 ? "未知错误（AutoLISP 没有返回错误消息）" : raw,
                Suggestion = "查看原始错误消息，并在出错位置附近检查变量值和函数参数。"
            };

            string lower = raw.ToLowerInvariant();

            if (Contains(lower, "acedinvoke"))
            {
                // 保留 acedInvoke 的真实状态码与尝试记录，不要折叠成一句套话，
                // 否则用户看不到 -5001 等关键信息，无法继续定位。
                result.Category = "调用层错误";
                result.FriendlyMessage = raw;
                result.Suggestion = "acedInvoke 是 AutoCAD 原生的 AutoLISP 求值接口。状态 -5001(RTERROR) 表示 LISP 求值层报错：请查看 AutoCAD 命令行是否打印了更具体的 LISP 错误；也可改用“逐表单调试”定位到具体表单。";
                return result;
            }

            if (Contains(lower, "malformed list") || Contains(raw, "列表有缺陷") || Contains(raw, "错误的列表"))
            {
                result.Category = "语法/结构错误";
                result.FriendlyMessage = "列表结构不完整或括号不匹配（malformed list）";
                result.Suggestion = "运行“语法检查”，重点检查报错行附近的 ( ) 是否成对，以及字符串引号是否闭合。";
                return result;
            }

            if (Contains(lower, "extra right paren") || Contains(raw, "多余的右括号"))
            {
                result.Category = "语法/结构错误";
                result.FriendlyMessage = "多余的右括号";
                result.Suggestion = "删除多余的 )，或检查前面是否漏写了 (。";
                return result;
            }

            if (Contains(lower, "no function definition") || Contains(raw, "未定义函数") || Contains(raw, "无函数定义"))
            {
                string name = ExtractAfter(raw, "no function definition:");
                if (name.Length == 0)
                {
                    name = ExtractAfter(raw, "未定义函数");
                }
                if (name.Length == 0)
                {
                    name = ExtractAfter(raw, "无函数定义");
                }
                result.Category = "未定义函数";
                result.FriendlyMessage = name.Length > 0
                    ? "调用了不存在的函数：" + name.Trim()
                    : "调用了不存在的函数";
                result.Suggestion = "检查函数名拼写；如果函数来自其他文件，先加载依赖文件；命令函数必须定义成 (defun c:名称 ...)。";
                return result;
            }

            if (Contains(lower, "bad function"))
            {
                result.Category = "无效函数";
                result.FriendlyMessage = "表达式不是一个可调用的函数（bad function）";
                result.Suggestion = "检查函数调用的第一个元素；如果它是变量，确认变量中保存的是函数或 lambda，而不是 nil/字符串/列表。";
                return result;
            }

            if (Contains(lower, "too few arguments") || Contains(raw, "参数太少"))
            {
                result.Category = "参数数量错误";
                result.FriendlyMessage = "函数参数太少";
                result.Suggestion = "检查报错位置附近的函数调用，补全必需参数。";
                return result;
            }

            if (Contains(lower, "too many arguments") || Contains(raw, "参数太多"))
            {
                result.Category = "参数数量错误";
                result.FriendlyMessage = "函数参数太多";
                result.Suggestion = "检查是否多写了参数，或把多余表达式放进 (progn ...)。";
                return result;
            }

            if (Contains(lower, "bad argument type") || Contains(raw, "参数类型错误") || Contains(raw, "数据类型错误"))
            {
                // 中文版 CAD 报的是“参数类型错误: stringp nil”，英文版是“bad argument type: stringp nil”。
                string type = ExtractAfter(raw, "bad argument type:");
                if (type.Length == 0)
                {
                    type = ExtractAfter(raw, "参数类型错误");
                }
                if (type.Length == 0)
                {
                    type = ExtractAfter(raw, "数据类型错误");
                }
                string typeName = type.Length > 0 ? type.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)[0] : string.Empty;
                result.Category = "参数类型错误";
                result.FriendlyMessage = typeName.Length > 0
                    ? "参数类型错误：需要 " + DescribeType(typeName) + "（" + typeName + "）"
                    : "参数类型错误（bad argument type）";
                result.Suggestion = "检查报错位置附近的变量值；常见原因是 nil、空字符串、空选择集，或点坐标/图元名传错。";
                return result;
            }

            if (Contains(lower, "divide by zero") || Contains(raw, "除数为零") || Contains(raw, "除以零"))
            {
                result.Category = "数学错误";
                result.FriendlyMessage = "除数为零";
                result.Suggestion = "在执行除法前判断除数是否为 0，尤其是由用户输入或图元数据计算出的值。";
                return result;
            }

            if (Contains(lower, "bad point") || Contains(raw, "点参数") || Contains(lower, "pointp"))
            {
                result.Category = "点坐标错误";
                result.FriendlyMessage = "点坐标参数无效";
                result.Suggestion = "确认传入的是长度为 2 或 3 的数值列表，例如 (list x y) 或 (list x y z)，且元素都是实数。";
                return result;
            }

            if (Contains(lower, "automation error") || Contains(lower, "activex") || Contains(raw, "自动化错误"))
            {
                result.Category = "ActiveX/COM 错误";
                result.FriendlyMessage = "ActiveX/COM 调用失败";
                result.Suggestion = "先执行 (vl-load-com) 初始化 ActiveX；再检查对象是否已释放、方法名和参数是否正确。";
                return result;
            }

            if (Contains(lower, "quit / exit abort") || Contains(lower, "quit") || Contains(raw, "退出"))
            {
                result.Category = "用户中断";
                result.FriendlyMessage = "加载被 quit/exit 取消";
                result.Suggestion = "这不是语法错误；文件中的代码主动退出了加载。检查是否调用了 (exit) 或 (quit)。";
                return result;
            }

            if (Contains(lower, "console break") || Contains(lower, "function cancelled") || Contains(raw, "取消"))
            {
                result.Category = "用户中断";
                result.FriendlyMessage = "用户按 ESC 或取消了命令";
                result.Suggestion = "如果在命令执行中按了 ESC，这属于正常中断；否则检查代码是否主动退出，或命令是否被其他插件取消。";
                return result;
            }

            if (Contains(lower, "file not found") || Contains(lower, "cannot open") ||
                Contains(lower, "no such file") || Contains(raw, "找不到文件") || Contains(raw, "无法打开"))
            {
                result.Category = "文件错误";
                result.FriendlyMessage = "文件不存在或无法打开";
                result.Suggestion = "检查路径、文件权限，以及 VLX/FAS 依赖的模块是否完整。";
                return result;
            }

            if (Contains(lower, "permission denied") || Contains(lower, "access is denied") || Contains(raw, "拒绝访问"))
            {
                result.Category = "文件权限";
                result.FriendlyMessage = "没有权限读取或写入文件";
                result.Suggestion = "关闭占用文件的程序，或把文件复制到可写目录后重试。";
                return result;
            }

            if (Contains(lower, "bad real number") || Contains(lower, "bad number"))
            {
                result.Category = "数值错误";
                result.FriendlyMessage = "数值格式无效";
                result.Suggestion = "检查数值字符串是否包含非法字符，或把字符串转换为数字后再参与运算。";
                return result;
            }

            if (Contains(lower, "bad selection set") || Contains(lower, "selection set"))
            {
                result.Category = "选择集错误";
                result.FriendlyMessage = "选择集无效或为空";
                result.Suggestion = "检查 ssget 的返回值；在使用选择集前判断是否为 nil。";
                return result;
            }

            if (Contains(lower, "bad entity") || Contains(lower, "lentityp") || Contains(raw, "图元"))
            {
                result.Category = "图元错误";
                result.FriendlyMessage = "图元名或图元对象无效";
                result.Suggestion = "确认图元仍然存在、没有被删除，并且是在正确的数据库/文档中打开。";
                return result;
            }

            if (Contains(lower, "load failed") || Contains(raw, "加载失败"))
            {
                result.Category = "加载失败";
                result.FriendlyMessage = "AutoLISP load 调用失败";
                result.Suggestion = "运行语法检查，并确认文件编码、路径和依赖文件都正确。";
                return result;
            }

            if (Contains(lower, "vl-catch-all") || Contains(lower, "catch-all"))
            {
                result.Category = "异常对象";
                result.FriendlyMessage = "捕获到 AutoLISP 异常对象";
                result.Suggestion = "使用 (vl-catch-all-error-message ...) 读取详细信息后再判断。";
                return result;
            }

            // ObjectARX / .NET 插件的常见错误码：这些名字直接出现在异常消息里，
            // 对 .NET 插件排查非常关键，单独给出中文说明。
            if (Contains(lower, "enullobjectid") || Contains(lower, "null objectid"))
            {
                result.Category = "ObjectARX 错误";
                result.FriendlyMessage = "对象 ID 为空（eNullObjectId）";
                result.Suggestion = "检查 ObjectId 是否来自有效的图元/块表记录；删除过的对象其 ObjectId 会变成空。";
                return result;
            }

            if (Contains(lower, "enotopenforwrite") || Contains(lower, "not open for write"))
            {
                result.Category = "ObjectARX 错误";
                result.FriendlyMessage = "对象没有以写方式打开（eNotOpenForWrite）";
                result.Suggestion = "用 Transaction.GetObject(id, OpenMode.ForWrite) 打开对象后再修改。";
                return result;
            }

            if (Contains(lower, "elockviolation") || Contains(lower, "lock violation"))
            {
                result.Category = "ObjectARX 错误";
                result.FriendlyMessage = "文档被锁定（eLockViolation）";
                result.Suggestion = "在修改数据库前加 Document.LockDocument()，用 using 确保释放。";
                return result;
            }

            if (Contains(lower, "einvalidinput") || Contains(raw, "无效输入"))
            {
                result.Category = "ObjectARX 错误";
                result.FriendlyMessage = "参数或输入无效（eInvalidInput）";
                result.Suggestion = "检查传入的点、选择集、ObjectId 是否有效，以及是否为空集合。";
                return result;
            }

            if (Contains(lower, "typeinitializationexception") || Contains(raw, "类型初始值设定项"))
            {
                result.Category = ".NET 插件错误";
                result.FriendlyMessage = "类型初始化失败（TypeInitializationException），通常是依赖 DLL 缺失或版本不匹配";
                result.Suggestion = "确认插件依赖的第三方 DLL（含资源 DLL，如 zh-CN 子目录）都在 DLL 搜索路径中；查看 InnerException 的第一层原因。";
                return result;
            }

            if (Contains(lower, "nullreferenceexception") || Contains(raw, "未将对象引用设置到对象的实例") ||
                Contains(raw, "对象引用未设置为对象的实例"))
            {
                result.Category = ".NET 插件错误";
                result.FriendlyMessage = "空引用异常（NullReferenceException）";
                result.Suggestion = "定位到报错的 .NET 代码行，检查对象是否尚未创建、已被释放，或属性返回了 null。";
                return result;
            }

            if (Contains(lower, "invalidcastexception") || Contains(raw, "指定的转换无效"))
            {
                result.Category = ".NET 插件错误";
                result.FriendlyMessage = "类型转换失败（InvalidCastException）";
                result.Suggestion = "确认被转换对象的实际类型；CAD 的 Transaction/Entity 派生类需要按具体类型转换。";
                return result;
            }

            if (Contains(lower, "badimageformat") || Contains(raw, "不是有效的 Win32"))
            {
                result.Category = ".NET 插件错误";
                result.FriendlyMessage = "程序集位数或格式不匹配（BadImageFormatException）";
                result.Suggestion = "64 位 CAD 只能加载 64 位 DLL；确认编译目标平台是 x64 且引用的 ObjectARX 版本匹配。";
                return result;
            }

            if (Contains(lower, "fileload") || Contains(lower, "could not load file or assembly") ||
                Contains(raw, "无法加载文件或程序集"))
            {
                result.Category = ".NET 插件错误";
                result.FriendlyMessage = "无法加载程序集，通常是缺少依赖 DLL";
                result.Suggestion = "把依赖 DLL 放到插件 DLL 同目录或 DLL 子目录；检查程序集版本号是否与引用一致。";
                return result;
            }

            return result;
        }

        private static bool Contains(string haystack, string needle)
        {
            return haystack != null && needle != null && haystack.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string ExtractAfter(string text, string marker)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(marker))
            {
                return string.Empty;
            }

            int index = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
            {
                return string.Empty;
            }

            string value = text.Substring(index + marker.Length).Trim();
            int end = value.IndexOfAny(new[] { '\r', '\n', ';' });
            if (end >= 0)
            {
                value = value.Substring(0, end).Trim();
            }
            return value.Trim(' ', '\t', ':', '.', '"');
        }

        private static string DescribeType(string typeName)
        {
            switch ((typeName ?? string.Empty).ToLowerInvariant())
            {
                case "stringp":
                case "string":
                    return "字符串";
                case "numberp":
                case "realp":
                case "fixnump":
                case "integerp":
                case "intp":
                case "real":
                    return "数字";
                case "listp":
                case "consp":
                case "list":
                    return "列表";
                case "symbolp":
                case "symbol":
                    return "符号";
                case "lentityp":
                case "enamep":
                case "entity":
                    return "图元名";
                case "vla-object":
                case "vla-objectp":
                    return "ActiveX 对象";
                case "picksetp":
                case "selection set":
                    return "选择集";
                case "pointp":
                case "point":
                    return "点坐标";
                case "functionp":
                case "subrp":
                case "usubrp":
                    return "函数";
                default:
                    return "其他类型";
            }
        }
    }
}
