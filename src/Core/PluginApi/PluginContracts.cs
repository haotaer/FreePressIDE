using System;

namespace FreePress.LispDebugger.Plugins
{
    /// <summary>
    /// 标记一个类为 LISP IDE 插件。
    ///
    /// 本文件编译成独立的 FreeLispPluginApi.dll：编辑器 DLL（在 CAD 里）与独立
    /// FreeLispEditor.exe 都引用它，插件也引用它。这样 ILispIdePlugin 在整个进程里
    /// 只有一个类型身份，插件不会因为宿主不同而变成“无插件实现”。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class LispIdePluginAttribute : Attribute
    {
        public string Id { get; private set; }
        public string Name { get; private set; }
        public string Version { get; private set; }

        public LispIdePluginAttribute(string id, string name, string version)
        {
            Id = id ?? string.Empty;
            Name = name ?? string.Empty;
            Version = version ?? string.Empty;
        }
    }

    /// <summary>一次分析完成的事件参数。</summary>
    public sealed class LispAnalysisCompletedEventArgs : EventArgs
    {
        public string FilePath { get; set; }
        public int ErrorCount { get; set; }
        public int WarningCount { get; set; }
    }

    /// <summary>
    /// 编辑器提供给插件的宿主接口：访问当前文档、加菜单、打开文件、写输出等。
    /// 所有成员都保证在 UI 线程上被调用（插件 Initialize 也在 UI 线程）。
    /// </summary>
    public interface ILispIdePluginHost
    {
        /// <summary>当前活动文档路径（未保存时可能为空）。</summary>
        string ActiveDocumentPath { get; }

        /// <summary>当前活动文档全文。</summary>
        string ActiveDocumentText { get; }

        /// <summary>打开文档事件（编辑器打开任意 .lsp 后触发）。</summary>
        event EventHandler DocumentOpened;

        /// <summary>分析完成事件（编辑器完成一次诊断分析后触发）。</summary>
        event EventHandler<LispAnalysisCompletedEventArgs> AnalysisCompleted;

        /// <summary>把一行文本写入编辑器的输出面板。</summary>
        void AppendOutput(string text);

        /// <summary>在“插件”菜单下新增一个菜单项。</summary>
        void AddMenuItem(string caption, Action handler);

        /// <summary>打开（或激活）一个文件。</summary>
        void OpenFile(string path);

        /// <summary>在状态栏注册/更新一个文本（key 用于去重，null 文本可移除）。</summary>
        void SetStatus(string key, Func<string> text);
    }

    /// <summary>插件主接口。每个插件一个实例。</summary>
    public interface ILispIdePlugin
    {
        string Id { get; }
        string Name { get; }
        string Version { get; }
        string Description { get; }

        /// <summary>初始化。插件在此注册菜单、命令、事件。</summary>
        void Initialize(ILispIdePluginHost host);

        /// <summary>编辑器关闭前调用，插件在此释放资源。</summary>
        void Shutdown();
    }
}
