using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace FreePressIde.Editing
{
    /// <summary>
    /// C# 文件大纲：用 Roslyn 语法树把命名空间/类型/成员按层级列出来（带行号）。
    ///
    /// 为什么不用正则：正则数不清嵌套的 class/方法，也分不出方法体里的局部函数。
    /// 这里只做"语法级"遍历，不需要语义模型，所以快且不挑工程（单文件也能跑）。
    /// </summary>
    public static class CSharpOutline
    {
        public sealed class Item
        {
            public string Kind;
            public string Name;
            public int Line;
            public int Depth;
        }

        public static List<Item> Collect(string code)
        {
            var items = new List<Item>();
            if (string.IsNullOrEmpty(code))
            {
                return items;
            }
            try
            {
                SyntaxTree tree = CSharpSyntaxTree.ParseText(code);
                SyntaxNode root = tree.GetRoot();
                Walk(root, items, 0);
            }
            catch
            {
                // 语法坏了就返回已经收集到的部分
            }
            return items;
        }

        private static void Walk(SyntaxNode node, List<Item> items, int depth)
        {
            foreach (SyntaxNode child in node.ChildNodes())
            {
                string kind = null;
                string name = null;
                int nextDepth = depth;

                if (child is NamespaceDeclarationSyntax ns)
                {
                    kind = "namespace";
                    name = ns.Name.ToString();
                    nextDepth = depth + 1;
                }
                else if (child is ClassDeclarationSyntax cls)
                {
                    kind = "class";
                    name = WithBase(cls.Identifier.Text, cls.BaseList);
                    nextDepth = depth + 1;
                }
                else if (child is StructDeclarationSyntax st)
                {
                    kind = "struct";
                    name = WithBase(st.Identifier.Text, st.BaseList);
                    nextDepth = depth + 1;
                }
                else if (child is InterfaceDeclarationSyntax it)
                {
                    kind = "interface";
                    name = it.Identifier.Text;
                    nextDepth = depth + 1;
                }
                else if (child is EnumDeclarationSyntax en)
                {
                    kind = "enum";
                    name = en.Identifier.Text;
                    nextDepth = depth + 1;
                }
                else if (child is RecordDeclarationSyntax rec)
                {
                    kind = "record";
                    name = rec.Identifier.Text;
                    nextDepth = depth + 1;
                }
                else if (child is MethodDeclarationSyntax method)
                {
                    kind = "method";
                    name = method.Identifier.Text + "(" + Parameters(method.ParameterList) + ")";
                }
                else if (child is ConstructorDeclarationSyntax ctor)
                {
                    kind = "ctor";
                    name = ctor.Identifier.Text + "(" + Parameters(ctor.ParameterList) + ")";
                }
                else if (child is PropertyDeclarationSyntax prop)
                {
                    kind = "property";
                    name = prop.Type + " " + prop.Identifier.Text;
                }
                else if (child is FieldDeclarationSyntax field)
                {
                    kind = "field";
                    name = field.Declaration.Type + " "
                        + string.Join(", ", field.Declaration.Variables.Select(v => v.Identifier.Text).ToArray());
                }
                else if (child is EventFieldDeclarationSyntax evt)
                {
                    kind = "event";
                    name = evt.Declaration.Type + " "
                        + string.Join(", ", evt.Declaration.Variables.Select(v => v.Identifier.Text).ToArray());
                }
                else if (child is DelegateDeclarationSyntax del)
                {
                    kind = "delegate";
                    name = del.Identifier.Text;
                }

                if (kind != null)
                {
                    FileLinePositionSpan span = child.GetLocation().GetLineSpan();
                    items.Add(new Item
                    {
                        Kind = kind,
                        Name = name ?? string.Empty,
                        Line = span.StartLinePosition.Line + 1,
                        Depth = depth
                    });
                }

                // 只往"有成员的类型/命名空间"里钻，避免把方法体里的语句也列出来
                if (child is NamespaceDeclarationSyntax || child is BaseTypeDeclarationSyntax
                    || child is MethodDeclarationSyntax || child is ConstructorDeclarationSyntax
                    || child is AccessorListSyntax)
                {
                    Walk(child, items, kind != null ? nextDepth : depth);
                }
            }
        }

        private static string WithBase(string name, BaseListSyntax baseList)
        {
            if (baseList == null || baseList.Types.Count == 0)
            {
                return name;
            }
            return name + " : " + string.Join(", ", baseList.Types.Select(t => t.Type.ToString()).ToArray());
        }

        private static string Parameters(ParameterListSyntax list)
        {
            if (list == null)
            {
                return string.Empty;
            }
            return string.Join(", ", list.Parameters.Select(p => p.Type + " " + p.Identifier.Text).ToArray());
        }

        /// <summary>给 AI / 状态栏用的可读文本（按层级缩进）。</summary>
        public static string Describe(string code)
        {
            List<Item> items = Collect(code);
            if (items.Count == 0)
            {
                return "（没有解析出任何声明，可能不是 C# 源码或语法有误）";
            }
            var builder = new StringBuilder();
            builder.AppendLine("共 " + items.Count + " 个声明：");
            foreach (Item item in items)
            {
                builder.Append(new string(' ', item.Depth * 2))
                    .Append(item.Line.ToString().PadLeft(5))
                    .Append("  ")
                    .Append(item.Kind.PadRight(9))
                    .Append(' ')
                    .AppendLine(item.Name);
            }
            return builder.ToString();
        }
    }
}
