using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
    //  441. NX Open API Binding — NX Open API 绑定
    //     参考: Siemens NX Open .NET API
    // ════════════════════════════════════════════════════════════════

    public sealed class NxOpenApiInfo { public string ClassName { get; set; } public string MethodName { get; set; } public string ReturnType { get; set; } public List<string> Parameters { get; set; } = new List<string>(); public string Description { get; set; } public string Module { get; set; } }

    public sealed class NxOpenApiBinding
    {
        private static readonly Lazy<NxOpenApiBinding> _instance = new Lazy<NxOpenApiBinding>(() => new NxOpenApiBinding());
        public static NxOpenApiBinding Instance => _instance.Value;
        private readonly List<NxOpenApiInfo> _apiIndex = new List<NxOpenApiInfo>();
        private NxOpenApiBinding() { LoadDefaults(); }

        private void LoadDefaults()
        {
            void Add(string cls, string method, string ret, List<string> ps, string desc, string mod) => _apiIndex.Add(new NxOpenApiInfo { ClassName = cls, MethodName = method, ReturnType = ret, Parameters = ps, Description = desc, Module = mod });
            Add("Session", "GetSession", "Session", new List<string>(), "获取当前 NX 会话", "NXOpen");
            Add("Part", "Save", "void", new List<string>(), "保存当前零件", "NXOpen");
            Add("Part", "Close", "void", new List<string>(), "关闭当前零件", "NXOpen");
            Add("Point3d", "Point3d", "", new List<string> { "double x", "double y", "double z" }, "创建3D点", "NXOpen.Geometry");
            Add("Vector3d", "Vector3d", "", new List<string> { "double x", "double y", "double z" }, "创建3D向量", "NXOpen.Geometry");
            Add("Matrix3x3", "Identity", "Matrix3x3", new List<string>(), "获取单位矩阵", "NXOpen.Geometry");
            Add("Line", "CreateLine", "Line", new List<string> { "Point3d start", "Point3d end" }, "创建直线", "NXOpen.Features");
            Add("Arc", "CreateArc", "Arc", new List<string> { "Point3d center", "double radius", "double startAngle", "double endAngle" }, "创建圆弧", "NXOpen.Features");
            Add("Circle", "CreateCircle", "Circle", new List<string> { "Point3d center", "double radius" }, "创建圆", "NXOpen.Features");
            Add("Sketch", "CreateSketch", "Sketch", new List<string> { "Plane plane" }, "创建草图", "NXOpen.Sketch");
            Add("Feature", "CreateFeature", "Feature", new List<string> { "FeatureType type" }, "创建特征", "NXOpen.Features");
            Add("Extrude", "CreateExtrude", "Extrude", new List<string> { "Section section", "double distance" }, "创建拉伸", "NXOpen.Features");
            Add("Revolve", "CreateRevolve", "Revolve", new List<string> { "Section section", "Line axis", "double angle" }, "创建旋转", "NXOpen.Features");
            Add("Sweep", "CreateSweep", "Sweep", new List<string> { "Section section", "List<Curve> guideCurves" }, "创建扫掠", "NXOpen.Features");
            Add("Blend", "CreateBlend", "Blend", new List<string> { "Edge edge", "double radius" }, "创建圆角", "NXOpen.Features");
            Add("Chamfer", "CreateChamfer", "Chamfer", new List<string> { "Edge edge", "double offset1", "double offset2" }, "创建倒角", "NXOpen.Features");
            Add("Hole", "CreateHole", "Hole", new List<string> { "Point3d position", "double diameter", "double depth" }, "创建孔", "NXOpen.Features");
            Add("Face", "GetFaces", "List<Face>", new List<string>(), "获取所有面", "NXOpen.Display");
            Add("Edge", "GetEdges", "List<Edge>", new List<string>(), "获取所有边", "NXOpen.Display");
            Add("Dimension", "CreateDimension", "Dimension", new List<string> { "object entity", "Point3d position" }, "创建标注", "NXOpen.Drafting");
            Add("Drawing", "CreateDrawing", "Drawing", new List<string> { "string name", "string paperSize" }, "创建工程图", "NXOpen.Drafting");
            Add("Layer", "SetLayer", "void", new List<string> { "object entity", "int layer" }, "设置图层", "NXOpen.Layer");
            Add("View", "CreateView", "View", new List<string> { "string viewType" }, "创建视图", "NXOpen.Display");
        }

        public List<NxOpenApiInfo> Search(string className, string methodName = null)
        {
            var results = _apiIndex.Where(a => a.ClassName == className);
            if (!string.IsNullOrEmpty(methodName)) results = results.Where(a => a.MethodName.IndexOf(methodName, StringComparison.OrdinalIgnoreCase) >= 0);
            return results.ToList();
        }
        public List<string> GetAllClasses() => _apiIndex.Select(a => a.ClassName).Distinct().OrderBy(c => c).ToList();
        public List<string> GetClassesByModule(string module) => _apiIndex.Where(a => a.Module == module).Select(a => a.ClassName).Distinct().ToList();
        public string FormatSignature(NxOpenApiInfo api) { return api == null ? "" : string.Format("{0} {1}.{2}({3})", api.ReturnType ?? "", api.ClassName, api.MethodName, string.Join(", ", api.Parameters ?? new List<string>())); }
    }

    // ════════════════════════════════════════════════════════════════
    //  442. UG Secondary Development Template — UG 二次开发模板
    // ════════════════════════════════════════════════════════════════

    public sealed class UgProjectTemplate
    {
        private static readonly Lazy<UgProjectTemplate> _instance = new Lazy<UgProjectTemplate>(() => new UgProjectTemplate());
        public static UgProjectTemplate Instance => _instance.Value;
        private UgProjectTemplate() { }

        public string GenerateNxOpenProject(string projectName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using NXOpen;");
            sb.AppendLine();
            sb.AppendLine("namespace " + projectName);
            sb.AppendLine("{");
            sb.AppendLine("    public class Program");
            sb.AppendLine("    {");
            sb.AppendLine("        public static void Main(string[] args)");
            sb.AppendLine("        {");
            sb.AppendLine("            Session session = Session.GetSession();");
            sb.AppendLine("            if (session == null) return;");
            sb.AppendLine("            Part part = session.Parts.Work;");
            sb.AppendLine("            if (part == null) return;");
            sb.AppendLine("            // TODO: Add your code here");
            sb.AppendLine("            part.Save();");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public string GenerateNxJournalTemplate(string projectName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using NXOpen;");
            sb.AppendLine("using NXOpen.UF;");
            sb.AppendLine();
            sb.AppendLine("public class " + projectName + "Journal");
            sb.AppendLine("{");
            sb.AppendLine("    public static void Main()");
            sb.AppendLine("    {");
            sb.AppendLine("        Session theSession = Session.GetSession();");
            sb.AppendLine("        UFSession theUFSession = UFSession.GetUFSession();");
            sb.AppendLine("        Part workPart = theSession.Parts.Work;");
            sb.AppendLine("        ListingWindow lw = theSession.ListingWindow;");
            sb.AppendLine("        lw.Open();");
            sb.AppendLine("        lw.WriteLine(\"" + projectName + " Journal Started\");");
            sb.AppendLine("        // TODO: Add journal code here");
            sb.AppendLine("        lw.WriteLine(\"Done.\");");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        public string GenerateCaeTemplate(string projectName)
        {
            var sb = new StringBuilder();
            sb.AppendLine("using System;");
            sb.AppendLine("using NXOpen;");
            sb.AppendLine("using NXOpen.CAE;");
            sb.AppendLine();
            sb.AppendLine("namespace " + projectName);
            sb.AppendLine("{");
            sb.AppendLine("    public class CaeAutomation");
            sb.AppendLine("    {");
            sb.AppendLine("        public static void Run()");
            sb.AppendLine("        {");
            sb.AppendLine("            Session session = Session.GetSession();");
            sb.AppendLine("            // TODO: CAE automation");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  443. NX Expression Evaluator — NX 表达式求值器
    //     参考: NX Open Expression system
    // ════════════════════════════════════════════════════════════════

    public sealed class NxExpression { public string Name { get; set; } public string Formula { get; set; } public double Value { get; set; } public string Type { get; set; } = "Number"; public string Comment { get; set; } }

    public sealed class NxExpressionEvaluator
    {
        private static readonly Lazy<NxExpressionEvaluator> _instance = new Lazy<NxExpressionEvaluator>(() => new NxExpressionEvaluator());
        public static NxExpressionEvaluator Instance => _instance.Value;
        private readonly Dictionary<string, NxExpression> _expressions = new Dictionary<string, NxExpression>(StringComparer.OrdinalIgnoreCase);
        private NxExpressionEvaluator() { }

        public void AddExpression(string name, string formula, string comment = null)
        {
            var expr = new NxExpression { Name = name, Formula = formula, Comment = comment };
            expr.Value = Evaluate(formula);
            _expressions[name] = expr;
        }

        /// <summary>
        /// 求值。原来是"字符串替换 + DataTable.Compute"，函数一律算不出来并静默返回 0，
        /// 现在改成自带的递归下降解析器：支持 + - * / % ^、括号、一元负号、常量 pi，
        /// 函数 sqrt/abs/sin/cos/tan/pow/min/max，以及已登记的表达式名（可嵌套引用，带环检测）。
        /// 解析失败抛 ArgumentException，不再静默给 0。
        /// </summary>
        public double Evaluate(string formula)
        {
            if (string.IsNullOrWhiteSpace(formula))
            {
                throw new ArgumentException("表达式为空。", "formula");
            }
            var parser = new ExpressionParser(formula, name => ResolveVariable(name, new HashSet<string>(StringComparer.OrdinalIgnoreCase)));
            double value = parser.Parse();
            if (double.IsNaN(value) || double.IsInfinity(value))
            {
                throw new ArgumentException("表达式结果是 NaN/∞：" + formula, "formula");
            }
            return value;
        }

        private double ResolveVariable(string name, HashSet<string> visiting)
        {
            NxExpression expr;
            if (!_expressions.TryGetValue(name, out expr) || expr == null)
            {
                throw new ArgumentException("未定义的变量/函数：" + name);
            }
            if (!visiting.Add(name))
            {
                throw new ArgumentException("表达式存在循环引用：" + name);
            }
            try
            {
                return string.IsNullOrWhiteSpace(expr.Formula) ? expr.Value : Evaluate(expr.Formula);
            }
            finally
            {
                visiting.Remove(name);
            }
        }

        /// <summary>递归下降解析器（只做四则/幂/函数，够 NX 表达式用）。</summary>
        private sealed class ExpressionParser
        {
            private readonly string _text;
            private readonly Func<string, double> _variable;
            private int _pos;

            public ExpressionParser(string text, Func<string, double> variable)
            {
                _text = text ?? string.Empty;
                _variable = variable;
            }

            public double Parse()
            {
                double value = ParseAdditive();
                SkipSpace();
                if (_pos < _text.Length)
                {
                    throw new ArgumentException("表达式在第 " + (_pos + 1).ToString(CultureInfo.InvariantCulture) + " 个字符处无法解析：" + _text);
                }
                return value;
            }

            private void SkipSpace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos]))
                {
                    _pos++;
                }
            }

            private double ParseAdditive()
            {
                double left = ParseMultiplicative();
                while (true)
                {
                    SkipSpace();
                    if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-'))
                    {
                        char op = _text[_pos++];
                        double right = ParseMultiplicative();
                        left = op == '+' ? left + right : left - right;
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private double ParseMultiplicative()
            {
                double left = ParsePower();
                while (true)
                {
                    SkipSpace();
                    if (_pos < _text.Length && (_text[_pos] == '*' || _text[_pos] == '/' || _text[_pos] == '%'))
                    {
                        char op = _text[_pos++];
                        double right = ParsePower();
                        if ((op == '/' || op == '%') && right == 0)
                        {
                            throw new DivideByZeroException("表达式里出现除以 0。");
                        }
                        left = op == '*' ? left * right : (op == '/' ? left / right : left % right);
                    }
                    else
                    {
                        return left;
                    }
                }
            }

            private double ParsePower()
            {
                double left = ParseUnary();
                SkipSpace();
                if (_pos < _text.Length && _text[_pos] == '^')
                {
                    _pos++;
                    double right = ParsePower();
                    return Math.Pow(left, right);
                }
                return left;
            }

            private double ParseUnary()
            {
                SkipSpace();
                if (_pos < _text.Length && (_text[_pos] == '-' || _text[_pos] == '+'))
                {
                    char sign = _text[_pos++];
                    double value = ParseUnary();
                    return sign == '-' ? -value : value;
                }
                return ParsePrimary();
            }

            private double ParsePrimary()
            {
                SkipSpace();
                if (_pos >= _text.Length)
                {
                    throw new ArgumentException("表达式意外结束：" + _text);
                }

                char c = _text[_pos];
                if (c == '(')
                {
                    _pos++;
                    double inner = ParseAdditive();
                    SkipSpace();
                    if (_pos >= _text.Length || _text[_pos] != ')')
                    {
                        throw new ArgumentException("括号没有闭合：" + _text);
                    }
                    _pos++;
                    return inner;
                }

                if (char.IsDigit(c) || c == '.')
                {
                    int start = _pos;
                    while (_pos < _text.Length && (char.IsDigit(_text[_pos]) || _text[_pos] == '.'))
                    {
                        _pos++;
                    }
                    // 支持 1e-3 这种科学计数
                    if (_pos < _text.Length && (_text[_pos] == 'e' || _text[_pos] == 'E'))
                    {
                        int save = _pos;
                        _pos++;
                        if (_pos < _text.Length && (_text[_pos] == '+' || _text[_pos] == '-'))
                        {
                            _pos++;
                        }
                        bool digits = false;
                        while (_pos < _text.Length && char.IsDigit(_text[_pos]))
                        {
                            _pos++;
                            digits = true;
                        }
                        if (!digits)
                        {
                            _pos = save;
                        }
                    }
                    string number = _text.Substring(start, _pos - start);
                    double parsed;
                    if (!double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
                    {
                        throw new ArgumentException("无法识别的数字：" + number);
                    }
                    return parsed;
                }

                if (char.IsLetter(c) || c == '_')
                {
                    int start = _pos;
                    while (_pos < _text.Length && (char.IsLetterOrDigit(_text[_pos]) || _text[_pos] == '_'))
                    {
                        _pos++;
                    }
                    string name = _text.Substring(start, _pos - start);
                    SkipSpace();
                    bool call = _pos < _text.Length && _text[_pos] == '(';
                    if (!call)
                    {
                        if (string.Equals(name, "pi", StringComparison.OrdinalIgnoreCase))
                        {
                            return Math.PI;
                        }
                        if (string.Equals(name, "e", StringComparison.OrdinalIgnoreCase))
                        {
                            return Math.E;
                        }
                        return _variable(name);
                    }

                    _pos++; // 吃掉 (
                    var args = new List<double>();
                    SkipSpace();
                    if (_pos < _text.Length && _text[_pos] == ')')
                    {
                        _pos++;
                    }
                    else
                    {
                        while (true)
                        {
                            args.Add(ParseAdditive());
                            SkipSpace();
                            if (_pos < _text.Length && _text[_pos] == ',')
                            {
                                _pos++;
                                continue;
                            }
                            if (_pos < _text.Length && _text[_pos] == ')')
                            {
                                _pos++;
                                break;
                            }
                            throw new ArgumentException("函数参数没有闭合：" + name);
                        }
                    }
                    return CallFunction(name, args);
                }

                throw new ArgumentException("表达式第 " + (_pos + 1).ToString(CultureInfo.InvariantCulture) + " 个字符不认识：" + c);
            }

            private static double CallFunction(string name, List<double> args)
            {
                switch (name.ToLowerInvariant())
                {
                    case "sqrt":
                        Need(name, args, 1);
                        return Math.Sqrt(args[0]);
                    case "abs":
                        Need(name, args, 1);
                        return Math.Abs(args[0]);
                    case "sin":
                        Need(name, args, 1);
                        return Math.Sin(args[0]);
                    case "cos":
                        Need(name, args, 1);
                        return Math.Cos(args[0]);
                    case "tan":
                        Need(name, args, 1);
                        return Math.Tan(args[0]);
                    case "asin":
                        Need(name, args, 1);
                        return Math.Asin(args[0]);
                    case "acos":
                        Need(name, args, 1);
                        return Math.Acos(args[0]);
                    case "atan":
                        Need(name, args, 1);
                        return Math.Atan(args[0]);
                    case "atan2":
                        Need(name, args, 2);
                        return Math.Atan2(args[0], args[1]);
                    case "ln":
                        Need(name, args, 1);
                        return Math.Log(args[0]);
                    case "log":
                        Need(name, args, 1);
                        return Math.Log10(args[0]);
                    case "exp":
                        Need(name, args, 1);
                        return Math.Exp(args[0]);
                    case "floor":
                        Need(name, args, 1);
                        return Math.Floor(args[0]);
                    case "ceil":
                        Need(name, args, 1);
                        return Math.Ceiling(args[0]);
                    case "round":
                        Need(name, args, 1);
                        return Math.Round(args[0]);
                    case "pow":
                        Need(name, args, 2);
                        return Math.Pow(args[0], args[1]);
                    case "min":
                        Need(name, args, 2);
                        return Math.Min(args[0], args[1]);
                    case "max":
                        Need(name, args, 2);
                        return Math.Max(args[0], args[1]);
                    default:
                        throw new ArgumentException("不支持的函数：" + name);
                }
            }

            private static void Need(string name, List<double> args, int count)
            {
                if (args.Count != count)
                {
                    throw new ArgumentException("函数 " + name + " 需要 " + count.ToString(CultureInfo.InvariantCulture) + " 个参数，实际 " + args.Count.ToString(CultureInfo.InvariantCulture) + " 个。");
                }
            }
        }

        public List<NxExpression> GetExpressions() => _expressions.Values.ToList();
        public NxExpression GetExpression(string name) => _expressions.ContainsKey(name) ? _expressions[name] : null;
        public void RemoveExpression(string name) { if (_expressions.ContainsKey(name)) _expressions.Remove(name); }
        public string GenerateNxExpressionCode() { var sb = new StringBuilder(); foreach (var e in _expressions) sb.AppendLine(string.Format("    {0} = {1}  // {2}", e.Key, e.Value.Formula, e.Value.Comment ?? "")); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  444. NX Geometry Helpers — NX 几何辅助工具
    // ════════════════════════════════════════════════════════════════

    public sealed class NxPoint3d { public double X { get; set; } public double Y { get; set; } public double Z { get; set; } }
    public sealed class NxVector3d { public double X { get; set; } public double Y { get; set; } public double Z { get; set; } }
    public sealed class NxMatrix3x3 { public double[,] Elements { get; set; } = new double[3, 3]; }

    public sealed class NxGeometryHelpers
    {
        public static NxPoint3d CreatePoint(double x, double y, double z) { return new NxPoint3d { X = x, Y = y, Z = z }; }
        public static NxVector3d CreateVector(double x, double y, double z) { return new NxVector3d { X = x, Y = y, Z = z }; }
        public static NxVector3d Normalize(NxVector3d v) { double len = Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z); return len == 0 ? v : new NxVector3d { X = v.X / len, Y = v.Y / len, Z = v.Z / len }; }
        public static double VectorLength(NxVector3d v) { return Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z); }
        public static double DotProduct(NxVector3d a, NxVector3d b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
        public static NxVector3d CrossProduct(NxVector3d a, NxVector3d b) { return new NxVector3d { X = a.Y * b.Z - a.Z * b.Y, Y = a.Z * b.X - a.X * b.Z, Z = a.X * b.Y - a.Y * b.X }; }
        public static double Distance(NxPoint3d a, NxPoint3d b) { return Math.Sqrt(Math.Pow(b.X - a.X, 2) + Math.Pow(b.Y - a.Y, 2) + Math.Pow(b.Z - a.Z, 2)); }
        public static NxPoint3d Midpoint(NxPoint3d a, NxPoint3d b) { return new NxPoint3d { X = (a.X + b.X) / 2, Y = (a.Y + b.Y) / 2, Z = (a.Z + b.Z) / 2 }; }
        public static NxVector3d Subtract(NxPoint3d a, NxPoint3d b) { return new NxVector3d { X = a.X - b.X, Y = a.Y - b.Y, Z = a.Z - b.Z }; }
        public static NxPoint3d Add(NxPoint3d p, NxVector3d v) { return new NxPoint3d { X = p.X + v.X, Y = p.Y + v.Y, Z = p.Z + v.Z }; }
        public static NxMatrix3x3 IdentityMatrix() { var m = new NxMatrix3x3(); m.Elements[0, 0] = m.Elements[1, 1] = m.Elements[2, 2] = 1; return m; }
        public static NxPoint3d Transform(NxPoint3d p, NxMatrix3x3 m) { return new NxPoint3d { X = m.Elements[0, 0] * p.X + m.Elements[0, 1] * p.Y + m.Elements[0, 2] * p.Z, Y = m.Elements[1, 0] * p.X + m.Elements[1, 1] * p.Y + m.Elements[1, 2] * p.Z, Z = m.Elements[2, 0] * p.X + m.Elements[2, 1] * p.Y + m.Elements[2, 2] * p.Z }; }
    }

    // ════════════════════════════════════════════════════════════════
    //  445. NX Layer Manager — NX 图层管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxLayer { public int Number { get; set; } public string Name { get; set; } public bool IsVisible { get; set; } = true; public bool IsSelectable { get; set; } = true; public int Category { get; set; } }
    public sealed class NxLayerManager
    {
        private static readonly Lazy<NxLayerManager> _instance = new Lazy<NxLayerManager>(() => new NxLayerManager());
        public static NxLayerManager Instance => _instance.Value;
        private readonly List<NxLayer> _layers = new List<NxLayer>();
        private NxLayerManager() { for (int i = 1; i <= 256; i++) _layers.Add(new NxLayer { Number = i, Name = "Layer " + i }); }
        public List<NxLayer> GetLayers() => _layers.ToList();
        public NxLayer GetLayer(int number) => _layers.FirstOrDefault(l => l.Number == number);
        public void SetVisible(int number, bool visible) { var l = GetLayer(number); if (l != null) l.IsVisible = visible; }
        public void SetSelectable(int number, bool selectable) { var l = GetLayer(number); if (l != null) l.IsSelectable = selectable; }
        public void SetName(int number, string name) { var l = GetLayer(number); if (l != null) l.Name = name; }
        public string GenerateLayerCode() { var sb = new StringBuilder(); sb.AppendLine("Layer[] layers = new Layer[256];"); foreach (var l in _layers) if (l.Name != "Layer " + l.Number) sb.AppendLine(string.Format("layers[{0}].Name = \"{1}\";", l.Number - 1, l.Name)); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  446. NX Sketch Manager — NX 草图管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxSketchEntity { public string Type { get; set; } public List<NxPoint3d> Points { get; set; } = new List<NxPoint3d>(); public double Radius { get; set; } public string ConstraintType { get; set; } }
    public sealed class NxSketchManager
    {
        private static readonly Lazy<NxSketchManager> _instance = new Lazy<NxSketchManager>(() => new NxSketchManager());
        public static NxSketchManager Instance => _instance.Value;
        private readonly List<NxSketchEntity> _entities = new List<NxSketchEntity>();
        private NxSketchManager() { }

        public void AddLine(NxPoint3d start, NxPoint3d end) { _entities.Add(new NxSketchEntity { Type = "Line", Points = new List<NxPoint3d> { start, end } }); }
        public void AddCircle(NxPoint3d center, double radius) { _entities.Add(new NxSketchEntity { Type = "Circle", Points = new List<NxPoint3d> { center }, Radius = radius }); }
        public void AddArc(NxPoint3d center, double radius, double startAngle, double endAngle) { _entities.Add(new NxSketchEntity { Type = "Arc", Points = new List<NxPoint3d> { center }, Radius = radius }); }
        public List<NxSketchEntity> GetEntities() => _entities.ToList();
        public void Clear() { _entities.Clear(); }
        public string GenerateSketchCode()
        {
            var sb = new StringBuilder();
            sb.AppendLine("// Auto-generated NX Sketch code");
            sb.AppendLine("Sketch sketch = ...; // Get sketch");
            foreach (var e in _entities)
            {
                if (e.Type == "Line") sb.AppendLine(string.Format("sketch.CreateLine(new Point3d({0}, {1}, {2}), new Point3d({3}, {4}, {5}));", e.Points[0].X, e.Points[0].Y, e.Points[0].Z, e.Points[1].X, e.Points[1].Y, e.Points[1].Z));
                else if (e.Type == "Circle") sb.AppendLine(string.Format("sketch.CreateCircle(new Point3d({0}, {1}, {2}), {3});", e.Points[0].X, e.Points[0].Y, e.Points[0].Z, e.Radius));
                else if (e.Type == "Arc") sb.AppendLine(string.Format("sketch.CreateArc(new Point3d({0}, {1}, {2}), {3}, startAngle, endAngle);", e.Points[0].X, e.Points[0].Y, e.Points[0].Z, e.Radius));
            }
            return sb.ToString();
        }
    }

    // ════════════════════════════════════════════════════════════════
    //  447. NX Feature Manager — NX 特征管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxFeature { public string Name { get; set; } public string Type { get; set; } public string Status { get; set; } = "Active"; public List<string> Parameters { get; set; } = new List<string>(); public DateTime CreatedTime { get; set; } = DateTime.Now; }
    public sealed class NxFeatureManager
    {
        private static readonly Lazy<NxFeatureManager> _instance = new Lazy<NxFeatureManager>(() => new NxFeatureManager());
        public static NxFeatureManager Instance => _instance.Value;
        private readonly List<NxFeature> _features = new List<NxFeature>();
        private NxFeatureManager() { }
        public void AddFeature(NxFeature feature) { _features.Add(feature); }
        public void RemoveFeature(string name) { _features.RemoveAll(f => f.Name == name); }
        public List<NxFeature> GetFeatures() => _features.ToList();
        public List<NxFeature> GetByType(string type) => _features.Where(f => f.Type == type).ToList();
        public void SuppressFeature(string name) { var f = _features.FirstOrDefault(x => x.Name == name); if (f != null) f.Status = "Suppressed"; }
        public void UnsuppressFeature(string name) { var f = _features.FirstOrDefault(x => x.Name == name); if (f != null) f.Status = "Active"; }
        public List<string> GetFeatureTypes() => new List<string> { "Extrude", "Revolve", "Sweep", "Blend", "Chamfer", "Hole", "Pocket", "Slot", "Boss", "Pad", "Thread", "Pattern", "Mirror", "Datum", "Sketch", "Trim", "Divide", "Offset", "Thicken" };
    }

    // ════════════════════════════════════════════════════════════════
    //  448. NX Assembly Manager — NX 装配管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxComponent { public string Name { get; set; } public string PartName { get; set; } public NxPoint3d Position { get; set; } = new NxPoint3d(); public NxMatrix3x3 Orientation { get; set; } = new NxMatrix3x3(); public List<NxComponent> Children { get; set; } = new List<NxComponent>(); public bool IsSuppressed { get; set; } }
    public sealed class NxAssemblyManager
    {
        private static readonly Lazy<NxAssemblyManager> _instance = new Lazy<NxAssemblyManager>(() => new NxAssemblyManager());
        public static NxAssemblyManager Instance => _instance.Value;
        private NxAssemblyManager() { }
        public NxComponent RootComponent { get; set; } = new NxComponent { Name = "Root" };
        public void AddComponent(NxComponent parent, NxComponent child) { parent.Children.Add(child); }
        public void RemoveComponent(NxComponent parent, string childName) { parent.Children.RemoveAll(c => c.Name == childName); }
        public List<NxComponent> GetAllComponents() { var result = new List<NxComponent>(); Collect(RootComponent, result); return result; }
        private void Collect(NxComponent node, List<NxComponent> result) { result.Add(node); foreach (var c in node.Children) Collect(c, result); }
        public string GenerateAssemblyCode() { var sb = new StringBuilder(); sb.AppendLine("// Auto-generated NX Assembly code"); GenerateAssemblyCode(RootComponent, sb, 0); return sb.ToString(); }
        private void GenerateAssemblyCode(NxComponent node, StringBuilder sb, int indent) { string pad = new string(' ', indent * 4); if (node != RootComponent) sb.AppendLine(pad + "Component " + node.Name + " = assembly.AddComponent(\"" + node.PartName + "\");"); foreach (var c in node.Children) GenerateAssemblyCode(c, sb, indent + 1); }
    }

    // ════════════════════════════════════════════════════════════════
    //  449. NX Drawing Manager — NX 工程图管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxView { public string Name { get; set; } public string Type { get; set; } public double Scale { get; set; } = 1.0; public NxPoint3d Position { get; set; } = new NxPoint3d(); }
    public sealed class NxDrawingManager
    {
        private static readonly Lazy<NxDrawingManager> _instance = new Lazy<NxDrawingManager>(() => new NxDrawingManager());
        public static NxDrawingManager Instance => _instance.Value;
        private readonly List<NxView> _views = new List<NxView>();
        private NxDrawingManager() { }
        public void AddView(NxView view) { _views.Add(view); }
        public void RemoveView(string name) { _views.RemoveAll(v => v.Name == name); }
        public List<NxView> GetViews() => _views.ToList();
        public List<string> GetViewTypes() => new List<string> { "Top", "Front", "Right", "Bottom", "Back", "Left", "Isometric", "Trimetric", "Section", "Detail", "Projected", "Auxiliary" };
        public List<string> GetPaperSizes() => new List<string> { "A0", "A1", "A2", "A3", "A4", "A5", "B0", "B1", "B2", "B3", "B4", "B5" };
        public string GenerateDrawingCode() { var sb = new StringBuilder(); sb.AppendLine("Drawing drawing = ...; "); foreach (var v in _views) sb.AppendLine(string.Format("drawing.AddView(\"{0}\", \"{1}\", {2}, new Point3d({3}, {4}, {5}));", v.Name, v.Type, v.Scale, v.Position.X, v.Position.Y, v.Position.Z)); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  450. Parametric Design Assistant — 参数化设计助手
    // ════════════════════════════════════════════════════════════════

    public sealed class ParametricConstraint { public string Name { get; set; } public string Type { get; set; } public string Formula { get; set; } public List<string> DependentParameters { get; set; } = new List<string>(); }
    public sealed class ParametricDesignAssistant
    {
        private static readonly Lazy<ParametricDesignAssistant> _instance = new Lazy<ParametricDesignAssistant>(() => new ParametricDesignAssistant());
        public static ParametricDesignAssistant Instance => _instance.Value;
        private readonly Dictionary<string, ParametricConstraint> _constraints = new Dictionary<string, ParametricConstraint>(StringComparer.OrdinalIgnoreCase);
        private ParametricDesignAssistant() { }

        public void AddConstraint(ParametricConstraint constraint) { _constraints[constraint.Name] = constraint; }
        public void RemoveConstraint(string name) { _constraints.Remove(name); }
        public List<ParametricConstraint> GetConstraints() => _constraints.Values.ToList();
        public List<string> GetConstraintTypes() => new List<string> { "Distance", "Angle", "Parallel", "Perpendicular", "Coincident", "Concentric", "Tangent", "Symmetric", "Equal", "Fix", "Horizontal", "Vertical", "Midpoint", "Collinear" };
        public string GenerateConstraintCode() { var sb = new StringBuilder(); foreach (var c in _constraints.Values) sb.AppendLine(string.Format("sketch.AddConstraint(ConstraintType.{0}, \"{1}\", new string[] {{ {2} }});", c.Type, c.Name, string.Join(", ", c.DependentParameters.Select(p => "\"" + p + "\"")))); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  451. NX Script Runner — NX 脚本运行器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxScriptRunner
    {
        private static readonly Lazy<NxScriptRunner> _instance = new Lazy<NxScriptRunner>(() => new NxScriptRunner());
        public static NxScriptRunner Instance => _instance.Value;
        public bool NxConnected { get; private set; }
        public string NxPath { get; set; }
        public Action<string> OnOutput { get; set; }
        private NxScriptRunner() { }

        public bool DetectNx() { var paths = new[] { @"C:\Program Files\Siemens\NX 2306\UGII\ugraf.exe", @"C:\Program Files\Siemens\NX 2306\UGII\ugraf.exe", @"C:\Program Files\Siemens\NX 2007\UGII\ugraf.exe", @"C:\Program Files\Siemens\NX 12.0\UGII\ugraf.exe" }; foreach (var p in paths) if (File.Exists(p)) { NxPath = p; NxConnected = true; return true; } return false; }
        public void RunJournal(string journalPath) { try { if (!File.Exists(journalPath)) { OnOutput?.Invoke("日志文件不存在\n"); return; } var psi = new ProcessStartInfo { FileName = NxPath ?? "ugraf.exe", Arguments = " -internal " + journalPath, UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }; Process.Start(psi); OnOutput?.Invoke("执行 NX 日志: " + journalPath + "\n"); } catch (Exception ex) { OnOutput?.Invoke("执行失败: " + ex.Message + "\n"); } }
        public void RunBatchScript(string[] commands) { foreach (var cmd in commands) OnOutput?.Invoke("执行: " + cmd + "\n"); }
    }

    // ════════════════════════════════════════════════════════════════
    //  452. NX Material Manager — NX 材料管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxMaterial { public string Name { get; set; } public double Density { get; set; } public double YoungsModulus { get; set; } public double PoissonRatio { get; set; } public double YieldStrength { get; set; } public double TensileStrength { get; set; } public string Color { get; set; } = "Silver"; }
    public sealed class NxMaterialManager
    {
        private static readonly Lazy<NxMaterialManager> _instance = new Lazy<NxMaterialManager>(() => new NxMaterialManager());
        public static NxMaterialManager Instance => _instance.Value;
        private readonly List<NxMaterial> _materials = new List<NxMaterial>();
        private NxMaterialManager() { _materials.Add(new NxMaterial { Name = "Steel", Density = 7850, YoungsModulus = 210e9, PoissonRatio = 0.3, YieldStrength = 250e6, TensileStrength = 460e6 }); _materials.Add(new NxMaterial { Name = "Aluminum", Density = 2700, YoungsModulus = 70e9, PoissonRatio = 0.33, YieldStrength = 95e6, TensileStrength = 110e6 }); _materials.Add(new NxMaterial { Name = "Copper", Density = 8960, YoungsModulus = 110e9, PoissonRatio = 0.34, YieldStrength = 70e6, TensileStrength = 220e6 }); _materials.Add(new NxMaterial { Name = "Titanium", Density = 4500, YoungsModulus = 116e9, PoissonRatio = 0.32, YieldStrength = 830e6, TensileStrength = 900e6 }); _materials.Add(new NxMaterial { Name = "Plastic", Density = 1200, YoungsModulus = 3e9, PoissonRatio = 0.4, YieldStrength = 50e6, TensileStrength = 60e6 }); }
        public List<NxMaterial> GetMaterials() => _materials.ToList();
        public NxMaterial GetMaterial(string name) => _materials.FirstOrDefault(m => m.Name == name);
        public void AddMaterial(NxMaterial material) { if (!_materials.Any(m => m.Name == material.Name)) _materials.Add(material); }
    }

    // ════════════════════════════════════════════════════════════════
    //  453. NX CAM Manager — NX CAM 管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxCamOperation { public string Name { get; set; } public string Type { get; set; } public string ToolName { get; set; } public double SpindleSpeed { get; set; } public double FeedRate { get; set; } public double DepthOfCut { get; set; } public string Strategy { get; set; } }
    public sealed class NxCamManager
    {
        private static readonly Lazy<NxCamManager> _instance = new Lazy<NxCamManager>(() => new NxCamManager());
        public static NxCamManager Instance => _instance.Value;
        private readonly List<NxCamOperation> _operations = new List<NxCamOperation>();
        private NxCamManager() { }
        public void AddOperation(NxCamOperation op) { _operations.Add(op); }
        public List<NxCamOperation> GetOperations() => _operations.ToList();
        public List<string> GetOperationTypes() => new List<string> { "Milling", "Turning", "Drilling", "Boring", "Reaming", "Tapping", "Threading", "Boring", "Roughing", "Finishing", "Contouring", "Pocketing", "Facing", "Profiling", "Chamfering", "Engraving" };
        public List<string> GetToolTypes() => new List<string> { "EndMill", "BallMill", "FaceMill", "Drill", "Tap", "Reamer", "BoringBar", "TurningTool", "GroovingTool", "ThreadMill", "ChamferMill", "SpotDrill" };
        public void GenerateGCode(NxCamOperation op) { NotificationService.Instance.Info("生成 G 代码: " + op.Name); }
    }

    // ════════════════════════════════════════════════════════════════
    //  454. NX Part Family Manager — NX 零件族管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxPartFamilyMember { public string Name { get; set; } public Dictionary<string, double> Parameters { get; set; } = new Dictionary<string, double>(); }
    public sealed class NxPartFamilyManager
    {
        private static readonly Lazy<NxPartFamilyManager> _instance = new Lazy<NxPartFamilyManager>(() => new NxPartFamilyManager());
        public static NxPartFamilyManager Instance => _instance.Value;
        private readonly List<NxPartFamilyMember> _members = new List<NxPartFamilyMember>();
        private readonly List<string> _parameters = new List<string>();
        private NxPartFamilyManager() { }
        public void AddParameter(string name) { _parameters.Add(name); }
        public void AddMember(NxPartFamilyMember member) { _members.Add(member); }
        public List<NxPartFamilyMember> GetMembers() => _members.ToList();
        public List<string> GetParameters() => _parameters.ToList();
        public string GeneratePartFamilyCode() { var sb = new StringBuilder(); sb.AppendLine("// NX Part Family code"); foreach (var m in _members) { sb.AppendLine("// " + m.Name); foreach (var p in m.Parameters) sb.AppendLine(string.Format("  {0} = {1}", p.Key, p.Value)); } return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  455. NX Motion Simulation Manager — NX 运动仿真管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxMotionLink { public string Name { get; set; } public List<string> Bodies { get; set; } = new List<string>(); public string MotionType { get; set; } = "Fixed"; }
    public sealed class NxMotionJoint { public string Name { get; set; } public string Type { get; set; } public string Link1 { get; set; } public string Link2 { get; set; } public string Origin { get; set; } public string Axis { get; set; } }
    public sealed class NxMotionManager
    {
        private static readonly Lazy<NxMotionManager> _instance = new Lazy<NxMotionManager>(() => new NxMotionManager());
        public static NxMotionManager Instance => _instance.Value;
        private readonly List<NxMotionLink> _links = new List<NxMotionLink>();
        private readonly List<NxMotionJoint> _joints = new List<NxMotionJoint>();
        private NxMotionManager() { }
        public void AddLink(NxMotionLink link) { _links.Add(link); }
        public void AddJoint(NxMotionJoint joint) { _joints.Add(joint); }
        public List<NxMotionLink> GetLinks() => _links.ToList();
        public List<NxMotionJoint> GetJoints() => _joints.ToList();
        public List<string> GetJointTypes() => new List<string> { "Revolute", "Slider", "Cylindrical", "Spherical", "Planar", "Fixed", "Universal", "Screw", "ConstantVelocity", "PointOnCurve", "PointOnSurface" };
        public List<string> GetMotionTypes() => new List<string> { "Fixed", "Rotational", "Translational", "General", "Cylindrical", "Spherical", "Planar" };
    }

    // ════════════════════════════════════════════════════════════════
    //  456. NX FEA Manager — NX 有限元分析管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxFeaMesh { public string Name { get; set; } public string ElementType { get; set; } public int NodeCount { get; set; } public int ElementCount { get; set; } public double ElementSize { get; set; } }
    public sealed class NxFeaLoad { public string Name { get; set; } public string Type { get; set; } public double Magnitude { get; set; } public string Direction { get; set; } }
    public sealed class NxFeaConstraint { public string Name { get; set; } public string Type { get; set; } public List<string> FixedDofs { get; set; } = new List<string>(); }
    public sealed class NxFeaManager
    {
        private static readonly Lazy<NxFeaManager> _instance = new Lazy<NxFeaManager>(() => new NxFeaManager());
        public static NxFeaManager Instance => _instance.Value;
        private NxFeaManager() { }
        public List<string> GetElementTypes() => new List<string> { "Tetrahedral4", "Tetrahedral10", "Hexahedral8", "Hexahedral20", "Shell4", "Shell8", "Beam2", "Beam3", "Triangle3", "Triangle6" };
        public List<string> GetLoadTypes() => new List<string> { "Force", "Pressure", "Moment", "Gravity", "Temperature", "Centrifugal", "Bearing", "NormalPressure", "Traction" };
        public List<string> GetConstraintTypes() => new List<string> { "Fixed", "Pinned", "Symmetry", "AntiSymmetry", "Cylindrical", "UserDefined", "Displacement", "Rotation" };
        public List<string> GetAnalysisTypes() => new List<string> { "Structural Static", "Modal", "Thermal", "Thermal-Structural", "Buckling", "Fatigue", "Optimization", "Frequency Response", "Transient Response" };
    }

    // ════════════════════════════════════════════════════════════════
    //  457. NX Rendering Manager — NX 渲染管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxRenderConfig { public string Quality { get; set; } = "High"; public string Background { get; set; } = "White"; public string LightMode { get; set; } = "Studio"; public int Resolution { get; set; } = 1920; public string OutputPath { get; set; } }
    public sealed class NxRenderManager
    {
        private static readonly Lazy<NxRenderManager> _instance = new Lazy<NxRenderManager>(() => new NxRenderManager());
        public static NxRenderManager Instance => _instance.Value;
        private NxRenderManager() { }
        public List<string> GetQualityLevels() => new List<string> { "Draft", "Standard", "High", "Ultra" };
        public List<string> GetLightModes() => new List<string> { "Studio", "Outdoor", "Indoor", "Custom", "Daylight", "Night", "Spot", "Global" };
        public List<string> GetBackgrounds() => new List<string> { "White", "Black", "Gray", "Sky", "Gradient", "Image", "Transparent" };
        public string GenerateRenderCode(NxRenderConfig config) { return string.Format("render(\"{0}\", \"{1}\", \"{2}\", {3}, \"{4}\");", config.Quality, config.Background, config.LightMode, config.Resolution, config.OutputPath ?? ""); }
    }

    // ════════════════════════════════════════════════════════════════
    //  458. NX Export Manager — NX 导出管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxExportManager
    {
        private static readonly Lazy<NxExportManager> _instance = new Lazy<NxExportManager>(() => new NxExportManager());
        public static NxExportManager Instance => _instance.Value;
        private NxExportManager() { }
        public List<string> GetExportFormats() => new List<string> { "STEP", "IGES", "PARASOLID", "STL", "OBJ", "VRML", "DXF", "DWG", "PDF", "JT", "CATIA", "SolidWorks", "ProE", "CATPart", "3DXML" };
        public void Export(string format, string outputPath) { NotificationService.Instance.Info("导出 " + format + " 到 " + outputPath); }
        public string GenerateExportCode(string format, string outputPath) { return string.Format("theSession.Export(\"{0}\", \"{1}\");", format, outputPath); }
    }

    // ════════════════════════════════════════════════════════════════
    //  459. NX Tooling Manager — NX 模具管理
    // ════════════════════════════════════════════════════════════════

    public sealed class NxMold { public string Name { get; set; } public string Type { get; set; } public int Cavities { get; set; } = 1; public List<string> Components { get; set; } = new List<string>(); }
    public sealed class NxToolingManager
    {
        private static readonly Lazy<NxToolingManager> _instance = new Lazy<NxToolingManager>(() => new NxToolingManager());
        public static NxToolingManager Instance => _instance.Value;
        private readonly List<NxMold> _molds = new List<NxMold>();
        private NxToolingManager() { }
        public void AddMold(NxMold mold) { _molds.Add(mold); }
        public List<NxMold> GetMolds() => _molds.ToList();
        public List<string> GetMoldTypes() => new List<string> { "Injection", "Die Casting", "Stamping", "Forging", "Compression", "Transfer", "Blow" };
        public List<string> GetMoldComponents() => new List<string> { "Cavity", "Core", "Slide", "Insert", "EjectorPin", "Runner", "Gate", "CoolingChannel", "GuidePin", "ReturnPin", "SprueBush", "LocatingRing" };
    }

    // ════════════════════════════════════════════════════════════════
    //  460. NX Simulation Manager — NX 仿真管理器
    // ════════════════════════════════════════════════════════════════

    public sealed class NxSimulationConfig { public string Type { get; set; } public double Duration { get; set; } public double TimeStep { get; set; } public int Steps { get; set; } public Dictionary<string, object> Parameters { get; set; } = new Dictionary<string, object>(); }
    public sealed class NxSimulationManager
    {
        private static readonly Lazy<NxSimulationManager> _instance = new Lazy<NxSimulationManager>(() => new NxSimulationManager());
        public static NxSimulationManager Instance => _instance.Value;
        private NxSimulationManager() { }
        public List<string> GetSimulationTypes() => new List<string> { "Kinematic", "Dynamic", "Thermal", "Fluid", "Electromagnetic", "Coupled", "Explicit", "Implicit", "SteadyState", "Transient" };
        public void RunSimulation(NxSimulationConfig config) { NotificationService.Instance.Info("运行仿真: " + config.Type + ", 时长=" + config.Duration + "s, 步数=" + config.Steps); }
    }

    // ════════════════════════════════════════════════════════════════
    //  461. CAD Universal Coordinate Converter — 通用坐标转换器
    // ════════════════════════════════════════════════════════════════

    public sealed class CoordinateConverter
    {
        private static readonly Lazy<CoordinateConverter> _instance = new Lazy<CoordinateConverter>(() => new CoordinateConverter());
        public static CoordinateConverter Instance => _instance.Value;
        private CoordinateConverter() { }

        public static NxPoint3d CartesianToSpherical(double x, double y, double z) { double r = Math.Sqrt(x * x + y * y + z * z); double theta = Math.Atan2(y, x); double phi = r == 0 ? 0 : Math.Acos(z / r); return new NxPoint3d { X = r, Y = theta * 180 / Math.PI, Z = phi * 180 / Math.PI }; }
        public static NxPoint3d SphericalToCartesian(double r, double theta, double phi) { double tr = theta * Math.PI / 180; double pr = phi * Math.PI / 180; return new NxPoint3d { X = r * Math.Sin(pr) * Math.Cos(tr), Y = r * Math.Sin(pr) * Math.Sin(tr), Z = r * Math.Cos(pr) }; }
        public static NxPoint3d CartesianToCylindrical(double x, double y, double z) { return new NxPoint3d { X = Math.Sqrt(x * x + y * y), Y = Math.Atan2(y, x) * 180 / Math.PI, Z = z }; }
        public static NxPoint3d CylindricalToCartesian(double r, double theta, double z) { double tr = theta * Math.PI / 180; return new NxPoint3d { X = r * Math.Cos(tr), Y = r * Math.Sin(tr), Z = z }; }
        public static NxPoint3d RotateX(NxPoint3d p, double angle) { double rad = angle * Math.PI / 180; return new NxPoint3d { X = p.X, Y = p.Y * Math.Cos(rad) - p.Z * Math.Sin(rad), Z = p.Y * Math.Sin(rad) + p.Z * Math.Cos(rad) }; }
        public static NxPoint3d RotateY(NxPoint3d p, double angle) { double rad = angle * Math.PI / 180; return new NxPoint3d { X = p.X * Math.Cos(rad) + p.Z * Math.Sin(rad), Y = p.Y, Z = -p.X * Math.Sin(rad) + p.Z * Math.Cos(rad) }; }
        public static NxPoint3d RotateZ(NxPoint3d p, double angle) { double rad = angle * Math.PI / 180; return new NxPoint3d { X = p.X * Math.Cos(rad) - p.Y * Math.Sin(rad), Y = p.X * Math.Sin(rad) + p.Y * Math.Cos(rad), Z = p.Z }; }
        public static NxPoint3d Translate(NxPoint3d p, double dx, double dy, double dz) { return new NxPoint3d { X = p.X + dx, Y = p.Y + dy, Z = p.Z + dz }; }
        public static NxPoint3d Scale(NxPoint3d p, double sx, double sy, double sz) { return new NxPoint3d { X = p.X * sx, Y = p.Y * sy, Z = p.Z * sz }; }
    }

    // ════════════════════════════════════════════════════════════════
    //  462. CAD Tolerance Analyzer — CAD 公差分析器
    // ════════════════════════════════════════════════════════════════

    public sealed class CadTolerance { public string Name { get; set; } public string Type { get; set; } public double Nominal { get; set; } public double Upper { get; set; } public double Lower { get; set; } public string Datum { get; set; } }
    public sealed class CadToleranceAnalyzer
    {
        private static readonly Lazy<CadToleranceAnalyzer> _instance = new Lazy<CadToleranceAnalyzer>(() => new CadToleranceAnalyzer());
        public static CadToleranceAnalyzer Instance => _instance.Value;
        private readonly List<CadTolerance> _tolerances = new List<CadTolerance>();
        private CadToleranceAnalyzer() { }

        public void AddTolerance(CadTolerance tol) { _tolerances.Add(tol); }
        public List<CadTolerance> GetTolerances() => _tolerances.ToList();
        public List<string> GetToleranceTypes() => new List<string> { "Linear", "Angular", "Geometric", "Position", "Flatness", "Roundness", "Cylindricity", "Parallelism", "Perpendicularity", "Symmetry", "Concentricity", "Runout", "Profile" };
        public double WorstCaseAnalysis(List<double> dimensions, List<double> uppers, List<double> lowers) { double max = 0, min = 0; for (int i = 0; i < dimensions.Count; i++) { max += dimensions[i] + uppers[i]; min += dimensions[i] + lowers[i]; } return max - min; }
        public double RssAnalysis(List<double> dimensions, List<double> uppers, List<double> lowers) { double sumSq = 0; for (int i = 0; i < uppers.Count; i++) { double range = uppers[i] - lowers[i]; sumSq += range * range; } return Math.Sqrt(sumSq); }
    }

    // ════════════════════════════════════════════════════════════════
    //  463. CAD Bill of Materials Generator — CAD BOM 生成器
    // ════════════════════════════════════════════════════════════════

    public sealed class BomItem { public int Number { get; set; } public string PartNumber { get; set; } public string Description { get; set; } public int Quantity { get; set; } public string Material { get; set; } public double Weight { get; set; } public string Supplier { get; set; } public double Cost { get; set; } }
    public sealed class BomGenerator
    {
        private static readonly Lazy<BomGenerator> _instance = new Lazy<BomGenerator>(() => new BomGenerator());
        public static BomGenerator Instance => _instance.Value;
        private readonly List<BomItem> _items = new List<BomItem>();
        private BomGenerator() { }
        public void AddItem(BomItem item) { item.Number = _items.Count + 1; _items.Add(item); }
        public List<BomItem> GetItems() => _items.ToList();
        public double GetTotalWeight() => _items.Sum(i => i.Weight * i.Quantity);
        public double GetTotalCost() => _items.Sum(i => i.Cost * i.Quantity);
        public string GenerateBomTable()
        {
            var sb = new StringBuilder();
            sb.AppendLine("| 序号 | 零件号 | 描述 | 数量 | 材料 | 重量 | 供应商 | 单价 | 小计 |");
            sb.AppendLine("|------|--------|------|------|------|------|--------|------|------|");
            foreach (var item in _items) sb.AppendLine(string.Format("| {0} | {1} | {2} | {3} | {4} | {5:F2} | {6} | {7:F2} | {8:F2} |", item.Number, item.PartNumber, item.Description, item.Quantity, item.Material, item.Weight, item.Supplier, item.Cost, item.Cost * item.Quantity));
            sb.AppendLine(string.Format("| | | | | | 合计 | | | {0:F2} |", GetTotalCost()));
            return sb.ToString();
        }
        public string GenerateBomCsv() { var sb = new StringBuilder(); sb.AppendLine("序号,零件号,描述,数量,材料,重量,供应商,单价"); foreach (var i in _items) sb.AppendLine(string.Format("{0},{1},{2},{3},{4},{5:F2},{6},{7:F2}", i.Number, i.PartNumber, i.Description, i.Quantity, i.Material, i.Weight, i.Supplier, i.Cost)); return sb.ToString(); }
    }

    // ════════════════════════════════════════════════════════════════
    //  464. CAD Model Validator — CAD 模型验证器
    // ════════════════════════════════════════════════════════════════

    public sealed class CadModelIssue { public string Type { get; set; } public string Severity { get; set; } public string Message { get; set; } public string Entity { get; set; } public string Fix { get; set; } }
    public sealed class CadModelValidator
    {
        private static readonly Lazy<CadModelValidator> _instance = new Lazy<CadModelValidator>(() => new CadModelValidator());
        public static CadModelValidator Instance => _instance.Value;
        private CadModelValidator() { }

        public List<CadModelIssue> ValidateGeometry(List<DxfEntity> entities)
        {
            var issues = new List<CadModelIssue>();
            // 检查零长度线段
            foreach (var e in entities) { if (e.Type == "LINE") { var x1 = GetProp(e, 10); var y1 = GetProp(e, 20); var x2 = GetProp(e, 11); var y2 = GetProp(e, 21); if (x1 == x2 && y1 == y2) issues.Add(new CadModelIssue { Type = "ZeroLengthLine", Severity = "Warning", Message = "零长度线段", Entity = e.Type, Fix = "删除零长度线段" }); } if (e.Type == "CIRCLE") { var r = GetProp(e, 40); if (r <= 0) issues.Add(new CadModelIssue { Type = "ZeroRadiusCircle", Severity = "Error", Message = "零半径圆", Entity = e.Type, Fix = "删除零半径圆" }); } }
            // 检查未关联实体
            if (entities.Any(e => string.IsNullOrEmpty(e.LayerName))) issues.Add(new CadModelIssue { Type = "NoLayer", Severity = "Warning", Message = "实体未分配图层", Fix = "分配默认图层" });
            return issues;
        }

        private static double GetProp(DxfEntity e, int code) { if (e.Properties.TryGetValue(code, out var v) && double.TryParse(v, out double d)) return d; return 0; }
        public List<string> GetValidationRules() => new List<string> { "零长度线段", "零半径圆", "零面积多边形", "重叠实体", "未关联实体", "图层检查", "颜色检查", "线型检查", "标注缺失", "单位一致性" };
    }

    // ════════════════════════════════════════════════════════════════
    //  465. CAD Pipeline / P&ID Manager — CAD 管道/工艺图管理
    // ════════════════════════════════════════════════════════════════

    public sealed class CadPipeSegment { public string Tag { get; set; } public string From { get; set; } public string To { get; set; } public double Diameter { get; set; } public string Material { get; set; } public double Length { get; set; } public string Fluid { get; set; } }
    public sealed class CadPipelineManager
    {
        private static readonly Lazy<CadPipelineManager> _instance = new Lazy<CadPipelineManager>(() => new CadPipelineManager());
        public static CadPipelineManager Instance => _instance.Value;
        private readonly List<CadPipeSegment> _segments = new List<CadPipeSegment>();
        private CadPipelineManager() { }
        public void AddSegment(CadPipeSegment seg) { _segments.Add(seg); }
        public List<CadPipeSegment> GetSegments() => _segments.ToList();
        public double GetTotalLength() => _segments.Sum(s => s.Length);
        public List<string> GetPipeMaterials() => new List<string> { "Steel", "Stainless", "PVC", "HDPE", "Copper", "Cast Iron", "Galvanized", "Aluminum", "Carbon Steel", "Alloy Steel" };
        public List<string> GetFluids() => new List<string> { "Water", "Oil", "Gas", "Steam", "Air", "Chemical", "Acid", "Coolant", "Brine", "Slurry" };
        public string GeneratePidCode() { var sb = new StringBuilder(); foreach (var s in _segments) sb.AppendLine(string.Format("PipeSegment {0}: {1} -> {2}, D={3}mm, Material={4}, L={5:F2}m, Fluid={6}", s.Tag, s.From, s.To, s.Diameter, s.Material, s.Length, s.Fluid)); return sb.ToString(); }
    }
}