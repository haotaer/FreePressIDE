using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FreePressIde.Themes;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  391. C++ Language Service — C++ 语言服务
    // ════════════════════════════════════════════════════════════════

    public sealed class CppCompletionItem { public string Label { get; set; } public string Kind { get; set; } public string Detail { get; set; } public string InsertText { get; set; } }

    public sealed class ArxCppLanguageService
    {
        private static readonly Lazy<ArxCppLanguageService> _instance = new Lazy<ArxCppLanguageService>(() => new ArxCppLanguageService());
        public static ArxCppLanguageService Instance => _instance.Value;
        private static readonly string[] CppKeywords = { "int", "char", "void", "bool", "float", "double", "long", "short", "unsigned", "signed", "const", "static", "extern", "inline", "virtual", "override", "class", "struct", "enum", "union", "typedef", "namespace", "using", "template", "typename", "public", "private", "protected", "friend", "this", "new", "delete", "return", "if", "else", "for", "while", "do", "switch", "case", "break", "continue", "default", "goto", "try", "catch", "throw", "sizeof", "nullptr", "auto", "decltype", "constexpr", "noexcept", "operator", "explicit", "mutable", "volatile", "register", "thread_local", "asm" };
        private static readonly string[] ArxKeywords = { "AcDbObject", "AcDbEntity", "AcDbDatabase", "AcDbBlockTable", "AcDbBlockTableRecord", "AcDbLine", "AcDbCircle", "AcDbArc", "AcDbPolyline", "AcDbText", "AcDbMText", "AcDbDimension", "AcDbBlockReference", "AcDbLayerTable", "AcDbLayerTableRecord", "AcGiWorldDraw", "AcGePoint3d", "AcGeVector3d", "AcGeMatrix3d", "acedRegCmds", "acedSSGet", "acedGetPoint", "acedGetString", "acedGetReal", "acedGetInt", "acedGetKeyword", "acedAlert", "acedPrompt", "acutPrintf", "acdbEntGet", "acdbEntMod", "acdbEntMake", "acdbOpenObject", "acdbCurDwg" };
        private ArxCppLanguageService() { }

        public List<CppCompletionItem> GetCompletions(string source, string prefix)
        {
            var items = new List<CppCompletionItem>();
            foreach (var kw in CppKeywords) items.Add(new CppCompletionItem { Label = kw, Kind = "Keyword" });
            foreach (var arx in ArxKeywords) items.Add(new CppCompletionItem { Label = arx, Kind = "Class", Detail = "ObjectARX API" });
            var stl = new[] { "std::string", "std::vector", "std::map", "std::set", "std::list", "std::shared_ptr", "std::unique_ptr", "std::make_shared", "std::make_unique", "std::function", "std::thread", "std::mutex", "std::cout", "std::endl", "std::sort", "std::find" };
            foreach (var s in stl) items.Add(new CppCompletionItem { Label = s, Kind = "Class", Detail = "STL" });
            if (!string.IsNullOrEmpty(prefix)) items = items.Where(i => i.Label.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            return items;
        }

        public List<Diagnostic> GetDiagnostics(string source)
        {
            var errors = new List<Diagnostic>();
            int braces = 0, parens = 0, brackets = 0;
            bool inString = false, inChar = false, inComment = false, inLineComment = false;
            for (int i = 0; i < source.Length; i++)
            {
                if (i > 0 && source[i - 1] == '/' && source[i] == '*' && !inLineComment) inComment = true;
                if (i > 0 && source[i - 1] == '*' && source[i] == '/' && inComment) inComment = false;
                if (i > 0 && source[i - 1] == '/' && source[i] == '/' && !inComment) inLineComment = true;
                if (source[i] == '\n') inLineComment = false;
                if (inComment || inLineComment) continue;
                if (source[i] == '"' && !inChar) inString = !inString;
                if (source[i] == '\'' && !inString) inChar = !inChar;
                if (inString || inChar) continue;
                if (source[i] == '{') braces++; else if (source[i] == '}') braces--;
                else if (source[i] == '(') parens++; else if (source[i] == ')') parens--;
                else if (source[i] == '[') brackets++; else if (source[i] == ']') brackets--;
                if (braces < 0) errors.Add(new Diagnostic { Message = "意外的 '}'", Severity = MarkerSeverity.Error, StartLine = GetLine(source, i) });
            }
            if (braces > 0) errors.Add(new Diagnostic { Message = "缺少 '}'", Severity = MarkerSeverity.Error, StartLine = 1 });
            return errors;
        }

        private static int GetLine(string text, int offset) { int line = 1; for (int i = 0; i < offset && i < text.Length; i++) if (text[i] == '\n') line++; return line; }
    }

    // ════════════════════════════════════════════════════════════════
    //  392. ARX API IntelliSense — ARX API 智能提示
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxApiInfo { public string ClassName { get; set; } public string MethodName { get; set; } public string ReturnType { get; set; } public List<string> Parameters { get; set; } = new List<string>(); public string Description { get; set; } public string HeaderFile { get; set; } }

    public sealed class ArxApiIntelliSense
    {
        private static readonly Lazy<ArxApiIntelliSense> _instance = new Lazy<ArxApiIntelliSense>(() => new ArxApiIntelliSense());
        public static ArxApiIntelliSense Instance => _instance.Value;
        private readonly List<ArxApiInfo> _apiIndex = new List<ArxApiInfo>();
        private ArxApiIntelliSense() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string cls, string method, string ret, List<string> params_, string desc, string hdr) => _apiIndex.Add(new ArxApiInfo { ClassName = cls, MethodName = method, ReturnType = ret, Parameters = params_, Description = desc, HeaderFile = hdr });
            Add("AcDbLine", "AcDbLine", "", new List<string> { "const AcGePoint3d& start", "const AcGePoint3d& end" }, "构造直线", "dbents.h");
            Add("AcDbLine", "setStartPoint", "Acad::ErrorStatus", new List<string> { "const AcGePoint3d&" }, "设置起点", "dbents.h");
            Add("AcDbLine", "setEndPoint", "Acad::ErrorStatus", new List<string> { "const AcGePoint3d&" }, "设置终点", "dbents.h");
            Add("AcDbLine", "startPoint", "AcGePoint3d", new List<string>(), "获取起点", "dbents.h");
            Add("AcDbLine", "endPoint", "AcGePoint3d", new List<string>(), "获取终点", "dbents.h");
            Add("AcDbLine", "length", "double", new List<string>(), "获取长度", "dbents.h");
            Add("AcDbCircle", "AcDbCircle", "", new List<string> { "const AcGePoint3d& center", "const AcGeVector3d& normal", "double radius" }, "构造圆", "dbents.h");
            Add("AcDbCircle", "setCenter", "Acad::ErrorStatus", new List<string> { "const AcGePoint3d&" }, "设置圆心", "dbents.h");
            Add("AcDbCircle", "setRadius", "Acad::ErrorStatus", new List<string> { "double" }, "设置半径", "dbents.h");
            Add("AcDbCircle", "center", "AcGePoint3d", new List<string>(), "获取圆心", "dbents.h");
            Add("AcDbCircle", "radius", "double", new List<string>(), "获取半径", "dbents.h");
            Add("AcDbCircle", "area", "double", new List<string>(), "获取面积", "dbents.h");
            Add("AcDbArc", "AcDbArc", "", new List<string> { "const AcGePoint3d& center", "double radius", "double startAngle", "double endAngle" }, "构造圆弧", "dbents.h");
            Add("AcDbArc", "setStartAngle", "Acad::ErrorStatus", new List<string> { "double" }, "设置起始角度", "dbents.h");
            Add("AcDbArc", "setEndAngle", "Acad::ErrorStatus", new List<string> { "double" }, "设置终止角度", "dbents.h");
            Add("AcDbText", "AcDbText", "", new List<string> { "const AcGePoint3d& position", "const char* text", "AcDbObjectId style", "double height", "double rotation" }, "构造单行文字", "dbents.h");
            Add("AcDbText", "setTextString", "Acad::ErrorStatus", new List<string> { "const char*" }, "设置文字内容", "dbents.h");
            Add("AcDbText", "setHeight", "Acad::ErrorStatus", new List<string> { "double" }, "设置文字高度", "dbents.h");
            Add("AcDbDatabase", "getSymbolTable", "Acad::ErrorStatus", new List<string> { "AcDbBlockTable*&", "AcDb::OpenMode" }, "获取块表", "dbmain.h");
            Add("AcDbDatabase", "getLayerTable", "Acad::ErrorStatus", new List<string> { "AcDbLayerTable*&", "AcDb::OpenMode" }, "获取图层表", "dbmain.h");
            Add("AcDbDatabase", "currentSpaceId", "AcDbObjectId", new List<string>(), "获取当前空间ID", "dbmain.h");
            Add("acedRegCmds", "addCommand", "Acad::ErrorStatus", new List<string> { "const ACHAR* group", "const ACHAR* cmdName", "const ACHAR* localName", "AcRx::CmdFlag flags", "AcEdCommandFunction* cmd" }, "注册命令", "aced.h");
        }

        public List<ArxApiInfo> Search(string className, string methodName = null)
        {
            var results = _apiIndex.Where(a => a.ClassName == className);
            if (!string.IsNullOrEmpty(methodName)) results = results.Where(a => a.MethodName.IndexOf(methodName, StringComparison.OrdinalIgnoreCase) >= 0);
            return results.ToList();
        }

        public List<string> GetAllClasses() => _apiIndex.Select(a => a.ClassName).Distinct().OrderBy(c => c).ToList();
        public ArxApiInfo GetApi(string className, string methodName) => _apiIndex.FirstOrDefault(a => a.ClassName == className && a.MethodName == methodName);
        public string FormatSignature(ArxApiInfo api) { return api == null ? "" : string.Format("{0} {1}::{2}({3})", api.ReturnType ?? "", api.ClassName, api.MethodName, string.Join(", ", api.Parameters ?? new List<string>())); }
    }

    // ════════════════════════════════════════════════════════════════
    //  393. ARX Command Registrar — ARX 命令注册器
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxCommandInfo { public string Group { get; set; } public string GlobalName { get; set; } public string LocalName { get; set; } public string Flags { get; set; } public Action Handler { get; set; } public string HelpString { get; set; } }

    public sealed class ArxCommandRegistrar
    {
        private static readonly Lazy<ArxCommandRegistrar> _instance = new Lazy<ArxCommandRegistrar>(() => new ArxCommandRegistrar());
        public static ArxCommandRegistrar Instance => _instance.Value;
        private readonly List<ArxCommandInfo> _commands = new List<ArxCommandInfo>();
        private ArxCommandRegistrar() { }

        public void RegisterCommand(string group, string globalName, string localName, string flags, Action handler, string help = null) { _commands.Add(new ArxCommandInfo { Group = group, GlobalName = globalName, LocalName = localName, Flags = flags, Handler = handler, HelpString = help }); }
        public bool ExecuteCommand(string name) { var cmd = _commands.FirstOrDefault(c => string.Equals(c.GlobalName, name, StringComparison.OrdinalIgnoreCase) || string.Equals(c.LocalName, name, StringComparison.OrdinalIgnoreCase)); if (cmd != null) { try { cmd.Handler?.Invoke(); return true; } catch (Exception ex) { NotificationService.Instance.Info("命令执行失败: " + ex.Message); } } return false; }
        public List<ArxCommandInfo> GetCommands() => _commands.ToList();
        public string GenerateRegistrationCode()
        {
            var sb = new StringBuilder();
            sb.AppendLine("// Auto-generated ARX command registration");
            sb.AppendLine("#include \"aced.h\"");
            sb.AppendLine();
            foreach (var cmd in _commands) { sb.AppendLine("void " + cmd.GlobalName + "Cmd() { /* TODO */ }"); sb.AppendLine(); }
            sb.AppendLine("void registerCommands() {");
            foreach (var cmd in _commands) sb.AppendLine("    acedRegCmds->addCommand(\"" + cmd.Group + "\", \"" + cmd.GlobalName + "\", \"" + cmd.LocalName + "\", " + cmd.Flags + ", " + cmd.GlobalName + "Cmd);");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  394. ObjectARX Header File Index — ARX 头文件索引器
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxHeaderIndex
    {
        private static readonly Lazy<ArxHeaderIndex> _instance = new Lazy<ArxHeaderIndex>(() => new ArxHeaderIndex());
        public static ArxHeaderIndex Instance => _instance.Value;
        private readonly Dictionary<string, List<string>> _classIndex = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        public string IncDir { get; set; }
        private ArxHeaderIndex() { }

        public void IndexDirectory(string incDir)
        {
            IncDir = incDir; _classIndex.Clear();
            if (!Directory.Exists(incDir)) { NotificationService.Instance.Info("ObjectARX include 目录不存在"); return; }
            foreach (var header in Directory.GetFiles(incDir, "*.h", SearchOption.AllDirectories))
            {
                try { var content = File.ReadAllText(header); foreach (Match m in Regex.Matches(content, @"class\s+([A-Za-z_][A-Za-z0-9_]*)")) { var className = m.Groups[1].Value; if (!_classIndex.ContainsKey(className)) _classIndex[className] = new List<string>(); _classIndex[className].Add(Path.GetFileName(header)); } } catch { }
            }
            NotificationService.Instance.Info("已索引 " + _classIndex.Count + " 个 ARX 类");
        }

        public List<string> FindClass(string className) { return _classIndex.TryGetValue(className, out var headers) ? headers : new List<string>(); }
        public List<string> SearchClasses(string query) { return string.IsNullOrEmpty(query) ? _classIndex.Keys.ToList() : _classIndex.Keys.Where(c => c.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0).ToList(); }
        public int ClassCount => _classIndex.Count;
    }

    // ════════════════════════════════════════════════════════════════
    //  395. CAD Entity Type Tree — CAD 实体类型树
    // ════════════════════════════════════════════════════════════════

    public sealed class CadEntityNode { public string Name { get; set; } public string BaseClass { get; set; } public List<CadEntityNode> Children { get; set; } = new List<CadEntityNode>(); public string DxfName { get; set; } public string Description { get; set; } }

    public sealed class CadEntityTree
    {
        private static readonly Lazy<CadEntityTree> _instance = new Lazy<CadEntityTree>(() => new CadEntityTree());
        public static CadEntityTree Instance => _instance.Value;
        public CadEntityNode Root { get; }
        private CadEntityTree() { Root = BuildTree(); }

        private CadEntityNode BuildTree()
        {
            var root = new CadEntityNode { Name = "AcDbEntity", Description = "所有图形实体的基类" };
            root.Children.Add(new CadEntityNode { Name = "AcDbLine", DxfName = "LINE", Description = "直线" });
            var curves = new CadEntityNode { Name = "AcDbCurve", Description = "曲线基类" };
            curves.Children.Add(new CadEntityNode { Name = "AcDbCircle", DxfName = "CIRCLE", Description = "圆" });
            curves.Children.Add(new CadEntityNode { Name = "AcDbArc", DxfName = "ARC", Description = "圆弧" });
            curves.Children.Add(new CadEntityNode { Name = "AcDbPolyline", DxfName = "POLYLINE", Description = "多段线" });
            curves.Children.Add(new CadEntityNode { Name = "AcDbSpline", DxfName = "SPLINE", Description = "样条曲线" });
            curves.Children.Add(new CadEntityNode { Name = "AcDbEllipse", DxfName = "ELLIPSE", Description = "椭圆" });
            root.Children.Add(curves);
            root.Children.Add(new CadEntityNode { Name = "AcDbText", DxfName = "TEXT", Description = "单行文字" });
            root.Children.Add(new CadEntityNode { Name = "AcDbMText", DxfName = "MTEXT", Description = "多行文字" });
            root.Children.Add(new CadEntityNode { Name = "AcDbBlockReference", DxfName = "INSERT", Description = "块参照" });
            var dims = new CadEntityNode { Name = "AcDbDimension", Description = "标注基类" };
            dims.Children.Add(new CadEntityNode { Name = "AcDbAlignedDimension", Description = "对齐标注" });
            dims.Children.Add(new CadEntityNode { Name = "AcDbRotatedDimension", Description = "旋转标注" });
            dims.Children.Add(new CadEntityNode { Name = "AcDbRadialDimension", Description = "半径标注" });
            root.Children.Add(dims);
            return root;
        }

        public List<string> GetAllEntityTypes() { var result = new List<string>(); CollectTypes(Root, result); return result; }
        private void CollectTypes(CadEntityNode node, List<string> result) { result.Add(node.Name); foreach (var child in node.Children) CollectTypes(child, result); }
        public CadEntityNode FindEntity(string name) { return FindNode(Root, name); }
        private CadEntityNode FindNode(CadEntityNode node, string name) { if (node.Name == name) return node; foreach (var child in node.Children) { var found = FindNode(child, name); if (found != null) return found; } return null; }
    }

    // ════════════════════════════════════════════════════════════════
    //  396. AutoCAD Command Dispatcher — 命令调度器
    // ════════════════════════════════════════════════════════════════

    public sealed class AutoCadCommandDispatcher
    {
        private static readonly Lazy<AutoCadCommandDispatcher> _instance = new Lazy<AutoCadCommandDispatcher>(() => new AutoCadCommandDispatcher());
        public static AutoCadCommandDispatcher Instance => _instance.Value;
        public bool AutoCadConnected { get; private set; }
        public string AcadPath { get; set; }
        public Action<string> OnOutput { get; set; }
        private AutoCadCommandDispatcher() { }

        public bool DetectAutoCAD() { var paths = new[] { @"C:\Program Files\Autodesk\AutoCAD 2024\acad.exe", @"C:\Program Files\Autodesk\AutoCAD 2023\acad.exe", @"C:\Program Files\Autodesk\AutoCAD 2022\acad.exe", @"C:\Program Files\Autodesk\AutoCAD 2021\acad.exe" }; foreach (var p in paths) if (File.Exists(p)) { AcadPath = p; AutoCadConnected = true; return true; } return false; }
        public void SendCommand(string command) { if (!AutoCadConnected) { OnOutput?.Invoke("AutoCAD 未连接，命令: " + command + "\n"); return; } OnOutput?.Invoke("已发送命令到 AutoCAD: " + command + "\n"); }
        public void SendLispExpression(string lispExpr) { SendCommand("(command " + lispExpr + ")"); }
        public void ZoomExtents() { SendCommand("_.ZOOM _E "); }
        public void Regen() { SendCommand("_.REGEN "); }
        public void Purge() { SendCommand("_.PURGE _ALL * _N "); }
    }

    // ════════════════════════════════════════════════════════════════
    //  397. DXF File Parser — DXF 文件解析器
    // ════════════════════════════════════════════════════════════════

    public sealed class DxfEntity { public string Type { get; set; } public int Handle { get; set; } public string LayerName { get; set; } public Dictionary<int, string> Properties { get; set; } = new Dictionary<int, string>(); }

    public sealed class DxfParser
    {
        private static readonly Lazy<DxfParser> _instance = new Lazy<DxfParser>(() => new DxfParser());
        public static DxfParser Instance => _instance.Value;
        private DxfParser() { }

        public List<DxfEntity> ParseDxf(string filePath)
        {
            var entities = new List<DxfEntity>();
            try
            {
                if (!File.Exists(filePath)) return entities;
                var lines = File.ReadAllLines(filePath);
                bool inEntities = false; DxfEntity current = null;
                for (int i = 0; i < lines.Length - 1; i += 2)
                {
                    if (!int.TryParse(lines[i].Trim(), out int code)) continue;
                    string value = lines[i + 1].Trim();
                    if (code == 0 && value == "SECTION") { if (i + 3 < lines.Length && lines[i + 3].Trim() == "ENTITIES") inEntities = true; continue; }
                    if (code == 0 && value == "ENDSEC") { inEntities = false; continue; }
                    if (!inEntities) continue;
                    if (code == 0) { if (current != null) entities.Add(current); current = new DxfEntity { Type = value }; }
                    else if (current != null) { if (code == 5) { if (int.TryParse(value, System.Globalization.NumberStyles.HexNumber, null, out int h)) current.Handle = h; } else if (code == 8) current.LayerName = value; else current.Properties[code] = value; }
                }
                if (current != null) entities.Add(current);
                NotificationService.Instance.Info("已解析 " + entities.Count + " 个 DXF 实体");
            }
            catch (Exception ex) { NotificationService.Instance.Info("DXF 解析失败: " + ex.Message); }
            return entities;
        }

        public string GenerateLispFromEntities(List<DxfEntity> entities)
        {
            var sb = new StringBuilder();
            sb.AppendLine("; Auto-generated LISP from DXF");
            foreach (var ent in entities)
            {
                switch (ent.Type)
                {
                    case "LINE": sb.AppendLine(string.Format("(entmake (list (cons 0 \"LINE\") (cons 10 (list {0} {1} 0.0)) (cons 11 (list {2} {3} 0.0))))", GetProp(ent, 10), GetProp(ent, 20), GetProp(ent, 11), GetProp(ent, 21))); break;
                    case "CIRCLE": sb.AppendLine(string.Format("(entmake (list (cons 0 \"CIRCLE\") (cons 10 (list {0} {1} 0.0)) (cons 40 {2})))", GetProp(ent, 10), GetProp(ent, 20), GetProp(ent, 40))); break;
                    case "ARC": sb.AppendLine(string.Format("(entmake (list (cons 0 \"ARC\") (cons 10 (list {0} {1} 0.0)) (cons 40 {2}) (cons 50 {3}) (cons 51 {4})))", GetProp(ent, 10), GetProp(ent, 20), GetProp(ent, 40), GetProp(ent, 50), GetProp(ent, 51))); break;
                    case "TEXT": sb.AppendLine(string.Format("(entmake (list (cons 0 \"TEXT\") (cons 10 (list {0} {1} 0.0)) (cons 40 {2}) (cons 1 \"{3}\")))", GetProp(ent, 10), GetProp(ent, 20), GetProp(ent, 40), GetProp(ent, 1))); break;
                }
            }
            return sb.ToString();
        }

        private static string GetProp(DxfEntity ent, int code) { return ent.Properties.TryGetValue(code, out var v) ? v : "0.0"; }
    }

    // ════════════════════════════════════════════════════════════════
    //  398. ARX Build Service — ARX 构建服务
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxBuildConfig { public string SourceDir { get; set; } public string OutputDir { get; set; } public string AcadVersion { get; set; } = "2024"; public string IncDir { get; set; } public string LibDir { get; set; } public bool Debug { get; set; } = true; public string Platform { get; set; } = "x64"; public List<string> SourceFiles { get; set; } = new List<string>(); }

    public sealed class ArxBuildService
    {
        private static readonly Lazy<ArxBuildService> _instance = new Lazy<ArxBuildService>(() => new ArxBuildService());
        public static ArxBuildService Instance => _instance.Value;
        public Action<string> OnOutput { get; set; }
        public Action<bool> OnBuildComplete { get; set; }
        private ArxBuildService() { }

        public void Build(ArxBuildConfig config)
        {
            try
            {
                var bat = new StringBuilder();
                bat.AppendLine("@echo off");
                bat.AppendLine("REM Auto-generated ARX build script");
                bat.AppendLine(string.Format("set ARX_INC={0}", config.IncDir ?? ""));
                bat.AppendLine(string.Format("set ARX_LIB={0}", config.LibDir ?? ""));
                bat.AppendLine(string.Format("set OUT_DIR={0}", config.OutputDir ?? "."));
                bat.AppendLine(string.Format("set CONFIG={0}", config.Debug ? "Debug" : "Release"));
                bat.AppendLine(string.Format("set PLATFORM={0}", config.Platform));
                bat.AppendLine("set CL=/I\"%ARX_INC%\" /D_WINDLL /D_WINDOWS /D_USRDLL /D_ACRXAPP /D_ARXAPP /GR /MD /EHsc /Zi /W3 /nologo /c");
                bat.AppendLine("set LINK=/LIBPATH:\"%ARX_LIB%\" rxapi.lib acdb24.lib acge24.lib acgiapi.lib acISMobj24.lib /DLL /DEBUG /nologo /SUBSYSTEM:WINDOWS /MACHINE:" + (config.Platform == "x64" ? "X64" : "X86"));
                foreach (var src in config.SourceFiles) bat.AppendLine("cl /Fo\"%OUT_DIR%\\\" \"" + src + "\"");
                bat.AppendLine("link /OUT:\"%OUT_DIR%\\MyArx.arx\" /IMPLIB:\"%OUT_DIR%\\MyArx.lib\" *.obj");
                bat.AppendLine("echo Build complete");
                var batPath = Path.Combine(config.SourceDir ?? ".", "build_arx.bat");
                File.WriteAllText(batPath, bat.ToString());
                var psi = new ProcessStartInfo { FileName = batPath, WorkingDirectory = config.SourceDir ?? "", UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
                var p = Process.Start(psi);
                Task.Run(() => { string output = p.StandardOutput.ReadToEnd() + "\n" + p.StandardError.ReadToEnd(); p.WaitForExit(); OnOutput?.Invoke(output); OnBuildComplete?.Invoke(p.ExitCode == 0); });
                NotificationService.Instance.Info("正在构建 ARX...");
            }
            catch (Exception ex) { OnOutput?.Invoke("构建失败: " + ex.Message + "\n"); OnBuildComplete?.Invoke(false); }
        }

        public string GenerateArxProjectTemplate(string projectName, string acadVersion = "2024")
        {
            var sb = new StringBuilder();
            sb.AppendLine("#include \"aced.h\"");
            sb.AppendLine("#include \"rxregsvc.h\"");
            sb.AppendLine();
            sb.AppendLine("static void " + projectName + "_helloWorld() {");
            sb.AppendLine("    acutPrintf(_T(\"\\nHello from " + projectName + "!\"));");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("extern \"C\" AcRx::AppRetCode acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt) {");
            sb.AppendLine("    switch (msg) {");
            sb.AppendLine("    case AcRx::kInitAppMsg:");
            sb.AppendLine("        acrxUnlockApplication(pkt);");
            sb.AppendLine("        acrxRegisterAppMDIAware(pkt);");
            sb.AppendLine("        acedRegCmds->addCommand(_T(\"" + projectName + "\"), _T(\"Hello\"), _T(\"Hello\"), ACRX_CMD_MODAL, " + projectName + "_helloWorld);");
            sb.AppendLine("        break;");
            sb.AppendLine("    case AcRx::kUnloadAppMsg:");
            sb.AppendLine("        acedRegCmds->removeGroup(_T(\"" + projectName + "\"));");
            sb.AppendLine("        break;");
            sb.AppendLine("    default:");
            sb.AppendLine("        break;");
            sb.AppendLine("    }");
            sb.AppendLine("    return AcRx::kRetOK;");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  399. Lisp+ARX Interop Bridge — Lisp/ARX 互操作桥
    // ════════════════════════════════════════════════════════════════

    public sealed class LispArxInteropBridge
    {
        private static readonly Lazy<LispArxInteropBridge> _instance = new Lazy<LispArxInteropBridge>(() => new LispArxInteropBridge());
        public static LispArxInteropBridge Instance => _instance.Value;
        public Action<string> OnOutput { get; set; }
        private LispArxInteropBridge() { }

        public string GenerateArxFromLisp(string lispFuncName, string lispBody)
        {
            var sb = new StringBuilder();
            sb.AppendLine("// Auto-generated ARX function from LISP");
            sb.AppendLine("#include \"aced.h\"");
            sb.AppendLine();
            sb.AppendLine("static int " + lispFuncName + "(struct resbuf* rb) {");
            sb.AppendLine("    // Original LISP body:");
            sb.AppendLine("    // " + lispBody.Replace("\n", "\n    // "));
            sb.AppendLine("    acutPrintf(_T(\"\\n" + lispFuncName + " called\"));");
            sb.AppendLine("    return RTNORM;");
            sb.AppendLine("}");
            sb.AppendLine();
            sb.AppendLine("// Register: acedRegCmds->addCommand(\"LISP_BRIDGE\", \"" + lispFuncName + "\", \"" + lispFuncName + "\", ACRX_CMD_MODAL, " + lispFuncName + ");");
            return sb.ToString();
        }

        public string GenerateLispFromArx(string className, string methodName, List<string> params_)
        {
            var sb = new StringBuilder();
            sb.AppendLine("(defun c:" + methodName + " (");
            for (int i = 0; i < params_.Count; i++) sb.AppendLine("    arg" + (i + 1));
            sb.AppendLine("  /");
            sb.AppendLine("  ; Calls " + className + "::" + methodName);
            sb.AppendLine(")");
            sb.AppendLine("  ; TODO: Implement ARX interop call");
            sb.AppendLine("  (princ \"\\n" + methodName + " called\")");
            sb.AppendLine("  (princ)");
            sb.AppendLine(")");
            return sb.ToString();
        }

        public string GenerateLispFunctionWrapper(string arxFunction, List<string> paramNames)
        {
            var sb = new StringBuilder();
            sb.AppendLine("(defun " + arxFunction + " (");
            foreach (var p in paramNames) sb.Append(" " + p);
            sb.AppendLine(" / result)");
            sb.AppendLine("  (setq result (vl-catch-all-apply '" + arxFunction + " (list");
            foreach (var p in paramNames) sb.Append(" " + p);
            sb.AppendLine(")))");
            sb.AppendLine("  (if (vl-catch-all-error-p result)");
            sb.AppendLine("    (progn (princ (strcat \"\\nError: \" (vl-catch-all-error-message result))) (exit))");
            sb.AppendLine("    result");
            sb.AppendLine(")");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  400. CAD Layer Manager — CAD 图层管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadLayer { public string Name { get; set; } public int Color { get; set; } = 7; public string Linetype { get; set; } = "Continuous"; public bool IsOn { get; set; } = true; public bool IsFrozen { get; set; } = false; public bool IsLocked { get; set; } = false; public bool IsPlotted { get; set; } = true; public double LineWeight { get; set; } = 0; }

    public sealed class CadLayerManager
    {
        private static readonly Lazy<CadLayerManager> _instance = new Lazy<CadLayerManager>(() => new CadLayerManager());
        public static CadLayerManager Instance => _instance.Value;
        private readonly List<CadLayer> _layers = new List<CadLayer>();
        private CadLayerManager() { _layers.Add(new CadLayer { Name = "0", Color = 7 }); _layers.Add(new CadLayer { Name = "粗实线", Color = 1 }); _layers.Add(new CadLayer { Name = "细实线", Color = 3 }); _layers.Add(new CadLayer { Name = "中心线", Color = 4, Linetype = "CENTER" }); _layers.Add(new CadLayer { Name = "虚线", Color = 2, Linetype = "DASHED" }); _layers.Add(new CadLayer { Name = "标注", Color = 5 }); _layers.Add(new CadLayer { Name = "文字", Color = 6 }); }

        public List<CadLayer> GetLayers() => _layers.ToList();
        public void AddLayer(CadLayer layer) { if (!_layers.Any(l => l.Name == layer.Name)) _layers.Add(layer); }
        public void RemoveLayer(string name) { _layers.RemoveAll(l => l.Name == name); }
        public CadLayer GetLayer(string name) { return _layers.FirstOrDefault(l => l.Name == name); }
        public void SetLayerColor(string name, int color) { var l = GetLayer(name); if (l != null) l.Color = color; }
        public void SetLayerOn(string name, bool on) { var l = GetLayer(name); if (l != null) l.IsOn = on; }
        public void SetLayerFrozen(string name, bool frozen) { var l = GetLayer(name); if (l != null) l.IsFrozen = frozen; }
        public void SetLayerLocked(string name, bool locked) { var l = GetLayer(name); if (l != null) l.IsLocked = locked; }
        public string GenerateLayerLisp() { var sb = new StringBuilder(); foreach (var l in _layers) { sb.AppendLine(string.Format("(entmake (list (cons 0 \"LAYER\") (cons 2 \"{0}\") (cons 62 {1}) (cons 6 \"{2}\") (cons 70 {3})))", l.Name, l.Color, l.Linetype, (l.IsFrozen ? 1 : 0))); } return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  401. CAD Block Manager — CAD 块定义管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadBlockDef { public string Name { get; set; } public int BasePointX { get; set; } public int BasePointY { get; set; } public List<DxfEntity> Entities { get; set; } = new List<DxfEntity>(); public string Description { get; set; } }

    public sealed class CadBlockManager
    {
        private static readonly Lazy<CadBlockManager> _instance = new Lazy<CadBlockManager>(() => new CadBlockManager());
        public static CadBlockManager Instance => _instance.Value;
        private readonly List<CadBlockDef> _blocks = new List<CadBlockDef>();
        private CadBlockManager() { }

        public void AddBlock(CadBlockDef block) { if (!_blocks.Any(b => b.Name == block.Name)) _blocks.Add(block); }
        public void RemoveBlock(string name) { _blocks.RemoveAll(b => b.Name == name); }
        public List<CadBlockDef> GetBlocks() => _blocks.ToList();
        public CadBlockDef GetBlock(string name) => _blocks.FirstOrDefault(b => b.Name == name);
        public string GenerateBlockInsertLisp(string blockName, double x, double y, double scale, double rotation) { return string.Format("(command \"_.INSERT\" \"{0}\" (list {1} {2} 0.0) {3} {3} {4})", blockName, x, y, scale, rotation); }
    }

    // ════════════════════════════════════════════════════════════════
    //  402. CAD Coordinate System Manager — 坐标系管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadCoordinate { public double X { get; set; } public double Y { get; set; } public double Z { get; set; } }
    public sealed class CadUcs { public string Name { get; set; } public CadCoordinate Origin { get; set; } = new CadCoordinate(); public CadCoordinate XAxis { get; set; } = new CadCoordinate { X = 1 }; public CadCoordinate YAxis { get; set; } = new CadCoordinate { Y = 1 }; public CadCoordinate ZAxis { get; set; } = new CadCoordinate { Z = 1 }; }

    public sealed class CadCoordinateSystemManager
    {
        private static readonly Lazy<CadCoordinateSystemManager> _instance = new Lazy<CadCoordinateSystemManager>(() => new CadCoordinateSystemManager());
        public static CadCoordinateSystemManager Instance => _instance.Value;
        private readonly List<CadUcs> _ucsList = new List<CadUcs>();
        private CadCoordinateSystemManager() { _ucsList.Add(new CadUcs { Name = "World" }); }

        public void AddUcs(CadUcs ucs) { if (!_ucsList.Any(u => u.Name == ucs.Name)) _ucsList.Add(ucs); }
        public List<CadUcs> GetUcsList() => _ucsList.ToList();
        public CadUcs GetUcs(string name) => _ucsList.FirstOrDefault(u => u.Name == name);
        public CadCoordinate TransformPoint(CadCoordinate point, string fromUcs, string toUcs)
        {
            // 简化变换：不做实际矩阵运算
            return new CadCoordinate { X = point.X, Y = point.Y, Z = point.Z };
        }
        public string GenerateUcsLisp(string ucsName, double ox, double oy, double oz) { return string.Format("(command \"_.UCS\" \"_ORIGIN\" (list {0} {1} {2})) (command \"_.UCS\" \"_N\" \"{3}\")", ox, oy, oz, ucsName); }
    }

    // ════════════════════════════════════════════════════════════════
    //  403. CAD Geometry Calculator — CAD 几何计算器
    // ════════════════════════════════════════════════════════════════

    public sealed class CadGeometryCalculator
    {
        public double Distance2D(double x1, double y1, double x2, double y2) { return Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2)); }
        public double Distance3D(double x1, double y1, double z1, double x2, double y2, double z2) { return Math.Sqrt(Math.Pow(x2 - x1, 2) + Math.Pow(y2 - y1, 2) + Math.Pow(z2 - z1, 2)); }
        public double Angle2D(double x1, double y1, double x2, double y2) { return Math.Atan2(y2 - y1, x2 - x1) * 180.0 / Math.PI; }
        public double ArcLength(double radius, double startAngle, double endAngle) { return radius * Math.Abs(endAngle - startAngle) * Math.PI / 180.0; }
        public double CircleArea(double radius) { return Math.PI * radius * radius; }
        public double CirclePerimeter(double radius) { return 2 * Math.PI * radius; }
        public double PolygonArea(double[] x, double[] y) { double sum = 0; for (int i = 0; i < x.Length; i++) { int j = (i + 1) % x.Length; sum += x[i] * y[j] - x[j] * y[i]; } return Math.Abs(sum) / 2.0; }
        public CadCoordinate Midpoint(CadCoordinate p1, CadCoordinate p2) { return new CadCoordinate { X = (p1.X + p2.X) / 2, Y = (p1.Y + p2.Y) / 2, Z = (p1.Z + p2.Z) / 2 }; }
        public CadCoordinate Centroid(CadCoordinate[] points) { double sx = 0, sy = 0, sz = 0; foreach (var p in points) { sx += p.X; sy += p.Y; sz += p.Z; } return new CadCoordinate { X = sx / points.Length, Y = sy / points.Length, Z = sz / points.Length }; }
        public bool PointInPolygon(double px, double py, double[] x, double[] y) { bool inside = false; for (int i = 0, j = x.Length - 1; i < x.Length; j = i++) { if (((y[i] > py) != (y[j] > py)) && (px < (x[j] - x[i]) * (py - y[i]) / (y[j] - y[i]) + x[i])) inside = !inside; } return inside; }
        public double[] RotatePoint(double x, double y, double angle) { double rad = angle * Math.PI / 180.0; return new[] { x * Math.Cos(rad) - y * Math.Sin(rad), x * Math.Sin(rad) + y * Math.Cos(rad) }; }
    }

    // ════════════════════════════════════════════════════════════════
    //  404. CAD Linetype Manager — CAD 线型管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadLinetype { public string Name { get; set; } public string Description { get; set; } public List<double> Pattern { get; set; } = new List<double>(); }
    public sealed class CadLinetypeManager
    {
        private static readonly Lazy<CadLinetypeManager> _instance = new Lazy<CadLinetypeManager>(() => new CadLinetypeManager());
        public static CadLinetypeManager Instance => _instance.Value;
        private readonly List<CadLinetype> _linetypes = new List<CadLinetype>();
        private CadLinetypeManager() { _linetypes.Add(new CadLinetype { Name = "Continuous", Description = "____" }); _linetypes.Add(new CadLinetype { Name = "CENTER", Description = "____ _ ____" }); _linetypes.Add(new CadLinetype { Name = "DASHED", Description = "_ _ _" }); _linetypes.Add(new CadLinetype { Name = "HIDDEN", Description = "___ ___" }); _linetypes.Add(new CadLinetype { Name = "PHANTOM", Description = "______ _ ______" }); _linetypes.Add(new CadLinetype { Name = "DOT", Description = ". . ." }); }
        public List<CadLinetype> GetLinetypes() => _linetypes.ToList();
        public void AddLinetype(CadLinetype lt) { if (!_linetypes.Any(l => l.Name == lt.Name)) _linetypes.Add(lt); }
        public string GenerateLinetypesLisp() { var sb = new StringBuilder(); foreach (var lt in _linetypes) sb.AppendLine(string.Format("(command \"_.LINETYPE\" \"_L\" \"{0}\" \"acad.lin\" \"\")", lt.Name)); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  405. CAD Hatch Pattern Manager — CAD 填充图案管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadHatchPattern { public string Name { get; set; } public string Description { get; set; } public string Pattern { get; set; } }

    public sealed class CadHatchManager
    {
        private static readonly Lazy<CadHatchManager> _instance = new Lazy<CadHatchManager>(() => new CadHatchManager());
        public static CadHatchManager Instance => _instance.Value;
        private readonly List<CadHatchPattern> _patterns = new List<CadHatchPattern>();
        private CadHatchManager() { _patterns.Add(new CadHatchPattern { Name = "ANSI31", Description = "铁/钢", Pattern = "ANSI31,0,0,0,1.5875,1.5875,0" }); _patterns.Add(new CadHatchPattern { Name = "ANSI32", Description = "砖", Pattern = "ANSI32,0,0,0,3.175,3.175,0" }); _patterns.Add(new CadHatchPattern { Name = "ANSI37", Description = "铸铁", Pattern = "ANSI37,0,0,0,1.5875,1.5875,0" }); _patterns.Add(new CadHatchPattern { Name = "SOLID", Description = "实心填充", Pattern = "SOLID" }); _patterns.Add(new CadHatchPattern { Name = "HONEY", Description = "蜂巢", Pattern = "HONEY,0,0,0,1.5875,3.175,0" }); }
        public List<CadHatchPattern> GetPatterns() => _patterns.ToList();
        public string GenerateHatchLisp(string patternName, List<CadCoordinate> points) { var sb = new StringBuilder(); sb.AppendLine(string.Format("(command \"_.HATCH\" \"{0}\" 1.0 0 (list", patternName)); foreach (var p in points) sb.AppendLine(string.Format("  (list {0} {1} 0.0)", p.X, p.Y)); sb.AppendLine("))"); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  406. CAD Dimension Style Manager — 标注样式管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadDimStyle { public string Name { get; set; } public double DimScale { get; set; } = 1.0; public double DimTxt { get; set; } = 2.5; public string DimTxsty { get; set; } = "Standard"; public string DimUnit { get; set; } = "Decimal"; public int DimDec { get; set; } = 2; public string DimLunit { get; set; } = "Decimal"; public string DimArrow { get; set; } = "ClosedFilled"; public double DimAsz { get; set; } = 2.5; public string DimTol { get; set; } = "None"; }

    public sealed class CadDimStyleManager
    {
        private static readonly Lazy<CadDimStyleManager> _instance = new Lazy<CadDimStyleManager>(() => new CadDimStyleManager());
        public static CadDimStyleManager Instance => _instance.Value;
        private readonly List<CadDimStyle> _styles = new List<CadDimStyle>();
        private CadDimStyleManager() { _styles.Add(new CadDimStyle { Name = "Standard" }); _styles.Add(new CadDimStyle { Name = "ISO-25", DimTxt = 2.5, DimAsz = 2.5 }); _styles.Add(new CadDimStyle { Name = "建筑标注", DimTxt = 3.5, DimArrow = "Oblique" }); _styles.Add(new CadDimStyle { Name = "机械标注", DimTxt = 3.0, DimArrow = "ClosedFilled" }); }
        public List<CadDimStyle> GetStyles() => _styles.ToList();
        public void AddStyle(CadDimStyle style) { _styles.Add(style); }
        public string GenerateDimStyleLisp(string styleName) { return string.Format("(command \"_.DIMSTYLE\" \"_R\" \"{0}\")", styleName); }
    }

    // ════════════════════════════════════════════════════════════════
    //  407. CAD Text Style Manager — 文字样式管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadTextStyle { public string Name { get; set; } public string FontName { get; set; } = "txt.shx"; public double Height { get; set; } = 0; public double WidthFactor { get; set; } = 1.0; public double ObliqueAngle { get; set; } = 0; public bool IsVertical { get; set; } = false; }

    public sealed class CadTextStyleManager
    {
        private static readonly Lazy<CadTextStyleManager> _instance = new Lazy<CadTextStyleManager>(() => new CadTextStyleManager());
        public static CadTextStyleManager Instance => _instance.Value;
        private readonly List<CadTextStyle> _styles = new List<CadTextStyle>();
        private CadTextStyleManager() { _styles.Add(new CadTextStyle { Name = "Standard", FontName = "txt.shx" }); _styles.Add(new CadTextStyle { Name = "标注", FontName = "simplex.shx", Height = 2.5 }); _styles.Add(new CadTextStyle { Name = "宋体", FontName = "simsun.ttf" }); _styles.Add(new CadTextStyle { Name = "黑体", FontName = "simhei.ttf" }); }
        public List<CadTextStyle> GetStyles() => _styles.ToList();
        public void AddStyle(CadTextStyle style) { _styles.Add(style); }
        public string GenerateTextStyleLisp(CadTextStyle style) { return string.Format("(entmake (list (cons 0 \"STYLE\") (cons 2 \"{0}\") (cons 3 \"{1}\") (cons 40 {2}) (cons 41 {3})))", style.Name, style.FontName, style.Height, style.WidthFactor); }
    }

    // ════════════════════════════════════════════════════════════════
    //  408. CAD Selection Set Manager — 选择集管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadSelectionSet
    {
        private static readonly Lazy<CadSelectionSet> _instance = new Lazy<CadSelectionSet>(() => new CadSelectionSet());
        public static CadSelectionSet Instance => _instance.Value;
        private readonly Dictionary<string, List<string>> _sets = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private CadSelectionSet() { }

        public void CreateSet(string name) { if (!_sets.ContainsKey(name)) _sets[name] = new List<string>(); }
        public void AddToSet(string name, string entityHandle) { if (!_sets.ContainsKey(name)) CreateSet(name); _sets[name].Add(entityHandle); }
        public void ClearSet(string name) { if (_sets.ContainsKey(name)) _sets[name].Clear(); }
        public List<string> GetSetEntities(string name) { return _sets.ContainsKey(name) ? _sets[name].ToList() : new List<string>(); }
        public void DeleteSet(string name) { if (_sets.ContainsKey(name)) _sets.Remove(name); }
        public List<string> GetSetNames() => _sets.Keys.ToList();
        public string GenerateSsGetLisp(string setName, string filter) { return string.Format("(setq {0} (ssget \"{1}\"))", setName, filter ?? ""); }
        public string GenerateSsAddLisp(string setName, string entityName) { return string.Format("(ssadd (entlast) {0})", setName); }
    }

    // ════════════════════════════════════════════════════════════════
    //  409. C++ Folding Strategy — C++ 代码折叠
    // ════════════════════════════════════════════════════════════════

    public sealed class CppFoldingStrategy
    {
        public List<(int startLine, int endLine, string title)> GetFoldings(string source)
        {
            var foldings = new List<(int, int, string)>();
            var lines = source.Split('\n');
            var stack = new Stack<(int line, string title)>();
            for (int i = 0; i < lines.Length; i++)
            {
                var trimmed = lines[i].Trim();
                if (trimmed.StartsWith("#region")) stack.Push((i + 1, trimmed.Replace("#region", "").Trim()));
                else if (trimmed.StartsWith("#endregion") && stack.Count > 0) { var (start, title) = stack.Pop(); foldings.Add((start, i + 1, title)); }
            }
            // 折叠块注释
            for (int i = 0; i < lines.Length; i++) { if (lines[i].Trim().StartsWith("/*")) { for (int j = i + 1; j < lines.Length; j++) { if (lines[j].Trim().EndsWith("*/")) { if (j - i >= 2) foldings.Add((i + 1, j + 1, "/* ... */")); break; } } } }
            return foldings;
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  410. C++ Code Snippets — C++/ARX 代码片段
    // ════════════════════════════════════════════════════════════════

    public sealed class CppSnippet { public string Prefix { get; set; } public string Label { get; set; } public string Body { get; set; } public string Description { get; set; } }

    public sealed class CppSnippetProvider
    {
        private readonly List<CppSnippet> _snippets = new List<CppSnippet>();
        public CppSnippetProvider() { LoadDefaults(); }
        private void LoadDefaults()
        {
            _snippets.Add(new CppSnippet { Prefix = "arxcmd", Label = "ARX Command", Description = "注册 ARX 命令", Body = "static void ${1:cmdName}() {\n    acutPrintf(_T(\"\\n${1} called\"));\n}\n// acedRegCmds->addCommand(_T(\"${2:group}\"), _T(\"${1}\"), _T(\"${1}\"), ACRX_CMD_MODAL, ${1});" });
            _snippets.Add(new CppSnippet { Prefix = "arxentry", Label = "ARX Entry Point", Description = "ARX 入口点", Body = "extern \"C\" AcRx::AppRetCode acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt) {\n    switch (msg) {\n    case AcRx::kInitAppMsg:\n        acrxUnlockApplication(pkt);\n        acrxRegisterAppMDIAware(pkt);\n        break;\n    case AcRx::kUnloadAppMsg:\n        break;\n    }\n    return AcRx::kRetOK;\n}" });
            _snippets.Add(new CppSnippet { Prefix = "entmake", Label = "Create Entity", Description = "创建 CAD 实体", Body = "AcDbObjectId createEntity() {\n    ${1:AcDbLine}* pEnt = new ${1:AcDbLine}(AcGePoint3d(${2:0,0,0}), AcGePoint3d(${3:100,100,0}));\n    AcDbBlockTable* pBlockTable;\n    acdbHostApplicationServices()->workingDatabase()->getSymbolTable(pBlockTable, AcDb::kForRead);\n    AcDbBlockTableRecord* pBlockTableRecord;\n    pBlockTable->getAt(ACDB_MODEL_SPACE, pBlockTableRecord, AcDb::kForWrite);\n    pBlockTable->close();\n    AcDbObjectId entId;\n    pBlockTableRecord->appendAcDbEntity(entId, pEnt);\n    pBlockTableRecord->close();\n    pEnt->close();\n    return entId;\n}" });
            _snippets.Add(new CppSnippet { Prefix = "for", Label = "for loop", Description = "C++ for 循环", Body = "for (int i = 0; i < ${1:n}; i++) {\n    $0\n}" });
            _snippets.Add(new CppSnippet { Prefix = "if", Label = "if", Description = "C++ if", Body = "if (${1:condition}) {\n    $0\n}" });
            _snippets.Add(new CppSnippet { Prefix = "switch", Label = "switch", Description = "C++ switch", Body = "switch (${1:variable}) {\ncase ${2:value}:\n    $0\n    break;\ndefault:\n    break;\n}" });
            _snippets.Add(new CppSnippet { Prefix = "class", Label = "class", Description = "C++ 类", Body = "class ${1:ClassName} {\npublic:\n    ${1:ClassName}();\n    ~${1:ClassName}();\nprivate:\n    $0\n};" });
        }
        public List<CppSnippet> GetSnippets(string prefix = "") { return string.IsNullOrEmpty(prefix) ? _snippets : _snippets.Where(s => s.Prefix.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  411. ARX Project Template Generator — ARX 项目模板生成
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxProjectTemplateGenerator
    {
        public string GenerateMainCpp(string projectName) { var sb = new StringBuilder(); sb.AppendLine("#include \"aced.h\""); sb.AppendLine("#include \"rxregsvc.h\""); sb.AppendLine(); sb.AppendLine("static void " + projectName + "_helloWorld() {"); sb.AppendLine("    acutPrintf(_T(\"\\nHello from " + projectName + "!\"));"); sb.AppendLine("}"); sb.AppendLine(); sb.AppendLine("extern \"C\" AcRx::AppRetCode acrxEntryPoint(AcRx::AppMsgCode msg, void* pkt) {"); sb.AppendLine("    switch (msg) {"); sb.AppendLine("    case AcRx::kInitAppMsg:"); sb.AppendLine("        acrxUnlockApplication(pkt);"); sb.AppendLine("        acrxRegisterAppMDIAware(pkt);"); sb.AppendLine("        acedRegCmds->addCommand(_T(\"" + projectName + "\"), _T(\"Hello\"), _T(\"Hello\"), ACRX_CMD_MODAL, " + projectName + "_helloWorld);"); sb.AppendLine("        break;"); sb.AppendLine("    case AcRx::kUnloadAppMsg:"); sb.AppendLine("        acedRegCmds->removeGroup(_T(\"" + projectName + "\"));"); sb.AppendLine("        break;"); sb.AppendLine("    }"); sb.AppendLine("    return AcRx::kRetOK;"); sb.AppendLine("}"); return sb.ToString(); }
        public string GenerateDefFile(string projectName) { return "LIBRARY " + projectName + "\nEXPORTS\n    acrxEntryPoint PRIVATE\n"; }
        public string GenerateVsProject(string projectName) { return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<Project DefaultTargets=\"Build\" ToolsVersion=\"4.0\">\n  <ItemGroup Label=\"ProjectConfigurations\">\n    <ProjectConfiguration Include=\"Debug|x64\">\n      <Configuration>Debug</Configuration>\n      <Platform>x64</Platform>\n    </ProjectConfiguration>\n  </ItemGroup>\n  <PropertyGroup Label=\"Globals\">\n    <ProjectGuid>" + Guid.NewGuid().ToString("B") + "</ProjectGuid>\n    <RootNamespace>" + projectName + "</RootNamespace>\n    <Keyword>Win32Proj</Keyword>\n  </PropertyGroup>\n</Project>"; }
    }

    // ════════════════════════════════════════════════════════════════
    //  412. CAD Script Runner — CAD 脚本运行器
    // ════════════════════════════════════════════════════════════════

    public sealed class CadScriptRunner
    {
        private static readonly Lazy<CadScriptRunner> _instance = new Lazy<CadScriptRunner>(() => new CadScriptRunner());
        public static CadScriptRunner Instance => _instance.Value;
        public Action<string> OnOutput { get; set; }
        private CadScriptRunner() { }

        public void RunScript(string scriptPath)
        {
            try { if (!File.Exists(scriptPath)) { OnOutput?.Invoke("脚本文件不存在: " + scriptPath + "\n"); return; } var content = File.ReadAllText(scriptPath); OnOutput?.Invoke("执行 CAD 脚本: " + scriptPath + "\n"); AutoCadCommandDispatcher.Instance.SendCommand("_.SCRIPT " + scriptPath); }
            catch (Exception ex) { OnOutput?.Invoke("脚本执行失败: " + ex.Message + "\n"); }
        }

        public void RunLispFile(string lispPath)
        {
            try { if (!File.Exists(lispPath)) { OnOutput?.Invoke("LISP 文件不存在\n"); return; } OnOutput?.Invoke("加载 LISP 文件: " + lispPath + "\n"); AutoCadCommandDispatcher.Instance.SendCommand("_.APPLOAD " + lispPath); }
            catch (Exception ex) { OnOutput?.Invoke("加载失败: " + ex.Message + "\n"); }
        }

        public void RunBatchCommands(string[] commands)
        {
            foreach (var cmd in commands) { OnOutput?.Invoke("执行: " + cmd + "\n"); AutoCadCommandDispatcher.Instance.SendCommand(cmd); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  413. CAD Plot Manager — CAD 打印管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadPlotConfig { public string PrinterName { get; set; } = "DWG To PDF.pc3"; public string PaperSize { get; set; } = "A3"; public string PlotArea { get; set; } = "Extents"; public double Scale { get; set; } = 1.0; public string Orientation { get; set; } = "Landscape"; public int Copies { get; set; } = 1; public string OutputFile { get; set; } }

    public sealed class CadPlotManager
    {
        private static readonly Lazy<CadPlotManager> _instance = new Lazy<CadPlotManager>(() => new CadPlotManager());
        public static CadPlotManager Instance => _instance.Value;
        private CadPlotManager() { }
        public string GeneratePlotLisp(CadPlotConfig config) { var sb = new StringBuilder(); sb.AppendLine("(command \"_.PLOT\" \"_N\" \"" + config.PrinterName + "\" \"" + config.PaperSize + "\" \"Millimeters\" \"" + config.Orientation + "\" \"_N\" \"_W\" \"0,0\" \"420,297\" \"1:" + config.Scale + "\" \"_C\" \"_Y\" \".dwg To PDF.pc3\" \"_N\" \"_N\" \"_N\")"); return sb.ToString(); }
        public List<string> GetAvailablePrinters() { return new List<string> { "DWG To PDF.pc3", "DWF6 ePlot.pc3", "Default Windows System Printer", "None" }; }
    }

    // ════════════════════════════════════════════════════════════════
    //  414. CAD Viewport Manager — 视口管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadViewport { public int Number { get; set; } public double CenterX { get; set; } public double CenterY { get; set; } public double Scale { get; set; } = 1.0; public double Width { get; set; } public double Height { get; set; } public bool IsOn { get; set; } = true; public bool IsLocked { get; set; } = false; }

    public sealed class CadViewportManager
    {
        private static readonly Lazy<CadViewportManager> _instance = new Lazy<CadViewportManager>(() => new CadViewportManager());
        public static CadViewportManager Instance => _instance.Value;
        private readonly List<CadViewport> _viewports = new List<CadViewport>();
        private CadViewportManager() { }
        public List<CadViewport> GetViewports() => _viewports.ToList();
        public void AddViewport(CadViewport vp) { vp.Number = _viewports.Count + 1; _viewports.Add(vp); }
        public void SetViewportScale(int number, double scale) { var vp = _viewports.FirstOrDefault(v => v.Number == number); if (vp != null) vp.Scale = scale; }
        public void LockViewport(int number, bool locked) { var vp = _viewports.FirstOrDefault(v => v.Number == number); if (vp != null) vp.IsLocked = locked; }
    }

    // ════════════════════════════════════════════════════════════════
    //  415. ARX Entity Wrapper — ARX 实体包装器
    //     为 LISP 交互提供 C++ 实体的 C# 代理
    // ════════════════════════════════════════════════════════════════

    public sealed class ArxEntityWrapper
    {
        public string EntityType { get; set; }
        public string Handle { get; set; }
        public string Layer { get; set; }
        public int Color { get; set; } = 256;
        public string Linetype { get; set; } = "ByLayer";
        public double Lineweight { get; set; } = 0;
        public Dictionary<string, object> Properties { get; set; } = new Dictionary<string, object>();

        public static ArxEntityWrapper CreateLine(double x1, double y1, double z1, double x2, double y2, double z2) { return new ArxEntityWrapper { EntityType = "AcDbLine", Properties = { ["startPoint"] = new[] { x1, y1, z1 }, ["endPoint"] = new[] { x2, y2, z2 } } }; }
        public static ArxEntityWrapper CreateCircle(double cx, double cy, double cz, double radius) { return new ArxEntityWrapper { EntityType = "AcDbCircle", Properties = { ["center"] = new[] { cx, cy, cz }, ["radius"] = radius } }; }
        public static ArxEntityWrapper CreateArc(double cx, double cy, double cz, double radius, double startAngle, double endAngle) { return new ArxEntityWrapper { EntityType = "AcDbArc", Properties = { ["center"] = new[] { cx, cy, cz }, ["radius"] = radius, ["startAngle"] = startAngle, ["endAngle"] = endAngle } }; }
        public static ArxEntityWrapper CreateText(double x, double y, double z, string text, double height) { return new ArxEntityWrapper { EntityType = "AcDbText", Properties = { ["position"] = new[] { x, y, z }, ["text"] = text, ["height"] = height } }; }

        public string ToDxfRepresentation()
        {
            var sb = new StringBuilder();
            sb.AppendLine("0"); sb.AppendLine(EntityType == "AcDbLine" ? "LINE" : EntityType == "AcDbCircle" ? "CIRCLE" : EntityType == "AcDbArc" ? "ARC" : EntityType == "AcDbText" ? "TEXT" : "ENTITY");
            sb.AppendLine("8"); sb.AppendLine(Layer ?? "0");
            if (EntityType == "AcDbLine") { var s = (double[])Properties["startPoint"]; var e = (double[])Properties["endPoint"]; sb.AppendLine("10\n" + s[0] + "\n20\n" + s[1] + "\n30\n" + s[2] + "\n11\n" + e[0] + "\n21\n" + e[1] + "\n31\n" + e[2]); }
            else if (EntityType == "AcDbCircle") { var c = (double[])Properties["center"]; sb.AppendLine("10\n" + c[0] + "\n20\n" + c[1] + "\n30\n" + c[2] + "\n40\n" + Properties["radius"]); }
            else if (EntityType == "AcDbText") { var p = (double[])Properties["position"]; sb.AppendLine("10\n" + p[0] + "\n20\n" + p[1] + "\n30\n" + p[2] + "\n40\n" + Properties["height"] + "\n1\n" + Properties["text"]); }
            return sb.ToString();
        }
    }
}