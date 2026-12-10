using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Controls;
// 平台命名空间（Autodesk.AutoCAD / ZwSoft.ZwCAD / Gssoft.Gscad）由 PlatformUsings.cs 统一映射。

namespace FreePressIde.Fdcl.AutoCAD
{
    /// <summary>
    /// 暴露给 AutoLISP 的原语（fdcl:*）。
    ///
    /// 这是整个兼容层唯一真正“注册”的地方：AutoCAD 在 NETLOAD 时扫描本程序集里
    /// 所有 [LispFunction] 标记的公开静态方法，把它们挂进 AutoLISP 符号表。
    /// 没有这个标记 → (type 'dcl-Form-Show) 永远是 nil，这就是原来“加载后没反应”的根因。
    ///
    /// 老 ODCL 的 dcl-* 函数名由 FdclDclApi 直接注册成 LispFunction（支持变参），
    /// Proj/Form、Proj/Form/Tile 裸符号在 Project-Load 成功后由 Document.SetLispSymbol 同步绑定。
    /// </summary>
    public static class FdclLispApi
    {
        /// <summary>
        /// 把 Proj/Form、Proj/Form/Tile 符号绑定成它们自己的名字字符串。
        /// 老代码写 (dcl-Form-Show InitForm/Initodcl)，AutoLISP 会先把裸符号求值成 nil，
        /// 所以必须在 Project-Load 返回之前同步 set（不能靠 SendStringToExecute 排队）。
        /// </summary>
        internal static void BindSymbols(FdclProjectInfo info)
        {
            if (info == null || info.Symbols == null || info.Symbols.Count == 0) return;
            try
            {
                Document doc = AcApp.DocumentManager.MdiActiveDocument;
                if (doc == null) return;

                int bound = 0;
                foreach (string name in info.Symbols)
                {
                    if (string.IsNullOrEmpty(name)) continue;
                    try
                    {
                        if (doc.GetLispSymbol(name) == null)
                        {
                            doc.SetLispSymbol(name, name);
                            bound++;
                        }
                    }
                    catch { }
                }
                FdclSession.Log("符号绑定：" + info.Key + " 新增 " + bound + " / 共 " + info.Symbols.Count);
            }
            catch (System.Exception ex)
            {
                FdclSession.Log("符号绑定失败：" + ex.Message);
            }
        }

        // ================= 项目 =================

        [LispFunction("fdcl:project-load")]
        public static ResultBuffer ProjectLoad(ResultBuffer args)
        {
            return Guard("fdcl:project-load", delegate
            {
                string path = Lisp.Text(args, 0);
                string key = Lisp.Text(args, 1);
                bool reload = Lisp.Bool(args, 2, true);

                string error;
                FdclProjectInfo info = FdclSession.LoadProject(path, key, reload, out error);
                if (info == null)
                {
                    // 原版 Project::Load 失败 → DisplayAlert(IDS_PROJECTLOADFAILURE)，而不是命令行中文
                    OdclError.ReportProjectLoadFailure(path);
                    FdclSession.Log("project-load 失败 " + path + "：" + error);
                    return Lisp.ToNil();
                }

                // 关键：把 "Proj/Form"、"Proj/Form/Tile" 绑成字符串，
                // 让 (dcl-Form-Show InitForm/Initodcl) 这种老写法能直接跑。
                BindSymbols(info);
                return Lisp.ToStr(info.Key);
            });
        }

        /// <summary>
        /// 内嵌 FDCL：LSP 里带 base64 的 FDB1 数据，不需要单独分发 .fdb。
        ///   (fdcl:embed-load base64 "key" "Form" ["password"])
        /// 返回 key（加载成功但没指定 Form）或 T；失败 nil。
        /// </summary>
        private static readonly object EmbedCacheLock = new object();
        private static readonly System.Collections.Generic.Dictionary<string, string> EmbedCache =
            new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        [LispFunction("fdcl:embed-load")]
        public static ResultBuffer EmbedLoad(ResultBuffer args)
        {
            return Guard("fdcl:embed-load", delegate
            {
                string base64 = Lisp.Text(args, 0);
                string key = Lisp.Text(args, 1);
                string form = Lisp.Text(args, 2);
                string password = Lisp.Text(args, 3);
                if (string.IsNullOrEmpty(base64))
                {
                    FdclSession.Log("embed-load：base64 数据为空");
                    return Lisp.ToNil();
                }
                byte[] bytes;
                try { bytes = Convert.FromBase64String(base64); }
                catch (FormatException)
                {
                    FdclSession.Log("embed-load：base64 数据损坏");
                    return Lisp.ToNil();
                }

                string json;
                string why;
                if (!FdclBinary.TryRead(bytes, password, out json, out why))
                {
                    FdclSession.Log("embed-load：解码失败 " + why);
                    return Lisp.ToNil();
                }

                string path;
                bool reused;
                path = ResolveEmbedFile(bytes, key, out reused);
                FdclSession.Log((reused ? "embed-load：复用缓存 " : "embed-load：写入临时文件 ") + path);

                string error;
                FdclProjectInfo info = FdclSession.LoadProject(path, key, true, out error);
                if (info == null)
                {
                    FdclSession.Log("embed-load：加载失败 " + error);
                    return Lisp.ToNil();
                }
                BindSymbols(info);
                if (string.IsNullOrEmpty(form))
                {
                    return Lisp.ToStr(info.Key);
                }
                string formPath = form.IndexOf('/') >= 0 ? form : info.Key + "/" + form;
                FdclFormHost host = FdclSession.ShowForm(formPath, out error);
                if (host == null)
                {
                    FdclSession.Log("embed-load：form-show 失败 " + formPath + "：" + error);
                    return Lisp.ToNil();
                }
                return Lisp.ToT();
            });
        }

        /// <summary>
        /// 把内嵌 FDB1 落到进程临时目录；同一进程里相同数据+key 只写一次，
        /// 重复 (fdcl:embed-load ...) 直接复用已有文件，返回 reused=true。
        /// </summary>
        public static string ResolveEmbedFile(byte[] bytes, string key, out bool reused)
        {
            reused = false;
            if (bytes == null || bytes.Length == 0) return string.Empty;
            string dir = Path.Combine(Path.GetTempPath(), "FreePress", "fdcl-embed");
            Directory.CreateDirectory(dir);
            string hash;
            using (SHA256 sha = SHA256.Create())
            {
                hash = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", string.Empty).Substring(0, 16);
            }
            string cacheKey = (string.IsNullOrEmpty(key) ? "embed" : SanitizeFileName(key)) + "-" + hash;
            lock (EmbedCacheLock)
            {
                string cached;
                if (EmbedCache.TryGetValue(cacheKey, out cached) && File.Exists(cached))
                {
                    reused = true;
                    return cached;
                }
                string path = Path.Combine(dir, cacheKey + ".fdb");
                File.WriteAllBytes(path, bytes);
                EmbedCache[cacheKey] = path;
                return path;
            }
        }

        private static string SanitizeFileName(string name)
        {
            foreach (char c in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(c, '_');
            }
            return name;
        }

        [LispFunction("fdcl:project-symbols")]        public static ResultBuffer ProjectSymbols(ResultBuffer args)
        {
            return Guard("fdcl:project-symbols", delegate
            {
                FdclProjectInfo info = FdclSession.FindProject(Lisp.Text(args, 0));
                if (info == null) return Lisp.ToStrList(new string[0]);
                return Lisp.ToStrList(info.Symbols);
            });
        }

        [LispFunction("fdcl:project-unload")]
        public static ResultBuffer ProjectUnload(ResultBuffer args)
        {
            return Guard("fdcl:project-unload", delegate
            {
                string key = Lisp.Text(args, 0);
                return FdclSession.UnloadProject(key) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:project-list")]
        public static ResultBuffer ProjectList(ResultBuffer args)
        {
            return Guard("fdcl:project-list", delegate
            {
                var lines = new List<string>();
                foreach (FdclProjectInfo info in FdclSession.LoadedProjects)
                {
                    lines.Add(string.Format("{0}|{1}|{2}|{3}",
                        info.Key, info.Doc.Dialogs.Count, info.Format, info.LoadedPath));
                }
                return Lisp.ToStrList(lines);
            });
        }

        // ================= 回调异常 =================
        //
        // 这些原语给 bootstrap 的 fdcl:_ev / fdcl:_evbtn 用，也可以被用户脚本直接调：
        //   (fdcl:report-error "c:P/Form/Btn1#OnClicked" "no function definition: FOO")
        //   (fdcl:callback-enabled "处理函数名")   → T / nil（连续失败过多会被停用）
        //   (fdcl:last-error)                      → 最近一条错误文本 / nil
        //   (fdcl:error-count ["处理函数名"])       → 次数
        //   (fdcl:error-report)                    → 多行摘要（FDCLINFO 也用它）
        //   (fdcl:clear-errors)                    → 清账本并恢复所有被停用的回调

        [LispFunction("fdcl:report-error")]
        public static ResultBuffer ReportError(ResultBuffer args)
        {
            return Guard("fdcl:report-error", delegate
            {
                string handler = Lisp.Text(args, 0);
                string message = Lisp.Text(args, 1);
                string form = Lisp.Text(args, 2);

                if (string.IsNullOrEmpty(message))
                {
                    message = "(无错误消息)";
                }

                // 记一条账，返回值告诉 LISP 侧还能不能继续调用这个处理函数。
                bool stillEnabled = FdclErrorLog.Record(handler, message, form);

                // 用户自定义错误钩子：*fdcl-error-handler* 绑定一个函数，接收 (处理函数 消息)。
                // 它的异常同样不能冒出去，所以整段包在 fdcl:_safe-call 里（bootstrap 里实现）。
                if (!string.IsNullOrEmpty(handler))
                {
                    Lisp.Write("[Fdcl] 回调出错：" + handler + " —— " + message);
                }

                return stillEnabled ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:callback-enabled")]
        public static ResultBuffer CallbackEnabled(ResultBuffer args)
        {
            return Guard("fdcl:callback-enabled", delegate
            {
                string handler = Lisp.Text(args, 0);
                return FdclErrorLog.IsEnabled(handler) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:note-callback-ok")]
        public static ResultBuffer NoteCallbackOk(ResultBuffer args)
        {
            return Guard("fdcl:note-callback-ok", delegate
            {
                FdclErrorLog.NoteSuccess(Lisp.Text(args, 0));
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:last-error")]
        public static ResultBuffer LastError(ResultBuffer args)
        {
            return Guard("fdcl:last-error", delegate
            {
                FdclErrorLog.Entry entry = FdclErrorLog.Last;
                return entry == null ? Lisp.ToNil() : Lisp.ToStr(entry.ToString());
            });
        }

        [LispFunction("fdcl:error-count")]
        public static ResultBuffer ErrorCount(ResultBuffer args)
        {
            return Guard("fdcl:error-count", delegate
            {
                return Lisp.ToInt(FdclErrorLog.CountOf(Lisp.Text(args, 0)));
            });
        }

        [LispFunction("fdcl:error-report")]
        public static ResultBuffer ErrorReport(ResultBuffer args)
        {
            return Guard("fdcl:error-report", delegate
            {
                return Lisp.ToStr(FdclErrorLog.Describe());
            });
        }

        [LispFunction("fdcl:clear-errors")]
        public static ResultBuffer ClearErrors(ResultBuffer args)
        {
            return Guard("fdcl:clear-errors", delegate
            {
                FdclErrorLog.Clear();
                return Lisp.ToT();
            });
        }

        // ================= 表单 =================

        [LispFunction("fdcl:form-show")]
        public static ResultBuffer FormShow(ResultBuffer args)
        {
            return Guard("fdcl:form-show", delegate
            {
                string path = Lisp.Text(args, 0);
                string error;
                FdclFormHost host = FdclSession.ShowForm(path, out error);
                if (host == null)
                {
                    // 原版 Form::Show 在 ActivateDclForm 失败时只返回 nil，不打印任何消息
                    FdclSession.Log("form-show 失败 " + path + "：" + error);
                    return Lisp.ToNil();
                }
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:form-close")]
        public static ResultBuffer FormClose(ResultBuffer args)
        {
            return Guard("fdcl:form-close", delegate
            {
                string path = Lisp.Text(args, 0);
                string reason = Lisp.Text(args, 1, "close");
                FdclFormHost host = FdclSession.FindForm(path);
                if (host == null) return Lisp.ToNil();
                host.Close(reason);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:form-hide")]
        public static ResultBuffer FormHide(ResultBuffer args)
        {
            return Guard("fdcl:form-hide", delegate
            {
                FdclFormHost host = FdclSession.FindForm(Lisp.Text(args, 0));
                if (host == null) return Lisp.ToNil();
                host.Hide();
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:form-active")]
        public static ResultBuffer FormActive(ResultBuffer args)
        {
            return Guard("fdcl:form-active", delegate
            {
                FdclFormHost host = FdclSession.FindForm(Lisp.Text(args, 0));
                return host != null && host.IsAlive ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:form-title")]
        public static ResultBuffer FormTitle(ResultBuffer args)
        {
            return Guard("fdcl:form-title", delegate
            {
                FdclFormHost host = FdclSession.FindForm(Lisp.Text(args, 0));
                if (host == null || host.Window == null) return Lisp.ToNil();
                string title = Lisp.Text(args, 1);
                if (title != null) host.Window.Title = title;
                return Lisp.ToStr(host.Window.Title);
            });
        }

        [LispFunction("fdcl:form-list")]
        public static ResultBuffer FormList(ResultBuffer args)
        {
            return Guard("fdcl:form-list", delegate
            {
                var lines = new List<string>();
                foreach (FdclFormHost host in FdclSession.OpenForms)
                    lines.Add(host.FullPath + "|" + (host.IsAlive ? "1" : "0"));
                return Lisp.ToStrList(lines);
            });
        }

        // ================= 控件通用 =================

        [LispFunction("fdcl:control-getvalue")]
        public static ResultBuffer ControlGetValue(ResultBuffer args)
        {
            return Guard("fdcl:control-getvalue", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                host.SyncValue(tile);
                return Lisp.ToValue(host.ReadValue(tile));
            });
        }

        [LispFunction("fdcl:control-setvalue")]
        public static ResultBuffer ControlSetValue(ResultBuffer args)
        {
            return Guard("fdcl:control-setvalue", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));

                TypedValue[] values = Lisp.Arr(args);
                object value = values.Length > 1 ? values[1].Value : null;
                host.WriteValue(tile, value);
                return Lisp.ToValue(host.ReadValue(tile));
            });
        }

        [LispFunction("fdcl:control-gettext")]
        public static ResultBuffer ControlGetText(ResultBuffer args)
        {
            return Guard("fdcl:control-gettext", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                object value = host.ReadValue(tile);
                return Lisp.ToStr(value == null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture));
            });
        }

        [LispFunction("fdcl:control-settext")]
        public static ResultBuffer ControlSetText(ResultBuffer args)
        {
            return Guard("fdcl:control-settext", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                host.WriteValue(tile, Lisp.Text(args, 1, string.Empty));
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:control-backcolor")]
        public static ResultBuffer ControlBackColor(ResultBuffer args)
        {
            return Guard("fdcl:control-backcolor", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                host.SetBackColor(tile, Lisp.Text(args, 1));
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:control-enable")]
        public static ResultBuffer ControlEnable(ResultBuffer args)
        {
            return Guard("fdcl:control-enable", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                bool enabled = args == null ? true : Lisp.Bool(args, 1, true);
                host.SetEnabled(tile, enabled);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:control-visible")]
        public static ResultBuffer ControlVisible(ResultBuffer args)
        {
            return Guard("fdcl:control-visible", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                bool visible = args == null ? true : Lisp.Bool(args, 1, true);
                host.SetVisible(tile, visible);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:control-focus")]
        public static ResultBuffer ControlFocus(ResultBuffer args)
        {
            return Guard("fdcl:control-focus", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Missing(Lisp.Text(args, 0), CallerName(args, 1));
                host.SetFocus(tile);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:control-enabled-p")]
        public static ResultBuffer ControlEnabledP(ResultBuffer args)
        {
            return Guard("fdcl:control-enabled-p", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Lisp.ToNil();
                return host.IsTileEnabled(tile) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:control-visible-p")]
        public static ResultBuffer ControlVisibleP(ResultBuffer args)
        {
            return Guard("fdcl:control-visible-p", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                if (host == null || tile == null) return Lisp.ToNil();
                return host.IsTileVisible(tile) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:control-exists-p")]
        public static ResultBuffer ControlExistsP(ResultBuffer args)
        {
            return Guard("fdcl:control-exists-p", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                return host != null && tile != null ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        // ================= 下拉框 =================

        [LispFunction("fdcl:combo-addstring")]
        public static ResultBuffer ComboAddString(ResultBuffer args)
        {
            return Guard("fdcl:combo-addstring", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) return Lisp.ToNil();
                int index = combo.Items.Add(Lisp.Text(args, 1, string.Empty));
                return Lisp.ToInt(index);
            });
        }

        [LispFunction("fdcl:combo-insertstring")]
        public static ResultBuffer ComboInsertString(ResultBuffer args)
        {
            return Guard("fdcl:combo-insertstring", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) return Lisp.ToNil();
                string text = Lisp.Text(args, 1, string.Empty);
                int index = Lisp.Int(args, 2, combo.Items.Count);
                if (index < 0) index = 0;
                if (index > combo.Items.Count) index = combo.Items.Count;
                combo.Items.Insert(index, text);
                return Lisp.ToInt(index);
            });
        }

        [LispFunction("fdcl:combo-clear")]
        public static ResultBuffer ComboClear(ResultBuffer args)
        {
            return Guard("fdcl:combo-clear", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) return Lisp.ToNil();
                combo.Items.Clear();
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:combo-findstring")]
        public static ResultBuffer ComboFindString(ResultBuffer args)
        {
            return Guard("fdcl:combo-findstring", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) { Missing(Lisp.Text(args, 0), FindCallerName(args)); return Lisp.ToInt(-1); }
                string text = Lisp.Text(args, 1, string.Empty);
                for (int i = 0; i < combo.Items.Count; i++)
                {
                    if (string.Equals(Convert.ToString(combo.Items[i]), text, StringComparison.OrdinalIgnoreCase))
                        return Lisp.ToInt(i);
                }
                return Lisp.ToInt(-1);
            });
        }

        [LispFunction("fdcl:combo-getcursel")]
        public static ResultBuffer ComboGetCurSel(ResultBuffer args)
        {
            return Guard("fdcl:combo-getcursel", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                return Lisp.ToInt(combo == null ? -1 : combo.SelectedIndex);
            });
        }

        [LispFunction("fdcl:combo-setcursel")]
        public static ResultBuffer ComboSetCurSel(ResultBuffer args)
        {
            return Guard("fdcl:combo-setcursel", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) return Lisp.ToNil();
                int index = Lisp.Int(args, 1, -1);
                if (index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                return Lisp.ToInt(combo.SelectedIndex);
            });
        }

        [LispFunction("fdcl:combo-getebtext")]
        public static ResultBuffer ComboGetEBText(ResultBuffer args)
        {
            return Guard("fdcl:combo-getebtext", delegate
            {
                ComboBox combo = Combo(Lisp.Text(args, 0));
                if (combo == null) { Missing(Lisp.Text(args, 0), FindCallerName(args)); return Lisp.ToStr(string.Empty); }
                return Lisp.ToStr(combo.Text ?? string.Empty);
            });
        }

        // ================= 列表框 =================

        [LispFunction("fdcl:list-add")]
        public static ResultBuffer ListAdd(ResultBuffer args)
        {
            return Guard("fdcl:list-add", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                if (list == null) return Lisp.ToNil();
                string[] items = Lisp.StringList(args, 1);
                foreach (string item in items) list.Items.Add(item);
                return Lisp.ToInt(list.Items.Count);
            });
        }

        [LispFunction("fdcl:list-addstring")]
        public static ResultBuffer ListAddString(ResultBuffer args)
        {
            return Guard("fdcl:list-addstring", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                if (list == null) return Lisp.ToNil();
                int index = list.Items.Add(Lisp.Text(args, 1, string.Empty));
                return Lisp.ToInt(index);
            });
        }

        [LispFunction("fdcl:list-clear")]
        public static ResultBuffer ListClear(ResultBuffer args)
        {
            return Guard("fdcl:list-clear", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                if (list == null) return Lisp.ToNil();
                list.Items.Clear();
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:list-setcursel")]
        public static ResultBuffer ListSetCurSel(ResultBuffer args)
        {
            return Guard("fdcl:list-setcursel", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                if (list == null) return Lisp.ToNil();
                int index = Lisp.Int(args, 1, -1);
                if (index >= 0 && index < list.Items.Count) list.SelectedIndex = index;
                return Lisp.ToInt(list.SelectedIndex);
            });
        }

        [LispFunction("fdcl:list-getcursel")]
        public static ResultBuffer ListGetCurSel(ResultBuffer args)
        {
            return Guard("fdcl:list-getcursel", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                return Lisp.ToInt(list == null ? -1 : list.SelectedIndex);
            });
        }

        [LispFunction("fdcl:list-getcount")]
        public static ResultBuffer ListGetCount(ResultBuffer args)
        {
            return Guard("fdcl:list-getcount", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                return Lisp.ToInt(list == null ? 0 : list.Items.Count);
            });
        }

        [LispFunction("fdcl:list-deletestring")]
        public static ResultBuffer ListDeleteString(ResultBuffer args)
        {
            return Guard("fdcl:list-deletestring", delegate
            {
                ListBox list = List(Lisp.Text(args, 0));
                if (list == null) return Lisp.ToNil();
                int index = Lisp.Int(args, 1, -1);
                if (index >= 0 && index < list.Items.Count) list.Items.RemoveAt(index);
                return Lisp.ToT();
            });
        }

        // ================= 网格 =================

        [LispFunction("fdcl:grid-addrow")]
        public static ResultBuffer GridAddRow(ResultBuffer args)
        {
            return Guard("fdcl:grid-addrow", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));

                int count = Lisp.Int(args, 1, 1);
                if (count < 1) count = 1;
                int last = 0;
                for (int i = 0; i < count; i++) last = host.GridAddRow(tile, grid);
                return Lisp.ToInt(last);
            });
        }

        [LispFunction("fdcl:grid-clear")]
        public static ResultBuffer GridClear(ResultBuffer args)
        {
            return Guard("fdcl:grid-clear", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));
                host.GridClear(tile, grid);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:grid-rowcount")]
        public static ResultBuffer GridRowCount(ResultBuffer args)
        {
            return Guard("fdcl:grid-rowcount", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) { Missing(Lisp.Text(args, 0), FindCallerName(args)); return Lisp.ToInt(0); }
                return Lisp.ToInt(host.GridRowCount(tile, grid));
            });
        }

        [LispFunction("fdcl:grid-getcell")]
        public static ResultBuffer GridGetCell(ResultBuffer args)
        {
            return Guard("fdcl:grid-getcell", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));
                return Lisp.ToStr(host.GridGetCell(tile, grid, Lisp.Int(args, 1, -1), Lisp.Int(args, 2, -1)));
            });
        }

        [LispFunction("fdcl:grid-setcell")]
        public static ResultBuffer GridSetCell(ResultBuffer args)
        {
            return Guard("fdcl:grid-setcell", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));
                host.GridSetCell(tile, grid, Lisp.Int(args, 1, -1), Lisp.Int(args, 2, -1), Lisp.Text(args, 3, string.Empty));
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:grid-getcheck")]
        public static ResultBuffer GridGetCheck(ResultBuffer args)
        {
            return Guard("fdcl:grid-getcheck", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));
                return host.GridGetCheck(tile, grid, Lisp.Int(args, 1, -1), Lisp.Int(args, 2, -1)) ? Lisp.ToT() : Lisp.ToNil();
            });
        }

        [LispFunction("fdcl:grid-setcheck")]
        public static ResultBuffer GridSetCheck(ResultBuffer args)
        {
            return Guard("fdcl:grid-setcheck", delegate
            {
                string tile;
                FdclFormHost host = FdclSession.FindFormAndTile(Lisp.Text(args, 0), out tile);
                DataGrid grid = host != null ? host.Tile(tile) as DataGrid : null;
                if (grid == null) return Missing(Lisp.Text(args, 0), FindCallerName(args));
                host.GridSetCheck(tile, grid, Lisp.Int(args, 1, -1), Lisp.Int(args, 2, -1),
                                  Lisp.Int(args, 3, 0) != 0);
                return Lisp.ToT();
            });
        }

        [LispFunction("fdcl:grid-setstyle")]
        public static ResultBuffer GridSetStyle(ResultBuffer args)
        {
            return Guard("fdcl:grid-setstyle", delegate
            {
                // 单元格样式（字体/颜色/对齐）在 Fdcl 渲染层按需扩展；
                // 这里保证老代码调用不报错。
                return Lisp.ToT();
            });
        }

        // ================= 诊断 =================

        [LispFunction("fdcl:info")]
        public static ResultBuffer Info(ResultBuffer args)
        {
            return Guard("fdcl:info", delegate { return Lisp.ToStr(FdclExtension.BuildInfoText()); });
        }

        [LispFunction("fdcl:selftest")]
        public static ResultBuffer SelfTest(ResultBuffer args)
        {
            return Guard("fdcl:selftest", delegate { return Lisp.ToStr(FdclSelfTest.Run()); });
        }

        [LispFunction("fdcl:probe")]
        public static ResultBuffer Probe(ResultBuffer args)
        {
            return Guard("fdcl:probe", delegate
            {
                var builder = new StringBuilder();
                TypedValue[] values = Lisp.Arr(args);
                for (int i = 0; i < values.Length; i++)
                {
                    builder.Append("arg").Append(i)
                           .Append(": code=").Append(values[i].TypeCode)
                           .Append(" value=").Append(Lisp.Text(values[i]) ?? "null")
                           .Append("; ");
                }
                string report = builder.Length == 0 ? "无参数" : builder.ToString();
                FdclSession.Log("probe: " + report);
                return Lisp.ToStr(report);
            });
        }

        [LispFunction("fdcl:log")]
        public static ResultBuffer Log(ResultBuffer args)
        {
            return Guard("fdcl:log", delegate
            {
                FdclSession.Log(Lisp.Text(args, 0, string.Empty));
                return Lisp.ToT();
            });
        }

        // ================= 内部工具 =================

        private static ResultBuffer Guard(string name, Func<ResultBuffer> body)
        {
            try
            {
                return body() ?? Lisp.ToNil();
            }
            catch (Exception ex)
            {
                // 原版这类内部异常会直接冒到 AutoLISP 的 *error*；这里保持命令行错误行格式，不用中文前缀
                Lisp.Write("; error: " + name + ": " + ex.Message);
                FdclSession.Log(name + " 异常：" + ex);
                return Lisp.ToNil();
            }
        }

        /// <summary>
        /// 控件/表单找不到。原版是 GetControlArgument 收尾的 argNoInstance，
        /// 弹「ODCL Runtime 错误」框并返回 nil；调用方名由 LISP 垫片带进来。
        /// </summary>
        private static ResultBuffer Missing(string path, string callerName = null)
        {
            string name = string.IsNullOrEmpty(callerName) ? "dcl-Control" : callerName;
            FdclSession.Log(name + " 找不到对象：" + (path ?? "nil") + "（已打开：" + DescribeForms() + "）");
            OdclError.ReportArgument(name, 0, ArgFault.NoObject);
            return Lisp.ToNil();
        }

        /// <summary>读取垫片传来的「调用方函数名」参数（可选）。</summary>
        private static string CallerName(ResultBuffer args, int index)
        {
            string s = Lisp.Text(args, index);
            return string.IsNullOrEmpty(s) ? null : s;
        }

        /// <summary>在实参里找垫片塞进来的 "dcl-XXX" 调用方名（位置不固定时用）。</summary>
        private static string FindCallerName(ResultBuffer args)
        {
            foreach (TypedValue tv in Lisp.Arr(args))
            {
                string s = tv.Value as string;
                if (string.IsNullOrEmpty(s)) continue;
                if (s.StartsWith("dcl-", StringComparison.OrdinalIgnoreCase)
                    || s.StartsWith("dcl_", StringComparison.OrdinalIgnoreCase))
                {
                    return s;
                }
            }
            return null;
        }

        private static string DescribeForms()
        {
            var builder = new StringBuilder();
            foreach (FdclFormHost host in FdclSession.OpenForms)
            {
                if (builder.Length > 0) builder.Append("、");
                builder.Append(host.FullPath);
            }
            return builder.Length == 0 ? "无" : builder.ToString();
        }

        private static ComboBox Combo(string path)
        {
            string tile;
            FdclFormHost host = FdclSession.FindFormAndTile(path, out tile);
            if (host == null || tile == null) return null;
            return host.Tile(tile) as ComboBox;
        }

        private static ListBox List(string path)
        {
            string tile;
            FdclFormHost host = FdclSession.FindFormAndTile(path, out tile);
            if (host == null || tile == null) return null;
            return host.Tile(tile) as ListBox;
        }
    }
}
