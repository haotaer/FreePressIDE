using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FreePressIde.Dcl
{
    /// <summary>
    /// DCL 能力的无界面回归：解析 / 序列化往返 / 内嵌提取 / 离屏渲染 PNG。
    /// 都跑在真实文件上（项目里现成的 .lsp），避免"只在示例上正确"。
    /// </summary>
    public static class DclSelfTest
    {
        public static int Run(string logPath, string pngPath)
        {
            StringBuilder sb = new StringBuilder();
            int failed = 0;
            Action<bool, string, string> check = (ok, name, detail) =>
            {
                if (!ok)
                {
                    failed++;
                }
                sb.AppendLine((ok ? "[PASS] " : "[FAIL] ") + name);
                if (!string.IsNullOrEmpty(detail))
                {
                    sb.AppendLine("       " + detail);
                }
            };

            try
            {
                // 1) 示例 DCL 解析
                DclDocument document;
                string error;
                bool ok = DclParser.TryParse(DclTileTypes.DemoSource(), out document, out error);
                check(ok, "示例 DCL 解析", ok ? "dialog=" + document.Dialogs.Count + " key控件=" + document.AllKeyTiles().Count
                    : error);
                if (ok)
                {
                    int tiles = CountTiles(document.Dialogs[0]);
                    check(tiles > 10, "瓦片树构建", "瓦片总数=" + tiles + " 根=" + document.Dialogs[0].DisplayName);
                    sb.AppendLine("       结构预览:");
                    foreach (string line in document.Dialogs[0].DisplayName.Split('\n'))
                    {
                        sb.AppendLine("         " + line);
                    }
                    sb.AppendLine(document.Describe());

                    // 1b) examples 目录下的 DCL / FDCL 示例必须全部可解析：示例是用户第一入口，
                //     不能出现“文档能看、文件本身解析不了”。
                string examplesDir = Path.Combine(AppContext.BaseDirectory, "examples");
                if (Directory.Exists(examplesDir))
                {
                    string[] exampleDcl = Directory.GetFiles(examplesDir, "*.dcl", SearchOption.TopDirectoryOnly);
                    int dclOk = 0;
                    StringBuilder dclBad = new StringBuilder();
                    for (int i = 0; i < exampleDcl.Length; i++)
                    {
                        try
                        {
                            DclDocument doc;
                            string err;
                            if (DclParser.TryParse(File.ReadAllText(exampleDcl[i]), out doc, out err) && doc.Dialogs.Count > 0)
                            {
                                dclOk++;
                            }
                            else
                            {
                                dclBad.AppendLine("       · " + Path.GetFileName(exampleDcl[i]) + ": " + err);
                            }
                        }
                        catch (Exception ex)
                        {
                            dclBad.AppendLine("       · " + Path.GetFileName(exampleDcl[i]) + ": " + ex.Message);
                        }
                    }
                    check(exampleDcl.Length > 0 && dclOk == exampleDcl.Length, "examples/*.dcl 全部可解析",
                        "共 " + exampleDcl.Length + " 个，通过 " + dclOk + " 个" + Environment.NewLine + dclBad);

                    string[] exampleFdcl = Directory.GetFiles(examplesDir, "*.fdcl", SearchOption.TopDirectoryOnly);
                    int fdclOk = 0;
                    StringBuilder fdclBad = new StringBuilder();
                    for (int i = 0; i < exampleFdcl.Length; i++)
                    {
                        try
                        {
                            FreePressIde.Fdcl.FdclDocument doc =
                                FreePressIde.Fdcl.FdclJsonReader.Parse(File.ReadAllText(exampleFdcl[i]));
                            if (doc != null && doc.Dialogs.Count > 0)
                            {
                                fdclOk++;
                            }
                            else
                            {
                                fdclBad.AppendLine("       · " + Path.GetFileName(exampleFdcl[i]) + ": 0 个 dialog");
                            }
                        }
                        catch (Exception ex)
                        {
                            fdclBad.AppendLine("       · " + Path.GetFileName(exampleFdcl[i]) + ": " + ex.Message);
                        }
                    }
                    check(exampleFdcl.Length == 0 || fdclOk == exampleFdcl.Length, "examples/*.fdcl 全部可解析",
                        "共 " + exampleFdcl.Length + " 个，通过 " + fdclOk + " 个" + Environment.NewLine + fdclBad);
                }

                // 2) 序列化往返：parse → write → parse，结构与属性数必须一致
                    string text = document.ToSource();
                    DclDocument again;
                    string error2;
                    bool ok2 = DclParser.TryParse(text, out again, out error2);
                    bool same = ok2
                        && again.Dialogs.Count == document.Dialogs.Count
                        && CountTiles(again.Dialogs[0]) == tiles
                        && again.Dialogs[0].Attributes.Count == document.Dialogs[0].Attributes.Count;
                    check(same, "序列化往返（结构不变）",
                        ok2 ? "dialog=" + again.Dialogs.Count + " 瓦片=" + CountTiles(again.Dialogs[0])
                            + " 二次序列化一致=" + (text == again.ToSource()) : error2);

                    // 3) 属性读写
                    DclTile edit = document.Dialogs[0].Children[0];
                    edit.Set("label", "改过的标题", true);
                    bool attrOk = edit.Get("label") == "改过的标题";
                    edit.SetFlag("fixed_width", true);
                    attrOk &= edit.Has("fixed_width") && edit.Find("fixed_width").IsFlag;
                    edit.SetFlag("fixed_width", false);
                    attrOk &= !edit.Has("fixed_width");
                    check(attrOk, "属性读写 / 开关属性", ":row 属性数=" + edit.Attributes.Count);

                    // 4) 取值收集
                    Dictionary<string, string> values = DclRenderer.CollectValues(document.Dialogs[0]);
                    check(values.Count > 3, "控件默认值收集",
                        "keys=" + string.Join(", ", new List<string>(values.Keys).GetRange(0,
                            Math.Min(6, values.Count))));

                    // 5) 离屏渲染 PNG
                    try
                    {
                        DclRenderer.ExportPng(document.Dialogs[0], pngPath, 1.25, false);
                        FileInfo info = new FileInfo(pngPath);
                        check(info.Exists && info.Length > 2000, "离屏渲染 PNG",
                            pngPath + " (" + info.Length + " 字节)");
                    }
                    catch (Exception ex)
                    {
                        check(false, "离屏渲染 PNG", ex.Message);
                    }
                }

                // 6) 从真实 LISP 提取内嵌 DCL
                string circles = @"D:\FreePress\APP\Free_Circles.lsp";
                if (File.Exists(circles))
                {
                    List<EmbeddedDcl> items = DclExtractor.FromFile(circles);
                    bool ok3 = items.Count > 0 && items[0].Source.IndexOf("dialog", StringComparison.OrdinalIgnoreCase) >= 0;
                    DclDocument doc3 = null;
                    string error3 = null;
                    if (ok3)
                    {
                        DclParser.TryParse(items[0].Source, out doc3, out error3);
                    }
                    check(doc3 != null && doc3.Dialogs.Count > 0, "内嵌 DCL 提取（Free_Circles.lsp）",
                        items.Count == 0 ? "未提取到"
                            : "段数=" + items.Count + " 静态行=" + items[0].StaticLines
                              + " 动态行=" + items[0].DynamicLines
                              + " dialog=" + (doc3 != null ? doc3.Dialogs[0].Name : "解析失败:" + error3)
                              + " 控件=" + (doc3 != null ? doc3.AllKeyTiles().Count : 0));
                }
                else
                {
                    sb.AppendLine("       （跳过 Free_Circles.lsp：文件不存在）");
                }

                // 6b) 写回 .lsp：改一段 DCL → WriteBackToLisp → 重新提取，内容与行数都要对得上。
                // 这一步是防"保存把整个 lsp 覆盖成 DCL"和"写回时行号错位"的。
                if (File.Exists(circles))
                {
                    string lisp = File.ReadAllText(circles);
                    List<EmbeddedDcl> parts = DclExtractor.FromLisp(lisp, circles);
                    if (parts.Count == 1)
                    {
                        string marker = "孔径批量修改";
                        bool hasMarker = parts[0].Source.IndexOf(marker, StringComparison.Ordinal) >= 0;
                        string newDcl = hasMarker
                            ? parts[0].Source.Replace(marker, marker + "-写回测试")
                            : parts[0].Source;
                        string written;
                        string writeError;
                        bool okWrite = DclExtractor.WriteBackToLisp(lisp, parts[0], newDcl,
                            out written, out writeError);
                        int reStatic = 0;
                        bool contentOk = false;
                        bool restIntact = false;
                        if (okWrite)
                        {
                            List<EmbeddedDcl> again = DclExtractor.FromLisp(written, circles);
                            if (again.Count == 1)
                            {
                                reStatic = again[0].StaticLines;
                                contentOk = !hasMarker || again[0].Source.IndexOf("写回测试", StringComparison.Ordinal) >= 0;
                            }
                            // 段外的 LISP 代码必须原样保留：文件开头到第一个 write-line 之间，
                            // 以及文件末尾 200 字符，都应该在写回结果里原样出现。
                            int firstWrite = lisp.IndexOf("(write-line", StringComparison.Ordinal);
                            string head = firstWrite > 0
                                ? lisp.Substring(0, Math.Min(firstWrite, 400))
                                : string.Empty;
                            string tail = lisp.Length > 200 ? lisp.Substring(lisp.Length - 200) : lisp;
                            restIntact = written.StartsWith(head, StringComparison.Ordinal)
                                && written.IndexOf(tail, StringComparison.Ordinal) >= 0;
                        }
                        check(okWrite && contentOk && reStatic == parts[0].StaticLines && restIntact,
                            "内嵌 DCL 写回 .lsp（往返）",
                            okWrite
                                ? "原静态行=" + parts[0].StaticLines + " 写回后静态行=" + reStatic
                                  + " 内容已更新=" + contentOk + " 其余代码保留=" + restIntact
                                : "写回失败: " + writeError);
                    }
                    else
                    {
                        sb.AppendLine("       （跳过写回往返：Free_Circles.lsp 提取到 " + parts.Count + " 段，需单段）");
                    }
                }

                // 7) 含 strcat 动态行的提取（必须如实报告省略了几行）
                string filter = @"D:\FreePress\APP\Free_Filter.lsp";
                if (File.Exists(filter))
                {
                    List<EmbeddedDcl> items = DclExtractor.FromFile(filter);
                    int dynamic = 0;
                    int parsed = 0;
                    for (int i = 0; i < items.Count; i++)
                    {
                        dynamic += items[i].DynamicLines;
                        DclDocument doc;
                        string err;
                        if (DclParser.TryParse(items[i].Source, out doc, out err))
                        {
                            parsed++;
                        }
                    }
                    check(items.Count > 0 && dynamic > 0, "动态 DCL 提取（Free_Filter.lsp）",
                        "段数=" + items.Count + " 可解析=" + parsed + " 动态行=" + dynamic
                        + (items.Count > 0 && items[0].DynamicSamples.Count > 0
                            ? " 例:" + items[0].DynamicSamples[0] : string.Empty));
                }
                else
                {
                    sb.AppendLine("       （跳过 Free_Filter.lsp：文件不存在）");
                }

                // 8) 所有 .dcl 文件都能解析（拿项目里现成的参考源码当语料）
                int dclFiles = 0;
                int dclParsed = 0;
                StringBuilder dclFailures = new StringBuilder();
                foreach (string file in SafeEnumerateDcl(@"D:\FreePress", 40))
                {
                    dclFiles++;
                    try
                    {
                        DclDocument doc;
                        string err;
                        if (DclParser.TryParse(File.ReadAllText(file), out doc, out err) && doc.Dialogs.Count > 0)
                        {
                            dclParsed++;
                        }
                        else
                        {
                            dclFailures.AppendLine("       · " + System.IO.Path.GetFileName(file) + ": " + err);
                        }
                    }
                    catch (Exception ex)
                    {
                        dclFailures.AppendLine("       · " + file + ": " + ex.Message);
                    }
                }
                check(dclFiles == 0 || dclParsed == dclFiles, "批量解析项目内 .dcl",
                    "找到 " + dclFiles + " 个，成功 " + dclParsed);
                if (dclFailures.Length > 0)
                {
                    sb.Append(dclFailures);
                }
            }
            catch (Exception ex)
            {
                failed++;
                sb.AppendLine("[FAIL] 异常: " + ex);
            }

            sb.AppendLine(failed == 0 ? "DCLTEST: ALL PASSED" : "DCLTEST: " + failed + " FAILED");
            File.WriteAllText(logPath, sb.ToString(), new UTF8Encoding(false));
            return failed;
        }

        private static int CountTiles(DclTile tile)
        {
            if (tile == null)
            {
                return 0;
            }
            int count = 1;
            for (int i = 0; i < tile.Children.Count; i++)
            {
                count += CountTiles(tile.Children[i]);
            }
            return count;
        }

        private static IEnumerable<string> SafeEnumerateDcl(string root, int limit)
        {
            List<string> files = new List<string>();
            if (!Directory.Exists(root))
            {
                return files;
            }
            try
            {
                foreach (string file in Directory.EnumerateFiles(root, "*.dcl", SearchOption.AllDirectories))
                {
                    if (file.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) >= 0
                        || file.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }
                    files.Add(file);
                    if (files.Count >= limit)
                    {
                        break;
                    }
                }
            }
            catch
            {
                // 目录太大/无权限时返回已收集到的
            }
            return files;
        }
    }
}
