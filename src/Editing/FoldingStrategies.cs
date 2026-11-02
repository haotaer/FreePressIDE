using System;
using System.Collections.Generic;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Folding;

namespace FreePressIde.Editing
{
    /// <summary>
    /// AutoLISP 折叠：每个跨行的 (...) 形成一个可折叠块，块标题取该行开头的函数名/关键字。
    /// 扫描时跳过字符串与 ; 注释，避免把括号当结构。
    /// </summary>
    public sealed class LispFoldingStrategy
    {
        public void UpdateFoldings(FoldingManager manager, TextDocument document)
        {
            if (manager == null || document == null)
            {
                return;
            }
            List<NewFolding> foldings = CreateFoldings(document);
            manager.UpdateFoldings(foldings, -1);
        }

        public static List<NewFolding> CreateFoldings(TextDocument document)
        {
            var foldings = new List<NewFolding>();
            if (document == null || document.TextLength == 0)
            {
                return foldings;
            }
            string text = document.Text;
            var open = new Stack<int>();
            bool inString = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inString)
                {
                    if (c == '\\')
                    {
                        i++;
                    }
                    else if (c == '"')
                    {
                        inString = false;
                    }
                    continue;
                }
                if (c == '"')
                {
                    inString = true;
                    continue;
                }
                if (c == ';')
                {
                    // 跳行注释到行尾
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '(')
                {
                    open.Push(i);
                }
                else if (c == ')')
                {
                    if (open.Count == 0)
                    {
                        continue;
                    }
                    int start = open.Pop();
                    int startLine = document.GetLineByOffset(start).LineNumber;
                    int endLine = document.GetLineByOffset(Math.Min(i, document.TextLength)).LineNumber;
                    if (endLine <= startLine)
                    {
                        continue;   // 单行不折叠
                    }
                    int lineEnd = document.GetLineByNumber(startLine).EndOffset;
                    string title = BuildTitle(text, start, lineEnd);
                    foldings.Add(new NewFolding(start, i + 1)
                    {
                        Name = title,
                        DefaultClosed = false
                    });
                }
            }
            AddRegionFoldings(document, foldings);
            return foldings;
        }

        /// <summary>;;;#region / ;;;#endregion 折叠（AutoLISP 扩展的 Insert Code Region 用的就是这套标记）。</summary>
        private static void AddRegionFoldings(TextDocument document, List<NewFolding> foldings)
        {
            var open = new Stack<Tuple<int, string>>();
            for (int n = 1; n <= document.LineCount; n++)
            {
                DocumentLine line = document.GetLineByNumber(n);
                string text = document.GetText(line).Trim();
                if (text.StartsWith(";;;#region", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith(";;; #region", StringComparison.OrdinalIgnoreCase))
                {
                    string name = text.Substring(text.IndexOf("region", StringComparison.OrdinalIgnoreCase) + 6).Trim();
                    open.Push(Tuple.Create(line.Offset, string.IsNullOrEmpty(name) ? "region" : name));
                }
                else if ((text.StartsWith(";;;#endregion", StringComparison.OrdinalIgnoreCase)
                    || text.StartsWith(";;; #endregion", StringComparison.OrdinalIgnoreCase)) && open.Count > 0)
                {
                    var start = open.Pop();
                    foldings.Add(new NewFolding(start.Item1, line.EndOffset)
                    {
                        Name = "#region " + start.Item2,
                        DefaultClosed = false
                    });
                }
            }
        }

        /// <summary>折叠块标题：优先 "(defun c:xxx"，否则取该行前 40 个非空字符。</summary>
        private static string BuildTitle(string text, int start, int lineEnd)
        {
            int end = Math.Min(lineEnd, text.Length);
            if (end <= start)
            {
                return "(";
            }
            string line = text.Substring(start, end - start).Replace("\r", string.Empty).Replace("\n", string.Empty).Trim();
            if (line.Length > 48)
            {
                line = line.Substring(0, 48) + " …";
            }
            return line.Length == 0 ? "(" : line;
        }
    }

    /// <summary>XML/XAML 折叠：按元素开闭标签形成块（Canvas/Grid/Window 这些常见容器效果最明显）。</summary>
    public sealed class XmlFoldingStrategy
    {
        public void UpdateFoldings(FoldingManager manager, TextDocument document)
        {
            if (manager == null || document == null)
            {
                return;
            }
            manager.UpdateFoldings(CreateFoldings(document), -1);
        }

        public static List<NewFolding> CreateFoldings(TextDocument document)
        {
            var foldings = new List<NewFolding>();
            if (document == null)
            {
                return foldings;
            }
            string text = document.Text;
            var stack = new Stack<Tuple<string, int>>();
            int i = 0;
            while (i < text.Length)
            {
                int lt = text.IndexOf('<', i);
                if (lt < 0)
                {
                    break;
                }
                if (lt + 1 >= text.Length)
                {
                    break;
                }
                // 注释与 CDATA 直接跳过
                if (string.CompareOrdinal(text, lt, "<!--", 0, 4) == 0)
                {
                    int endComment = text.IndexOf("-->", lt + 4, StringComparison.Ordinal);
                    i = endComment < 0 ? text.Length : endComment + 3;
                    continue;
                }
                char next = text[lt + 1];
                if (next == '/' || next == '?' || next == '!')
                {
                    if (next == '/')
                    {
                        int gt = text.IndexOf('>', lt);
                        string name = gt > lt ? text.Substring(lt + 2, Math.Max(0, gt - lt - 2)).Trim() : string.Empty;
                        if (stack.Count > 0)
                        {
                            var top = stack.Pop();
                            if (string.Equals(top.Item1, name, StringComparison.OrdinalIgnoreCase))
                            {
                                int startLine = document.GetLineByOffset(top.Item2).LineNumber;
                                int endLine = document.GetLineByOffset(Math.Min(gt, document.TextLength)).LineNumber;
                                if (endLine > startLine)
                                {
                                    foldings.Add(new NewFolding(top.Item2, gt + 1)
                                    {
                                        Name = "<" + name + ">",
                                        DefaultClosed = false
                                    });
                                }
                            }
                        }
                        i = gt < 0 ? text.Length : gt + 1;
                    }
                    else
                    {
                        int gt = text.IndexOf('>', lt);
                        i = gt < 0 ? text.Length : gt + 1;
                    }
                    continue;
                }

                int tagEnd = text.IndexOf('>', lt);
                if (tagEnd < 0)
                {
                    break;
                }
                bool selfClosing = text[tagEnd - 1] == '/';
                string tagText = text.Substring(lt + 1, tagEnd - lt - 1);
                int space = tagText.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                string tagName = space > 0 ? tagText.Substring(0, space) : tagText;
                tagName = tagName.TrimEnd('/');
                if (!selfClosing && tagName.Length > 0)
                {
                    stack.Push(Tuple.Create(tagName, lt));
                }
                i = tagEnd + 1;
            }
            return foldings;
        }
    }

    /// <summary>
    /// DCL 折叠：按 { } 配对。块标题取开括号那一行（`:boxed_column { label = "参数"; ...`），
    /// 这样折叠后还能看出折叠的是哪个控件。字符串与 // 注释里的花括号不算结构。
    /// </summary>
    public sealed class BraceFoldingStrategy
    {
        public void UpdateFoldings(FoldingManager manager, TextDocument document)
        {
            if (manager == null || document == null)
            {
                return;
            }
            manager.UpdateFoldings(CreateFoldings(document), -1);
        }

        public static List<NewFolding> CreateFoldings(TextDocument document)
        {
            var foldings = new List<NewFolding>();
            if (document == null)
            {
                return foldings;
            }
            string text = document.Text;
            var open = new Stack<int>();
            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '"')
                {
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\')
                        {
                            i += 2;
                            continue;
                        }
                        if (text[i] == '"')
                        {
                            i++;
                            break;
                        }
                        i++;
                    }
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        i++;
                    }
                    continue;
                }
                if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
                {
                    int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    i = end < 0 ? text.Length : end + 2;
                    continue;
                }
                if (c == '{')
                {
                    open.Push(i);
                }
                else if (c == '}')
                {
                    if (open.Count == 0)
                    {
                        i++;
                        continue;
                    }
                    int start = open.Pop();
                    int startLine = document.GetLineByOffset(start).LineNumber;
                    int endLine = document.GetLineByOffset(Math.Min(i, document.TextLength - 1)).LineNumber;
                    if (endLine > startLine)
                    {
                        string line = document.GetText(document.GetLineByNumber(startLine)).Trim();
                        if (line.Length > 46)
                        {
                            line = line.Substring(0, 46) + " …";
                        }
                        foldings.Add(new NewFolding(start, i + 1)
                        {
                            Name = line,
                            DefaultClosed = false
                        });
                    }
                }
                i++;
            }
            return foldings;
        }
    }
}
