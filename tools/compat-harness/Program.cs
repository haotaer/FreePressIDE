using System;
using System.Reflection;
using Autodesk.AutoCAD.DatabaseServices;
using LispDataType = Autodesk.AutoCAD.Runtime.LispDataType;

internal static class Program
{
    private static Assembly _asm;
    private static Type _err;
    private static Type _args;

    private static int Main()
    {
        try { return Run(); }
        catch (System.Exception ex) { Console.WriteLine("EX: " + ex.GetType().FullName + " / " + SafeMsg(ex)); return 2; }
    }

    private static string SafeMsg(System.Exception ex)
    {
        try { return ex.Message; } catch { return "(no message)"; }
    }

    private static int Run()
    {
        _asm = Assembly.LoadFrom(@"D:\FreePressProjects\C#.netFreePressIDE\FreeFdclRuntime\bin\Release\net48\FreePressIde.Fdcl.dll");
        _err = _asm.GetType("FreePressIde.Fdcl.AutoCAD.OdclError");
        _args = _asm.GetType("FreePressIde.Fdcl.AutoCAD.ArgReader");
        if (_err == null || _args == null)
        {
            Console.WriteLine("FAILED: 找不到 OdclError / ArgReader");
            return 1;
        }

        // 抑制弹窗，只验行为
        FieldInfo suppress = _err.GetField("MessagesSuppressed", BindingFlags.NonPublic | BindingFlags.Static);
        suppress.SetValue(null, true);

        int fail = 0;
        fail += Check("文案含『参数太多』", Text("dcl-Form-Show", 2, "TooMany").Contains("参数太多"));
        fail += Check("文案含函数名", Text("dcl-Form-Show", 2, "TooMany").Contains("dcl-Form-Show"));
        fail += Check("文案含参数序号", Text("dcl-Form-Show", 2, "TooMany").Contains("参数: 2"));
        fail += Check("文案首行是 FDCL 自有措辞",
            Text("dcl-Control-SetText", 1, "WrongType").StartsWith("FDCL 参数处理异常！"));

        fail += Check("NIL 当字符串→空串", Str(Tv(LispDataType.Nil), true));
        fail += Check("NIL 当整数→失败", !Int(Tv(LispDataType.Nil), true));
        fail += Check("1.5 当整数→参数无效(失败)", !Int(Tv(LispDataType.Double, 1.5), true));
        fail += Check("2.0 当整数→成功", Int(Tv(LispDataType.Double, 2.0), true));
        fail += Check("字符串当布尔→失败", !Bool(Tv(LispDataType.Text, "X"), true));
        fail += Check("T 当布尔→成功", Bool(Tv(LispDataType.T_atom), true));
        fail += Check("'P/F' 路径→成功", Path("P/F", true));
        fail += Check("'P' 单串→参数太少(失败)", !Path("P", true));
        fail += Check("多余实参→参数太多(失败)", !TooMany());

        Console.WriteLine(fail == 0 ? "ALL PASSED" : fail + " FAILED");
        return fail == 0 ? 0 : 1;
    }

    private static TypedValue Tv(LispDataType type, object value = null)
    {
        return new TypedValue((int)type, value);
    }

    private static string Text(string function, int index, string kindName)
    {
        Type kind = _asm.GetType("FreePressIde.Fdcl.AutoCAD.ArgFault");
        object k = Enum.Parse(kind, kindName);
        MethodInfo m = _err.GetMethod("BuildArgumentText", BindingFlags.NonPublic | BindingFlags.Static);
        return (string)m.Invoke(null, new object[] { function, index, k, null });
    }

    private static object NewArgs(params TypedValue[] values)
    {
        ConstructorInfo ctor = _args.GetConstructor(
            BindingFlags.NonPublic | BindingFlags.Instance, null, new[] { typeof(string), typeof(ResultBuffer) }, null);
        return ctor.Invoke(new object[] { "dcl-SelfTest", new ResultBuffer(values) });
    }

    private static bool Str(TypedValue v, bool expect)
    {
        object a = NewArgs(v);
        object[] p = { null, false };
        bool ok = (bool)_args.GetMethod("TakeText", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(a, p);
        return ok == expect;
    }

    private static bool Int(TypedValue v, bool expect)
    {
        object a = NewArgs(v);
        object[] p = { 0, false };
        bool ok = (bool)_args.GetMethod("TakeInt", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(a, p);
        return ok == expect;
    }

    private static bool Bool(TypedValue v, bool expect)
    {
        object a = NewArgs(v);
        object[] p = { false, false };
        bool ok = (bool)_args.GetMethod("TakeFlag", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(a, p);
        return ok == expect;
    }

    private static bool Path(string text, bool expect)
    {
        object a = NewArgs(Tv(LispDataType.Text, text));
        object[] p = { null };
        bool ok = (bool)_args.GetMethod("TakeFormKey", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(a, p);
        return ok == expect;
    }

    private static bool TooMany()
    {
        object a = NewArgs(Tv(LispDataType.Text, "a"), Tv(LispDataType.Text, "b"));
        return (bool)_args.GetMethod("RejectExtra", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(a, null);
    }

    private static int Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "  OK   " : "  FAIL ") + name);
        return ok ? 0 : 1;
    }
}
