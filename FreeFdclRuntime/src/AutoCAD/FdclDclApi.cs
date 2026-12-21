using System;
using System.Collections.Generic;
using System.Globalization;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// ODCL 兼容名层 —— .NET 侧注册的 dcl-* / dcl_* 函数。
    ///
    /// 为什么这层必须是 .NET 而不是 LISP 垫片：
    ///   AutoLISP 的 defun 参数个数是固定的，`(dcl-Project-Load p)`、
    ///   `(dcl-Project-Load p T)`、`(dcl-Form-Show f)`、`(dcl-Form-Show f T)`
    ///   这种「同一个函数 1~3 个参数混用」的老代码一调就报「参数太多/太少」。
    ///   只有托管 LispFunction 才能接收不定长 ResultBuffer。
    ///
    /// ★★ 参数校验口径（本项目自有实现，依据各函数的公开参数表）：
    ///    · 每个函数按「必选 / 可选」逐个消费实参，消费完还有剩余即判「参数太多」；
    ///    · 未取到必选实参判「参数太少」；类型不符判「参数类型错误」；
    ///    · 失败时弹「FDCL 运行时错误」框，正文为「错误 / 函数 / 参数」三项；
    ///    · 找不到表单/控件 → "没有对象实例"；
    ///    · dcl-SuppressMessages / dcl-HideErrorMsgBox 抑制后不弹窗。
    ///
    /// ★★ 注册表必须与 Fdcl.bootstrap.lsp 严格遵守分工，否则会刷屏
    ///    「用户警告: 给保护符号赋值: dcl-Control-GetText &lt;- #&lt;USUBR ...&gt;」：
    ///    托管注册的函数名在 AutoLISP 里是**受保护符号**，垫片再用 defun 覆盖同名
    ///    就会给每个名字吐一条警告（功能仍生效，但每次 NETLOAD 刷几十行噪音）。
    ///
    ///    分工原则：
    ///      - 需要「变参」或「返回值无标量语义」的（Set/Show/Close/Add/Clear/Insert…）
    ///        只在 .NET 注册，垫片不碰；
    ///      - 需要「标量返回值」的取值函数（GetText/GetCount/GetCurSel/IsEnabled…）
    ///        只在垫片用 defun 实现（内部调 fdcl:* 原语再取 car），.NET 不注册同名。
    ///    这样两边永不撞名，NETLOAD 后命令行一条警告都不会有。
    /// </summary>
    public static class FdclDclApi
    {
        // ============ 项目 ============

        // (dcl_Project_Load <FileName> [ForceReload] [ProjectKey])
        // 内部 fdcl:project-load 的参数顺序是 (path key reload)，这里重排。
        [LispFunction("dcl-Project-Load")]
        [LispFunction("dcl_Project_Load")]
        public static ResultBuffer ProjectLoad(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Project-Load", args);
                string path;
                if (!a.TakeText(out path)) return Lisp.ToNil();
                if (string.IsNullOrEmpty(path))
                {
                    // 原版：sPath.IsEmpty() → RSERR（不弹窗）
                    FdclSession.Log("dcl-Project-Load 空路径");
                    return Lisp.ToNil();
                }
                bool force;
                string key = null;
                if (a.TakeFlag(out force, true))
                {
                    if (!a.TakeText(out key, true)) key = null;
                }
                if (!a.RejectExtra()) return Lisp.ToNil();

                var list = new List<TypedValue>();
                list.Add(TextTv(path));
                list.Add(key == null ? new TypedValue((int)LispDataType.Nil) : TextTv(key));
                list.Add(force ? new TypedValue((int)LispDataType.T_atom) : new TypedValue((int)LispDataType.Nil));
                return FdclLispApi.ProjectLoad(new ResultBuffer(list.ToArray()));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Project-Load", ex);
        }
    }

        [LispFunction("dcl-Project-Unload")]
        [LispFunction("dcl_Project_Unload")]
        public static ResultBuffer ProjectUnload(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Project-Unload", args);
                string key;
                if (!a.TakeText(out key)) return Lisp.ToNil();
                bool force;
                a.TakeFlag(out force, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                return FdclLispApi.ProjectUnload(new ResultBuffer(TextTv(key)));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Project-Unload", ex);
        }
    }

        // ============ 表单 ============

        [LispFunction("dcl-Form-Show")]
        [LispFunction("dcl_Form_Show")]
        public static ResultBuffer FormShow(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Form-Show", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                // 原版：给了 X 就必须给 Y
                int x, y;
                if (a.TakeInt(out x, true))
                {
                    if (!a.TakeInt(out y)) return Lisp.ToNil();
                }
                if (!a.RejectExtra()) return Lisp.ToNil();
                return ShowFormByName(path, a);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Form-Show", ex);
        }
    }

        [LispFunction("dcl-Form-Close")]
        [LispFunction("dcl_Form_Close")]
        public static ResultBuffer FormClose(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Form-Close", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int status;
                a.TakeInt(out status, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (FdclSession.FindForm(path) == null) return Lisp.ToNil(); // 原版 dialog not found → nil，静默
                return FdclLispApi.FormClose(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Form-Close", ex);
        }
    }

        [LispFunction("dcl-Form-Hide")]
        [LispFunction("dcl_Form_Hide")]
        public static ResultBuffer FormHide(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Form-Hide", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (FdclSession.FindForm(path) == null) return Lisp.ToNil();
                return FdclLispApi.FormHide(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Form-Hide", ex);
        }
    }

        [LispFunction("dcl-Form-SetTitle")]
        [LispFunction("dcl_Form_SetTitle")]
        public static ResultBuffer FormSetTitle(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Form-SetTitle", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string title;
                if (!a.TakeText(out title)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (FdclSession.FindForm(path) == null) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.FormTitle(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Form-SetTitle", ex);
        }
    }

        // dcl-Form-IsActive 走垫片（标量返回值）

        // ============ 通用控件 ============

        [LispFunction("dcl-Control-SetValue")]
        [LispFunction("dcl_Control_SetValue")]
        public static ResultBuffer ControlSetValue(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-SetValue", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (a.Exhausted)
                {
                    OdclError.ReportArgument("dcl-Control-SetValue", a.Cursor, ArgFault.Missing);
                    return Lisp.ToNil();
                }
                // 第二参是值，T/nil/整数/字符串都合法，只消费不校验
                TypedValue value;
                if (!a.TakeRaw(out value)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlSetValue(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-SetValue", ex);
        }
    }

        [LispFunction("dcl-Control-SetText")]
        [LispFunction("dcl_Control_SetText")]
        public static ResultBuffer ControlSetText(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-SetText", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string text;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlSetText(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-SetText", ex);
        }
    }

        [LispFunction("dcl-Control-SetBackColor")]
        [LispFunction("dcl_Control_SetBackColor")]
        public static ResultBuffer ControlSetBackColor(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-SetBackColor", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string color;
                if (!a.TakeText(out color)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlBackColor(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-SetBackColor", ex);
        }
    }

        [LispFunction("dcl-Control-Enable")]
        [LispFunction("dcl_Control_Enable")]
        public static ResultBuffer ControlEnable(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-Enable", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                bool enable;
                a.TakeFlag(out enable, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlEnable(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-Enable", ex);
        }
    }

        [LispFunction("dcl-Control-Visible")]
        [LispFunction("dcl_Control_Visible")]
        public static ResultBuffer ControlVisible(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-Visible", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                bool visible;
                a.TakeFlag(out visible, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlVisible(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-Visible", ex);
        }
    }

        [LispFunction("dcl-Control-SetFocus")]
        [LispFunction("dcl_Control_SetFocus")]
        public static ResultBuffer ControlSetFocus(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Control-SetFocus", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ControlFocus(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Control-SetFocus", ex);
        }
    }

        // dcl-Control-GetValue / GetText / IsEnabled / IsVisible 走垫片（标量返回值）

        // ============ 下拉框 ============

        [LispFunction("dcl-ComboBox-AddString")]
        [LispFunction("dcl_ComboBox_AddString")]
        public static ResultBuffer ComboAddString(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ComboBox-AddString", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string text;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ComboAddString(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ComboBox-AddString", ex);
        }
    }

        [LispFunction("dcl-ComboBox-InsertString")]
        [LispFunction("dcl_ComboBox_InsertString")]
        public static ResultBuffer ComboInsertString(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ComboBox-InsertString", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string text;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                int index;
                a.TakeInt(out index, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ComboInsertString(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ComboBox-InsertString", ex);
        }
    }

        [LispFunction("dcl-ComboBox-Clear")]
        [LispFunction("dcl_ComboBox_Clear")]
        public static ResultBuffer ComboClear(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ComboBox-Clear", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ComboClear(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ComboBox-Clear", ex);
        }
    }

        [LispFunction("dcl-ComboBox-SetCurSel")]
        [LispFunction("dcl_ComboBox_SetCurSel")]
        public static ResultBuffer ComboSetCurSel(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ComboBox-SetCurSel", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int index;
                if (!a.TakeInt(out index)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ComboSetCurSel(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ComboBox-SetCurSel", ex);
        }
    }

        // dcl-ComboBox-FindString / GetCurSel / GetEBText 走垫片（标量返回值）

        // ============ 列表框 ============

        [LispFunction("dcl-ListBox-AddList")]
        [LispFunction("dcl_ListBox_AddList")]
        public static ResultBuffer ListAddList(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ListBox-AddList", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (a.Exhausted) { OdclError.ReportArgument("dcl-ListBox-AddList", a.Cursor, ArgFault.Missing); return Lisp.ToNil(); }
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ListAdd(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ListBox-AddList", ex);
        }
    }

        [LispFunction("dcl-ListBox-AddString")]
        [LispFunction("dcl_ListBox_AddString")]
        public static ResultBuffer ListAddString(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ListBox-AddString", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                string text;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ListAddString(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ListBox-AddString", ex);
        }
    }

        [LispFunction("dcl-ListBox-Clear")]
        [LispFunction("dcl_ListBox_Clear")]
        public static ResultBuffer ListClear(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ListBox-Clear", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ListClear(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ListBox-Clear", ex);
        }
    }

        [LispFunction("dcl-ListBox-SetCurSel")]
        [LispFunction("dcl_ListBox_SetCurSel")]
        public static ResultBuffer ListSetCurSel(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ListBox-SetCurSel", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int index;
                if (!a.TakeInt(out index)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ListSetCurSel(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ListBox-SetCurSel", ex);
        }
    }

        [LispFunction("dcl-ListBox-DeleteString")]
        [LispFunction("dcl_ListBox_DeleteString")]
        public static ResultBuffer ListDeleteString(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ListBox-DeleteString", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int index;
                if (!a.TakeInt(out index)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.ListDeleteString(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ListBox-DeleteString", ex);
        }
    }

        // dcl-ListBox-GetCurSel / GetCount 走垫片（标量返回值）

        // ============ 网格 ============

        [LispFunction("dcl-Grid-AddRow")]
        [LispFunction("dcl_Grid_AddRow")]
        public static ResultBuffer GridAddRow(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Grid-AddRow", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.GridAddRow(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Grid-AddRow", ex);
        }
    }

        [LispFunction("dcl-Grid-Clear")]
        [LispFunction("dcl_Grid_Clear")]
        public static ResultBuffer GridClear(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Grid-Clear", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.GridClear(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Grid-Clear", ex);
        }
    }

        [LispFunction("dcl-Grid-SetCellText")]
        [LispFunction("dcl_Grid_SetCellText")]
        public static ResultBuffer GridSetCellText(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Grid-SetCellText", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int row, col;
                if (!a.TakeInt(out row)) return Lisp.ToNil();
                if (!a.TakeInt(out col)) return Lisp.ToNil();
                string text;
                if (!a.TakeText(out text)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.GridSetCell(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Grid-SetCellText", ex);
        }
    }

        [LispFunction("dcl-Grid-SetCellCheckState")]
        [LispFunction("dcl_Grid_SetCellCheckState")]
        public static ResultBuffer GridSetCellCheckState(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Grid-SetCellCheckState", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int row, col;
                if (!a.TakeInt(out row)) return Lisp.ToNil();
                if (!a.TakeInt(out col)) return Lisp.ToNil();
                bool state;
                if (!a.TakeFlag(out state)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.GridSetCheck(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Grid-SetCellCheckState", ex);
        }
    }

        [LispFunction("dcl-Grid-SetCellStyle")]
        [LispFunction("dcl_Grid_SetCellStyle")]
        public static ResultBuffer GridSetCellStyle(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-Grid-SetCellStyle", args);
                string path;
                if (!a.TakeFormKey(out path)) return Lisp.ToNil();
                int row, col;
                if (!a.TakeInt(out row)) return Lisp.ToNil();
                if (!a.TakeInt(out col)) return Lisp.ToNil();
                int style;
                if (!a.TakeInt(out style)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (!ControlExists(path)) { a.ReportMissingObject(); return Lisp.ToNil(); }
                return FdclLispApi.GridSetStyle(WithPath(path, args, a.PathStop));
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-Grid-SetCellStyle", ex);
        }
    }

        // dcl-Grid-GetRowCount / GetCellText / GetCellCheckState 走垫片（标量返回值）

        // ============ 错误消息开关 ============

        /// <summary>(dcl-SuppressMessages [Suppress])，默认 T。</summary>
        [LispFunction("dcl-SuppressMessages")]
        [LispFunction("dcl_SuppressMessages")]
        public static ResultBuffer SuppressMessages(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-SuppressMessages", args);
                bool suppress = true;
                a.TakeFlag(out suppress, true);
                if (!a.RejectExtra()) return Lisp.ToNil();
                OdclError.MessagesSuppressed = suppress;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-SuppressMessages", ex);
        }
    }

        /// <summary>(dcl-HideErrorMsgBox) —— 打开抑制。</summary>
        [LispFunction("dcl-HideErrorMsgBox")]
        [LispFunction("dcl_HideErrorMsgBox")]
        public static ResultBuffer HideErrorMsgBox(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-HideErrorMsgBox", args);
                if (!a.RejectExtra()) return Lisp.ToNil();
                OdclError.MessagesSuppressed = true;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-HideErrorMsgBox", ex);
        }
    }

        /// <summary>(dcl-ShowErrorMsgBox) —— 关闭抑制。</summary>
        [LispFunction("dcl-ShowErrorMsgBox")]
        [LispFunction("dcl_ShowErrorMsgBox")]
        public static ResultBuffer ShowErrorMsgBox(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("dcl-ShowErrorMsgBox", args);
                if (!a.RejectExtra()) return Lisp.ToNil();
                OdclError.MessagesSuppressed = false;
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("dcl-ShowErrorMsgBox", ex);
        }
    }

        /// <summary>兼容层自检：报当前错误显示设置，便于用户确认"到底跟原版差在哪"。</summary>
        [LispFunction("fdcl:compat-info")]
        public static ResultBuffer CompatInfo(ResultBuffer args)
        {
        try
        {

                string text = "FDCL 运行时：错误显示=" + (OdclError.MessagesSuppressed ? "已抑制" : "弹窗")
                            + "，语言=" + (OdclError.Language == 1 ? "ENU" : "CHS")
                            + "，函数名表=" + OdclFunctionTable.Count + " 项";
                return Lisp.ToStr(text);
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl:compat-info", ex);
        }
    }

        // ============ FDCL 扩展：标题栏图标 ============

        /// <summary>
        /// (fdcl-Form-SetIcon "项目/表单" "C:\\logo.ico") → T/nil
        /// 运行时改标题栏图标。ODCL 的图标只能来自项目图片表（属性 135），原版没有 SetIcon，
        /// 这里给出 fdcl 专有入口；表单没打开时只记录，下次 Show 时用（写入表单的 Icon 属性）。
        /// </summary>
        [LispFunction("fdcl-Form-SetIcon")]
        [LispFunction("fdcl:form-seticon")]
        public static ResultBuffer FormSetIcon(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl-Form-SetIcon", args);
                string formPath, iconPath;
                if (!a.TakeText(out formPath)) return Lisp.ToNil();
                if (!a.TakeText(out iconPath, true)) return Lisp.ToNil();
                if (!a.RejectExtra()) return Lisp.ToNil();
                if (string.IsNullOrEmpty(formPath) || string.IsNullOrEmpty(iconPath)) return Lisp.ToNil();

                FdclFormHost host = FdclSession.FindForm(formPath);
                if (host != null)
                {
                    bool ok = FdclFormHost.SetWindowIcon(host.Window, iconPath);
                    if (ok)
                    {
                        FdclControl dialog = host.Dialog;
                        if (dialog != null) dialog.Set("Icon", iconPath);
                    }
                    return ok ? Lisp.ToT() : Lisp.ToNil();
                }

                // 表单没打开：先把路径挂到模型上，Show 时 ApplyTitleBarIcon 会读到
                string formName = formPath;
                int slash = formPath.LastIndexOf('/');
                if (slash >= 0 && slash + 1 < formPath.Length) formName = formPath.Substring(slash + 1);
                FdclControl found = FindDialogByName(formName);
                if (found == null)
                {
                    a.ReportMissingObject();
                    return Lisp.ToNil();
                }
                found.Set("Icon", iconPath);
                return Lisp.ToT();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl-Form-SetIcon", ex);
        }
    }

        // ============ FDCL 扩展：运行期键位绑定 ============

        /// <summary>
        /// (fdcl-Form-BindKey "项目/表单" "mmb" "ok" "escape" "cancel" ...) → T/nil
        /// 给已打开的表单追加键位：任意键盘键 / ctrl+组合 / 鼠标中键(左中右/侧键) / 滚轮 / 双击。
        /// 命中等于点击目标控件（按钮走 ClickEvent，#OnClicked 照常触发）。
        /// 表单未打开时返回 nil。
        /// </summary>
        [LispFunction("fdcl-Form-BindKey")]
        [LispFunction("fdcl:form-bindkey")]
        public static ResultBuffer FormBindKey(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl-Form-BindKey", args);
                string formPath;
                if (!a.TakeText(out formPath)) return Lisp.ToNil();
                if (string.IsNullOrEmpty(formPath)) return Lisp.ToNil();

                FdclFormHost host = FdclSession.FindForm(formPath);
                if (host == null)
                {
                    a.ReportMissingObject();
                    return Lisp.ToNil();
                }

                int ok = 0;
                string spec, tile;
                while (!a.Exhausted)
                {
                    if (!a.TakeText(out spec)) break;
                    if (!a.TakeText(out tile, true)) break;
                    string error;
                    if (host.BindKey(spec, tile, out error)) ok++;
                    else FdclSession.Log("fdcl-Form-BindKey：" + error);
                }
                return ok > 0 ? Lisp.ToT() : Lisp.ToNil();
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl-Form-BindKey", ex);
        }
    }

        /// <summary>(fdcl-Form-Keys "项目/表单") → ("escape=cancel" "mmb=ok" …)，无绑定时 nil。</summary>
        [LispFunction("fdcl-Form-Keys")]
        [LispFunction("fdcl:form-keys")]
        public static ResultBuffer FormKeys(ResultBuffer args)
        {
        try
        {

                var a = new ArgReader("fdcl-Form-Keys", args);
                string formPath;
                if (!a.TakeText(out formPath)) return Lisp.ToNil();
                FdclFormHost host = string.IsNullOrEmpty(formPath) ? null : FdclSession.FindForm(formPath);
                if (host == null || host.KeyBindings.Count == 0) return Lisp.ToNil();
                return Lisp.ToStrList(host.DescribeKeys());
        
        }
        catch (Exception ex)
        {
            return FdclGuard.LispError("fdcl-Form-Keys", ex);
        }
    }

        private static FdclControl FindDialogByName(string formName)
        {
            foreach (FdclProjectInfo info in FdclSession.LoadedProjects)
            {
                if (info == null || info.Doc == null) continue;
                foreach (FdclControl dialog in info.Doc.Dialogs)
                {
                    if (string.Equals(dialog.Name, formName, StringComparison.OrdinalIgnoreCase))
                        return dialog;
                }
            }
            return null;
        }

        // ============ 内部 ============

        private static ResultBuffer ShowFormByName(string path, ArgReader a)
        {
            FdclFormHost host = FdclSession.FindForm(path);
            if (host != null)
            {
                FdclLispApi.FormShow(new ResultBuffer(TextTv(path)));
                return Lisp.ToT();
            }
            // 还没打开 → 交给会话层加载后显示；真找不到才算「没有对象实例」
            string error;
            host = FdclSession.ShowForm(path, out error);
            if (host == null)
            {
                a.ReportMissingObject();
                FdclSession.Log("dcl-Form-Show 失败 " + path + "：" + error);
                return Lisp.ToNil();
            }
            return Lisp.ToT();
        }

        private static bool ControlExists(string path)
        {
            string tile;
            return FdclSession.FindFormAndTile(path, out tile) != null && tile != null;
        }

        private static ResultBuffer WithPath(string path, ResultBuffer original, int consumed)
        {
            var list = new List<TypedValue>();
            list.Add(TextTv(path));
            TypedValue[] src = Lisp.Arr(original);
            for (int i = consumed; i < src.Length; i++)
            {
                list.Add(src[i]);
            }
            return new ResultBuffer(list.ToArray());
        }

        private static TypedValue TextTv(string s)
        {
            return new TypedValue((int)LispDataType.Text, s ?? string.Empty);
        }
    }
}
