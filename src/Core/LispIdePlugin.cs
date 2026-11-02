using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;

namespace FreePress.LispDebugger.Plugins
{
    /// <summary>单个插件（或单个 DLL 文件）的加载结果。</summary>
    public sealed class LispPluginLoadItem
    {
        public string Name;
        public string Version;
        public string Error;
        public string FilePath;

        /// <summary>插件已实例化并完成 Initialize。</summary>
        public bool Loaded;

        /// <summary>编辑器自身/系统程序集，按设计跳过扫描。</summary>
        public bool Skipped;

        /// <summary>DLL 能加载，但不含本编辑器的 ILispIdePlugin 实现。</summary>
        public bool NoImplementation;

        /// <summary>这是其它编辑器（飞诗 LispEdit）的插件，本编辑器不兼容。</summary>
        public bool ForeignEditor;
    }

    /// <summary>一次插件加载的总报告。</summary>
    public sealed class LispPluginLoadReport
    {
        public List<LispPluginLoadItem> Items = new List<LispPluginLoadItem>();
        public int LoadedCount;
        public int FailedCount;
        public int NoImplementationCount;
        public int ForeignEditorCount;
        public int SkippedCount;
    }
}

namespace FreePress.LispDebugger.Core
{
    using FreePress.LispDebugger.Plugins;

    /// <summary>
    /// 插件加载器：扫描插件文件夹里的 *.dll，反射实例化 ILispIdePlugin。
    /// 跳过编辑器自身与系统程序集。单个插件失败不影响其它插件。
    ///
    /// 插件契约（ILispIdePlugin / ILispIdePluginHost）在独立的 FreeLispPluginApi.dll 中，
    /// 编辑器 DLL 与独立 EXE 引用同一份程序集，插件因此不会因宿主不同而“无实现”。
    /// </summary>
    public sealed class LispPluginManager
    {
        private static readonly string[] SkipPrefixes =
        {
            "System.", "Microsoft.", "mscorlib", "netstandard", "System.Data.SQLite",
            "FreeLispDebugger", "FreeLispEditor", "FreeLispPluginApi",
            "ICSharpCode", "AvalonEdit", "Newtonsoft", "UtfUnknown"
        };

        /// <summary>其它编辑器的主程序集名：这些 DLL 是它们的插件，二进制不兼容。</summary>
        private static readonly string[] ForeignEditorAssemblies =
        {
            "LispEdit", "FeiShi", "FeiShiEditor", "LispEditor"
        };

        private readonly List<ILispIdePlugin> _plugins = new List<ILispIdePlugin>();

        /// <summary>插件依赖的探测目录（插件目录 + 宿主目录），供 AssemblyResolve 使用。</summary>
        private static readonly List<string> ProbeFolders = new List<string>();
        private static readonly object ProbeLock = new object();

        static LispPluginManager()
        {
            // 插件依赖（如 FreeLispPluginApi.dll）可能不在 CAD 的 app base 下：
            // 没有这一步，插件里的接口类型会解析失败，界面上就会显示“无插件实现”。
            AppDomain.CurrentDomain.AssemblyResolve -= ResolvePluginDependency;
            AppDomain.CurrentDomain.AssemblyResolve += ResolvePluginDependency;
        }

        private static Assembly ResolvePluginDependency(object sender, ResolveEventArgs args)
        {
            string name;
            try
            {
                name = new AssemblyName(args.Name).Name;
            }
            catch (Exception)
            {
                return null;
            }

            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            List<string> folders = new List<string>();
            lock (ProbeLock)
            {
                folders.AddRange(ProbeFolders);
            }

            try
            {
                string hostDir = Path.GetDirectoryName(typeof(LispPluginManager).Assembly.Location);
                if (!string.IsNullOrEmpty(hostDir))
                {
                    folders.Add(hostDir);
                }
            }
            catch (Exception)
            {
                // 取宿主目录失败时只用插件目录。
            }

            for (int i = 0; i < folders.Count; i++)
            {
                try
                {
                    string path = Path.Combine(folders[i], name + ".dll");
                    if (File.Exists(path))
                    {
                        return Assembly.LoadFrom(path);
                    }
                }
                catch (Exception)
                {
                    // 单个探测路径失败不影响其它路径。
                }
            }
            return null;
        }

        /// <summary>把插件目录加入依赖探测列表（去重）。</summary>
        private static void AddProbeFolder(string folder)
        {
            if (string.IsNullOrEmpty(folder))
            {
                return;
            }

            lock (ProbeLock)
            {
                for (int i = 0; i < ProbeFolders.Count; i++)
                {
                    if (string.Equals(ProbeFolders[i], folder, StringComparison.OrdinalIgnoreCase))
                    {
                        return;
                    }
                }
                ProbeFolders.Add(folder);
            }
        }

        public IList<ILispIdePlugin> LoadedPlugins { get { return _plugins.AsReadOnly(); } }

        /// <summary>扫描 folder 下的插件 dll 并初始化。folder 不存在时返回空报告。</summary>
        public LispPluginLoadReport Load(string folder, ILispIdePluginHost host)
        {
            LispPluginLoadReport report = new LispPluginLoadReport();
            if (host == null || string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                return report;
            }

            AddProbeFolder(folder);

            string[] dlls;
            try
            {
                dlls = Directory.GetFiles(folder, "*.dll");
            }
            catch (Exception)
            {
                return report;
            }
            Array.Sort(dlls, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < dlls.Length; i++)
            {
                string fileName = Path.GetFileName(dlls[i]);
                if (ShouldSkip(fileName))
                {
                    report.Items.Add(new LispPluginLoadItem
                    {
                        Name = fileName,
                        FilePath = dlls[i],
                        Skipped = true
                    });
                    report.SkippedCount++;
                    continue;
                }

                try
                {
                    Assembly assembly = Assembly.LoadFrom(dlls[i]);
                    string foreign = DetectForeignEditor(assembly);

                    string typeLoadError = null;
                    Type[] types;
                    try
                    {
                        types = assembly.GetTypes();
                    }
                    catch (ReflectionTypeLoadException ex)
                    {
                        // 有些插件依赖的程序集不在插件目录里，GetTypes 会整体抛错；
                        // 但能取到的类型仍然可以实例化，同时把真实缺失的程序集名带给用户。
                        types = FilterNullTypes(ex.Types);
                        typeLoadError = DescribeTypeLoadException(ex);
                    }

                    int matched = 0;
                    for (int j = 0; j < types.Length; j++)
                    {
                        Type type = types[j];
                        if (type.IsAbstract || !typeof(ILispIdePlugin).IsAssignableFrom(type))
                        {
                            continue;
                        }
                        if (type.GetConstructor(Type.EmptyTypes) == null)
                        {
                            continue;
                        }

                        matched++;
                        try
                        {
                            ILispIdePlugin plugin = (ILispIdePlugin)Activator.CreateInstance(type);
                            plugin.Initialize(host);
                            _plugins.Add(plugin);
                            report.Items.Add(new LispPluginLoadItem
                            {
                                Name = string.IsNullOrEmpty(plugin.Name) ? type.Name : plugin.Name,
                                Version = plugin.Version,
                                FilePath = dlls[i],
                                Loaded = true
                            });
                            report.LoadedCount++;
                        }
                        catch (Exception ex)
                        {
                            report.Items.Add(new LispPluginLoadItem
                            {
                                Name = fileName,
                                FilePath = dlls[i],
                                Error = "插件初始化失败：" + ex.Message
                            });
                            report.FailedCount++;
                        }
                    }

                    if (matched == 0)
                    {
                        if (!string.IsNullOrEmpty(foreign))
                        {
                            // 飞诗 LispEdit 等其它编辑器的插件：程序集能读，但接口完全不兼容。
                            report.Items.Add(new LispPluginLoadItem
                            {
                                Name = fileName,
                                FilePath = dlls[i],
                                ForeignEditor = true,
                                Error = "这是“" + foreign + "”（飞诗 LISP 编辑器）的插件，依赖它的主程序集，"
                                    + "与本编辑器不兼容；请改放本编辑器的插件（实现 ILispIdePlugin）。"
                            });
                            report.ForeignEditorCount++;
                            continue;
                        }

                        report.Items.Add(new LispPluginLoadItem
                        {
                            Name = fileName,
                            FilePath = dlls[i],
                            NoImplementation = true,
                            Error = string.IsNullOrEmpty(typeLoadError)
                                ? "不含 ILispIdePlugin 实现（不是本编辑器的插件）"
                                : typeLoadError
                        });
                        report.NoImplementationCount++;
                    }
                }
                catch (BadImageFormatException)
                {
                    report.Items.Add(new LispPluginLoadItem
                    {
                        Name = fileName,
                        FilePath = dlls[i],
                        NoImplementation = true,
                        Error = "不是有效的 .NET 程序集（可能是 32 位或原生 DLL）"
                    });
                    report.NoImplementationCount++;
                }
                catch (Exception ex)
                {
                    report.Items.Add(new LispPluginLoadItem
                    {
                        Name = fileName,
                        FilePath = dlls[i],
                        Error = ex.Message
                    });
                    report.FailedCount++;
                }
            }
            return report;
        }

        /// <summary>判断 DLL 引用的是否为其它编辑器的主程序集（如飞诗 LispEdit）。</summary>
        private static string DetectForeignEditor(Assembly assembly)
        {
            try
            {
                AssemblyName[] references = assembly.GetReferencedAssemblies();
                for (int i = 0; i < references.Length; i++)
                {
                    string name = references[i].Name;
                    for (int j = 0; j < ForeignEditorAssemblies.Length; j++)
                    {
                        if (string.Equals(name, ForeignEditorAssemblies[j], StringComparison.OrdinalIgnoreCase))
                        {
                            return name;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // 读不到引用表就按普通“无实现”处理。
            }
            return null;
        }

        private static Type[] FilterNullTypes(Type[] types)
        {
            if (types == null)
            {
                return new Type[0];
            }

            List<Type> result = new List<Type>();
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i] != null)
                {
                    result.Add(types[i]);
                }
            }
            return result.ToArray();
        }

        /// <summary>把 ReflectionTypeLoadException 翻译成用户能看懂的“缺哪个程序集”。</summary>
        private static string DescribeTypeLoadException(ReflectionTypeLoadException ex)
        {
            if (ex == null)
            {
                return string.Empty;
            }

            List<string> reasons = new List<string>();
            Exception[] loader = ex.LoaderExceptions;
            if (loader != null)
            {
                for (int i = 0; i < loader.Length; i++)
                {
                    Exception inner = loader[i];
                    if (inner == null)
                    {
                        continue;
                    }

                    string message = inner.Message;
                    if (string.IsNullOrEmpty(message) || reasons.Contains(message))
                    {
                        continue;
                    }
                    reasons.Add(message);
                    if (reasons.Count >= 3)
                    {
                        break;
                    }
                }
            }

            if (reasons.Count == 0)
            {
                return "类型加载失败：" + ex.Message;
            }

            return "类型加载失败：" + string.Join("；", reasons.ToArray());
        }

        /// <summary>编辑器关闭前调用，逐个 Shutdown 已加载插件。</summary>
        public void ShutdownAll()
        {
            for (int i = 0; i < _plugins.Count; i++)
            {
                try
                {
                    _plugins[i].Shutdown();
                }
                catch (Exception)
                {
                    // 插件自身 Shutdown 异常不影响其它插件。
                }
            }
            _plugins.Clear();
        }

        private static bool ShouldSkip(string name)
        {
            for (int i = 0; i < SkipPrefixes.Length; i++)
            {
                if (name.StartsWith(SkipPrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}
