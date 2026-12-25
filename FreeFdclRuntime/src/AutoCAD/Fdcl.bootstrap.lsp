;;; ============================================================================
;;; FreePressIde.Fdcl  —— ODCL / DCL 兼容层 LISP 垫片
;;; 由 FreePressIde.Fdcl.dll 在 Initialize 时释放到 %APPDATA%\FreePress\ 并自动 load。
;;; 不要手改这个部署副本；源文件在 FreeFdclRuntime\src\AutoCAD\Fdcl.bootstrap.lsp。
;;;
;;; 分工：
;;;   - dcl-* / dcl_* 的“变参”函数（Project-Load、Form-Show、SetValue、Grid-* ...）
;;;     全部由 .NET 侧 [LispFunction] 注册 —— AutoLISP 的 defun 不能接收不定长参数，
;;;     老代码 (dcl-Project-Load p) / (dcl-Project-Load p T) / (dcl-Project-Load p T "Key")
;;;     混用时只有托管函数不会报“参数太多/太少”。
;;;   ※ 托管注册的函数名在 AutoLISP 里是**受保护符号**：本文件绝不能 defun 这些同名函数，
;;;     否则每次 NETLOAD 都会给每个名字吐一条“用户警告: 给保护符号赋值”。
;;;     需要标量返回值的取值函数改由本文件实现（见下方“标量返回修正”一节），
;;;     .NET 侧对应名字已取消注册，两边永不撞名（见 FdclDclApi.cs 的类注释）。
;;;   - Proj/Form、Proj/Form/Tile 裸符号由 .NET 在 Project-Load 成功后
;;;     用 Document.SetLispSymbol 同步绑成字符串（同步！不能靠 SendStringToExecute 排队，
;;;     否则下一行 (dcl-Form-Show InitForm/Initodcl) 还是 nil）。
;;;   - 本文件只负责三件事：
;;;       1) 标量返回修正：托管函数返回的 ResultBuffer 在 LISP 侧一律是列表，
;;;          单值就成了 ("abc")/(3)，取 car 还原成标量；
;;;       2) 事件派发：c:Proj/Form#OnInitialize、c:Proj/Form/Tile#OnClicked ...
;;;       3) 少量 fdcl:* 便捷别名。
;;; ============================================================================

;;; ---------------------------------------------------------------------------
;;; 基础助手
;;; ---------------------------------------------------------------------------
(defun fdcl:_v (x)
  (if (and (= (type x) 'LIST) (= (length x) 1)) (car x) x)
)

(defun fdcl:_2s (v)
  (cond ((null v) nil)
        ((= (type v) 'STR) v)
        ((= (type v) 'SYM) (vl-symbol-name v))
        ((= (type v) 'INT) (itoa v))
        ((= (type v) 'REAL) (rtos v 2 6))
        (T (vl-prin1-to-string v))
  )
)

(defun fdcl:_2b (v)
  (cond ((null v) nil)
        ((= (type v) 'INT) (/= v 0))
        ((= (type v) 'REAL) (/= v 0.0))
        ((= (type v) 'STR) (not (member (strcase v) '("" "NIL" "0" "FALSE" "NO"))))
        (T T)
  )
)

(defun fdcl:_2i (v d)
  (cond ((null v) d)
        ((= (type v) 'INT) v)
        ((= (type v) 'REAL) (fix v))
        ((= (type v) 'STR) (if (distof v 2) (fix (distof v 2)) d))
        (T d)
  )
)

;;; ---------------------------------------------------------------------------
;;; 符号绑定（兜底；正常路径由 .NET Document.SetLispSymbol 完成）
;;; ---------------------------------------------------------------------------
(defun fdcl:_bind (proj / lst n key)
  (setq key (fdcl:_v proj))
  (if (= (type key) 'LIST) (setq key (car key)))
  (if (and key (= (type key) 'STR))
    (progn
      (setq lst (fdcl:project-symbols key))
      (if (and lst (= (type lst) 'LIST))
        (foreach n lst
          (if (and (= (type n) 'STR) (not (boundp (read n)))) (set (read n) n))
        )
      )
      key
    )
  )
)

;;; ---------------------------------------------------------------------------
;;; 事件派发（.NET 侧用 SendStringToExecute 调进来）
;;;   c:Proj/Form#OnInitialize
;;;   c:Proj/Form/Tile#OnClicked / #OnSelChanged / #OnEditChanged / #OnDblClicked / #OnScroll
;;;
;;; 回调异常的处理原则（三条，改之前先读一遍）：
;;;   1) 处理函数出错**不能打断 CAD**：一律 vl-catch-all-apply，且本文件里的
;;;      每一层都不允许把错误抛出函数体；
;;;   2) 出错要留痕：交给 .NET 的 (fdcl:report-error) 记账 —— 主日志、计数、
;;;      命令行一行可读提示都由它负责，本文件只负责把"谁、什么错"传过去；
;;;   3) 同一个处理函数连续失败太多次要停用（.NET 侧计数，超过阈值
;;;      fdcl:callback-enabled 返回 nil），否则一个坏按钮能被回环刷到卡死。
;;;
;;; 用户还可以绑 *fdcl-error-handler* 自己接管：
;;;   (defun my-handler (name msg) ... )   (setq *fdcl-error-handler* 'my-handler)
;;; 返回值含义：T = 已处理（按默认策略继续），nil = 也按默认策略继续。
;;; 想中止整个表单，请在处理函数里自己 (fdcl:form-close ...)，不要在这里抛错。
;;; ---------------------------------------------------------------------------
;;; 符号是否"可调用"。
;;; ★ 这里不能用 vl-catch-all-apply 去试：AutoLISP 的 vl-catch-all-apply
;;;   **拦不住 "无函数定义"**（实测直接把错误抛到顶层，整条表达式作废），
;;;   而 eval 一个没绑定的符号只会安静地返回 nil。所以先用 eval 探测。
(defun fdcl:_fnp (sym / v)
  (setq v (vl-catch-all-apply 'eval (list sym)))
  (if (vl-catch-all-error-p v) nil (if v T nil))
)

(defun fdcl:_fail (name msg form / r h)
  ;; 记账：.NET 侧负责写主日志、计数、命令行提示；返回值这里不用
  (if (fdcl:_fnp 'fdcl:report-error)
    (vl-catch-all-apply 'fdcl:report-error (list name msg form))
    ;; .NET 侧没加载（比如只 load 了本垫片）时，至少留一行可读提示
    (princ (strcat "\n[Fdcl] handler failed " (if name name "?") ": " msg))
  )
  ;; 用户自定义钩子：它自己出错也照样吞掉
  (if (and (boundp '*fdcl-error-handler*) (setq h (eval '*fdcl-error-handler*)))
    (vl-catch-all-apply h (list name msg))
  )
  (princ)
)

;;; 回调是否还能调用。.NET 侧没加载 / 调用失败时按"能用"处理：
;;; 宁可多报一次错，也不要把正常回调误停用。
(defun fdcl:_enabled (name / r)
  (if (not (fdcl:_fnp 'fdcl:callback-enabled))
    T
    (progn
      (setq r (vl-catch-all-apply 'fdcl:callback-enabled (list name)))
      (if (vl-catch-all-error-p r) T (if (fdcl:_v r) T nil))
    )
  )
)

;;; 安全调用：把处理函数整个包在错误捕获里，成功/失败都回写账本。
;;; 返回 T 表示调用成功，nil 表示失败（失败时已由 fdcl:_fail 记过账）。
(defun fdcl:_call (sym form / r nm)
  (setq nm (vl-symbol-name sym))
  (cond
    ((not (fdcl:_fnp sym))
      (fdcl:_fail nm "no function definition" form)
      nil)
    (T
      (setq r (vl-catch-all-apply sym nil))
      (if (vl-catch-all-error-p r)
        (progn (fdcl:_fail nm (vl-catch-all-error-message r) form) nil)
        (progn
          ;; 成功一次就把连续失败计数清零，避免"偶发失败累积到停用"
          (if (fdcl:_fnp 'fdcl:note-callback-ok)
            (vl-catch-all-apply 'fdcl:note-callback-ok (list nm))
          )
          T
        )
      )
    )
  )
)

;;; 把 "c:Proj/Form#OnXxx" 这类字符串解析成符号；解析失败返回 nil。
(defun fdcl:_sym (name / s)
  (setq s (vl-catch-all-apply 'read (list name)))
  (if (vl-catch-all-error-p s) nil s)
)

(defun fdcl:_ev (name / sym)
  (if (= (type name) 'LIST) (setq name (car name)))
  ;; 名字里还带 "#" 说明这是宿主原始事件（c:项目/表单/键#OnClicked），
  ;; .NET 那边没找到用户注册的回调。这不是错误，静默忽略即可，
  ;; 否则会冒出 "*no function definition*" 之类的假报错。
  (if (and name (= (type name) 'STR) (vl-string-search "#" name))
    (setq name nil)
  )
  (if (and name (= (type name) 'STR))
    (progn
      (setq sym (fdcl:_sym name))
      (cond
        ((null sym)
          (fdcl:_fail name "unreadable event name" nil))
        ;; 已被停用的回调直接跳过：界面不会因为一个坏处理函数而反复报错
        ((not (fdcl:_enabled name))
          (princ (strcat "\n[Fdcl] handler disabled after repeated failures: " name
                         " -- run (fdcl:clear-errors) to re-enable")))
        (T (fdcl:_call sym nil))
      )
    )
  )
  (princ)
)

;;; 表单是否还开着（.NET 侧没加载就当没开）。
(defun fdcl:_alive (form / r)
  (if (not (fdcl:_fnp 'fdcl:form-active))
    nil
    (progn
      (setq r (vl-catch-all-apply 'fdcl:form-active (list form)))
      (if (vl-catch-all-error-p r) nil (if (fdcl:_v r) T nil))
    )
  )
)

;;; 标准按钮：跑完 handler 后按 ODCL 语义关闭表单。
;;; ★ 处理函数失败时**不**关闭表单：否则用户看到"点了确定、界面关掉、什么都没发生"，
;;;   数据没保存还查不出原因。这正是原版 ODCL 行为里最坑的一处。
(defun fdcl:_evbtn (name form / sym ok)
  (if (= (type name) 'LIST) (setq name (car name)))
  (if (and name (= (type name) 'STR))
    (progn
      (setq sym (fdcl:_sym name))
      (cond
        ((null sym)
          (fdcl:_fail name "unreadable event name" form))
        ((not (fdcl:_enabled name))
          (princ (strcat "\n[Fdcl] handler disabled after repeated failures: " name
                         " -- run (fdcl:clear-errors) to re-enable")))
        (T (setq ok (fdcl:_call sym form)))
      )
    )
  )
  (if ok
    (if (and form (fdcl:_alive form))
      (if (fdcl:_fnp 'fdcl:form-close) (fdcl:form-close form "accept"))
    )
    (if (and name (= (type name) 'STR))
      (princ "\n[Fdcl] handler did not complete; form stays open.")
    )
  )
  (princ)
)

;;; ---------------------------------------------------------------------------
;;; 标量返回修正：这些都是老代码会拿去做 strcat / 算术 / 比较的取值函数
;;;
;;; 统一走 fdcl:_g：
;;;   1) vl-catch-all-apply 吃掉托管原语抛出的错误（取不到东西时按 nil 返回，
;;;      不能让 (dcl-Form-IsActive 已关闭表单) 这种探测直接把调用方脚本炸掉）；
;;;   2) 托管 ResultBuffer 在 LISP 侧一律是列表，单值取 car 还原成标量。
;;; ---------------------------------------------------------------------------
(defun fdcl:_g (fn / r)
  (setq r (vl-catch-all-apply fn nil))
  (cond ((vl-catch-all-error-p r) nil)
        ((and (= (type r) 'LIST) (= (length r) 1)) (car r))
        (T r)
  )
)

(defun dcl-Control-GetText (tile) (fdcl:_g '(lambda () (fdcl:control-gettext (fdcl:_2s tile) "dcl-Control-GetText"))))
(defun dcl_Control_GetText (tile) (dcl-Control-GetText tile))
(defun dcl-Control-GetValue (tile) (fdcl:_g '(lambda () (fdcl:control-getvalue (fdcl:_2s tile) "dcl-Control-GetValue"))))
(defun dcl_Control_GetValue (tile) (dcl-Control-GetValue tile))
(defun dcl-Control-IsEnabled (tile) (fdcl:_g '(lambda () (fdcl:control-enabled-p (fdcl:_2s tile) "dcl-Control-IsEnabled"))))
(defun dcl_Control_IsEnabled (tile) (dcl-Control-IsEnabled tile))
(defun dcl-Control-IsVisible (tile) (fdcl:_g '(lambda () (fdcl:control-visible-p (fdcl:_2s tile) "dcl-Control-IsVisible"))))
(defun dcl_Control_IsVisible (tile) (dcl-Control-IsVisible tile))
(defun dcl-Form-IsActive (form) (fdcl:_g '(lambda () (fdcl:form-active (fdcl:_2s form)))))
(defun dcl_Form_IsActive (form) (dcl-Form-IsActive form))
(defun dcl-ComboBox-GetCurSel (tile) (fdcl:_g '(lambda () (fdcl:combo-getcursel (fdcl:_2s tile) "dcl-ComboBox-GetCurSel"))))
(defun dcl_ComboBox_GetCurSel (tile) (dcl-ComboBox-GetCurSel tile))
(defun dcl-ComboBox-GetEBText (tile) (fdcl:_g '(lambda () (fdcl:combo-getebtext (fdcl:_2s tile) "dcl-ComboBox-GetEBText"))))
(defun dcl_ComboBox_GetEBText (tile) (dcl-ComboBox-GetEBText tile))
(defun dcl-ComboBox-FindString (tile text) (fdcl:_g '(lambda () (fdcl:combo-findstring (fdcl:_2s tile) (fdcl:_2s text) "dcl-ComboBox-FindString"))))
(defun dcl_ComboBox_FindString (tile text) (dcl-ComboBox-FindString tile text))
(defun dcl-ListBox-GetCurSel (tile) (fdcl:_g '(lambda () (fdcl:list-getcursel (fdcl:_2s tile) "dcl-ListBox-GetCurSel"))))
(defun dcl_ListBox_GetCurSel (tile) (dcl-ListBox-GetCurSel tile))
(defun dcl-ListBox-GetCount (tile) (fdcl:_g '(lambda () (fdcl:list-getcount (fdcl:_2s tile) "dcl-ListBox-GetCount"))))
(defun dcl_ListBox_GetCount (tile) (dcl-ListBox-GetCount tile))
(defun dcl-Grid-GetRowCount (grid) (fdcl:_g '(lambda () (fdcl:grid-rowcount (fdcl:_2s grid) "dcl-Grid-GetRowCount"))))
(defun dcl_Grid_GetRowCount (grid) (dcl-Grid-GetRowCount grid))
(defun dcl-Grid-GetCellText (grid row col) (fdcl:_g '(lambda () (fdcl:grid-getcell (fdcl:_2s grid) row col "dcl-Grid-GetCellText"))))
(defun dcl_Grid_GetCellText (grid row col) (dcl-Grid-GetCellText grid row col))
(defun dcl-Grid-GetCellCheckState (grid row col) (fdcl:_g '(lambda () (fdcl:grid-getcheck (fdcl:_2s grid) row col "dcl-Grid-GetCellCheckState"))))
(defun dcl_Grid_GetCellCheckState (grid row col) (dcl-Grid-GetCellCheckState grid row col))

;;; ---------------------------------------------------------------------------
;;; dcl-Invoke：按名字同步调用无参 AutoLISP 函数并返回它的结果
;;;
;;; 为什么放在 LISP 里而不是 .NET：托管侧没有「同步求值一个 LISP 符号」的公开入口，
;;; 而这里用 eval 就能直接做；返回 ResultBuffer 的路径 (fdcl:dcl "...") 做不到这件事。
;;; ★ 函数不存在时直接调用会抛「no function definition」，vl-catch-all-apply 拦不住，
;;;   所以先用 atoms-family 探测一次（未定义返回 nil，安静回 nil 不炸调用方）。
;;; ---------------------------------------------------------------------------
(defun dcl-Invoke (name / fn r)
  (setq name (fdcl:_v name))
  (cond
    ((null name) (setq fn nil))
    ((= (type name) 'SYM) (setq fn name))
    ((= (type name) 'STR)
      (setq fn (vl-catch-all-apply 'read (list name)))
      (if (vl-catch-all-error-p fn) (setq fn nil))
    )
    (T (setq fn nil))
  )
  (cond
    ((or (null fn) (/= (type fn) 'SYM)) nil)
    ((null (atoms-family 1 (list (vl-symbol-name fn)))) nil)
    (T
      (setq r (vl-catch-all-apply fn nil))
      (if (vl-catch-all-error-p r) nil r)
    )
  )
)
(defun dcl_Invoke (name) (dcl-Invoke name))

;;; ---------------------------------------------------------------------------
;;; fdcl:* 便捷别名
;;; ---------------------------------------------------------------------------
(defun fdcl:load (file) (dcl-Project-Load file))
(defun fdcl:show (file form callback)
  (if (> (strlen (fdcl:_2s file)) 0) (dcl-Project-Load file))
  (dcl-Form-Show form)
)
(defun fdcl:get (key) (dcl-Control-GetValue key))
(defun fdcl:set (key value) (dcl-Control-SetValue key value))
(defun fdcl:enable (key flag) (dcl-Control-Enable key flag))
(defun fdcl:visible (key flag) (dcl-Control-Visible key flag))
(defun fdcl:close (reason) (dcl-Form-Close nil reason))

(princ "\n[Fdcl] compatibility shim loaded (dcl-* functions available).")
(princ)
