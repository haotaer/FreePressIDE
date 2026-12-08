// ============================================================================
//  平台类型别名（AutoCAD / 中望 ZWCAD / 浩辰 GstarCAD）
// ----------------------------------------------------------------------------
//  三家的 .NET API 是同一套 ObjectARX 接口的命名空间改写：
//      Autodesk.AutoCAD.*  →  ZwSoft.ZwCAD.*  →  Gssoft.Gscad.*
//
//  ★ 这里只做「类型别名」，不做 `global using 命名空间`：
//    整命名空间导入会把 CAD 的 Font / FlowDirection / DataTable / Image / RegistryKey
//    等类型一并拉进来，与 WinForms / WPF / ADO.NET 全面撞名（CS0104）。
//    别名只引入确实用到的类型，UI 与纯逻辑代码完全不受影响。
//
//  由 CAD_PLATFORM 决定（见 FreeFdclRuntime.csproj / Platforms\*\*.csproj）：
//      CAD_PLATFORM=AutoCAD   → CAD_AUTOCAD
//      CAD_PLATFORM=Zwcad     → CAD_ZWCAD
//      CAD_PLATFORM=GstarCAD  → CAD_GSTARCAD
// ============================================================================

global using Exception = System.Exception;

#if CAD_ZWCAD
global using AcApp = ZwSoft.ZwCAD.ApplicationServices.Application;
global using Document = ZwSoft.ZwCAD.ApplicationServices.Document;
global using Database = ZwSoft.ZwCAD.DatabaseServices.Database;
global using Transaction = ZwSoft.ZwCAD.DatabaseServices.Transaction;
global using ObjectId = ZwSoft.ZwCAD.DatabaseServices.ObjectId;
global using Entity = ZwSoft.ZwCAD.DatabaseServices.Entity;
global using Editor = ZwSoft.ZwCAD.EditorInput.Editor;
global using PromptResult = ZwSoft.ZwCAD.EditorInput.PromptResult;
global using PromptStatus = ZwSoft.ZwCAD.EditorInput.PromptStatus;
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
global using Database = Gssoft.Gscad.DatabaseServices.Database;
global using Transaction = Gssoft.Gscad.DatabaseServices.Transaction;
global using ObjectId = Gssoft.Gscad.DatabaseServices.ObjectId;
global using Entity = Gssoft.Gscad.DatabaseServices.Entity;
global using Editor = Gssoft.Gscad.EditorInput.Editor;
global using PromptResult = Gssoft.Gscad.EditorInput.PromptResult;
global using PromptStatus = Gssoft.Gscad.EditorInput.PromptStatus;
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
global using Database = Autodesk.AutoCAD.DatabaseServices.Database;
global using Transaction = Autodesk.AutoCAD.DatabaseServices.Transaction;
global using ObjectId = Autodesk.AutoCAD.DatabaseServices.ObjectId;
global using Entity = Autodesk.AutoCAD.DatabaseServices.Entity;
global using Editor = Autodesk.AutoCAD.EditorInput.Editor;
global using PromptResult = Autodesk.AutoCAD.EditorInput.PromptResult;
global using PromptStatus = Autodesk.AutoCAD.EditorInput.PromptStatus;
global using ResultBuffer = Autodesk.AutoCAD.DatabaseServices.ResultBuffer;
global using TypedValue = Autodesk.AutoCAD.DatabaseServices.TypedValue;
global using LispDataType = Autodesk.AutoCAD.Runtime.LispDataType;
global using LispFunctionAttribute = Autodesk.AutoCAD.Runtime.LispFunctionAttribute;
global using CommandMethodAttribute = Autodesk.AutoCAD.Runtime.CommandMethodAttribute;
global using CommandFlags = Autodesk.AutoCAD.Runtime.CommandFlags;
global using ExtensionApplicationAttribute = Autodesk.AutoCAD.Runtime.ExtensionApplicationAttribute;
global using IExtensionApplication = Autodesk.AutoCAD.Runtime.IExtensionApplication;
#endif
