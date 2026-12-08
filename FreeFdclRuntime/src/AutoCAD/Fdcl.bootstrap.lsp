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
;;; ---------------------------------------------------------------------------
(defun fdcl:_ev (name / sym r)
  (if (= (type name) 'LIST) (setq name (car name)))
  (if (and name (= (type name) 'STR))
    (progn
      (setq sym (read name))
      (if (not (boundp sym))
        (princ (strcat "\n[Fdcl] no handler defined: " name))
        (progn
          (setq r (vl-catch-all-apply sym nil))
          (if (vl-catch-all-error-p r)
            (princ (strcat "\n[Fdcl] handler failed " name ": " (vl-catch-all-error-message r)))
          )
        )
      )
    )
  )
  (princ)
)

;;; 标准按钮：跑完 handler 后按 ODCL 语义关闭表单。
(defun fdcl:_evbtn (name form / sym r)
  (if (= (type name) 'LIST) (setq name (car name)))
  (if (and name (= (type name) 'STR))
    (progn
      (setq sym (read name))
      (if (boundp sym)
        (progn
          (setq r (vl-catch-all-apply sym nil))
          (if (vl-catch-all-error-p r)
            (princ (strcat "\n[Fdcl] handler failed " name ": " (vl-catch-all-error-message r)))
          )
        )
        (princ (strcat "\n[Fdcl] no handler defined: " name))
      )
    )
  )
  (if (and form (fdcl:_v (fdcl:form-active form)))
    (fdcl:form-close form "accept")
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
