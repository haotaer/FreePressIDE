;;; fdcl-ui-state-demo.lsp —— FDCL 动态界面 v2 状态层演示
;;; 用法：
;;;   (command "_NETLOAD" "D:\\FreePressIDE\\FreePressIde.Fdcl.dll")
;;;   (load "fdcl-ui-state-demo.lsp")
;;;   FDCLSTATE        打开演示窗口（声明式建界面 / 快照 / 批量 / 值持久化 / 布局记忆 / 文件对话框 / 剪贴板）
;;;   FDCLSTATERESET   清除本演示保存在 %AppData%\FreePress\ui-state 下的记录
;;;
;;; 说明：fdcl:ui-new 返回的是单元素表，ArgReader 会自动拆包，
;;;       所以直接把变量传给其它 fdcl:ui-* 函数即可。

(defun c:FDCLSTATE (/ dlg snap n)
  (setq dlg (fdcl:ui-new "状态层演示" 460 300 "theme=light" "resizable=1"))
  (setq *fdcl-state-dlg* dlg)

  ;; 声明式一次建完整张界面：每行 = (类型 键 x y 宽 高 [文本] [属性=值 ...])
  (fdcl:ui-spec dlg
    '(("label"    "lb1"  18 16 220 22 "名称（会记住上次输入）:")
      ("textbox"  "name" 18 42 300 30 "零件A" "placeholder=请输入名称")
      ("label"    "lb2"  18 82 220 22 "数量:")
      ("numeric"  "qty"  18 108 120 30 "10")
      ("checkbox" "lock" 150 112 120 24 "锁定")
      ("label"    "lb3"  18 148 220 22 "进度:")
      ("progress" "bar"  18 174 300 12)
      ("label"    "lb4"  18 200 300 22 "状态：就绪")
      ("button"   "ok"   246 248 92 34 "保存并关闭" "accent=#2563EB")
      ("button"   "pick" 150 248 92 34 "选文件..." "variant=secondary")
      ("button"   "copy" 54  248 92 34 "复制名称" "variant=secondary")))

  (fdcl:ui-key dlg "enter" "ok" "escape" "ok")
  (fdcl:ui-on dlg "ok" "click" "c:FDCLSTATE-OnOk")
  (fdcl:ui-on dlg "pick" "click" "c:FDCLSTATE-OnPick")
  (fdcl:ui-on dlg "copy" "click" "c:FDCLSTATE-OnCopy")
  (fdcl:ui-on dlg "name" "change" "c:FDCLSTATE-OnName")

  (fdcl:ui-show dlg)

  ;; 打开后先恢复上次位置/尺寸，再回填上次的值（首次运行两者都返回 nil）
  (if (fdcl:ui-layout-restore dlg)
    (princ "\n[FDCLSTATE] 已恢复上次窗口位置/尺寸"))
  (setq n (fdcl:ui-values-load dlg))
  (if n (princ (strcat "\n[FDCLSTATE] 已回填 " (itoa n) " 个控件的上次值")))

  ;; 批量操作：一次 IPC 合并完成 改值 + 改属性 + 置进度
  (fdcl:ui-batch dlg
    '(("progress" "bar" 100)
      ("value" "lb4" "状态：已就绪")
      ("set" "lb4" "foreground" "#16A34A")))

  ;; 快照：读回所有带值控件的当前值（关联表）
  (setq snap (fdcl:ui-snapshot dlg))
  (princ (strcat "\n[FDCLSTATE] 当前快照：" (vl-prin1-to-string snap)))
  (princ)
)

(defun c:FDCLSTATE-OnName (/ dlg)
  (setq dlg *fdcl-state-dlg*)
  (if dlg
    (fdcl:ui-set dlg "lb4" "text" (strcat "状态：名称 = " (fdcl:ui-value dlg "name")))))

(defun c:FDCLSTATE-OnCopy (/ dlg)
  (setq dlg *fdcl-state-dlg*)
  (if dlg
    (progn
      (fdcl:ui-clipboard (fdcl:ui-value dlg "name"))
      (fdcl:ui-toast "名称已复制到剪贴板"))))

(defun c:FDCLSTATE-OnPick (/ dlg path)
  (setq dlg *fdcl-state-dlg*)
  (if dlg
    (progn
      (setq path (fdcl:ui-file dlg "open" "选择一个 LISP 文件"
                  "LISP 文件|*.lsp|所有文件|*.*" "D:\\"))
      (if path
        (fdcl:ui-toast (strcat "已选择：" (vl-filename-base path)))
        (fdcl:ui-toast "已取消")))))

(defun c:FDCLSTATE-OnOk (/ dlg path)
  (setq dlg *fdcl-state-dlg*)
  (if dlg
    (progn
      ;; 保存：值 → 状态层演示.values.ini；窗口几何 → 状态层演示.layout.ini
      (setq path (fdcl:ui-values-save dlg))
      (fdcl:ui-layout-save dlg)
      (fdcl:ui-toast (if path "参数已保存" "保存失败"))
      (fdcl:ui-close dlg "ok")
      (setq *fdcl-state-dlg* nil)))
  (princ)
)

(defun c:FDCLSTATERESET (/ dir)
  ;; 删除本演示的持久化记录（%AppData%\FreePress\ui-state\状态层演示.*.ini）
  (setq dir (strcat (getenv "APPDATA") "\\FreePress\\ui-state\\"))
  (foreach f (list (strcat dir "状态层演示.values.ini")
                   (strcat dir "状态层演示.layout.ini"))
    (if (findfile f) (vl-file-delete f)))
  (princ "\n[FDCLSTATERESET] 已清除状态层演示的保存记录")
  (princ)
)

(princ "\n[FDCL] 已加载 fdcl-ui-state-demo：FDCLSTATE 打开窗口，FDCLSTATERESET 清除保存记录")
(princ)
