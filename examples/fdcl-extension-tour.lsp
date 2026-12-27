;;; fdcl-extension-tour.lsp
;;; FDCL 扩展能力演示：真实滚动条（ScrollBar）+ 批量图层状态 + 图形范围读取。
;;; 准备：NETLOAD 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll
;;; 命令：
;;;   FDCLEXT   打开扩展演示表单（滚动条、图层开关/冻结/解冻、读取范围）
;;;
;;; 说明：
;;;   - 滚动条控件类型名是 "scrollbar"，方向由 orientation=Vertical|Horizontal 决定；
;;;     事件用 "scroll"，属性有 minimum/maximum/value/smallchange/largechange/viewportsize。
;;;   - (fdcl:cad-layer-state 模式 动作) 支持通配与逗号列表，返回实际变更的图层数；
;;;     不会冻结当前图层与 "0" 层，也不会锁定 "0" 层。
;;;   - (fdcl:cad-extents) 返回 (minx miny maxx maxy)，空图返回 nil。
;;;   - fdcl:ui-new 在 AutoLISP 侧可能返回 ("ui:1") 这样的表，统一用 fdclext:handle 取首元素。

(defun fdclext:handle (v)
  (if (listp v) (car v) v)
)

(defun fdclext:text (v)
  (cond
    ((null v) "")
    ((listp v) (if v (vl-princ-to-string (car v)) ""))
    (T (vl-princ-to-string v))
  )
)

;;; —— 事件回调 ——

(defun fdclext:on-scroll-v ()
  (if fdclext:dlg
    (fdcl:ui-set fdclext:dlg "vsval" "text"
                 (strcat "纵向滚动条："
                         (fdclext:text (fdcl:ui-get fdclext:dlg "vs" "value"))))
  )
)

(defun fdclext:on-scroll-h ()
  (if fdclext:dlg
    (fdcl:ui-set fdclext:dlg "hsval" "text"
                 (strcat "横向滚动条："
                         (fdclext:text (fdcl:ui-get fdclext:dlg "hs" "value"))))
  )
)

(defun fdclext:layer-pattern ()
  (if fdclext:dlg
    (fdclext:text (fdcl:ui-get fdclext:dlg "pattern"))
    ""
  )
)

(defun fdclext:apply-layer-state (action caption)
  (if fdclext:dlg
    (progn
      (setq fdclext:changed (fdcl:cad-layer-state (fdclext:layer-pattern) action))
      (fdcl:ui-set fdclext:dlg "status" "text"
                   (strcat caption "：" (fdclext:text fdclext:changed) " 个图层已变更"))
      (fdcl:ui-toast (strcat "图层状态 " caption))
    )
  )
)

(defun fdclext:on-on ()     (fdclext:apply-layer-state "on" "打开"))
(defun fdclext:on-off ()    (fdclext:apply-layer-state "off" "关闭"))
(defun fdclext:on-freeze () (fdclext:apply-layer-state "freeze" "冻结"))
(defun fdclext:on-thaw ()   (fdclext:apply-layer-state "thaw" "解冻"))

(defun fdclext:on-extents ( / ext)
  (if fdclext:dlg
    (progn
      (setq ext (fdcl:cad-extents))
      (if ext
        (fdcl:ui-set fdclext:dlg "extents" "text"
                     (strcat "模型空间范围：("
                             (fdclext:text (nth 0 ext)) ", " (fdclext:text (nth 1 ext)) ") - ("
                             (fdclext:text (nth 2 ext)) ", " (fdclext:text (nth 3 ext)) ")"))
        (fdcl:ui-set fdclext:dlg "extents" "text" "模型空间里没有可量取的实体")
      )
      (fdcl:ui-toast "已刷新范围")
    )
  )
)

(defun fdclext:on-close ()
  (if fdclext:dlg
    (progn
      (fdcl:ui-close fdclext:dlg "close")
      (setq fdclext:dlg nil)
    )
  )
)

;;; —— 主命令 ——

(defun c:FDCLEXT ( / dlg ext)
  (setq dlg (fdclext:handle (fdcl:ui-new "FDCL 扩展演示：滚动条 / 图层状态 / 图形范围" 640 460
                                          "theme=light" "accent=#2563EB" "resizable=true")))
  (setq fdclext:dlg dlg)

  ;; 标题
  (fdcl:ui-add dlg "label" "title" 16 14 600 26 "FDCL 扩展 API 演示"
               "font_size=16" "font_weight=bold")

  ;; 滚动条（真实 ScrollBar 控件）
  (fdcl:ui-add dlg "label" "vsLabel" 16 50 180 22 "纵向滚动条 (0-100)")
  (fdcl:ui-add dlg "scrollbar" "vs" 16 76 18 150 ""
               "orientation=Vertical" "minimum=0" "maximum=100" "value=30"
               "smallchange=1" "largechange=10" "viewportsize=20")
  (fdcl:ui-add dlg "label" "vsval" 44 76 160 24 "纵向滚动条：30" "foreground=#64748B")

  (fdcl:ui-add dlg "label" "hsLabel" 16 236 220 22 "横向滚动条 (0-100)")
  (fdcl:ui-add dlg "scrollbar" "hs" 16 262 180 18 ""
               "orientation=Horizontal" "minimum=0" "maximum=100" "value=40"
               "smallchange=1" "largechange=10" "viewportsize=20")
  (fdcl:ui-add dlg "label" "hsval" 16 286 240 24 "横向滚动条：40" "foreground=#64748B")

  ;; 图层批量状态
  (fdcl:ui-add dlg "label" "patternLabel" 240 50 360 22 "图层名 / 通配模式（支持逗号分隔，例如 WALL*,DOOR*）")
  (fdcl:ui-add dlg "textbox" "pattern" 240 76 360 30 "*" "placeholder=* 或 WALL*,DOOR*")
  (fdcl:ui-add dlg "button" "btnOn" 240 118 88 30 "全部打开" "variant=secondary")
  (fdcl:ui-add dlg "button" "btnOff" 336 118 88 30 "全部关闭" "variant=secondary")
  (fdcl:ui-add dlg "button" "btnFreeze" 432 118 88 30 "冻结匹配" "variant=secondary")
  (fdcl:ui-add dlg "button" "btnThaw" 528 118 88 30 "解冻匹配" "variant=secondary")

  ;; 图形范围
  (fdcl:ui-add dlg "label" "extLabel" 240 164 360 22 "模型空间范围")
  (fdcl:ui-add dlg "button" "btnExt" 240 190 140 30 "读取范围" "accent=#2563EB")
  (fdcl:ui-add dlg "label" "extents" 240 228 360 44 "点击「读取范围」获取 (minx miny maxx maxy)" "foreground=#64748B")

  ;; 状态栏与按钮
  (fdcl:ui-add dlg "label" "status" 16 326 600 24 "就绪" "foreground=#64748B")
  (fdcl:ui-add dlg "button" "close" 530 390 90 32 "关闭" "variant=secondary")

  ;; 事件
  (fdcl:ui-on dlg "vs" "scroll" "fdclext:on-scroll-v")
  (fdcl:ui-on dlg "hs" "scroll" "fdclext:on-scroll-h")
  (fdcl:ui-on dlg "btnOn" "click" "fdclext:on-on")
  (fdcl:ui-on dlg "btnOff" "click" "fdclext:on-off")
  (fdcl:ui-on dlg "btnFreeze" "click" "fdclext:on-freeze")
  (fdcl:ui-on dlg "btnThaw" "click" "fdclext:on-thaw")
  (fdcl:ui-on dlg "btnExt" "click" "fdclext:on-extents")
  (fdcl:ui-on dlg "close" "click" "fdclext:on-close")
  (fdcl:ui-key dlg "escape" "close")

  ;; 打开前先用代码取一次范围，界面一出来就能看到
  (setq ext (fdcl:cad-extents))
  (if ext
    (fdcl:ui-set dlg "extents" "text"
                 (strcat "模型空间范围：("
                         (fdclext:text (nth 0 ext)) ", " (fdclext:text (nth 1 ext)) ") - ("
                         (fdclext:text (nth 2 ext)) ", " (fdclext:text (nth 3 ext)) ")"))
  )

  (fdcl:ui-show dlg)
  (princ (strcat "\nFDCLEXT 已打开，句柄=" dlg))
  (princ)
)

(princ "\nfdcl-extension-tour 已加载：输入 FDCLEXT 打开扩展演示表单。")
(princ)