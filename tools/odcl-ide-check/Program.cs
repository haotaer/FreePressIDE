using System;
using System.Collections.Generic;
using System.Linq;
using FreePress.Debugger.Core;

namespace OdclIdeCheck
{
    /// <summary>
    /// IDE 侧函数资料与语义检查的回归工具：
    ///   1) 函数库是否装入了 dcl-* / dcl_* 全量条目；
    ///   2) 补全与调用提示是否取得到签名；
    ///   3) 语义分析是否报「未知 OpenDCL 函数」与参数个数错误；
    ///   4) 可变参数（max = -1）与可选参数（min < max）是否既不误报、也仍能抓到真错。
    /// </summary>
    internal static class Program
    {
        private static int _failed;

        private static int Main()
        {
            LispFunctionDatabase db = LispFunctionDatabase.Instance;
            Console.WriteLine("库内函数总数: " + db.Count);

            int odcl = 0;
            foreach (LispBuiltinFunction f in db.All)
            {
                if (LispFunctionDatabase.IsOpenDclName(f.Name))
                {
                    odcl++;
                }
            }
            Console.WriteLine("其中 DCL 条目: " + odcl);

            LispBuiltinFunction show = db.Find("dcl-Form-Show");
            Console.WriteLine("dcl-Form-Show: " + (show == null
                ? "未找到"
                : show.Signature + " | " + show.MinArgs + "~" + show.MaxArgs + " | " + show.ReturnType + " | " + show.DisplayDescription));

            LispBuiltinFunction setText = db.Find("dcl-Control-SetText");
            Console.WriteLine("dcl-Control-SetText: " + (setText == null ? "未找到" : setText.Signature + " | " + setText.MinArgs + "~" + setText.MaxArgs));

            Console.WriteLine("调用提示: " + db.GetCallTip("dcl-Grid-SetCellText").Replace("\r\n", " / "));
            Console.WriteLine("补全 dcl-Grid-Set 命中: " + db.GetCompletionItems("dcl-Grid-Set", 50).Count);
            Console.WriteLine("补全 dcl_form_show 命中: " + db.GetCompletionItems("dcl_form_show", 50).Count);
            var first = db.GetCompletionItems("dcl-Form-Show", 1);
            if (first.Count > 0)
            {
                Console.WriteLine("补全项描述: " + first[0].Description);
            }

            const string code =
                "(defun c:Test ()\n" +
                "  (dcl-Form-Shw \"P/F\")\n" +
                "  (dcl-Control-SetText \"P/F/tile\" \"x\" 1 2)\n" +
                "  (dcl-Form-Show \"P/F\" 10 20)\n" +
                "  (dcl-Grid-SetCellText \"P/F/g\" 0 0 \"a\")\n" +
                "  (princ)\n" +
                ")";

            LispAnalysisResult result = LispAnalyzer.Analyze(code, null, true);
            Console.WriteLine("语义诊断:");
            foreach (LispDiagnostic d in result.Diagnostics)
            {
                Console.WriteLine("  [" + d.Code + "] " + d.Message);
                if (!string.IsNullOrEmpty(d.Suggestion))
                {
                    Console.WriteLine("        建议: " + d.Suggestion);
                }
            }

            bool okName = HasCode(result, "LSP104");
            bool okArity = HasCode(result, "LSP101");

            Console.WriteLine();
            Console.WriteLine("=== 参数个数推导（可变参数 max=-1 / 可选参数 min<max）===");
            // AutoLISP 内置：0..n、1..n、固定可选
            CheckArity("list", 0, -1);
            CheckArity("strcat", 0, -1);
            CheckArity("princ", 0, 2);
            CheckArity("if", 2, 3);
            CheckArity("setq", 2, -1);
            CheckArity("substr", 2, 3);
            CheckArity("mapcar", 2, -1);
            CheckArity("-", 1, -1);
            // OpenDCL：可选坐标 / 固定 2 个
            CheckArity("dcl-Form-Show", 1, 3);
            CheckArity("dcl-Control-SetText", 2, 2);

            Console.WriteLine();
            Console.WriteLine("=== 可变 / 可选参数的调用检查 ===");
            // 这些都合法：不能报参数个数错误
            ExpectNoArity("(list 1 2 3 4 5 6)",
                "(defun t1 () (list 1 2 3 4 5 6))");
            ExpectNoArity("(strcat \"a\" \"b\" \"c\")",
                "(defun t2 () (strcat \"a\" \"b\" \"c\"))");
            ExpectNoArity("(princ) / (princ \"x\" \"f\")",
                "(defun t3 () (princ) (princ \"x\" \"f\"))");
            ExpectNoArity("(if a b)",
                "(defun t4 (a b) (if a b))");
            ExpectNoArity("(setq a 1 b 2 c 3)",
                "(defun t5 () (setq a 1 b 2 c 3))");
            ExpectNoArity("(mapcar '1+ l1 l2)",
                "(defun t6 (l1 l2) (mapcar '1+ l1 l2))");
            ExpectNoArity("(substr s 2)",
                "(defun t7 (s) (substr s 2))");
            ExpectNoArity("(dcl-Form-Show \"P/F\")",
                "(defun t8 () (dcl-Form-Show \"P/F\"))");

            // 这些确实少/多了参数：必须报出来
            ExpectArity("(mapcar '1+) 少传列表", "(defun t9 () (mapcar '1+))", "LSP101");
            ExpectArity("(princ 1 2 3) 多传", "(defun t10 () (princ 1 2 3))", "LSP101");
            ExpectArity("(if a) 缺 then", "(defun t11 (a) (if a))", "LSP030", "LSP101");
            ExpectArity("(dcl-Form-Show a b c d) 多传", "(defun t12 (a b c d) (dcl-Form-Show a b c d))", "LSP101");

            Console.WriteLine();
            Console.WriteLine("=== 用户函数：defun 形参 vs 局部变量 ===");
            // (a b / c d)：只有 a、b 是形参，c、d 是局部变量
            ExpectArity("(g 1 2 3) 多传（局部变量不算形参）",
                "(defun g (a b / c d) (setq c 1 d 2))\n(defun t13 () (g 1 2 3))", "LSP102");
            ExpectArity("(g 1) 少传",
                "(defun g (a b / c d) (setq c 1 d 2))\n(defun t14 () (g 1))", "LSP103");
            ExpectNoArity("(g 1 2) 正常",
                "(defun g (a b / c d) (setq c 1 d 2))\n(defun t15 () (g 1 2))");

            Console.WriteLine();
            Console.WriteLine("=== AutoCAD 系统变量（补全专用，不进函数字典）===");
            IList<string> sv = db.GetSystemVariableCompletions("CLA", 10);
            Console.WriteLine("  补全 CLA 命中: " + string.Join(", ", new List<string>(sv).ToArray()));
            Check(sv.Contains("CLAYER"), "补全能找到 CLAYER");
            Check(db.IsSystemVariable("OSMODE"), "OSMODE 识别为系统变量");
            Check(!db.IsSystemVariable("princ"), "princ 不应识别为系统变量");
            Check(db.Find("CLAYER") == null, "系统变量没混进函数字典（(clayer) 仍按未知函数处理）");
            Check(db.Find("princ") != null, "函数字典本身完好");

            Console.WriteLine();
            Console.WriteLine("=== 反应器函数名（修正笔误后）===");
            Check(db.Find("vlr-reaction-names") != null, "vlr-reaction-names 已入库");
            Check(db.Find("vlr-reaction-name") == null, "旧错名 vlr-reaction-name 已清除");
            Check(db.Find("vlr-document") != null, "vlr-document 已补入");

            Console.WriteLine();
            Console.WriteLine("=== DCL 属性/取值关键字（@lisp 扩展 MIT 数据）===");
            Console.WriteLine("  DclKeyCatalog 条数: " + DclKeyCatalog.Count);
            Check(DclKeyCatalog.Count >= 100, "DCL 关键字表已装入");
            Check(DclKeyCatalog.Completions("edit_", 20).Contains("edit_width"), "补全能找到 edit_width");
            Check(DclKeyCatalog.Completions("is_", 20).Contains("is_default"), "补全能找到 is_default");

            Console.WriteLine();
            Console.WriteLine("=== 反应器事件标识（@lisp 扩展 MIT 数据）===");
            Console.WriteLine("  VlrEventCatalog 事件数: " + VlrEventCatalog.Count);
            Check(VlrEventCatalog.Count >= 120, "事件表已装入");
            Check(VlrEventCatalog.Completions(":vlr-mod", 20).Contains(":vlr-modified"), "补全能找到 :vlr-modified");
            Check(VlrEventCatalog.Completions(":prog", 20).Contains(":prog-id"), "补全能找到 :prog-id");
            Check(VlrEventCatalog.IsEventId(":VLR-CommandEnded"), "事件名大小写不敏感");
            Check(!VlrEventCatalog.IsEventId(":vlr-nosuchevent"), "乱写的事件名不认");

            Console.WriteLine();
            Console.WriteLine("=== 补入的 4 个反应器/ActiveX 函数 ===");
            Check(db.Find("vlr-pers-dictname") != null, "vlr-pers-dictname 已入库");
            Check(db.Find("vlr-pers-activate") != null, "vlr-pers-activate 已入库");
            Check(db.Find("vlax-queueexpr") != null, "vlax-queueexpr 已入库");
            Check(db.Find("vlax-reg-app") != null, "vlax-reg-app 已入库");
            ExpectNoArity("(vlr-pers-dictname) 零参数合法", "(vlr-pers-dictname)");
            ExpectNoArity("(vlr-pers-activate r) 合法", "(vlr-pers-activate r)");

            Console.WriteLine();
            Console.WriteLine("=== 新增语义规则（LSP110-114）===");
            ExpectArity("形参未使用 → LSP110", "(defun f (a b / c) (setq c a) (princ c))", "LSP110");
            ExpectArity("常量条件 → LSP111", "(defun f () (if t (princ 1) (princ 2)))", "LSP111");
            ExpectArity("两分支相同 → LSP112", "(defun f (a) (if a (princ 1) (princ 1)))", "LSP112");
            ExpectArity("自比较 → LSP113", "(defun f (a) (if (= a a) 1 2))", "LSP113");
            ExpectArity("循环里 strcat 累积 → LSP114",
                "(defun f (lst / s) (setq s \"\") (while lst (setq s (strcat s (car lst))) (setq lst (cdr lst))) s)",
                "LSP114");
            ExpectNoCode("正常 if 不误报", "(defun f (a) (if (> a 0) (princ a) (princ 0)))", "LSP111", "LSP112");
            ExpectNoCode("不同变量比较不误报", "(defun f (a b) (if (= a b) 1 2))", "LSP113");
            ExpectNoCode("形参都用上不误报", "(defun f (a b) (princ a) (princ b))", "LSP110");
            ExpectNoCode("正常累加不误报", "(defun f (lst / s) (setq s 0) (while lst (setq s (+ s (car lst))) (setq lst (cdr lst))) s)",
                "LSP114");
            ExpectNoCode("(while t ... (exit)) 不当问题", "(defun f () (while t (if (null (getstring)) (exit))))", "LSP111");

            Console.WriteLine();
            Console.WriteLine("=== 残缺代码不能把分析器打崩 ===");
            ExpectNoThrow("缺最外层右括号", "(defun Free_IsAbsPath (p /\n  (and (= (type p) 'STR)\n       (> (strlen p) 2)\n       (or (wcmatch p \"[A-Za-z]:*\") (wcmatch p \"\\\\\\\\*\")))");
            ExpectNoThrow("只有一个 (", "(");
            ExpectNoThrow("if 无参数", "(if)");
            ExpectNoThrow("空文档", "");

            Console.WriteLine();
            Console.WriteLine("=== 缺右括号必须报语法错 ===");
            LispCheckResult broken = LispFileInspector.CheckText("(defun Free_IsAbsPath (p /\n  (and (= (type p) 'STR)\n       (> (strlen p) 2)", false);
            string codes = string.Join(",", broken.Diagnostics.Select(d => d.Code).Distinct().ToArray());
            Console.WriteLine("  LispFileInspector 诊断码: " + (codes.Length == 0 ? "（空）" : codes));
            Check(broken.Diagnostics.Count > 0, "缺括号产生了诊断");
            ExpectArity("缺括号能定位到括号（LSP003）", "(defun f (a) (princ a)", "LSP003");

            Console.WriteLine();
            Console.WriteLine("=== FDCL 扩展函数表（fdcl:* / fdcl-*）===");
            int fdcl = 0;
            foreach (LispBuiltinFunction f in db.All)
            {
                if (LispFunctionDatabase.IsFdclName(f.Name)) fdcl++;
            }
            Console.WriteLine("其中 FDCL 条目: " + fdcl);
            Check(fdcl == 182, "FDCL 函数表 182 条已装入");
            Check(db.Find("fdcl:cad-info") != null, "fdcl:cad-info 已入库");
            Check(db.Find("fdcl:ui-show") != null, "fdcl:ui-show 已入库");
            Check(db.Find("fdcl:cad-layer-state") != null, "fdcl:cad-layer-state 已入库");
            Check(db.Find("fdcl:cad-extents") != null, "fdcl:cad-extents 已入库");
            Check(db.Find("fdcl-Form-BindKey") != null, "fdcl-Form-BindKey 已入库");
            Check(db.GetCompletionItems("fdcl:ui-", 100).Count >= 30, "补全 fdcl:ui- 命中 >=30");
            Check(db.GetCompletionItems("fdcl:cad-", 200).Count >= 80, "补全 fdcl:cad- 命中 >=80");
            string fdclTip = db.GetCallTip("fdcl:cad-add-line");
            Check(fdclTip.Contains("fdcl:cad-add-line"), "调用提示带 fdcl 签名");
            Check(db.SuggestFdcl("fdcl:ui-shw", 3).Contains("fdcl:ui-show"), "拼写建议 fdcl:ui-shw → fdcl:ui-show");
            Check(db.SuggestFdcl("fdcl_ui_show", 3).Contains("fdcl:ui-show"), "拼写建议 fdcl_ui_show → fdcl:ui-show");
            CheckArity("fdcl:ui-show", 1, 1);
            CheckArity("fdcl:ui-add", 8, -1);
            CheckArity("fdcl:ui-grid", 4, 4);
            CheckArity("fdcl:ui-spec", 2, 2);
            CheckArity("fdcl:ui-batch", 2, 2);
            CheckArity("fdcl:ui-tree", 3, 3);
            CheckArity("fdcl:ui-key", 3, -1);
            CheckArity("fdcl:control-setvalue", 1, 2);
            CheckArity("fdcl:cad-layer-state", 2, 2);
            CheckArity("fdcl:cad-extents", 0, 0);
            CheckArity("fdcl:cad-find", 0, -1);
            LispAnalysisResult fdclUnknown = LispAnalyzer.Analyze("(defun f () (fdcl:ui-shw \"x\"))", null, true);
            bool hasLsp107 = false;
            foreach (LispDiagnostic d in fdclUnknown.Diagnostics)
            {
                if (d.Code == "LSP107" && (d.Suggestion ?? string.Empty).Contains("fdcl:ui-show")) hasLsp107 = true;
            }
            Check(hasLsp107, "未知 fdcl 函数报 LSP107 并给出 fdcl:ui-show 建议");
            ExpectArity("(fdcl:ui-show) 少传", "(defun f () (fdcl:ui-show))", "LSP101");
            ExpectNoArity("(fdcl:ui-grid dlg \"g\" cols rows) 合法",
                "(defun f (dlg cols rows) (fdcl:ui-grid dlg \"g\" cols rows))");
            ExpectNoArity("(fdcl:cad-add-line 0 0 10 10) 合法",
                "(defun f () (fdcl:cad-add-line 0 0 10 10))");
            ExpectNoArity("(fdcl:ui-add dlg \"button\" \"ok\" 1 2 3 4 \"OK\" \"k=v\") 合法",
                "(defun f (dlg) (fdcl:ui-add dlg \"button\" \"ok\" 1 2 3 4 \"OK\" \"k=v\"))");

            bool ok = okName && okArity && _failed == 0;
            Console.WriteLine();
            Console.WriteLine(ok ? "RESULT: PASS" : ("RESULT: FAIL（" + _failed + " 项）"));
            return ok ? 0 : 1;
        }

        private static void Check(bool ok, string label)
        {
            if (!ok) _failed++;
            Console.WriteLine("  " + (ok ? "PASS" : "FAIL") + "  " + label);
        }

        private static void CheckArity(string name, int min, int max)
        {
            LispBuiltinFunction f = LispFunctionDatabase.Instance.Find(name);
            string actual = f == null ? "未找到" : f.MinArgs + "~" + f.MaxArgs;
            bool ok = f != null && f.MinArgs == min && f.MaxArgs == max;
            if (!ok) _failed++;
            Console.WriteLine(string.Format("  {0,-24} 期望 {1,3}~{2,-3} 实际 {3,-10} {4}",
                name, min, max, actual, ok ? "PASS" : "FAIL"));
        }

        private static void ExpectNoArity(string label, string code)
        {
            LispAnalysisResult r = LispAnalyzer.Analyze(code, null, false);
            bool bad = HasCode(r, "LSP101") || HasCode(r, "LSP102");
            if (bad) _failed++;
            Console.WriteLine(string.Format("  {0,-42} {1}", label, bad ? "FAIL（不应报参数错）" : "PASS"));
            if (bad) Dump(r);
        }

        private static void ExpectArity(string label, string code, params string[] codeNames)
        {
            LispAnalysisResult r = LispAnalyzer.Analyze(code, null, false);
            string hit = null;
            foreach (string c in codeNames)
            {
                if (HasCode(r, c)) { hit = c; break; }
            }
            bool ok = hit != null;
            if (!ok) _failed++;
            Console.WriteLine(string.Format("  {0,-42} {1}", label,
                ok ? ("PASS（" + hit + "）") : ("FAIL（未报 " + string.Join("/", codeNames) + "）")));
            if (!ok) Dump(r);
        }

        private static void ExpectNoCode(string label, string code, params string[] codeNames)
        {
            LispAnalysisResult r = LispAnalyzer.Analyze(code, null, false);
            string hit = null;
            foreach (string c in codeNames)
            {
                if (HasCode(r, c)) { hit = c; break; }
            }
            if (hit != null) _failed++;
            Console.WriteLine(string.Format("  {0,-42} {1}", label,
                hit == null ? "PASS" : ("FAIL（误报 " + hit + "）")));
            if (hit != null) Dump(r);
        }

        private static void ExpectNoThrow(string label, string code)
        {
            try
            {
                LispAnalyzer.Analyze(code, null, false);
                Console.WriteLine(string.Format("  {0,-42} PASS", label));
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine(string.Format("  {0,-42} FAIL（{1}: {2}）", label, ex.GetType().Name, ex.Message));
            }
        }

        private static void Dump(LispAnalysisResult r)
        {
            foreach (LispDiagnostic d in r.Diagnostics)
            {
                Console.WriteLine("        [" + d.Code + "] " + d.Message);
            }
        }

        private static bool HasCode(LispAnalysisResult result, string code)
        {
            foreach (LispDiagnostic d in result.Diagnostics)
            {
                if (string.Equals(d.Code, code, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }
    }
}

