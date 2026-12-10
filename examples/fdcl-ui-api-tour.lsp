;;; fdcl-ui-api-tour.lsp
;;; FDCL 动态界面 API 全功能示例（纯 LISP 建界面，不写 .dcl / .fdcl 文件）。
;;; 准备：NETLOAD 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll
;;; 命令：
;;;   FDCLTOUR   打开综合表单：控件、事件、items/grid/tree/progress、快捷键
;;;   FDCLTOAST  右下角提示
;;;   FDCLINPUT  单行输入框
;;;   FDCLWAIT   等待窗（立即结束）
;;;   FDCLMSG    现代提示框
;;;   FDCLTHEME  查询/切换主题
;;;   FDCLLIST   列出当前动态表单
;;;   FDCLDEFAULTS 打印 FDCL 专有参数默认值
;;;
;;; 说明：fdcl:ui-new 在 AutoLISP 侧可能返回 ("ui:1") 这样的表，
;;; 统一用 fdcl-tour:handle 取首元素，避免后续函数收到表而不是字符串。

(defun fdcl-tour:handle (v)
  (if (listp v) (car v) v)
)

(defun fdcl-tour:text (v)
  (cond
    ((null v) "")
    ((listp v) (if v (vl-princ-to-string (car v)) ""))
    (T (vl-princ-to-string v))
  )
)

(defun fdcl-tour:on-init ()
  (if fdcl-tour:dlg
    (progn
      (fdcl:ui-set fdcl-tour:dlg "status" "text" "表单已初始化（init 事件）")
      (fdcl:ui-set fdcl-tour:dlg "progress" "value" "15")
    )
  )
)

(defun fdcl-tour:on-change ()
  (if fdcl-tour:dlg
    (fdcl:ui-set fdcl-tour:dlg "status" "text"
                 (strcat "change：名称=" (fdcl-tour:text (fdcl:ui-value fdcl-tour:dlg "name"))))
  )
)

(defun fdcl-tour:on-select ()
  (if fdcl-tour:dlg
    (fdcl:ui-set fdcl-tour:dlg "status" "text"
                 (strcat "select：材料=" (fdcl-tour:text (fdcl:ui-value fdcl-tour:dlg "material"))))
  )
)

(defun fdcl-tour:on-ok ()
  (if fdcl-tour:dlg
    (progn
      (fdcl:ui-set fdcl-tour:dlg "progress" "value" "100")
      (fdcl:ui-toast "参数已应用")
      (princ (strcat "\nFDCLTOUR：名称=" (fdcl-tour:text (fdcl:ui-value fdcl-tour:dlg "name"))
                     "，材料=" (fdcl-tour:text (fdcl:ui-value fdcl-tour:dlg "material"))
                     "，补偿=" (fdcl-tour:text (fdcl:ui-value fdcl-tour:dlg "comp"))))
      (fdcl:ui-close fdcl-tour:dlg "ok")
    )
  )
)

(defun fdcl-tour:on-cancel ()
  (if fdcl-tour:dlg
    (progn
      (princ "\nFDCLTOUR：用户取消。")
      (fdcl:ui-close fdcl-tour:dlg "cancel")
    )
  )
)

(defun c:FDCLTOUR ( / dlg)
  (setq dlg (fdcl-tour:handle (fdcl:ui-new "FDCL UI API 全功能演示" 560 450
                                           "theme=light" "accent=#2563EB" "resizable=true")))
  (setq fdcl-tour:dlg dlg)

  ;; 基础控件
  (fdcl:ui-add dlg "label" "title" 16 14 500 26 "FDCL 动态界面 API 全功能演示"
               "font_size=16" "font_weight=bold")
  (fdcl:ui-add dlg "textbox" "name" 16 50 240 30 "FreePress" "placeholder=输入名称")
  (fdcl:ui-add dlg "combobox" "material" 16 88 240 30 "" "items=SPCC|S355MC|HC800LA")
  (fdcl:ui-add dlg "checkbox" "comp" 16 126 240 26 "启用回弹补偿" "ischecked=true")
  (fdcl:ui-add dlg "numeric" "thickness" 16 160 120 30 "1.5" "minimum=0" "maximum=10" "step=0.1")
  (fdcl:ui-add dlg "slider" "tol" 150 160 220 30 "" "minimum=0" "maximum=100" "value=20")
  (fdcl:ui-add dlg "listbox" "layers" 16 200 180 90 ""
               "items=0|轮廓线|中心线|隐藏线" "selectedindex=0")
  (fdcl:ui-add dlg "grid" "grid" 210 200 330 90 ""
               "columns=项目|值" "items=料厚|1.5")
  (fdcl:ui-add dlg "tree" "tree" 16 300 180 90 "")
  (fdcl:ui-add dlg "progress" "progress" 210 300 330 24 "" "maximum=100" "value=0")
  (fdcl:ui-add dlg "label" "status" 210 332 330 24 "等待操作…" "foreground=#64748B")
  (fdcl:ui-add dlg "button" "ok" 340 390 90 32 "确定" "accent=#2563EB")
  (fdcl:ui-add dlg "button" "cancel" 440 390 90 32 "取消" "variant=secondary")

  ;; 一次性灌数据：列表 / 表格 / 树
  (fdcl:ui-items dlg "layers" '("0" "轮廓线" "中心线" "隐藏线") 0)
  (fdcl:ui-grid dlg "grid" '("项目" "值")
                '(("料厚" "1.5") ("材料" "SPCC") ("公差" "20%")))
  (fdcl:ui-tree dlg "tree" '("零件" ("板料" ("上模" "下模")) "工艺"))
  (fdcl:ui-progress dlg "progress" 15)

  ;; 事件：click / change / select / init / close
  (fdcl:ui-on dlg "ok" "click" "fdcl-tour:on-ok")
  (fdcl:ui-on dlg "cancel" "click" "fdcl-tour:on-cancel")
  (fdcl:ui-on dlg "name" "change" "fdcl-tour:on-change")
  (fdcl:ui-on dlg "material" "select" "fdcl-tour:on-select")
  (fdcl:ui-on dlg "*" "init" "fdcl-tour:on-init")

  ;; 键位：Enter = 确定，Esc = 取消
  (fdcl:ui-key dlg "enter" "ok" "escape" "cancel")

  (fdcl:ui-theme "light")
  (princ (strcat "\nFDCLTOUR 读取 ok.enabled="
                 (fdcl-tour:text (fdcl:ui-get dlg "ok" "enabled"))))
  (fdcl:ui-show dlg)
  (princ (strcat "\nFDCLTOUR 已打开，句柄=" dlg))
  (princ "\n当前动态表单：")
  (princ (fdcl:ui-list))
  (princ)
)

(defun c:FDCLTOAST ()
  (fdcl:ui-toast "FDCL：这是一条 1.8 秒后自动消失的提示")
  (princ "\nFDCLTOAST 已发送。")
  (princ)
)

(defun c:FDCLINPUT ( / v)
  (setq v (fdcl:ui-input "请输入零件名称" "FreePress"))
  (if v
    (princ (strcat "\nFDCLINPUT 返回：" (fdcl-tour:text v)))
    (princ "\nFDCLINPUT：用户取消。")
  )
  (princ)
)

(defun c:FDCLWAIT ()
  (fdcl:ui-wait "处理中…")
  (fdcl:ui-wait-end)
  (princ "\nFDCLWAIT：等待窗已打开并关闭。")
  (princ)
)

(defun c:FDCLMSG ()
  (fdcl:ui-message "这是 fdcl:ui-message 的现代提示框。" "FDCL 提示")
  (princ)
)

(defun c:FDCLTHEME ( / current)
  (setq current (fdcl:ui-theme "dark"))
  (princ (strcat "\nFDCLTHEME：当前主题=" (fdcl-tour:text current)))
  (fdcl:ui-theme "light")
  (princ)
)

(defun c:FDCLLIST ()
  (princ "\n当前动态表单（句柄|标题|是否显示）：")
  (princ (fdcl:ui-list))
  (princ)
)

(defun c:FDCLDEFAULTS ()
  (princ "\nFDCL 专有参数默认值：")
  (princ (fdcl:ui-defaults))
  (princ)
)

(princ "\nfdcl-ui-api-tour.lsp 已加载：FDCLTOUR / FDCLTOAST / FDCLINPUT / FDCLWAIT / FDCLMSG / FDCLTHEME / FDCLLIST / FDCLDEFAULTS")
(princ)
