using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

// FDCL 运行时控件覆盖自检（脱离 CAD 进程跑）：
// 加载发布目录里的 FreePressIde.Fdcl.dll，反射调用内部的 FdclUiAudit.Audit，
// 把每种 FdclControlType 真正构造成 WPF 元素，验证「工具箱有的类型运行时可建」。
internal static class Program
{
    private const string PluginDir = @"D:\FreePressIDE";
    private const string AcadDir = @"D:\Program Files\Autodesk\AutoCAD 2025";

    [STAThread]
    private static int Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string name = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { PluginDir, AcadDir })
            {
                string full = Path.Combine(dir, name);
                if (File.Exists(full)) return Assembly.LoadFrom(full);
            }
            return null;
        };

        try
        {
            Assembly asm = Assembly.LoadFrom(Path.Combine(PluginDir, "FreePressIde.Fdcl.dll"));
            Type audit = asm.GetType("FreePressIde.Fdcl.AutoCAD.FdclUiAudit", true);
            MethodInfo method = audit.GetMethod("Audit", BindingFlags.NonPublic | BindingFlags.Static);
            string filter = args.Length > 0 ? args[0] : null;
            string report = (string)method.Invoke(null, new object[] { filter });
            Console.WriteLine(report);
            return report.Contains("FAILED") ? 1 : 0;
        }
        catch (Exception ex)
        {
            Exception inner = ex;
            while (inner.InnerException != null) inner = inner.InnerException;
            Console.WriteLine("RUNTIME-CHECK 异常: " + inner.GetType().Name + ": " + inner.Message);
            Console.WriteLine(inner.StackTrace);
            return 2;
        }
    }
}
