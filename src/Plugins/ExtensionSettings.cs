using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace FreePressIde.Plugins
{
    /// <summary>
    /// 扩展的启用/禁用状态。
    ///
    /// 存 <c>%USERPROFILE%\.freepress\extensions.json</c>：
    /// <code>{ "disabled": ["ms-vscode.cpptools", "some.ext@1.2.3"] }</code>
    ///
    /// 为什么用"禁用表"而不是"启用表"：新装进来的扩展默认就该生效，
    /// 用禁用表可以保证老配置不会把新扩展误伤。
    /// 匹配规则：同时认 id 与 "id@version"，两边归一化后比 ——
    /// 用户升级扩展后版本号变了，禁用状态不该丢。
    /// </summary>
    public sealed class ExtensionSettings
    {
        public List<string> Disabled = new List<string>();

        /// <summary>
        /// 扩展设置项的当前值（key = 完整设置键，例如 autolispext.format.enable）。
        /// 只存"用户改过的"，没改过的读扩展声明的 default —— 这样扩展升级后新增项的默认值不会漏。
        /// </summary>
        public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>取设置值：用户改过就用用户的，否则返回 fallback（通常是扩展声明的默认值）。</summary>
        public string GetValue(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key))
            {
                return fallback;
            }
            string value;
            return Values.TryGetValue(key, out value) ? value : fallback;
        }

        /// <summary>写设置值。和默认值相同就删掉这条，避免配置文件里堆积无意义的覆盖项。</summary>
        public void SetValue(string key, string value, string defaultValue)
        {
            if (string.IsNullOrEmpty(key))
            {
                return;
            }
            if (string.Equals(value ?? string.Empty, defaultValue ?? string.Empty, StringComparison.Ordinal))
            {
                Values.Remove(key);
                return;
            }
            Values[key] = value ?? string.Empty;
        }

        /// <summary>清掉某个扩展的全部设置覆盖（"恢复默认"）。</summary>
        public int ResetValues(string idPrefix)
        {
            if (string.IsNullOrEmpty(idPrefix))
            {
                return 0;
            }
            var keys = Values.Keys
                .Where(k => k.StartsWith(idPrefix + ".", StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (string key in keys)
            {
                Values.Remove(key);
            }
            return keys.Count;
        }

        public static string ConfigDirectory
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".freepress");
            }
        }

        public static string ConfigPath
        {
            get
            {
                // 同 IdeSettings：允许重定向，自测才不会动用户真实配置
                string overridePath = Environment.GetEnvironmentVariable("FREEPRESS_EXTENSIONS_CONFIG");
                if (!string.IsNullOrEmpty(overridePath))
                {
                    return overridePath;
                }
                return Path.Combine(ConfigDirectory, "extensions.json");
            }
        }

        public static ExtensionSettings Load()
        {
            var settings = new ExtensionSettings();
            try
            {
                string path = ConfigPath;
                if (!File.Exists(path))
                {
                    return settings;
                }
                using (JsonDocument document = JsonDocument.Parse(File.ReadAllText(path)))
                {
                    JsonElement root = document.RootElement;
                    JsonElement disabled;
                    if (root.ValueKind == JsonValueKind.Object
                        && root.TryGetProperty("disabled", out disabled)
                        && disabled.ValueKind == JsonValueKind.Array)
                    {
                        foreach (JsonElement item in disabled.EnumerateArray())
                        {
                            if (item.ValueKind == JsonValueKind.String)
                            {
                                string value = item.GetString();
                                if (!string.IsNullOrWhiteSpace(value))
                                {
                                    settings.Disabled.Add(value.Trim());
                                }
                            }
                        }
                    }
                    JsonElement values;
                    if (root.ValueKind == JsonValueKind.Object
                        && root.TryGetProperty("values", out values)
                        && values.ValueKind == JsonValueKind.Object)
                    {
                        foreach (JsonProperty property in values.EnumerateObject())
                        {
                            settings.Values[property.Name] = property.Value.ValueKind == JsonValueKind.String
                                ? (property.Value.GetString() ?? string.Empty)
                                : property.Value.ToString();
                        }
                    }
                }
            }
            catch
            {
                // 配置坏了就当全启用，不影响启动
            }
            return settings;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(ConfigDirectory);
                var payload = new Dictionary<string, object>
                {
                    { "disabled", Disabled ?? new List<string>() },
                    { "values", Values ?? new Dictionary<string, string>() }
                };
                string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(ConfigPath, json, new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        /// <summary>某个扩展是否被禁用。</summary>
        public bool IsDisabled(string id, string version)
        {
            if (string.IsNullOrEmpty(id))
            {
                return false;
            }
            foreach (string entry in Disabled)
            {
                if (Matches(entry, id, version))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>设置启用/禁用（写盘由调用方决定，这里只改内存）。</summary>
        public void SetEnabled(string id, string version, bool enabled)
        {
            if (string.IsNullOrEmpty(id))
            {
                return;
            }
            Disabled.RemoveAll(x => Matches(x, id, version));
            if (!enabled)
            {
                Disabled.Add(id);
            }
        }

        private static bool Matches(string entry, string id, string version)
        {
            if (string.IsNullOrEmpty(entry) || string.IsNullOrEmpty(id))
            {
                return false;
            }
            string entryId = entry;
            int at = entry.IndexOf('@');
            if (at > 0)
            {
                entryId = entry.Substring(0, at);
            }
            return string.Equals(entryId, id, StringComparison.OrdinalIgnoreCase);
        }
    }
}
