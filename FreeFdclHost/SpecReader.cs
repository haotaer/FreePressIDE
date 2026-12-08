using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using FreePressIde.Fdcl;

namespace FreeFdclHost
{
    /// <summary>
    /// 读取 CAD 侧写出来的表单描述（spec.json），还原成 FdclControl 树。
    /// 只依赖 System.Text.Json，格式和 FreeFdclRuntime 的 FdclIpc 写出来的一一对应。
    /// </summary>
    internal sealed class FdclSpec
    {
        public string FormPath = "";
        public string ProjectKey = "";
        public string FormName = "";
        public string Format = "fdcl";
        public string Title = "";
        public string Theme = "";
        public bool Resizable;
        public IntPtr Owner = IntPtr.Zero;
        public readonly List<KeyValuePair<string, string>> Keys = new List<KeyValuePair<string, string>>();
        public FdclControl Dialog;

        public static FdclSpec Load(string path)
        {
            string text = System.IO.File.ReadAllText(path, Encoding.UTF8);
            using (JsonDocument doc = JsonDocument.Parse(text))
            {
                JsonElement root = doc.RootElement;
                var spec = new FdclSpec();
                spec.FormPath = Str(root, "form");
                spec.ProjectKey = Str(root, "project");
                spec.FormName = Str(root, "name");
                spec.Format = Str(root, "format");
                spec.Title = Str(root, "title");
                spec.Theme = Str(root, "theme");
                spec.Resizable = Bool(root, "resizable");
                long owner;
                if (long.TryParse(Str(root, "owner"), out owner)) spec.Owner = new IntPtr(owner);

                JsonElement keys;
                if (root.TryGetProperty("keys", out keys) && keys.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement pair in keys.EnumerateArray())
                    {
                        if (pair.ValueKind != JsonValueKind.Array) continue;
                        string k = null, t = null;
                        int i = 0;
                        foreach (JsonElement item in pair.EnumerateArray())
                        {
                            if (i == 0) k = item.GetString();
                            else if (i == 1) t = item.GetString();
                            i++;
                        }
                        if (!string.IsNullOrEmpty(k) && !string.IsNullOrEmpty(t))
                            spec.Keys.Add(new KeyValuePair<string, string>(k, t));
                    }
                }

                JsonElement dialog;
                if (root.TryGetProperty("dialog", out dialog))
                    spec.Dialog = ReadControl(dialog);
                return spec;
            }
        }

        private static FdclControl ReadControl(JsonElement node)
        {
            FdclControlType type;
            string t = Str(node, "t");
            if (!Enum.TryParse(t, true, out type)) type = FdclControlType.Label;

            var control = new FdclControl(type);
            control.Key = Str(node, "k") ?? "";
            control.Name = Str(node, "n") ?? "";

            JsonElement props;
            if (node.TryGetProperty("p", out props) && props.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement pair in props.EnumerateArray())
                {
                    if (pair.ValueKind != JsonValueKind.Array) continue;
                    int i = 0;
                    string name = null;
                    object value = null;
                    foreach (JsonElement item in pair.EnumerateArray())
                    {
                        if (i == 0) name = item.GetString();
                        else value = ToValue(item);
                        i++;
                    }
                    if (!string.IsNullOrEmpty(name)) control.Set(name, value);
                }
            }

            JsonElement children;
            if (node.TryGetProperty("c", out children) && children.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement child in children.EnumerateArray())
                {
                    FdclControl c = ReadControl(child);
                    if (c != null) control.AddChild(c);
                }
            }
            return control;
        }

        private static object ToValue(JsonElement item)
        {
            switch (item.ValueKind)
            {
                case JsonValueKind.Number:
                    double d;
                    if (item.TryGetDouble(out d))
                        return d == Math.Floor(d) && Math.Abs(d) < int.MaxValue ? (object)(int)d : d;
                    return 0d;
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.String: return item.GetString();
                default: return null;
            }
        }

        private static string Str(JsonElement obj, string name)
        {
            JsonElement e;
            if (!obj.TryGetProperty(name, out e)) return "";
            if (e.ValueKind == JsonValueKind.String) return e.GetString();
            return e.ToString();
        }

        private static bool Bool(JsonElement obj, string name)
        {
            JsonElement e;
            if (!obj.TryGetProperty(name, out e)) return false;
            if (e.ValueKind == JsonValueKind.True) return true;
            if (e.ValueKind == JsonValueKind.False) return false;
            bool b;
            return bool.TryParse(e.ToString(), out b) && b;
        }
    }
}
