;;; fdcl-practical-params.lsp
;;; FDCL 实战示例：参数录入 + 校验 + 重置 + 状态/进度 + 表格预览。
;;; 准备：NETLOAD 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll
;;; 命令：FDCLPARAM

(defun fdcl-param:handle (v) (if (listp v) (car v) v))

(defun fdcl-param:text (v)
  (cond ((null v) "")
        ((listp v) (if v (vl-princ-to-string (car v)) ""))
        (T (vl-princ-to-string v)))
)

(defun fdcl-param:refresh ( / thk mat)
  (setq thk (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "thk"))
        mat (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "mat")))
  (fdcl:ui-set fdcl-param:dlg "tolText" "text"
               (strcat "公差：" (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "tol")) "%"))
  (fdcl:ui-set fdcl-param:dlg "status" "text"
               (strcat "材料=" mat "  料厚=" thk " mm  工艺="
                       (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "process"))))
  (fdcl:ui-grid fdcl-param:dlg "preview" '("参数" "当前值")
                (list (list "材料" mat)
                      (list "料厚" thk)
                      (list "工艺" (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "process")))
                      (list "补偿" (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "comp")))))
)

(defun fdcl-param:on-change () (if fdcl-param:dlg (fdcl-param:refresh)))

(defun fdcl-param:on-reset ()
  (if fdcl-param:dlg
    (progn
      (fdcl:ui-set fdcl-param:dlg "thk" "value" "1.5")
      (fdcl:ui-set fdcl-param:dlg "tol" "value" "20")
      (fdcl:ui-set fdcl-param:dlg "comp" "value" "1")
      (fdcl:ui-set fdcl-param:dlg "mat" "value" "0")
      (fdcl:ui-set fdcl-param:dlg "process" "value" "0")
      (fdcl:ui-progress fdcl-param:dlg "bar" 20)
      (fdcl:ui-toast "已恢复默认参数")
      (fdcl-param:refresh)
    )
  )
)

(defun fdcl-param:on-ok ( / thk)
  (if fdcl-param:dlg
    (progn
      (setq thk (atof (fdcl-param:text (fdcl:ui-value fdcl-param:dlg "thk"))))
      (cond
        ((<= thk 0.0)
         (fdcl:ui-message "料厚必须大于 0。" "参数校验")
         (fdcl:ui-set fdcl-param:dlg "thk" "focus" "1")
        )
        ((> thk 10.0)
         (fdcl:ui-message "料厚超过 10 mm，请确认。" "参数校验")
        )
        (T
         (fdcl:ui-progress fdcl-param:dlg "bar" 100)
         (fdcl:ui-toast "参数已应用")
         (fdcl:ui-close fdcl-param:dlg "ok")
        )
      )
    )
  )
)

(defun fdcl-param:on-cancel ()
  (if fdcl-param:dlg (fdcl:ui-close fdcl-param:dlg "cancel"))
)

(defun c:FDCLPARAM ( / dlg)
  (setq dlg (fdcl-param:handle
              (fdcl:ui-new "冲压参数（FDCL 实战）" 620 500
                           "theme=light" "accent=#0F766E" "resizable=true")))
  (setq fdcl-param:dlg dlg)

  (fdcl:ui-add dlg "label" "title" 18 14 580 28 "冲压参数设置" "font_size=17" "font_weight=bold")
  (fdcl:ui-add dlg "label" "lblMat" 18 54 80 24 "材料:")
  (fdcl:ui-add dlg "combobox" "mat" 100 52 180 30 "" "items=SPCC|S355MC|HC800LA" "selectedindex=0")
  (fdcl:ui-add dlg "label" "lblThk" 300 54 80 24 "料厚(mm):")
  (fdcl:ui-add dlg "numeric" "thk" 386 52 120 30 "1.5" "minimum=0" "maximum=10" "step=0.1")
  (fdcl:ui-add dlg "label" "lblProc" 18 94 80 24 "工艺:")
  (fdcl:ui-add dlg "combobox" "process" 100 92 180 30 "" "items=落料|冲孔|折弯|成形" "selectedindex=0")
  (fdcl:ui-add dlg "checkbox" "comp" 300 94 220 26 "启用回弹补偿" "ischecked=true")
  (fdcl:ui-add dlg "label" "lblTol" 18 134 80 24 "公差:")
  (fdcl:ui-add dlg "slider" "tol" 100 132 300 30 "" "minimum=0" "maximum=100" "value=20")
  (fdcl:ui-add dlg "label" "tolText" 410 134 160 24 "公差：20%")
  (fdcl:ui-add dlg "grid" "preview" 18 180 580 130 "" "columns=参数|当前值")
  (fdcl:ui-add dlg "progress" "bar" 18 324 580 22 "" "maximum=100" "value=20")
  (fdcl:ui-add dlg "label" "status" 18 354 580 24 "修改参数后点“确定”。" "foreground=#64748B")
  (fdcl:ui-add dlg "button" "reset" 320 410 90 34 "重置" "variant=secondary")
  (fdcl:ui-add dlg "button" "ok" 416 410 90 34 "确定" "accent=#0F766E")
  (fdcl:ui-add dlg "button" "cancel" 512 410 90 34 "取消" "variant=secondary")

  (fdcl:ui-on dlg "ok" "click" "fdcl-param:on-ok")
  (fdcl:ui-on dlg "cancel" "click" "fdcl-param:on-cancel")
  (fdcl:ui-on dlg "reset" "click" "fdcl-param:on-reset")
  (fdcl:ui-on dlg "thk" "change" "fdcl-param:on-change")
  (fdcl:ui-on dlg "tol" "change" "fdcl-param:on-change")
  (fdcl:ui-on dlg "mat" "select" "fdcl-param:on-change")
  (fdcl:ui-on dlg "process" "select" "fdcl-param:on-change")
  (fdcl:ui-key dlg "enter" "ok" "escape" "cancel")
  (fdcl-param:refresh)
  (fdcl:ui-show dlg)
  (princ "\nFDCLPARAM 已打开：修改材料/料厚/工艺/公差，点确定应用。")
  (princ)
)

(princ "\nfdcl-practical-params.lsp 已加载：FDCLPARAM")
(princ)
