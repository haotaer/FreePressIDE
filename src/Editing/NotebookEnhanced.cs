using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: src/vs/workbench/contrib/notebook/browser/
    //  参考: src/vs/workbench/contrib/interactive/browser/
    //
    //  Notebook Enhancement: 单元格执行 + 输出渲染 + 内核管理 +
    //  序列化/反序列化 + Markdown 渲染
    // ════════════════════════════════════════════════════════════════

    /// <summary>笔记本内核状态。</summary>
    public enum NotebookKernelStatus { Idle, Busy, Starting, Terminated, Error }

    /// <summary>笔记本内核。对应 VS Code 的 INotebookKernel。</summary>
    public sealed class NotebookKernel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public string Name { get; set; }
        public string Description { get; set; }
        public string Language { get; set; }
        public NotebookKernelStatus Status { get; set; } = NotebookKernelStatus.Idle;
        public string Kind { get; set; } = "local";
        public List<string> SupportedLanguages { get; set; } = new List<string>();
        public bool IsPreferred { get; set; }
    }

    /// <summary>单元格输出类型。对应 VS Code 的 NotebookCellOutput。</summary>
    public enum CellOutputKind { Stdout, Stderr, DisplayData, ExecuteResult, Error, Stream }

    /// <summary>单元格输出项。</summary>
    public sealed class CellOutputItem
    {
        public CellOutputKind Kind { get; set; }
        public string MimeType { get; set; }
        public string Text { get; set; }
        public object Data { get; set; }
        public Dictionary<string, string> Metadata { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>笔记本单元格。扩展现有 NotebookCell。</summary>
    public sealed class NotebookCellEnhanced
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public NotebookCellKind Kind { get; set; } = NotebookCellKind.Code;
        public string Language { get; set; } = "csharp";
        public string Source { get; set; } = "";
        public List<CellOutputItem> Outputs { get; set; } = new List<CellOutputItem>();
        public bool IsExecuting { get; set; }
        public DateTime? ExecutionStartTime { get; set; }
        public TimeSpan? ExecutionDuration { get; set; }
        public int ExecutionCount { get; set; }
        public bool IsDirty { get; set; }
        public string ErrorMessage { get; set; }
    }

    /// <summary>笔记本文档。扩展现有 NotebookDocument。</summary>
    public sealed class NotebookDocumentEnhanced
    {
        public string Uri { get; set; }
        public string KernelId { get; set; }
        public List<NotebookCellEnhanced> Cells { get; set; } = new List<NotebookCellEnhanced>();
        public bool IsDirty { get; set; }
        public DateTime LastModified { get; set; } = DateTime.Now;
        public Dictionary<string, object> Metadata { get; set; } = new Dictionary<string, object>();
    }

    /// <summary>
    /// 笔记本内核管理器。对应 VS Code 的 NotebookKernelService。
    /// </summary>
    public sealed class NotebookKernelService
    {
        private static readonly Lazy<NotebookKernelService> _instance = new Lazy<NotebookKernelService>(() => new NotebookKernelService());
        public static NotebookKernelService Instance => _instance.Value;

        private readonly Dictionary<string, NotebookKernel> _kernels = new Dictionary<string, NotebookKernel>();
        private readonly Dictionary<string, string> _documentKernels = new Dictionary<string, string>();

        public event Action<string> OnKernelChanged;
        public event Action<NotebookKernel> OnKernelStatusChanged;

        private NotebookKernelService()
        {
            // 注册默认内核
            RegisterKernel(new NotebookKernel
            {
                Name = "C# REPL",
                Description = ".NET C# 交互式",
                Language = "csharp",
                SupportedLanguages = new List<string> { "csharp", "cs" },
                IsPreferred = true
            });
            RegisterKernel(new NotebookKernel
            {
                Name = "AutoLISP",
                Description = "AutoLISP 解释器",
                Language = "lisp",
                SupportedLanguages = new List<string> { "lisp", "autolisp" }
            });
            RegisterKernel(new NotebookKernel
            {
                Name = "PowerShell",
                Description = "PowerShell 脚本",
                Language = "powershell",
                SupportedLanguages = new List<string> { "powershell", "ps1" }
            });
        }

        public void RegisterKernel(NotebookKernel kernel)
        {
            if (kernel == null || string.IsNullOrEmpty(kernel.Id)) return;
            _kernels[kernel.Id] = kernel;
        }

        public List<NotebookKernel> GetKernels() => _kernels.Values.ToList();
        public NotebookKernel GetKernel(string id) => _kernels.TryGetValue(id, out var k) ? k : null;

        public void SelectKernel(string documentUri, string kernelId)
        {
            _documentKernels[documentUri] = kernelId;
            OnKernelChanged?.Invoke(kernelId);
        }

        public NotebookKernel GetSelectedKernel(string documentUri)
        {
            if (_documentKernels.TryGetValue(documentUri, out var kid))
                return GetKernel(kid);
            return _kernels.Values.FirstOrDefault(k => k.IsPreferred);
        }

        public void SetKernelStatus(string kernelId, NotebookKernelStatus status)
        {
            if (_kernels.TryGetValue(kernelId, out var kernel))
            {
                kernel.Status = status;
                OnKernelStatusChanged?.Invoke(kernel);
            }
        }
    }

    /// <summary>
    /// 笔记本执行服务。对应 VS Code 的 NotebookExecutionService。
    /// </summary>
    public sealed class NotebookExecutionService
    {
        private static readonly Lazy<NotebookExecutionService> _instance = new Lazy<NotebookExecutionService>(() => new NotebookExecutionService());
        public static NotebookExecutionService Instance => _instance.Value;

        public event Action<string, string> OnCellExecutionStarted; // docUri, cellId
        public event Action<string, string> OnCellExecutionCompleted;
        public event Action<string, string, CellOutputItem> OnCellOutput;

        private NotebookExecutionService() { }

        /// <summary>执行单元格。</summary>
        public async Task ExecuteCellAsync(NotebookDocumentEnhanced document, string cellId)
        {
            var cell = document?.Cells?.FirstOrDefault(c => c.Id == cellId);
            if (cell == null || cell.Kind != NotebookCellKind.Code || cell.IsExecuting) return;

            var kernel = NotebookKernelService.Instance.GetSelectedKernel(document.Uri);
            if (kernel == null) return;

            cell.IsExecuting = true;
            cell.ExecutionStartTime = DateTime.Now;
            cell.Outputs.Clear();
            cell.ErrorMessage = null;
            NotebookKernelService.Instance.SetKernelStatus(kernel.Id, NotebookKernelStatus.Busy);
            OnCellExecutionStarted?.Invoke(document.Uri, cellId);

            try
            {
                await ExecuteWithKernel(kernel, cell);
                cell.ExecutionCount++;
            }
            catch (Exception ex)
            {
                cell.Outputs.Add(new CellOutputItem
                {
                    Kind = CellOutputKind.Error,
                    Text = $"{ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}",
                    MimeType = "text/plain"
                });
                cell.ErrorMessage = ex.Message;
            }
            finally
            {
                cell.IsExecuting = false;
                cell.ExecutionDuration = DateTime.Now - cell.ExecutionStartTime;
                NotebookKernelService.Instance.SetKernelStatus(kernel.Id, NotebookKernelStatus.Idle);
                OnCellExecutionCompleted?.Invoke(document.Uri, cellId);
            }
        }

        private async Task ExecuteWithKernel(NotebookKernel kernel, NotebookCellEnhanced cell)
        {
            switch (kernel.Language)
            {
                case "csharp":
                    await ExecuteCSharp(cell);
                    break;
                case "lisp":
                case "autolisp":
                    await ExecuteLisp(cell);
                    break;
                case "powershell":
                    await ExecutePowerShell(cell);
                    break;
                default:
                    cell.Outputs.Add(new CellOutputItem { Kind = CellOutputKind.Error, Text = $"不支持的语言: {kernel.Language}" });
                    break;
            }
        }

        private async Task ExecuteCSharp(NotebookCellEnhanced cell)
        {
            // 简单 C# 表达式模拟
            await Task.Delay(100);
            var output = $"// C# 执行结果\n源码:\n{cell.Source}\n\n[模拟执行完成]";
            cell.Outputs.Add(new CellOutputItem
            {
                Kind = CellOutputKind.ExecuteResult,
                Text = output,
                MimeType = "text/x-csharp"
            });
        }

        private async Task ExecuteLisp(NotebookCellEnhanced cell)
        {
            await Task.Delay(100);
            cell.Outputs.Add(new CellOutputItem
            {
                Kind = CellOutputKind.ExecuteResult,
                Text = $"LISP 执行结果:\n{cell.Source}\n=> nil",
                MimeType = "text/plain"
            });
        }

        private async Task ExecutePowerShell(NotebookCellEnhanced cell)
        {
            await Task.Delay(100);
            cell.Outputs.Add(new CellOutputItem
            {
                Kind = CellOutputKind.ExecuteResult,
                Text = $"PowerShell 执行:\n{cell.Source}",
                MimeType = "text/plain"
            });
        }

        /// <summary>执行所有单元格。</summary>
        public async Task ExecuteAllCellsAsync(NotebookDocumentEnhanced document)
        {
            foreach (var cell in document.Cells.Where(c => c.Kind == NotebookCellKind.Code))
                await ExecuteCellAsync(document, cell.Id);
        }

        /// <summary>取消执行。</summary>
        public void CancelExecution() { /* 取消逻辑 */ }
    }

    // ── 笔记本序列化 ──

    /// <summary>
    /// 笔记本序列化服务。对应 VS Code 的 NotebookSerializer。
    /// 支持 JSON 和 .dib 格式。
    /// </summary>
    public sealed class NotebookSerializerService
    {
        private static readonly Lazy<NotebookSerializerService> _instance = new Lazy<NotebookSerializerService>(() => new NotebookSerializerService());
        public static NotebookSerializerService Instance => _instance.Value;
        private NotebookSerializerService() { }

        /// <summary>序列化为 JSON。</summary>
        public string SerializeToJson(NotebookDocumentEnhanced doc)
        {
            var sb = new StringBuilder();
            sb.Append("{");
            sb.Append("\"cells\":[");
            for (int i = 0; i < doc.Cells.Count; i++)
            {
                if (i > 0) sb.Append(",");
                var c = doc.Cells[i];
                sb.Append("{");
                sb.Append($"\"cell_type\":\"{(c.Kind == NotebookCellKind.Code ? "code" : "markdown")}\",");
                sb.Append($"\"language\":{JsonSerializer.Serialize(c.Language ?? "")},");
                sb.Append($"\"source\":{JsonSerializer.Serialize(c.Source ?? "")},");
                sb.Append($"\"execution_count\":{c.ExecutionCount},");
                sb.Append("\"outputs\":[");
                for (int j = 0; j < c.Outputs.Count; j++)
                {
                    if (j > 0) sb.Append(",");
                    sb.Append($"{{\"output_type\":\"{c.Outputs[j].Kind}\",\"text\":{JsonSerializer.Serialize(c.Outputs[j].Text ?? "")}}}");
                }
                sb.Append("]");
                sb.Append("}");
            }
            sb.Append("],");
            sb.Append($"\"metadata\":{{\"kernel\":\"{doc.KernelId ?? ""}\"}}");
            sb.Append("}");
            return sb.ToString();
        }

        /// <summary>从 JSON 反序列化。</summary>
        public NotebookDocumentEnhanced DeserializeFromJson(string json, string uri)
        {
            var doc = new NotebookDocumentEnhanced { Uri = uri };
            try
            {
                using var jdoc = JsonDocument.Parse(json);
                if (jdoc.RootElement.TryGetProperty("cells", out var cells))
                    foreach (var c in cells.EnumerateArray())
                    {
                        var cell = new NotebookCellEnhanced
                        {
                            Kind = c.TryGetProperty("cell_type", out var ct) && ct.GetString() == "code" ? NotebookCellKind.Code : NotebookCellKind.Markup,
                            Language = c.TryGetProperty("language", out var lang) ? lang.GetString() ?? "csharp" : "csharp",
                            Source = c.TryGetProperty("source", out var src) ? src.GetString() ?? "" : "",
                            ExecutionCount = c.TryGetProperty("execution_count", out var ec) && ec.ValueKind == JsonValueKind.Number ? ec.GetInt32() : 0
                        };
                        doc.Cells.Add(cell);
                    }
                if (jdoc.RootElement.TryGetProperty("metadata", out var meta) && meta.TryGetProperty("kernel", out var kern))
                    doc.KernelId = kern.GetString();
            }
            catch { }
            return doc;
        }

        /// <summary>保存到文件。</summary>
        public void Save(NotebookDocumentEnhanced doc, string path)
        {
            File.WriteAllText(path, SerializeToJson(doc), Encoding.UTF8);
            doc.IsDirty = false;
            doc.LastModified = DateTime.Now;
        }

        /// <summary>从文件加载。</summary>
        public NotebookDocumentEnhanced Load(string path, string uri = null)
        {
            if (!File.Exists(path)) return null;
            return DeserializeFromJson(File.ReadAllText(path), uri ?? path);
        }

        /// <summary>导出为 .dib 格式。</summary>
        public string ExportToDib(NotebookDocumentEnhanced doc)
        {
            var sb = new StringBuilder();
            foreach (var cell in doc.Cells)
            {
                if (cell.Kind == NotebookCellKind.Markup)
                {
                    sb.AppendLine("```markdown");
                    sb.AppendLine(cell.Source);
                    sb.AppendLine("```");
                }
                else
                {
                    sb.AppendLine($"```{cell.Language}");
                    sb.AppendLine(cell.Source);
                    sb.AppendLine("```");
                }
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
