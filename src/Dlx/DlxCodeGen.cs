using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace FreePressIde.Dlx
{
    /// <summary>
    /// 由 .dlx 生成 NXOpen 回调骨架。生成的代码只做"把块取出来 + 事件挂上 + 回调骨架"，
    /// 业务逻辑留空 —— 目标是省掉手抄 API Name 和按错块类型这两件最容易出错的事。
    /// </summary>
    public static class DlxCodeGen
    {
        /// <summary>NX 里 BlockControl 的实际类型（决定生成的字段类型和事件签名）。</summary>
        private static readonly Dictionary<string, string> BlockTypes =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "UGS::UICOMP_group", "Group" },
                { "UGS::UICOMP_tabs", "TabControl" },
                { "UGS::UI::Comp::ScrolledWindow", "ScrolledWindow" },
                { "UGS::UI::Comp::DrawingArea", "DrawingArea" },
                { "UGS::UI::Comp::Explorer", "Explorer" },
                { "UGS::UI::Comp::Wizard", "Wizard" },
                { "UGS::UI::Comp::WizardGroup", "Wizard" },
                { "UICOMP_label", "Label" },
                { "UICOMP_separator", "Separator" },
                { "UICOMP_string", "StringBlock" },
                { "UICOMP_multiline_string", "MultilineString" },
                { "UICOMP_integer", "IntegerBlock" },
                { "UICOMP_double", "DoubleBlock" },
                { "UICOMP_expression", "ExpressionBlock" },
                { "UGS::ExpKfUI::SelectExpression", "ExpressionBlock" },
                { "UICOMP_list_box", "ListBox" },
                { "UICOMP_list", "SetList" },
                { "UICOMP_enum", "Enumeration" },
                { "UICOMP_toggle", "Toggle" },
                { "UICOMP_button", "Button" },
                { "UGS::UI::Comp::NativeFileBrowser", "FileSelection" },
                { "UGS::UI::Comp::NativeFolderBrowser", "FolderSelection" },
                { "UGS::UI::Comp::ColorPicker", "ColorPicker" },
                { "UGS::UI::Comp::RGBColorPicker", "ColorPicker" },
                { "UGS::UI::Comp::LineFont", "LineFont" },
                { "UGS::UI::Comp::LineWidth", "LineWidth" },
                { "UICOMP_selection", "Selection" },
                { "UICOMP_edge_select", "CurveCollector" },
                { "UICOMP_face_select", "FaceCollector" },
                { "UGS::UI::Comp::BodySelect", "BodyCollector" },
                { "UICOMP_select_feature", "SelectFeature" },
                { "UGS::UI::Comp::FacetSelect", "FacetSelection" },
                { "UICOMP_point", "Point" },
                { "UGS::UI::Comp::SuperPoint", "SpecifyPoint" },
                { "UICOMP_vector", "Vector" },
                { "UICOMP_axis", "SpecifyAxis" },
                { "UICOMP_plane", "SpecifyPlane" },
                { "UICOMP_coord_system", "SpecifyCSYS" },
                { "UICOMP_manip", "SpecifyOrientation" },
                { "UICOMP_direction", "ReverseDirection" },
                { "UICOMP_section", "Section" },
                { "UICOMP_super_section", "SuperSection" },
                { "UICOMP_tree_control", "TreeList" },
                { "UGS::UI::Comp::IntegerTable", "IntegerTable" },
                { "UGS::UI::Comp::DoubleTable", "DoubleTable" },
                { "UICOMP_linear_dim", "LinearDimension" },
                { "UICOMP_angular_dim", "AngularDimension" },
                { "UICOMP_radius_dim", "RadiusDimension" },
                { "UICOMP_on_path_dim", "OnPathDimension" },
                { "UGS::CaeUI::SelectElements", "SelectElement" },
                { "UGS::CaeUI::SelectNodes", "SelectNode" },
                { "UGS::GatewayUI::SelectPart", "SelectPart" },
            };

        private static readonly HashSet<string> NoValueChanged = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Group", "TabControl", "ScrolledWindow", "DrawingArea", "Explorer", "Wizard",
            "Label", "Separator", "Button", "TableLayout"
        };

        public static string TypeOf(DlxBlock block)
        {
            string t;
            return BlockTypes.TryGetValue(block.ClassName ?? string.Empty, out t) ? t : "BlockControl";
        }

        private static bool IsCallback(DlxDocument doc, string id)
        {
            DlxProperty p = doc.AutoGenProperty(id);
            return p != null && p.BoolValue;
        }

        private static string ClassNameFor(DlxDocument doc)
        {
            string name = Path.GetFileNameWithoutExtension(doc.FilePath ?? "Dialog");
            StringBuilder sb = new StringBuilder();
            bool upper = true;
            foreach (char c in name)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    upper = true;
                    continue;
                }
                sb.Append(upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            string cls = sb.Length == 0 ? "Dialog" : sb.ToString();
            if (char.IsDigit(cls[0]))
            {
                cls = "Dlg" + cls;
            }
            return cls;
        }

        private static string DlxFileName(DlxDocument doc)
        {
            string f = Path.GetFileName(doc.FilePath ?? string.Empty);
            return string.IsNullOrEmpty(f) ? "dialog.dlx" : f;
        }

        // ───────────────────────────── C# ─────────────────────────────

        public static string GenerateCSharp(DlxDocument doc)
        {
            string cls = ClassNameFor(doc);
            string file = DlxFileName(doc);
            List<DlxBlock> blocks = doc.AllBlocks.Where(b => !string.IsNullOrWhiteSpace(b.ApiName)).ToList();
            StringBuilder sb = new StringBuilder();

            sb.AppendLine("//------------------------------------------------------------------------------");
            sb.AppendLine("// <auto-generated>");
            sb.AppendLine("//     由 FreePress IDE · UG Block Styler (DLX) 设计器生成");
            sb.AppendLine("//     对话框：" + (doc.Title ?? string.Empty) + "    文件：" + file);
            sb.AppendLine("//     生成的是回调骨架：块已按 API Name 取好、事件已挂上，业务逻辑写在 TODO 处。");
            sb.AppendLine("// </auto-generated>");
            sb.AppendLine("//------------------------------------------------------------------------------");
            sb.AppendLine("using System;");
            sb.AppendLine("using NXOpen;");
            sb.AppendLine("using NXOpen.BlockStyler;");
            sb.AppendLine();
            sb.AppendLine("public partial class " + cls);
            sb.AppendLine("{");
            sb.AppendLine("    private static Session theSession = Session.GetSession();");
            sb.AppendLine("    private static UI theUI = UI.GetUI();");
            sb.AppendLine();
            sb.AppendLine("    private BlockDialog theDialog;");
            sb.AppendLine();
            sb.AppendLine("    // ── 控件（名字 = .dlx 里的 API Name）");
            foreach (DlxBlock b in blocks)
            {
                sb.AppendLine("    private " + TypeOf(b) + " " + b.ApiName + ";" +
                    (string.IsNullOrEmpty(b.DisplayLabel) ? "" : "   // " + b.DisplayLabel));
            }
            sb.AppendLine();
            sb.AppendLine("    public " + cls + "()");
            sb.AppendLine("    {");
            sb.AppendLine("        theDialog = theUI.CreateDialog(\"" + file + "\");");
            sb.AppendLine("        if (theDialog == null)");
            sb.AppendLine("        {");
            sb.AppendLine("            throw new Exception(\"打不开对话框：" + file + "（确认它和 dll 在同一个 application 目录）。\");");
            sb.AppendLine("        }");
            if (IsCallback(doc, "Initialize")) sb.AppendLine("        theDialog.AddInitializeHandler(new BlockDialog.Initialize(Initialize_cb));");
            if (IsCallback(doc, "Dialog Shown")) sb.AppendLine("        theDialog.AddDialogShownHandler(new BlockDialog.DialogShown(DialogShown_cb));");
            if (IsCallback(doc, "Update")) sb.AppendLine("        theDialog.AddUpdateHandler(new BlockDialog.Update(Update_cb));");
            if (IsCallback(doc, "Apply")) sb.AppendLine("        theDialog.AddApplyHandler(new BlockDialog.Apply(Apply_cb));");
            if (IsCallback(doc, "OK")) sb.AppendLine("        theDialog.AddOkHandler(new BlockDialog.Ok(OK_cb));");
            if (IsCallback(doc, "Cancel")) sb.AppendLine("        theDialog.AddCancelHandler(new BlockDialog.Cancel(Cancel_cb));");
            if (IsCallback(doc, "Close")) sb.AppendLine("        theDialog.AddCloseHandler(new BlockDialog.Close(Close_cb));");
            if (IsCallback(doc, "Filter")) sb.AppendLine("        theDialog.AddFilterHandler(new BlockDialog.Filter(Filter_cb));");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    /// <summary>NX 调用入口。</summary>");
            sb.AppendLine("    public static int Main(string[] args)");
            sb.AppendLine("    {");
            sb.AppendLine("        int ret = 0;");
            sb.AppendLine("        " + cls + " dlg = new " + cls + "();");
            sb.AppendLine("        try");
            sb.AppendLine("        {");
            sb.AppendLine("            dlg.Launch();");
            sb.AppendLine("        }");
            sb.AppendLine("        catch (Exception ex)");
            sb.AppendLine("        {");
            sb.AppendLine("            theUI.NXMessageBox.Show(\"" + cls + "\", NXMessageBox.DialogType.Error, ex.Message);");
            sb.AppendLine("            ret = 1;");
            sb.AppendLine("        }");
            sb.AppendLine("        finally");
            sb.AppendLine("        {");
            sb.AppendLine("            dlg.Dispose();");
            sb.AppendLine("        }");
            sb.AppendLine("        return ret;");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public void Launch()");
            sb.AppendLine("    {");
            sb.AppendLine("        theDialog.Show();");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    public void Dispose()");
            sb.AppendLine("    {");
            sb.AppendLine("        if (theDialog != null)");
            sb.AppendLine("        {");
            sb.AppendLine("            theDialog.Dispose();");
            sb.AppendLine("            theDialog = null;");
            sb.AppendLine("        }");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    // ── 回调");
            if (IsCallback(doc, "Initialize"))
            {
                sb.AppendLine("    private int Initialize_cb()");
                sb.AppendLine("    {");
                sb.AppendLine("        try");
                sb.AppendLine("        {");
                foreach (DlxBlock b in blocks)
                {
                    sb.AppendLine("            " + b.ApiName + " = (" + TypeOf(b) + ")theDialog.GetBlock(\"" + b.ApiName + "\");");
                }
                sb.AppendLine();
                foreach (DlxBlock b in blocks.Where(b => !NoValueChanged.Contains(TypeOf(b))))
                {
                    sb.AppendLine("            " + b.ApiName + ".AddValueChangedHandler(new " + TypeOf(b) + ".ValueChanged(On" +
                        UpperFirst(b.ApiName) + "Changed));");
                }
                sb.AppendLine("            // TODO: 初始化默认值 / 读上一次的设置");
                sb.AppendLine("        }");
                sb.AppendLine("        catch (Exception ex)");
                sb.AppendLine("        {");
                sb.AppendLine("            theUI.NXMessageBox.Show(\"Initialize\", NXMessageBox.DialogType.Error, ex.Message);");
                sb.AppendLine("            return 1;");
                sb.AppendLine("        }");
                sb.AppendLine("        return 0;");
                sb.AppendLine("    }");
                sb.AppendLine();
            }
            foreach (DlxBlock b in blocks.Where(b => !NoValueChanged.Contains(TypeOf(b))))
            {
                sb.AppendLine("    private int On" + UpperFirst(b.ApiName) + "Changed(" + TypeOf(b) + " block)");
                sb.AppendLine("    {");
                sb.AppendLine("        // TODO: " + (string.IsNullOrEmpty(b.DisplayLabel) ? b.ApiName : b.DisplayLabel) + " 变化后的处理");
                sb.AppendLine("        return 0;");
                sb.AppendLine("    }");
                sb.AppendLine();
            }
            AppendCSharpCallbacks(sb, doc, "DialogShown", "DialogShown_cb", false);
            AppendCSharpCallbacks(sb, doc, "Update", "Update_cb", true);
            AppendCSharpCallbacks(sb, doc, "Apply", "Apply_cb", false);
            AppendCSharpCallbacks(sb, doc, "OK", "OK_cb", false);
            AppendCSharpCallbacks(sb, doc, "Cancel", "Cancel_cb", false);
            AppendCSharpCallbacks(sb, doc, "Close", "Close_cb", false);
            if (IsCallback(doc, "Filter"))
            {
                sb.AppendLine("    private int Filter_cb(BlockControl block)");
                sb.AppendLine("    {");
                sb.AppendLine("        // TODO: 返回 1 表示拒绝这次输入");
                sb.AppendLine("        return 0;");
                sb.AppendLine("    }");
                sb.AppendLine();
            }
            sb.AppendLine("}");
            return sb.ToString();
        }

        private static void AppendCSharpCallbacks(StringBuilder sb, DlxDocument doc, string flag, string method, bool withBlock)
        {
            if (!IsCallback(doc, flag))
            {
                return;
            }
            sb.AppendLine("    private int " + method + "(" + (withBlock ? "BlockControl block" : "") + ")");
            sb.AppendLine("    {");
            sb.AppendLine("        // TODO: " + flag + " 回调");
            sb.AppendLine("        return 0;");
            sb.AppendLine("    }");
            sb.AppendLine();
        }

        // ───────────────────────────── C++ ─────────────────────────────

        public static string GenerateCpp(DlxDocument doc)
        {
            string cls = ClassNameFor(doc);
            string file = DlxFileName(doc);
            List<DlxBlock> blocks = doc.AllBlocks.Where(b => !string.IsNullOrWhiteSpace(b.ApiName)).ToList();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("//------------------------------------------------------------------------------");
            sb.AppendLine("// 由 FreePress IDE · UG Block Styler (DLX) 设计器生成（C++ 回调骨架）");
            sb.AppendLine("// 对话框：" + (doc.Title ?? string.Empty) + "    文件：" + file);
            sb.AppendLine("//------------------------------------------------------------------------------");
            sb.AppendLine("#include <string>");
            sb.AppendLine("#include <NXOpen/Session.hxx>");
            sb.AppendLine("#include <NXOpen/UI.hxx>");
            sb.AppendLine("#include <NXOpen/NXMessageBox.hxx>");
            sb.AppendLine("#include <NXOpen/BlockStyler_BlockDialog.hxx>");
            sb.AppendLine("#include <NXOpen/BlockStyler_BlockControl.hxx>");
            sb.AppendLine();
            sb.AppendLine("using namespace NXOpen;");
            sb.AppendLine();
            sb.AppendLine("class " + cls);
            sb.AppendLine("{");
            sb.AppendLine("public:");
            sb.AppendLine("    " + cls + "() : theDialog(NULL) {}");
            sb.AppendLine("    ~" + cls + "() { if (theDialog) { theDialog->Dispose(); theDialog = NULL; } }");
            sb.AppendLine();
            sb.AppendLine("    void Launch()");
            sb.AppendLine("    {");
            sb.AppendLine("        theDialog = UI::GetUI()->CreateDialog(\"" + file + "\");");
            sb.AppendLine("        if (theDialog == NULL)");
            sb.AppendLine("        {");
            sb.AppendLine("            throw NXException::Create(\"打不开对话框：" + file + "\");");
            sb.AppendLine("        }");
            if (IsCallback(doc, "Initialize")) sb.AppendLine("        theDialog->AddInitializeHandler(make_callback(this, &" + cls + "::initialize_cb));");
            if (IsCallback(doc, "Dialog Shown")) sb.AppendLine("        theDialog->AddDialogShownHandler(make_callback(this, &" + cls + "::dialogShown_cb));");
            if (IsCallback(doc, "Update")) sb.AppendLine("        theDialog->AddUpdateHandler(make_callback(this, &" + cls + "::update_cb));");
            if (IsCallback(doc, "Apply")) sb.AppendLine("        theDialog->AddApplyHandler(make_callback(this, &" + cls + "::apply_cb));");
            if (IsCallback(doc, "OK")) sb.AppendLine("        theDialog->AddOkHandler(make_callback(this, &" + cls + "::ok_cb));");
            if (IsCallback(doc, "Cancel")) sb.AppendLine("        theDialog->AddCancelHandler(make_callback(this, &" + cls + "::cancel_cb));");
            sb.AppendLine("        theDialog->Show();");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("private:");
            sb.AppendLine("    BlockStyler::BlockDialog* theDialog;");
            foreach (DlxBlock b in blocks)
            {
                sb.AppendLine("    BlockStyler::BlockControl* " + b.ApiName + ";   // " + (b.DisplayLabel ?? string.Empty));
            }
            sb.AppendLine();
            sb.AppendLine("    int initialize_cb()");
            sb.AppendLine("    {");
            foreach (DlxBlock b in blocks)
            {
                sb.AppendLine("        " + b.ApiName + " = theDialog->GetBlock(\"" + b.ApiName + "\");");
            }
            sb.AppendLine("        // TODO: 初始化默认值");
            sb.AppendLine("        return 0;");
            sb.AppendLine("    }");
            sb.AppendLine();
            if (IsCallback(doc, "Dialog Shown"))
            {
                sb.AppendLine("    int dialogShown_cb() { /* TODO */ return 0; }");
            }
            if (IsCallback(doc, "Update"))
            {
                sb.AppendLine("    int update_cb(BlockStyler::BlockControl* block) { /* TODO */ return 0; }");
            }
            if (IsCallback(doc, "Apply"))
            {
                sb.AppendLine("    int apply_cb() { /* TODO */ return 0; }");
            }
            if (IsCallback(doc, "OK"))
            {
                sb.AppendLine("    int ok_cb() { /* TODO */ return 0; }");
            }
            if (IsCallback(doc, "Cancel"))
            {
                sb.AppendLine("    int cancel_cb() { /* TODO */ return 0; }");
            }
            sb.AppendLine("};");
            sb.AppendLine();
            sb.AppendLine("extern \"C\" DllExport void ufusr(char* parm, int* returnCode, int rlen)");
            sb.AppendLine("{");
            sb.AppendLine("    try");
            sb.AppendLine("    {");
            sb.AppendLine("        " + cls + " dlg;");
            sb.AppendLine("        dlg.Launch();");
            sb.AppendLine("        *returnCode = 0;");
            sb.AppendLine("    }");
            sb.AppendLine("    catch (const NXException& ex)");
            sb.AppendLine("    {");
            sb.AppendLine("        UI::GetUI()->NXMessageBox()->Show(\"" + cls + "\", NXOpen::NXMessageBox::DialogTypeError, ex.Message());");
            sb.AppendLine("        *returnCode = 1;");
            sb.AppendLine("    }");
            sb.AppendLine("}");
            return sb.ToString();
        }

        /// <summary>按 AutoGenData 里的"Automation Language"决定默认生成哪一种。</summary>
        public static bool PrefersCpp(DlxDocument doc)
        {
            DlxProperty p = doc.AutoGenProperty("Automation Language");
            DlxOption o = p != null ? p.SelectedOption : null;
            return o != null && o.Value == "1";
        }

        private static string UpperFirst(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "Block";
            }
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
    }
}
