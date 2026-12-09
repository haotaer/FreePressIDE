using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Media;

namespace FreePressIde.Fdcl
{
    /// <summary>
    /// Fdcl 文档序列化/反序列化（JSON 格式）。
    /// .fdcl 文件是 JSON 格式，比 DCL 文本格式更适合现代 UI 开发。
    /// </summary>
    public static class FdclSerializer
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            // 中文不要转义成 \u65B0\u5BF9\u8BDD\u6846：.fdcl 是给人看、给人改的文本格式，
            // 设计器底部「源码」面板里满屏 \\uXXXX 谁也没法手改。
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        /// <summary>序列化 FdclDocument 为 JSON 字符串。</summary>
        public static string Serialize(FdclDocument doc)
        {
            var dto = new DocumentDto
            {
                SourcePath = doc.SourcePath,
                Dialogs = new List<ControlDto>()
            };
            foreach (FdclControl d in doc.Dialogs)
            {
                dto.Dialogs.Add(ToDto(d));
            }
            return JsonSerializer.Serialize(dto, Options);
        }

        /// <summary>序列化单个对话框（增量编译复用未变化窗体时使用）。</summary>
        public static string SerializeDialog(FdclControl dialog)
        {
            if (dialog == null) return "{}";
            return JsonSerializer.Serialize(ToDto(dialog), Options);
        }

        /// <summary>从 JSON 字符串反序列化为 FdclDocument。</summary>
        public static FdclDocument Deserialize(string json)
        {
            FdclDocument doc = new FdclDocument();
            try
            {
                DocumentDto dto = JsonSerializer.Deserialize<DocumentDto>(json, Options);
                if (dto?.Dialogs != null)
                {
                    doc.SourcePath = dto.SourcePath;
                    foreach (ControlDto d in dto.Dialogs)
                    {
                        doc.Dialogs.Add(FromDto(d));
                    }
                }
            }
            catch { }
            return doc;
        }

        /// <summary>从文件加载 FdclDocument（文本 .fdcl 或二进制 .fdb 自动识别）。</summary>
        public static FdclDocument Load(string path)
        {
            string error;
            return Load(path, out error);
        }

        /// <summary>从文件加载；二进制且密码错误时通过 error 返回原因，不静默当成空文档。</summary>
        public static FdclDocument Load(string path, out string error)
        {
            error = null;
            if (!File.Exists(path)) return new FdclDocument { SourcePath = path };
            if (FdclBinary.IsBinaryFile(path))
            {
                string json;
                string why;
                if (FdclBinary.TryReadFile(path, FdclBinary.PasswordFromEnvironment(), out json, out why))
                {
                    FdclDocument doc = Deserialize(json);
                    doc.SourcePath = path;
                    return doc;
                }
                error = why;
                return new FdclDocument { SourcePath = path };
            }
            return Deserialize(File.ReadAllText(path));
        }

        /// <summary>保存 FdclDocument 到文件。</summary>
        public static void Save(FdclDocument doc, string path)
        {
            File.WriteAllText(path, Serialize(doc));
        }

        // --- DTO 映射 ---

        private static ControlDto ToDto(FdclControl ctrl)
        {
            var dto = new ControlDto
            {
                Type = ctrl.Type.ToString(),
                Key = ctrl.Key,
                Name = ctrl.Name,
                Properties = new List<PropertyDto>(),
                Children = new List<ControlDto>()
            };
            foreach (FdclProperty p in ctrl.Properties)
            {
                dto.Properties.Add(new PropertyDto
                {
                    Name = p.Name,
                    Value = p.Value?.ToString() ?? string.Empty,
                    Category = p.Category
                });
            }
            foreach (FdclControl child in ctrl.Children)
            {
                dto.Children.Add(ToDto(child));
            }
            return dto;
        }

        private static FdclControl FromDto(ControlDto dto)
        {
            FdclControlType type;
            try { type = (FdclControlType)Enum.Parse(typeof(FdclControlType), dto.Type, true); }
            catch { type = FdclControlType.Label; }

            var ctrl = new FdclControl(type)
            {
                Key = dto.Key ?? string.Empty,
                Name = dto.Name ?? string.Empty
            };
            if (dto.Properties != null)
            {
                foreach (PropertyDto p in dto.Properties)
                {
                    ctrl.Properties.Add(new FdclProperty(p.Name, ParseValue(p.Value), p.Category ?? "常用"));
                }
            }
            if (dto.Children != null)
            {
                foreach (ControlDto child in dto.Children)
                {
                    ctrl.Children.Add(FromDto(child));
                }
            }
            return ctrl;
        }

        /// <summary>尝试将字符串值解析为合适的类型。</summary>
        private static object ParseValue(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (bool.TryParse(s, out bool b)) return b;
            if (int.TryParse(s, out int i)) return i;
            if (double.TryParse(s, out double d)) return d;
            return s;
        }

        // --- DTO 类 ---

        private sealed class DocumentDto
        {
            public string SourcePath { get; set; }
            public List<ControlDto> Dialogs { get; set; }
        }

        private sealed class ControlDto
        {
            public string Type { get; set; }
            public string Key { get; set; }
            public string Name { get; set; }
            public List<PropertyDto> Properties { get; set; }
            public List<ControlDto> Children { get; set; }
        }

        private sealed class PropertyDto
        {
            public string Name { get; set; }
            public string Value { get; set; }
            public string Category { get; set; }
        }
    }
}
