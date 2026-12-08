using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
// SymbolKind 瀹氫箟鍦?ScmService.cs 涓紝姝ゅ浠呭畾涔?DocumentSymbol 绛夎ˉ鍏呯被鍨?
// CodeEditor 鏄?TextEditor 鐨勫瓙绫伙紝鏈?FilePath 鍜?CodeLanguage 灞炴€?

namespace FreePressIde.Editing
{
    // 鈹€鈹€ Document Symbols 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€
    // 瀵瑰簲 VS Code: editor/contrib/documentSymbols/browser/documentSymbols.ts
    // 瑙ｆ瀽鏂囨。绗﹀彿锛堢被銆佹柟娉曘€佸睘鎬х瓑锛夛紝鐢ㄤ簬澶х翰瑙嗗浘鍜岄潰鍖呭睉瀵艰埅

    public sealed class DocumentSymbol
    {
        public string Name { get; set; }
        public string Detail { get; set; }
        public SymbolKind Kind { get; set; }
        public int StartLine { get; set; }
        public int EndLine { get; set; }
        public int StartColumn { get; set; }
        public int EndColumn { get; set; }
        public List<DocumentSymbol> Children { get; set; } = new List<DocumentSymbol>();
        public bool IsExpanded { get; set; } = true;
    }

    // SymbolKind 鏋氫妇瀹氫箟鍦?ScmService.cs 涓紙鍏ㄥ眬鍏变韩锛?

    public static class SymbolKindNames
    {
        public static string GetName(SymbolKind kind) => kind switch
        {
            SymbolKind.File => "File",
            SymbolKind.Module => "Module",
            SymbolKind.Namespace => "Namespace",
            SymbolKind.Class => "Class",
            SymbolKind.Method => "Method",
            SymbolKind.Property => "Property",
            SymbolKind.Field => "Field",
            SymbolKind.Constructor => "Constructor",
            SymbolKind.Enum => "Enum",
            SymbolKind.Interface => "Interface",
            SymbolKind.Function => "Function",
            SymbolKind.Variable => "Variable",
            SymbolKind.Constant => "Constant",
            SymbolKind.Struct => "Struct",
            SymbolKind.Event => "Event",
            _ => kind.ToString()
        };

        public static string GetIcon(SymbolKind kind) => kind switch
        {
            SymbolKind.Class => "C",
            SymbolKind.Interface => "I",
            SymbolKind.Method => "M",
            SymbolKind.Function => "F",
            SymbolKind.Property => "P",
            SymbolKind.Field => "F",
            SymbolKind.Variable => "V",
            SymbolKind.Constant => "C",
            SymbolKind.Enum => "E",
            SymbolKind.Namespace => "N",
            SymbolKind.Struct => "S",
            SymbolKind.Event => "E",
            SymbolKind.Constructor => "C",
            _ => "T"
        };
    }

    public sealed class DocumentSymbolProvider
    {
        private readonly TextEditor _editor;

        public DocumentSymbolProvider(TextEditor editor)
        {
            _editor = editor;
        }

        public List<DocumentSymbol> GetSymbols()
        {
            var text = _editor.Document.Text;
            var language = (_editor is CodeEditor ce ? ce.CodeLanguage : null) ?? DetectLanguage(text);
            return language switch
            {
                "C#" => ParseCSharp(text),
                "C++" or "C" => ParseCpp(text),
                "JavaScript" or "TypeScript" => ParseJavaScript(text),
                _ => ParseGeneric(text),
            };
        }

        private string DetectLanguage(string text)
        {
            // Simple heuristic
            if (Regex.IsMatch(text, @"using\s+System|namespace\s+\w")) return "C#";
            if (Regex.IsMatch(text, @"#include|std::")) return "C++";
            if (Regex.IsMatch(text, @"function\s|const\s|let\s|var\s")) return "JavaScript";
            return "Generic";
        }

        private List<DocumentSymbol> ParseCSharp(string text)
        {
            var symbols = new List<DocumentSymbol>();
            var lines = text.Split('\n');
            var namespaceStack = new Stack<DocumentSymbol>();

            // Namespace
            foreach (Match match in Regex.Matches(text, @"namespace\s+([\w.]+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Namespace,
                    StartLine = line,
                    EndLine = line,
                    Detail = "namespace"
                });
            }

            // Classes
            foreach (Match match in Regex.Matches(text, @"(?:public|internal|private|protected)?\s*(?:sealed\s+|abstract\s+|static\s+)?class\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Class,
                    StartLine = line,
                    EndLine = FindClosingBrace(text, match.Index),
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Interfaces
            foreach (Match match in Regex.Matches(text, @"(?:public|internal|private|protected)?\s*interface\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Interface,
                    StartLine = line,
                    EndLine = FindClosingBrace(text, match.Index),
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Enums
            foreach (Match match in Regex.Matches(text, @"(?:public|internal|private|protected)?\s*enum\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Enum,
                    StartLine = line,
                    EndLine = FindClosingBrace(text, match.Index),
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Methods
            foreach (Match match in Regex.Matches(text, @"(?:public|private|protected|internal)?\s*(?:static\s+|virtual\s+|override\s+|async\s+)*(\w+)\s+(\w+)\s*\("))
            {
                var line = GetLineNumber(text, match.Index);
                if (match.Groups[2].Value == "class" || match.Groups[2].Value == "interface") continue;
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[2].Value,
                    Kind = SymbolKind.Method,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Fields/Properties
            foreach (Match match in Regex.Matches(text, @"(?:public|private|protected|internal)?\s*(?:static\s+)?(\w+)\s+(\w+)\s*\{"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[2].Value,
                    Kind = SymbolKind.Property,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            return symbols.OrderBy(s => s.StartLine).ToList();
        }

        private List<DocumentSymbol> ParseCpp(string text)
        {
            var symbols = new List<DocumentSymbol>();
            var lines = text.Split('\n');

            // Classes/Structs
            foreach (Match match in Regex.Matches(text, @"(?:class|struct)\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = match.Value.StartsWith("struct") ? SymbolKind.Struct : SymbolKind.Class,
                    StartLine = line,
                    EndLine = FindClosingBrace(text, match.Index),
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Functions
            foreach (Match match in Regex.Matches(text, @"(\w+(?:::\w+)*)\s+(\w+)\s*\("))
            {
                var line = GetLineNumber(text, match.Index);
                if (match.Groups[2].Value == "class" || match.Groups[2].Value == "struct") continue;
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[2].Value,
                    Kind = SymbolKind.Function,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            return symbols.OrderBy(s => s.StartLine).ToList();
        }

        private List<DocumentSymbol> ParseJavaScript(string text)
        {
            var symbols = new List<DocumentSymbol>();
            var lines = text.Split('\n');

            // Classes
            foreach (Match match in Regex.Matches(text, @"class\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Class,
                    StartLine = line,
                    EndLine = FindClosingBrace(text, match.Index),
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Functions
            foreach (Match match in Regex.Matches(text, @"function\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Function,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Arrow/const functions
            foreach (Match match in Regex.Matches(text, @"(?:const|let|var)\s+(\w+)\s*=\s*(?:async\s*)?\("))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Function,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            // Variables
            foreach (Match match in Regex.Matches(text, @"(?:const|let|var)\s+(\w+)\s*="))
            {
                var line = GetLineNumber(text, match.Index);
                if (!symbols.Any(s => s.Name == match.Groups[1].Value && s.StartLine == line))
                {
                    symbols.Add(new DocumentSymbol
                    {
                        Name = match.Groups[1].Value,
                        Kind = SymbolKind.Variable,
                        StartLine = line,
                        EndLine = line,
                        Detail = ExtractLine(lines, line).Trim()
                    });
                }
            }

            return symbols.OrderBy(s => s.StartLine).ToList();
        }

        private List<DocumentSymbol> ParseGeneric(string text)
        {
            var symbols = new List<DocumentSymbol>();
            var lines = text.Split('\n');

            // Section headers (comments, pragmas)
            foreach (Match match in Regex.Matches(text, @"^\s*//\s*===+\s*(.+?)\s*===+", RegexOptions.Multiline))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Module,
                    StartLine = line,
                    EndLine = line,
                    Detail = "Section"
                });
            }

            // Function-like patterns (def, fn, function)
            foreach (Match match in Regex.Matches(text, @"(?:def|fn|function|sub)\s+(\w+)"))
            {
                var line = GetLineNumber(text, match.Index);
                symbols.Add(new DocumentSymbol
                {
                    Name = match.Groups[1].Value,
                    Kind = SymbolKind.Function,
                    StartLine = line,
                    EndLine = line,
                    Detail = ExtractLine(lines, line).Trim()
                });
            }

            return symbols.OrderBy(s => s.StartLine).ToList();
        }

        private int GetLineNumber(string text, int offset)
        {
            int line = 1;
            for (int i = 0; i < offset && i < text.Length; i++)
                if (text[i] == '\n') line++;
            return line;
        }

        private int FindClosingBrace(string text, int openOffset)
        {
            int depth = 0;
            for (int i = openOffset; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return GetLineNumber(text, i);
                }
            }
            return GetLineNumber(text, openOffset);
        }

        private string ExtractLine(string[] lines, int lineNumber)
        {
            if (lineNumber <= 0 || lineNumber > lines.Length) return "";
            return lines[lineNumber - 1];
        }
    }

    // 鈹€鈹€ Breadcrumb Data 鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€鈹€
    // BreadcrumbProvider 宸插湪 WorkbenchContribUI.cs 涓畾涔夛紝姝ゅ浠呰ˉ鍏?BreadcrumbData

    public sealed class BreadcrumbData
    {
        public string Label { get; set; }
        public SymbolKind Kind { get; set; }
        public int Line { get; set; }
        public List<BreadcrumbData> Trail { get; set; } = new List<BreadcrumbData>();
    }

    // BreadcrumbProvider 鍦?WorkbenchContribUI.cs 涓凡瀹氫箟
    internal sealed class DocumentSymbolBreadcrumbProvider
    {
        private readonly TextEditor _editor;
        private readonly DocumentSymbolProvider _symbolProvider;

        public DocumentSymbolBreadcrumbProvider(TextEditor editor)
        {
            _editor = editor;
            _symbolProvider = new DocumentSymbolProvider(editor);
        }

        public List<BreadcrumbData> GetBreadcrumb(int currentLine)
        {
            var symbols = _symbolProvider.GetSymbols();
            var trail = new List<BreadcrumbData>();

            // Find the innermost symbol containing the current line
            var containing = symbols
                .Where(s => currentLine >= s.StartLine && currentLine <= s.EndLine)
                .OrderBy(s => s.StartLine)
                .ToList();

            // Also add parent symbols (those whose range contains the current line and start earlier)
            foreach (var sym in containing)
            {
                trail.Add(new BreadcrumbData
                {
                    Label = sym.Name,
                    Kind = sym.Kind,
                    Line = sym.StartLine
                });
            }

            // Add file name as the first breadcrumb
            var fileName = (_editor is CodeEditor ce ? ce.FilePath : null);
            var fn = !string.IsNullOrEmpty(fileName)
                ? System.IO.Path.GetFileName(fileName)
                : "untitled";
            trail.Insert(0, new BreadcrumbData { Label = fn, Kind = SymbolKind.File, Line = 1 });

            return trail;
        }
    }
}
