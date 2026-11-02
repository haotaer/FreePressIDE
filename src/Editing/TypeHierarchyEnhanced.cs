using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace FreePressIde.Editing
{
    // ════════════════════════════════════════════════════════════════
    //  参考: VS Code "Type Hierarchy" + JetBrains "Type Hierarchy"
    //  参考: src/vs/workbench/contrib/typeHierarchy/
    //
    //  类型层级：显示类的继承关系（基类 + 派生类），
    //  支持 Roslyn 解析、树形视图、双击跳转。
    // ════════════════════════════════════════════════════════════════

    /// <summary>类型层级节点。</summary>
    public sealed class TypeHierarchyEnhancedNode
    {
        public string Name { get; set; }
        public string Kind { get; set; } // class / interface / struct / enum
        public string Namespace { get; set; }
        public string FilePath { get; set; }
        public int Line { get; set; }
        public List<TypeHierarchyEnhancedNode> BaseTypes { get; set; } = new List<TypeHierarchyEnhancedNode>();
        public List<TypeHierarchyEnhancedNode> DerivedTypes { get; set; } = new List<TypeHierarchyEnhancedNode>();
        public bool IsExpanded { get; set; } = true;
    }

    /// <summary>
    /// 类型层级服务。对应 VS Code 的 TypeHierarchyService。
    /// </summary>
    public sealed class TypeHierarchyEnhancedService
    {
        private static readonly Lazy<TypeHierarchyEnhancedService> _instance =
            new Lazy<TypeHierarchyEnhancedService>(() => new TypeHierarchyEnhancedService());
        public static TypeHierarchyEnhancedService Instance => _instance.Value;

        private TypeHierarchyEnhancedService() { }

        /// <summary>构建指定类型的层级树。</summary>
        public TypeHierarchyEnhancedNode BuildHierarchy(string source, string filePath, string typeName)
        {
            try
            {
                var tree = CSharpSyntaxTree.ParseText(source, path: filePath);
                var root = tree.GetRoot();

                var typeDecl = root.DescendantNodes()
                    .OfType<TypeDeclarationSyntax>()
                    .FirstOrDefault(t => t.Identifier.ValueText == typeName);

                if (typeDecl == null) return null;

                var node = CreateNode(typeDecl, filePath);

                // 基类 / 接口
                if (typeDecl.BaseList != null)
                {
                    foreach (var baseType in typeDecl.BaseList.Types)
                    {
                        var baseName = baseType.Type.ToString();
                        var baseNode = new TypeHierarchyEnhancedNode
                        {
                            Name = baseName,
                            Kind = "base",
                            Namespace = ""
                        };
                        node.BaseTypes.Add(baseNode);
                    }
                }

                // 派生类：在同一文件中搜索继承此类型的类
                var allTypes = root.DescendantNodes().OfType<TypeDeclarationSyntax>();
                foreach (var t in allTypes)
                {
                    if (t.Identifier.ValueText == typeName) continue;
                    if (t.BaseList != null)
                    {
                        foreach (var bt in t.BaseList.Types)
                        {
                            if (bt.Type.ToString().Contains(typeName))
                            {
                                node.DerivedTypes.Add(CreateNode(t, filePath));
                                break;
                            }
                        }
                    }
                }

                return node;
            }
            catch { return null; }
        }

        private TypeHierarchyEnhancedNode CreateNode(TypeDeclarationSyntax typeDecl, string filePath)
        {
            var span = typeDecl.GetLocation().GetLineSpan();
            var kind = typeDecl.Kind() switch
            {
                SyntaxKind.ClassDeclaration => "class",
                SyntaxKind.InterfaceDeclaration => "interface",
                SyntaxKind.StructDeclaration => "struct",
                SyntaxKind.EnumDeclaration => "enum",
                SyntaxKind.RecordDeclaration => "record",
                SyntaxKind.RecordStructDeclaration => "record",
                _ => "type"
            };

            // 获取命名空间
            var ns = typeDecl.Ancestors()
                .OfType<NamespaceDeclarationSyntax>()
                .Select(n => n.Name.ToString())
                .FirstOrDefault() ?? "";

            return new TypeHierarchyEnhancedNode
            {
                Name = typeDecl.Identifier.ValueText,
                Kind = kind,
                Namespace = ns,
                FilePath = filePath,
                Line = span.StartLinePosition.Line + 1
            };
        }
    }

    /// <summary>
    /// 类型层级窗口。
    /// </summary>
    public sealed class TypeHierarchyEnhancedWindow : Window
    {
        private readonly TreeView _tree;
        public Action<string, int> OnNavigate { get; set; }

        public TypeHierarchyEnhancedWindow(TypeHierarchyEnhancedNode root)
        {
            Title = $"类型层级 — {root?.Name ?? ""}";
            Width = 600;
            Height = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var grid = new Grid { Margin = new Thickness(4) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new TextBlock
            {
                Text = $"类型：{root?.Name}  命名空间：{root?.Namespace}  文件：{System.IO.Path.GetFileName(root?.FilePath)}:{root?.Line}",
                Margin = new Thickness(4, 4, 4, 8),
                FontWeight = FontWeights.Bold
            };
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            _tree = new TreeView { Margin = new Thickness(4) };

            if (root != null)
            {
                var rootNode = CreateTreeViewItem(root);
                _tree.Items.Add(rootNode);
            }

            Grid.SetRow(_tree, 1);
            grid.Children.Add(_tree);

            _tree.MouseDoubleClick += (s, e) =>
            {
                if (_tree.SelectedItem is TreeViewItem item && item.Tag is TypeHierarchyEnhancedNode node)
                {
                    if (!string.IsNullOrEmpty(node.FilePath) && node.Line > 0)
                        OnNavigate?.Invoke(node.FilePath, node.Line);
                }
            };

            Content = grid;
        }

        private TreeViewItem CreateTreeViewItem(TypeHierarchyEnhancedNode node)
        {
            var item = new TreeViewItem
            {
                Header = $"[{node.Kind}] {node.Name}" + (node.BaseTypes.Count > 0 || node.DerivedTypes.Count > 0 ? "" : ""),
                Tag = node,
                IsExpanded = true
            };

            if (node.BaseTypes.Count > 0)
            {
                var basesItem = new TreeViewItem { Header = "↑ 基类 / 接口", IsExpanded = true };
                foreach (var b in node.BaseTypes)
                    basesItem.Items.Add(CreateTreeViewItem(b));
                item.Items.Add(basesItem);
            }

            if (node.DerivedTypes.Count > 0)
            {
                var derivedItem = new TreeViewItem { Header = "↓ 派生类型", IsExpanded = true };
                foreach (var d in node.DerivedTypes)
                    derivedItem.Items.Add(CreateTreeViewItem(d));
                item.Items.Add(derivedItem);
            }

            return item;
        }
    }
}
