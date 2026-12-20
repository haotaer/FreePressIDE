;;; fdcl-cad-v2-demo.lsp —— fdcl:cad-* 互动基础扩展 v2 演示
;;; 用法：
;;;   (command "_NETLOAD" "D:\\FreePressIDE\\FreePressIde.Fdcl.dll")
;;;   (load "fdcl-cad-v2-demo.lsp")
;;;   FDCADGEOM    创建多段线/圆弧/椭圆/多行文字/点并读回属性（可 U 撤销）
;;;   FDCADXFORM   复制/移动/旋转/缩放/镜像/分解演示（可 U 撤销）
;;;   FDCADQUERY   条件查询、块/符号表/布局/视图信息打印
;;;   FDCADX       块定义、块的插入与扩展数据写入/读取/清除（可 U 撤销）
;;;
;;; 说明：单值返回在 AutoLISP 里是单元素表，句柄/计数要 (car ...)；
;;;       句柄列表（cad-find / cad-copy / cad-mirror / cad-explode 等）本身就是表。

(defun c:FDCADGEOM (/ hPoly hArc hEll hMt hPt info)
  (fdcl:cad-undo "begin")
  (fdcl:cad-layer-create "FDCL-DEMO" 3)

  ;; 闭合多段线（点串列表）
  (setq hPoly (car (fdcl:cad-add-polyline
                     '("0,0" "80,0" "80,40" "0,40") T "FDCL-DEMO")))
  ;; 圆弧：圆心 (40,20) 半径 30，从 0° 到 120°
  (setq hArc  (car (fdcl:cad-add-arc 40 20 30 0 120 "FDCL-DEMO")))
  ;; 椭圆：圆心 (150,20) 长半轴 40 短长比 0.5 旋转 15°
  (setq hEll  (car (fdcl:cad-add-ellipse 150 20 40 0.5 15 "FDCL-DEMO")))
  ;; 多行文字
  (setq hMt   (car (fdcl:cad-add-mtext 0 -25 "FDCL CAD v2\n第二行" 3.5 60 "FDCL-DEMO")))
  ;; 点对象（z 省略默认 0）
  (setq hPt   (car (fdcl:cad-add-point 10 10 0 "FDCL-DEMO")))

  (if hPoly
    (progn
      (setq info (fdcl:cad-entity hPoly))
      (princ (strcat "\n[FDCADGEOM] 多段线 " (cdr (assoc "handle" info))
                     " 顶点=" (cdr (assoc "vertices" info))
                     " 闭合=" (cdr (assoc "closed" info))
                     " 长度=" (cdr (assoc "length" info))))))
  (if hArc
    (progn
      (setq info (fdcl:cad-entity hArc))
      (princ (strcat "\n[FDCADGEOM] 圆弧 半径=" (cdr (assoc "radius" info))
                     " 起角=" (cdr (assoc "startangle" info))
                     " 终角=" (cdr (assoc "endangle" info))
                     " 弧长=" (cdr (assoc "length" info))))))
  (if hEll
    (progn
      (setq info (fdcl:cad-entity hEll))
      (princ (strcat "\n[FDCADGEOM] 椭圆 中心=" (cdr (assoc "center" info))
                     " 短长比=" (cdr (assoc "ratio" info))
                     " 长半轴=" (cdr (assoc "majorradius" info))))))
  (if hMt
    (princ (strcat "\n[FDCADGEOM] 多行文字句柄 " hMt
                   " 宽=" (cdr (assoc "width" (fdcl:cad-entity hMt)))
                   " 字高=" (cdr (assoc "height" (fdcl:cad-entity hMt))))))
  (if hPt
    (princ (strcat "\n[FDCADGEOM] 点对象 位置="
                   (cdr (assoc "position" (fdcl:cad-entity hPt))))))

  (fdcl:cad-undo "end")
  (fdcl:cad-zoom "extents")
  (princ "\n[FDCADGEOM] 已创建多段线/圆弧/椭圆/多行文字/点；按 U 可撤销整组。")
  (princ))

(defun c:FDCADXFORM (/ hLine hCopy2 hMir r)
  (fdcl:cad-undo "begin")

  (setq hLine (car (fdcl:cad-add-line 0 0 50 0)))
  (if hLine
    (progn
      ;; 复制两份：向上 30、向下 30
      (setq hCopy2 (fdcl:cad-copy hLine 0 30 0))
      (if hCopy2
        (progn
          (princ (strcat "\n[FDCADXFORM] 复制出 " (itoa (length hCopy2)) " 个实体"))
          ;; 整体右移 20
          (princ (strcat "\n[FDCADXFORM] 移动成功 " (itoa (car (fdcl:cad-move hCopy2 20 0 0))) " 个"))
          ;; 绕 (20,30) 旋转 30 度
          (princ (strcat "\n[FDCADXFORM] 旋转成功 " (itoa (car (fdcl:cad-rotate hCopy2 20 30 30))) " 个"))
          ;; 绕 (20,30) 放大 1.5 倍
          (princ (strcat "\n[FDCADXFORM] 缩放成功 " (itoa (car (fdcl:cad-scale hCopy2 20 30 1.5))) " 个"))
          ;; 以 x=0 竖轴镜像，保留原对象
          (setq hMir (fdcl:cad-mirror hCopy2 0 0 0 1 nil))
          (if hMir (princ (strcat "\n[FDCADXFORM] 镜像生成 " (itoa (length hMir)) " 个实体")))))

      ;; 多段线分解成子图元
      (setq r (car (fdcl:cad-add-polyline '("0,80" "60,80" "60,120") T)))
      (if r
        (progn
          (setq r (fdcl:cad-explode r T))
          (princ (strcat "\n[FDCADXFORM] 多段线分解出 "
                         (if r (itoa (length r)) "0") " 个子图元（原多段线已删除）"))))))

  (fdcl:cad-undo "end")
  (fdcl:cad-zoom "extents")
  (princ "\n[FDCADXFORM] 变换演示完成；按 U 可撤销整组。")
  (princ))

(defun c:FDCADQUERY (/ lines info view layouts)
  ;; 条件查询：模型空间里的直线/多段线/文字，按图层与关键字过滤
  (setq lines (fdcl:cad-find "type=LINE,*TEXT" "space=model" "limit=10"))
  (princ (strcat "\n[FDCADQUERY] cad-find 命中 "
                 (if lines (itoa (length lines)) "0") " 个实体"))

  ;; 块信息 / 符号表 / 布局 / 视图
  (princ (strcat "\n[FDCADQUERY] 块数量：" (itoa (length (fdcl:cad-blocks)))))
  (princ (strcat "\n[FDCADQUERY] 线型：" (vl-prin1-to-string (fdcl:cad-linetypes))))
  (princ (strcat "\n[FDCADQUERY] 文字样式：" (vl-prin1-to-string (fdcl:cad-textstyles))))
  (princ (strcat "\n[FDCADQUERY] 标注样式：" (vl-prin1-to-string (fdcl:cad-dimstyles))))
  (setq layouts (fdcl:cad-layouts))
  (princ (strcat "\n[FDCADQUERY] 布局：" (vl-prin1-to-string layouts)))
  (princ (strcat "\n[FDCADQUERY] 当前布局：" (car (fdcl:cad-layout))))

  (setq view (fdcl:cad-view))
  (princ (strcat "\n[FDCADQUERY] 当前视图 中心=" (cdr (assoc "center" view))
                 " 高=" (cdr (assoc "height" view))
                 " 宽=" (cdr (assoc "width" view))))

  ;; 图层重命名演示（建临时图层再改名）
  (fdcl:cad-layer-create "FDCL-OLD" 5)
  (if (fdcl:cad-layer-rename "FDCL-OLD" "FDCL-NEW")
    (progn
      (princ "\n[FDCADQUERY] 图层重命名 FDCL-OLD -> FDCL-NEW 成功")
      (fdcl:cad-layer-delete "FDCL-NEW")))
  (princ "\n[FDCADQUERY] 查询演示完成。")
  (princ))

(defun c:FDCADX (/ blk hIns info xd)
  (fdcl:cad-undo "begin")

  ;; 建空块定义 → 查看信息 → 插入
  (fdcl:cad-block-create "FDCL-XBLK" 10 20)
  (setq info (fdcl:cad-block-info "FDCL-XBLK"))
  (if info
    (princ (strcat "\n[FDCADX] 块 FDCL-XBLK 基点=" (cdr (assoc "base" info))
                   " 实体数=" (cdr (assoc "entities" info))
                   " 内容=" (cdr (assoc "contents" info)))))

  (setq hIns (car (fdcl:cad-insert "FDCL-XBLK" 0 0)))
  (if hIns
    (progn
      (princ (strcat "\n[FDCADX] 已插入块参照：" hIns))
      ;; 写扩展数据：字符串 / 整数 / 实数 / 3D 点
      (if (fdcl:cad-xdata-set hIns "FDCL_DEMO" "标签文本" 42 3.14159 '(1 2 3))
        (progn
          (setq xd (fdcl:cad-xdata-get hIns "FDCL_DEMO"))
          (princ "\n[FDCADX] XData 读回：")
          (foreach row xd
            (princ (strcat "\n          app=" (nth 0 row)
                           " code=" (nth 1 row)
                           " value=" (nth 2 row))))
          ;; 清掉该应用的数据
          (fdcl:cad-xdata-clear hIns "FDCL_DEMO")
          (if (null (fdcl:cad-xdata-get hIns "FDCL_DEMO"))
            (princ "\n[FDCADX] 指定应用 XData 已清除"))))
      ;; 普通块没有属性，cad-attribs 安全返回 nil
      (if (null (fdcl:cad-attribs hIns))
        (princ "\n[FDCADX] 该块无块属性（cad-attribs 返回 nil）"))))

  (fdcl:cad-undo "end")
  (princ "\n[FDCADX] 块与 XData 演示完成；按 U 可撤销整组。")
  (princ))

(princ "\n[fdcl-cad-v2-demo] 已加载：FDCADGEOM / FDCADXFORM / FDCADQUERY / FDCADX")
(princ)
