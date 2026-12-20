;;; fdcl-cad-demo.lsp —— fdcl:cad-* 与 CAD 互动基础扩展演示
;;; 用法：
;;;   (command "_NETLOAD" "D:\\FreePressIDE\\FreePressIde.Fdcl.dll")
;;;   (load "fdcl-cad-demo.lsp")
;;;   FDCAD       打印当前图档信息、当前图层与模型空间实体数量
;;;   FDCADDEMO   创建一个图层与直线/圆/文字（可用 U 一次撤销整组），并读出实体属性
;;;   FDCADPICK   点选一个实体并打印它的句柄、类型、图层、颜色、范围
;;;
;;; 说明：单值返回在 AutoLISP 里是单元素表，句柄要 (car ...)；
;;;       关联表用 (cdr (assoc "键" alist)) 取值；句柄列表/行表本身就是表。

(defun c:FDCAD (/ info)
  (if (setq info (fdcl:cad-info))
    (progn
      (princ (strcat "\n[FDCAD] 图名：" (cdr (assoc "name" info))))
      (princ (strcat "\n        路径：" (cdr (assoc "path" info))))
      (princ (strcat "\n        产品/版本：" (cdr (assoc "product" info))
                     " / " (cdr (assoc "version" info))))
      (princ (strcat "\n        当前图层：" (cdr (assoc "layer" info))
                     "，单位代码：" (cdr (assoc "units" info))))
      (princ (strcat "\n        模型空间实体数：" (cdr (assoc "entities" info))))
      (if (cdr (assoc "extents" info))
        (princ (strcat "\n        图档范围：" (cdr (assoc "extents" info)))))
      (princ (strcat "\n        已打开图形：" (vl-prin1-to-string (fdcl:cad-docs))))
      (princ "\n        图层表：")
      (foreach row (fdcl:cad-layers)
        (princ (strcat "\n          " (car row)
                       "  颜色=" (nth 4 row)
                       "  线型=" (nth 5 row)
                       (if (= (nth 1 row) "0") "  [关]" "")
                       (if (= (nth 2 row) "1") "  [冻结]" "")
                       (if (= (nth 3 row) "1") "  [锁定]" "")))))
    (princ "\n[FDCAD] 当前没有活动图形"))
  (princ))

(defun c:FDCADDEMO (/ hLine hCircle hText info)
  ;; 整组操作包在一个撤销标记里，执行后按 U 可整体回退
  (fdcl:cad-undo "begin")

  (fdcl:cad-layer-create "FDCL-DEMO" 3)
  (fdcl:cad-layer-current "FDCL-DEMO")

  (setq hLine   (car (fdcl:cad-add-line 0 0 100 0)))
  (setq hCircle (car (fdcl:cad-add-circle 50 30 20)))
  (setq hText   (car (fdcl:cad-add-text 0 -20 "FDCL CAD Demo" 4)))

  ;; 改属性：直线放到 0 层并设颜色
  (if hLine
    (progn
      (fdcl:cad-entity-set hLine "layer" "0")
      (fdcl:cad-entity-set hLine "color" "1")))

  ;; 读回实体属性
  (if hText
    (progn
      (setq info (fdcl:cad-entity hText))
      (princ (strcat "\n[FDCADDEMO] 文字句柄 " (cdr (assoc "handle" info))
                     "，内容=" (cdr (assoc "text" info))
                     "，字高=" (cdr (assoc "height" info))))))
  (if hCircle
    (progn
      (setq info (fdcl:cad-entity hCircle))
      (princ (strcat "\n[FDCADDEMO] 圆心 " (cdr (assoc "center" info))
                     "，半径=" (cdr (assoc "radius" info))))))

  (fdcl:cad-undo "end")
  (fdcl:cad-zoom "extents")
  (princ (strcat "\n[FDCADDEMO] 已创建 line/circle/text，并切到图层 FDCL-DEMO；按 U 可撤销整组。"))
  (princ))

(defun c:FDCADPICK (/ h info)
  (if (setq h (car (fdcl:cad-pick "选择一个实体")))
    (if (setq info (fdcl:cad-entity h))
      (progn
        (princ (strcat "\n[FDCADPICK] 句柄：" (cdr (assoc "handle" info))
                       "  类型：" (cdr (assoc "type" info))
                       "  图层：" (cdr (assoc "layer" info))
                       "  颜色：" (cdr (assoc "color" info))))
        (if (cdr (assoc "extents" info))
          (princ (strcat "\n              范围：" (cdr (assoc "extents" info)))))
        (if (cdr (assoc "text" info))
          (princ (strcat "\n              文字：" (cdr (assoc "text" info)))))
        (if (cdr (assoc "name" info))
          (princ (strcat "\n              块名：" (cdr (assoc "name" info)))))
        (if (cdr (assoc "length" info))
          (princ (strcat "\n              长度：" (cdr (assoc "length" info))))))
      (princ "\n[FDCADPICK] 无法读取该实体"))
    (princ "\n[FDCADPICK] 已取消"))
  (princ))

(princ "\n[fdcl-cad-demo] 已加载：FDCAD / FDCADDEMO / FDCADPICK")
(princ)
