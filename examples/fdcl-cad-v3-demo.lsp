;;; fdcl-cad-v3-demo.lsp —— fdcl:cad-* 互动扩展 v3 演示
;;; 用法：
;;;   (command "_NETLOAD" "D:\\FreePressIDE\\FreePressIde.Fdcl.dll")
;;;   (load "fdcl-cad-v3-demo.lsp")
;;;   FDCADV3     几何辅助（距离/方向角/极坐标/中点）+ 线性/对齐/半径标注（可 U 撤销）
;;;   FDCADTEXT   批量替换文字、批量改图层、文字包围盒、块重命名与块内实体查询
;;;   FDCADXREF   外部参照查询；设置 FDCL_XREF_FILE 环境变量后演示附着与拆离
;;;
;;; 说明：单值返回在 AutoLISP 里是单元素表，句柄/数值要 (car ...)；句柄列表/行表直接是表。

(defun c:FDCADV3 (/ d ang pt mid hLine hDim)
  (fdcl:cad-undo "begin")
  (fdcl:cad-layer-create "FDCL-V3" 4)

  ;; 纯数学辅助：不依赖图档，可当计算器用
  (setq d   (car (fdcl:cad-geom-dist 0 0 30 40)))     ; 50.0
  (setq ang (car (fdcl:cad-geom-angle 0 0 30 40)))    ; 约 53.13 度
  (setq pt  (car (fdcl:cad-geom-polar 10 10 45 20)))  ; 极坐标点 "x,y,z"
  (setq mid (car (fdcl:cad-geom-mid 0 0 30 40)))      ; "15,20,0"
  (princ (strcat "\n[FDCADV3] 距离=" (rtos d 2 4)
                 " 方向角=" (rtos ang 2 2)
                 " 极坐标点=" pt
                 " 中点=" mid))

  ;; 画一条基准线，再建三种标注（使用当前标注样式）
  (setq hLine (car (fdcl:cad-add-line 0 0 100 0)))
  (if hLine
    (progn
      (fdcl:cad-entity-set hLine "layer" "FDCL-V3")
      (setq hDim (car (fdcl:cad-add-dimlinear 0 0 100 0 0 -20 0 "L=100")))
      (if hDim (princ (strcat "\n[FDCADV3] 线性标注句柄=" hDim)))
      (setq hDim (car (fdcl:cad-add-dimaligned 0 0 100 40 0 25 "对齐")))
      (if hDim (princ (strcat "\n[FDCADV3] 对齐标注句柄=" hDim)))
      (setq hDim (car (fdcl:cad-add-dimradial 50 0 25 45 12)))
      (if hDim (princ (strcat "\n[FDCADV3] 半径标注句柄=" hDim)))))

  (fdcl:cad-undo "end")
  (fdcl:cad-zoom "extents")
  (princ "\n[FDCADV3] 几何辅助与标注演示完成；按 U 可撤销整组。")
  (princ))

(defun c:FDCADTEXT (/ hTxt n bounds)
  (fdcl:cad-undo "begin")
  (fdcl:cad-layer-create "FDCL-V3" 4)

  (setq hTxt (car (fdcl:cad-add-text 0 10 "FDCL-旧标记" 3.5 "FDCL-V3")))
  (if hTxt
    (progn
      ;; 包围盒 "minx,miny,maxx,maxy"
      (setq bounds (car (fdcl:cad-entity-bounds hTxt)))
      (if bounds (princ (strcat "\n[FDCADTEXT] 文字包围盒=" bounds)))

      ;; 批量替换：只替换 FDCL-V3 图层上的单行/多行文字，返回替换的实体数
      (setq n (car (fdcl:cad-replace-text "旧标记" "新标记" "TEXT,MTEXT" "FDCL-V3")))
      (if n (princ (strcat "\n[FDCADTEXT] 替换文字实体数=" (itoa n))))

      ;; 批量改图层：单个句柄也可包成表，返回实际改动数
      (setq n (car (fdcl:cad-set-layer (list hTxt) "0")))
      (if n (princ (strcat "\n[FDCADTEXT] 改图层实体数=" (itoa n))))))

  ;; 块重命名 + 块内实体查询（空块返回 nil）
  (if (fdcl:cad-block-create "FDCLV3-OLD" 0 0)
    (if (fdcl:cad-block-rename "FDCLV3-OLD" "FDCLV3-NEW")
      (progn
        (princ "\n[FDCADTEXT] 块重命名 FDCLV3-OLD -> FDCLV3-NEW 成功")
        (if (null (fdcl:cad-block-entities "FDCLV3-NEW"))
          (princ "\n[FDCADTEXT] 空块没有实体（cad-block-entities 返回 nil）"))
        (fdcl:cad-block-delete "FDCLV3-NEW"))))

  (fdcl:cad-undo "end")
  (princ "\n[FDCADTEXT] 批量修改演示完成；按 U 可撤销整组。")
  (princ))

(defun c:FDCADXREF (/ xs path h)
  ;; 列出外部参照： (块名 路径 叠加"1/0" 已卸载"1/0")
  (setq xs (fdcl:cad-xrefs))
  (if xs
    (foreach row xs
      (princ (strcat "\n[FDCADXREF] 参照 块=" (nth 0 row)
                     " 路径=" (nth 1 row)
                     " 叠加=" (nth 2 row)
                     " 已卸载=" (nth 3 row))))
    (princ "\n[FDCADXREF] 当前图没有外部参照"))

  ;; 想试附着/拆离：先 (setenv "FDCL_XREF_FILE" "D:/temp/ref.dwg") 再运行
  (setq path (getenv "FDCL_XREF_FILE"))
  (if (and path (/= path "") (findfile path))
    (progn
      (setq h (car (fdcl:cad-xref-attach path "FDCL-XREF-DEMO" 0 0 1 0)))
      (if h
        (progn
          (princ (strcat "\n[FDCADXREF] 已附着 " path "，块参照句柄=" h))
          (fdcl:cad-entity-delete h)
          (if (fdcl:cad-xref-detach "FDCL-XREF-DEMO")
            (princ "\n[FDCADXREF] 已拆离 FDCL-XREF-DEMO")))))
    (princ "\n[FDCADXREF] 设置环境变量 FDCL_XREF_FILE 为存在的 dwg 路径后可演示附着/拆离"))
  (princ))

(princ "\n[fdcl-cad-v3-demo] 已加载：FDCADV3 / FDCADTEXT / FDCADXREF")
(princ)
