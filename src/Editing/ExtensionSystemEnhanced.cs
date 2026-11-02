using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/extensions/browser/
    //  参考: src/vs/workbench/api/common/
    //
    //  Extension System: 扩展 API + 激活事件 + 贡献点 +
    //  扩展清单解析 + 扩展依赖
    // ════════════════════════════════════════════════════════════════

    /// <summary>扩展状态。</summary>
    public enum ExtensionEnhancedState { Uninstalled, Installed, Enabled, Disabled, Activated, Error }

    /// <summary>扩展清单。对应 VS Code 的 IExtensionManifestEnhanced。</summary>
    public sealed class ExtensionManifestEnhanced
    {
        public string Name { get; set; }
        public string Publisher { get; set; }
        public string Version { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string Engine { get; set; } = "^1.0.0";
        public string Main { get; set; }
        public string[] Categories { get; set; } = Array.Empty<string>();
        public string[] Keywords { get; set; } = Array.Empty<string>();
        public ExtensionActivationEvents ActivationEvents { get; set; } = new ExtensionActivationEvents();
        public ExtensionContributes Contributes { get; set; } = new ExtensionContributes();
        public Dictionary<string, string> Dependencies { get; set; } = new Dictionary<string, string>();
        public string Icon { get; set; }
        public string Repository { get; set; }
        public string License { get; set; }
    }

    /// <summary>激活事件。对应 VS Code 的 IActivationEvents。</summary>
    public sealed class ExtensionActivationEvents
    {
        public List<string> OnCommand { get; set; } = new List<string>();
        public List<string> OnLanguage { get; set; } = new List<string>();
        public List<string> OnView { get; set; } = new List<string>();
        public List<string> OnFileSystem { get; set; } = new List<string>();
        public List<string> OnWorkspaceContains { get; set; } = new List<string>();
        public List<string> OnStartupFinished { get; set; } = new List<string>();
        public bool OnStartup { get; set; }
    }

    /// <summary>贡献点。对应 VS Code 的 IExtensionContributes。</summary>
    public sealed class ExtensionContributes
    {
        public List<ExtensionCommandContribution> Commands { get; set; } = new List<ExtensionCommandContribution>();
        public List<ExtensionKeybindingContribution> Keybindings { get; set; } = new List<ExtensionKeybindingContribution>();
        public List<ExtensionConfigurationContribution> Configuration { get; set; } = new List<ExtensionConfigurationContribution>();
        public List<string> Languages { get; set; } = new List<string>();
        public List<string> Grammars { get; set; } = new List<string>();
        public List<string> Snippets { get; set; } = new List<string>();
        public List<string> Themes { get; set; } = new List<string>();
        public List<string> Views { get; set; } = new List<string>();
        public List<string> Menus { get; set; } = new List<string>();
    }

    public sealed class ExtensionCommandContribution
    {
        public string Command { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string Icon { get; set; }
        public string When { get; set; }
    }

    public sealed class ExtensionKeybindingContribution
    {
        public string Command { get; set; }
        public string Key { get; set; }
        public string Mac { get; set; }
        public string When { get; set; }
    }

    public sealed class ExtensionConfigurationContribution
    {
        public string Title { get; set; }
        public List<ExtensionConfigProperty> Properties { get; set; } = new List<ExtensionConfigProperty>();
    }

    public sealed class ExtensionConfigProperty
    {
        public string Key { get; set; }
        public string Type { get; set; }
        public string Default { get; set; }
        public string Description { get; set; }
    }

    /// <summary>已安装扩展。</summary>
    public sealed class InstalledExtension
    {
        public ExtensionManifestEnhanced Manifest { get; set; }
        public string InstallPath { get; set; }
        public ExtensionEnhancedState State { get; set; } = ExtensionEnhancedState.Uninstalled;
        public DateTime InstallDate { get; set; } = DateTime.Now;
        public DateTime? ActivationTime { get; set; }
        public string Error { get; set; }
        public string FullId => $"{Manifest?.Publisher}.{Manifest?.Name}";
    }

    /// <summary>
    /// 扩展管理器。对应 VS Code 的 IExtensionService。
    /// </summary>
    public sealed class ExtensionManagerEnhanced
    {
        private static readonly Lazy<ExtensionManagerEnhanced> _instance = new Lazy<ExtensionManagerEnhanced>(() => new ExtensionManagerEnhanced());
        public static ExtensionManagerEnhanced Instance => _instance.Value;

        private readonly Dictionary<string, InstalledExtension> _extensions = new Dictionary<string, InstalledExtension>();
        private readonly List<string> _activationOrder = new List<string>();

        public event Action<InstalledExtension> OnExtensionInstalled;
        public event Action<InstalledExtension> OnExtensionActivated;
        public event Action<InstalledExtension> OnExtensionError;

        private ExtensionManagerEnhanced() { }

        /// <summary>解析 package.json 扩展清单。</summary>
        public ExtensionManifestEnhanced ParseManifest(string jsonContent)
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonContent);
                var root = doc.RootElement;
                var manifest = new ExtensionManifestEnhanced
                {
                    Name = GetString(root, "name"),
                    Publisher = GetString(root, "publisher"),
                    Version = GetString(root, "version"),
                    DisplayName = GetString(root, "displayName"),
                    Description = GetString(root, "description"),
                    Main = GetString(root, "main"),
                    Engine = GetString(root, "engines", "vscode") ?? "^1.0.0"
                };

                // 解析 categories
                if (root.TryGetProperty("categories", out var cats))
                    manifest.Categories = cats.EnumerateArray().Select(e => e.GetString()).ToArray();

                // 解析 contributes
                if (root.TryGetProperty("contributes", out var contrib))
                {
                    if (contrib.TryGetProperty("commands", out var cmds))
                        foreach (var cmd in cmds.EnumerateArray())
                            manifest.Contributes.Commands.Add(new ExtensionCommandContribution
                            {
                                Command = GetString(cmd, "command"),
                                Title = GetString(cmd, "title"),
                                Category = GetString(cmd, "category"),
                                When = GetString(cmd, "when")
                            });

                    if (contrib.TryGetProperty("keybindings", out var kbs))
                        foreach (var kb in kbs.EnumerateArray())
                            manifest.Contributes.Keybindings.Add(new ExtensionKeybindingContribution
                            {
                                Command = GetString(kb, "command"),
                                Key = GetString(kb, "key"),
                                Mac = GetString(kb, "mac"),
                                When = GetString(kb, "when")
                            });

                    if (contrib.TryGetProperty("languages", out var langs))
                        foreach (var lang in langs.EnumerateArray())
                            manifest.Contributes.Languages.Add(GetString(lang, "id"));

                    if (contrib.TryGetProperty("snippets", out var snips))
                        foreach (var sn in snips.EnumerateArray())
                            manifest.Contributes.Snippets.Add(GetString(sn, "path"));
                }

                // 解析 activationEvents
                if (root.TryGetProperty("activationEvents", out var events))
                    foreach (var evt in events.EnumerateArray())
                    {
                        var evtStr = evt.GetString() ?? "";
                        if (evtStr.StartsWith("onCommand:"))
                            manifest.ActivationEvents.OnCommand.Add(evtStr.Substring("onCommand:".Length));
                        else if (evtStr.StartsWith("onLanguage:"))
                            manifest.ActivationEvents.OnLanguage.Add(evtStr.Substring("onLanguage:".Length));
                        else if (evtStr.StartsWith("onView:"))
                            manifest.ActivationEvents.OnView.Add(evtStr.Substring("onView:".Length));
                        else if (evtStr == "*")
                            manifest.ActivationEvents.OnStartup = true;
                        else if (evtStr == "onStartupFinished")
                            manifest.ActivationEvents.OnStartupFinished.Add(evtStr);
                    }

                return manifest;
            }
            catch { return null; }
        }

        /// <summary>安装扩展。</summary>
        public InstalledExtension Install(string manifestPath, string installDir)
        {
            if (!File.Exists(manifestPath)) return null;
            var manifest = ParseManifest(File.ReadAllText(manifestPath));
            if (manifest == null || string.IsNullOrEmpty(manifest.Name)) return null;

            var fullId = $"{manifest.Publisher}.{manifest.Name}";
            var ext = new InstalledExtension
            {
                Manifest = manifest,
                InstallPath = installDir,
                State = ExtensionEnhancedState.Installed
            };
            _extensions[fullId] = ext;
            OnExtensionInstalled?.Invoke(ext);
            return ext;
        }

        /// <summary>激活扩展。</summary>
        public bool Activate(string extensionId, string trigger = "manual")
        {
            if (!_extensions.TryGetValue(extensionId, out var ext))
            {
                OnExtensionError?.Invoke(new InstalledExtension { Error = $"扩展 {extensionId} 未安装" });
                return false;
            }

            try
            {
                ext.State = ExtensionEnhancedState.Activated;
                ext.ActivationTime = DateTime.Now;
                _activationOrder.Add(extensionId);

                // 注册贡献点
                RegisterContributions(ext);

                OnExtensionActivated?.Invoke(ext);
                return true;
            }
            catch (Exception ex)
            {
                ext.State = ExtensionEnhancedState.Error;
                ext.Error = ex.Message;
                OnExtensionError?.Invoke(ext);
                return false;
            }
        }

        private void RegisterContributions(InstalledExtension ext)
        {
            // 注册命令
            foreach (var cmd in ext.Manifest.Contributes.Commands)
                CommandPaletteService.Instance.RegisterCommand(
                    cmd.Command, cmd.Title, cmd.Category, null, null, cmd.When);

            // 注册快捷键
            foreach (var kb in ext.Manifest.Contributes.Keybindings)
            {
                // 注册到键绑定服务
            }
        }

        /// <summary>检查是否需要激活。</summary>
        public void CheckActivation(string trigger, string value = null)
        {
            foreach (var ext in _extensions.Values.Where(e => e.State == ExtensionEnhancedState.Installed))
            {
                bool shouldActivate = false;
                switch (trigger)
                {
                    case "language":
                        shouldActivate = ext.Manifest.ActivationEvents.OnLanguage.Contains(value);
                        break;
                    case "command":
                        shouldActivate = ext.Manifest.ActivationEvents.OnCommand.Contains(value);
                        break;
                    case "view":
                        shouldActivate = ext.Manifest.ActivationEvents.OnView.Contains(value);
                        break;
                    case "startup":
                        shouldActivate = ext.Manifest.ActivationEvents.OnStartup;
                        break;
                }
                if (shouldActivate) Activate(ext.FullId, trigger);
            }
        }

        /// <summary>卸载扩展。</summary>
        public void Uninstall(string extensionId)
        {
            _extensions.Remove(extensionId);
            _activationOrder.Remove(extensionId);
        }

        /// <summary>获取所有已安装扩展。</summary>
        public List<InstalledExtension> GetAllExtensions() => _extensions.Values.ToList();

        /// <summary>获取已激活扩展。</summary>
        public List<InstalledExtension> GetActivatedExtensions() =>
            _extensions.Values.Where(e => e.State == ExtensionEnhancedState.Activated).ToList();

        private static string GetString(JsonElement parent, string name, string childName = null)
        {
            if (!parent.TryGetProperty(name, out var elem)) return null;
            if (childName != null && elem.ValueKind == JsonValueKind.Object)
            {
                if (!elem.TryGetProperty(childName, out var child)) return null;
                return child.GetString();
            }
            return elem.GetString();
        }
    }
}
