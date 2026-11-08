using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.CodeCompletion;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Editing;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace FreePressIde.Editing
{
    /// <summary>
    /// Roslyn 语法级补全：C# 关键字 + 当前文档内已声明的类型/方法/属性/变量名。
    /// 通过 Microsoft.CodeAnalysis.CSharp（MIT）做语法树解析，收集候选。
    /// </summary>
    public static class RoslynCompletion
    {
        private static readonly string[] Keywords =
        {
            "public","private","protected","internal","static","readonly","const","sealed","abstract","virtual",
            "override","partial","async","await","class","struct","interface","enum","namespace","using",
            "var","void","int","long","short","byte","sbyte","uint","ulong","ushort","float","double","decimal",
            "bool","string","char","object","dynamic","true","false","null","this","base","new","return",
            "if","else","for","foreach","while","do","switch","case","default","break","continue","goto",
            "try","catch","finally","throw","new","typeof","sizeof","checked","unchecked","unsafe",
            "out","ref","params","in","yield","lock","fixed","stackalloc","is","as","when","where"
        };

        /// <summary>返回按 prefix 过滤后的补全候选。</summary>
        public static List<string> GetCompletion(string text, int offset, string prefix)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var tree = CSharpSyntaxTree.ParseText(text);
                SyntaxNode root = tree.GetRoot();
                foreach (var n in root.DescendantNodes())
                {
                    if (n is ClassDeclarationSyntax cds) names.Add(cds.Identifier.Text);
                    else if (n is StructDeclarationSyntax sds) names.Add(sds.Identifier.Text);
                    else if (n is InterfaceDeclarationSyntax ids) names.Add(ids.Identifier.Text);
                    else if (n is EnumDeclarationSyntax eds) names.Add(eds.Identifier.Text);
                    else if (n is MethodDeclarationSyntax mds) names.Add(mds.Identifier.Text);
                    else if (n is PropertyDeclarationSyntax pds) names.Add(pds.Identifier.Text);
                    else if (n is VariableDeclaratorSyntax vds) names.Add(vds.Identifier.Text);
                    else if (n is ParameterSyntax ps && ps.Identifier.Text.Length > 0) names.Add(ps.Identifier.Text);
                    else if (n is LocalDeclarationStatementSyntax lds)
                    {
                        foreach (var v in lds.DescendantNodes().OfType<VariableDeclaratorSyntax>()) names.Add(v.Identifier.Text);
                    }
                }
            }
            catch
            {
                // 解析失败仍可给出关键字补全
            }

            var result = new List<string>();
            if (string.IsNullOrEmpty(prefix))
            {
                result.AddRange(Keywords);
                result.AddRange(names);
            }
            else
            {
                result.AddRange(Keywords.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
                result.AddRange(names.Where(n => n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)));
            }
            return result.Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>AvalonEdit 补全条目。</summary>
    public sealed class CompletionData : ICompletionData
    {
        private readonly string _description;

        public CompletionData(string text)
            : this(text, null)
        {
        }

        public CompletionData(string text, string description)
        {
            Text = text;
            _description = description;
        }

        public ImageSource Image => null;

        public string Text { get; }

        public object Content => Text;

        public object Description => string.IsNullOrEmpty(_description) ? Text : _description;

        public double Priority => 0;

        public void Complete(TextArea textArea, ISegment segment, EventArgs insertionRequestEventArgs)
        {
            textArea.Document.Replace(segment, Text);
        }
    }
}
