// ============================================================================
//  平台类型别名（AutoCAD / 中望 ZWCAD / 浩辰 GstarCAD）
// ----------------------------------------------------------------------------
//  三家的 .NET API 是同一套 ObjectARX 接口的命名空间改写：
//      Autodesk.AutoCAD.*  →  ZwSoft.ZwCAD.*  →  Gssoft.Gscad.*
//
//  ★ 只做「类型别名」，不做 `global using 命名空间`：
//    整命名空间导入会把 CAD 的 Font / FlowDirection / DataTable / Image / RegistryKey
//    等一并拉进来，与本工程的 WinForms 界面（LispDebuggerForm / LispBreakDialog）
//    全面撞名（CS0104）。别名只引入用到的类型。
//
//  ★ 属性只给「带 Attribute 后缀」的别名，源码继续写 [LispFunction("x")] /
//    [CommandMethod("X")]，编译器会自动补 Attribute 后缀，不会与反射代码
//    直接引用的 LispFunctionAttribute 撞名。
// ============================================================================

global using Exception = System.Exception;

#if CAD_ZWCAD
global using AcApp = ZwSoft.ZwCAD.ApplicationServices.Application;
global using Document = ZwSoft.ZwCAD.ApplicationServices.Document;
global using DocumentCollectionEventArgs = ZwSoft.ZwCAD.ApplicationServices.DocumentCollectionEventArgs;
global using CommandEventArgs = ZwSoft.ZwCAD.ApplicationServices.CommandEventArgs;
global using Database = ZwSoft.ZwCAD.DatabaseServices.Database;
global using Transaction = ZwSoft.ZwCAD.DatabaseServices.Transaction;
global using ObjectId = ZwSoft.ZwCAD.DatabaseServices.ObjectId;
global using Entity = ZwSoft.ZwCAD.DatabaseServices.Entity;
global using DisposableWrapper = ZwSoft.ZwCAD.Runtime.DisposableWrapper;
global using Editor = ZwSoft.ZwCAD.EditorInput.Editor;
global using PromptResult = ZwSoft.ZwCAD.EditorInput.PromptResult;
global using PromptStatus = ZwSoft.ZwCAD.EditorInput.PromptStatus;
global using PromptStringOptions = ZwSoft.ZwCAD.EditorInput.PromptStringOptions;
global using ResultBuffer = ZwSoft.ZwCAD.DatabaseServices.ResultBuffer;
global using TypedValue = ZwSoft.ZwCAD.DatabaseServices.TypedValue;
global using LispDataType = ZwSoft.ZwCAD.Runtime.LispDataType;
global using LispFunctionAttribute = ZwSoft.ZwCAD.Runtime.LispFunctionAttribute;
global using CommandMethodAttribute = ZwSoft.ZwCAD.Runtime.CommandMethodAttribute;
global using CommandFlags = ZwSoft.ZwCAD.Runtime.CommandFlags;
global using ExtensionApplicationAttribute = ZwSoft.ZwCAD.Runtime.ExtensionApplicationAttribute;
global using IExtensionApplication = ZwSoft.ZwCAD.Runtime.IExtensionApplication;
#elif CAD_GSTARCAD
global using AcApp = Gssoft.Gscad.ApplicationServices.Application;
global using Document = Gssoft.Gscad.ApplicationServices.Document;
global using DocumentCollectionEventArgs = Gssoft.Gscad.ApplicationServices.DocumentCollectionEventArgs;
global using CommandEventArgs = Gssoft.Gscad.ApplicationServices.CommandEventArgs;
global using Database = Gssoft.Gscad.DatabaseServices.Database;
global using Transaction = Gssoft.Gscad.DatabaseServices.Transaction;
global using ObjectId = Gssoft.Gscad.DatabaseServices.ObjectId;
global using Entity = Gssoft.Gscad.DatabaseServices.Entity;
global using DisposableWrapper = Gssoft.Gscad.Runtime.DisposableWrapper;
global using Editor = Gssoft.Gscad.EditorInput.Editor;
global using PromptResult = Gssoft.Gscad.EditorInput.PromptResult;
global using PromptStatus = Gssoft.Gscad.EditorInput.PromptStatus;
global using PromptStringOptions = Gssoft.Gscad.EditorInput.PromptStringOptions;
global using ResultBuffer = Gssoft.Gscad.DatabaseServices.ResultBuffer;
global using TypedValue = Gssoft.Gscad.DatabaseServices.TypedValue;
global using LispDataType = Gssoft.Gscad.Runtime.LispDataType;
global using LispFunctionAttribute = Gssoft.Gscad.Runtime.LispFunctionAttribute;
global using CommandMethodAttribute = Gssoft.Gscad.Runtime.CommandMethodAttribute;
global using CommandFlags = Gssoft.Gscad.Runtime.CommandFlags;
global using ExtensionApplicationAttribute = Gssoft.Gscad.Runtime.ExtensionApplicationAttribute;
global using IExtensionApplication = Gssoft.Gscad.Runtime.IExtensionApplication;
#else
global using AcApp = Autodesk.AutoCAD.ApplicationServices.Application;
global using Document = Autodesk.AutoCAD.ApplicationServices.Document;
global using DocumentCollectionEventArgs = Autodesk.AutoCAD.ApplicationServices.DocumentCollectionEventArgs;
global using CommandEventArgs = Autodesk.AutoCAD.ApplicationServices.CommandEventArgs;
global using Database = Autodesk.AutoCAD.DatabaseServices.Database;
global using Transaction = Autodesk.AutoCAD.DatabaseServices.Transaction;
global using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;
global using Entity = Autodesk.AutoCAD.DatabaseServices.Entity;
global using DisposableWrapper = Autodesk.AutoCAD.Runtime.DisposableWrapper;
global using Editor = Autodesk.AutoCAD.EditorInput.Editor;
global using PromptResult = Autodesk.AutoCAD.EditorInput.PromptResult;
global using PromptStatus = Autodesk.AutoCAD.EditorInput.PromptStatus;
global using PromptStringOptions = Autodesk.AutoCAD.EditorInput.PromptStringOptions;
global using ResultBuffer = Autodesk.AutoCAD.DatabaseServices.ResultBuffer;
global using TypedValue = Autodesk.AutoCAD.DatabaseServices.TypedValue;
global using LispDataType = Autodesk.AutoCAD.Runtime.LispDataType;
global using LispFunctionAttribute = Autodesk.AutoCAD.Runtime.LispFunctionAttribute;
global using CommandMethodAttribute = Autodesk.AutoCAD.Runtime.CommandMethodAttribute;
global using CommandFlags = Autodesk.AutoCAD.Runtime.CommandFlags;
global using ExtensionApplicationAttribute = Autodesk.AutoCAD.Runtime.ExtensionApplicationAttribute;
global using IExtensionApplication = Autodesk.AutoCAD.Runtime.IExtensionApplication;
#endif
