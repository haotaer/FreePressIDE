﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

namespace FreePressIde.Editing
{
    /// <summary>
    /// Roslyn 实时编译诊断：用 Microsoft.CodeAnalysis.CSharp（MIT）后台编译当前文档，
    /// 返回错误/警告及位置（行/列），供编辑器画红/绿波浪线。
    /// </summary>
    public static class RoslynDiagnostics
    {
        private static readonly List<MetadataReference> ReferenceCache = new List<MetadataReference>();

        private static IEnumerable<MetadataReference> BasicReferences()
        {
            if (ReferenceCache.Count > 0)
            {
                return ReferenceCache;
            }
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "mscorlib", "System", "System.Core", "System.Data", "System.Data.DataSetExtensions",
                "System.Xml", "System.Xml.Linq", "System.Windows.Forms", "System.Drawing",
                "WindowsBase", "PresentationCore", "PresentationFramework",
                "System.Configuration", "System.Numerics", "System.Runtime.Serialization",
                "System.Net.Http", "System.ComponentModel.DataAnnotations"
            };
            foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    string loc = asm.Location;
                    if (string.IsNullOrEmpty(loc))
                    {
                        continue;
                    }
                    string name = asm.GetName().Name;
                    if (names.Contains(name))
                    {
                        ReferenceCache.Add(MetadataReference.CreateFromFile(loc));
                    }
                }
                catch
                {
                    // 忽略无法引用的程序集
                }
            }
            return ReferenceCache;
        }

        /// <summary>
        /// 编译代码，返回错误（≥Error）与警告（==Warning）的诊断。
        /// filePath 用来装配工程引用（&lt;Reference&gt; / NuGet / CAD / NX 程序集）；
        /// 传 null 时只用核心库，等同于"孤立代码片段"检查。
        /// </summary>
        public static List<CompileIssue> GetDiagnostics(string code, string filePath = null)
        {
            var result = new List<CompileIssue>();
            if (string.IsNullOrWhiteSpace(code))
            {
                return result;
            }
            try
            {
                var tree = CSharpSyntaxTree.ParseText(code,
                    new CSharpParseOptions(LanguageVersion.Latest), path: filePath ?? "snippet.cs");
                var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
                IEnumerable<MetadataReference> references = string.IsNullOrEmpty(filePath)
                    ? (IEnumerable<MetadataReference>)RoslynReferences.Core
                    : RoslynReferences.ForFile(filePath);
                var compilation = CSharpCompilation.Create(
                    "FreePressDiag",
                    new[] { tree },
                    references,
                    options);
                foreach (var d in compilation.GetDiagnostics())
                {
                    if (d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error || d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    {
                        var pos = d.Location.GetLineSpan().StartLinePosition;
                        result.Add(new CompileIssue
                        {
                            Id = d.Id,
                            Message = d.GetMessage(),
                            Severity = (DiagnosticSeverity)(int)d.Severity,
                            StartLine = pos.Line + 1,        // 1-based 行
                            StartChar = pos.Character,        // 0-based 列
                            Length = d.Location.SourceSpan.Length
                        });
                    }
                }
                return result.OrderBy(i => i.StartLine).ThenBy(i => i.StartChar).ToList();
            }
            catch (Exception ex)
            {
                result.Add(new CompileIssue
                {
                    Id = "PARSE",
                    Message = "解析失败: " + ex.Message,
                    Severity = DiagnosticSeverity.Error,
                    StartLine = 1,
                    StartChar = 0,
                    Length = 0
                });
                return result;
            }
        }
    }

    /// <summary>一条编译诊断（错误/警告）。</summary>
    public sealed class CompileIssue
    {
        public string Id;
        public string Message;
        public DiagnosticSeverity Severity;
        public int StartLine;   // 1-based
        public int StartChar;   // 0-based column
        public int Length;
    }
}
