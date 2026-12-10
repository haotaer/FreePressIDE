;;; dcl-params.lsp
;;; 配套 dcl-params.dcl：真实项目里常见的“参数 + 校验 + 预览 + 帮助”流程。
;;; 命令：DCLPARAM

(defun dcl-params-path ( / p)
  (setq p (findfile "dcl-params.dcl"))
  (if (null p)
    (setq p (strcat (getvar "dwgprefix") "dcl-params.dcl"))
  )
  p
)

(defun dcl-params-fill ()
  (start_list "mat" 2)
  (add_list "SPCC")
  (add_list "S355MC")
  (add_list "HC800LA")
  (end_list)
  (set_tile "mat" "0")

  (start_list "layers" 2)
  (add_list "0")
  (add_list "轮廓线")
  (add_list "中心线")
  (add_list "隐藏线")
  (add_list "辅助线")
  (end_list)
)

(defun dcl-params-preview ( / w h)
  (setq w (dimx_tile "preview")
        h (dimy_tile "preview"))
  (start_image "preview")
  (fill_image 0 0 w h 7)
  ;; 简单示意：板料 + 冲头 + 两条中心线。
  (vector_image 2 2 (1- w) 2 1)
  (vector_image (1- w) 2 (1- w) (1- h) 1)
  (vector_image (1- w) (1- h) 2 (1- h) 1)
  (vector_image 2 (1- h) 2 2 1)
  (vector_image 4 (/ h 2) (- w 4) (/ h 2) 3)
  (vector_image (/ w 2) 4 (/ w 2) (- h 4) 3)
  (vector_image (/ w 3) (- h 3) (/ (* 2 w) 3) (- h 3) 5)
  (vector_image (/ w 3) (- h 3) (/ w 3) (/ h 2) 5)
  (vector_image (/ (* 2 w) 3) (- h 3) (/ (* 2 w) 3) (/ h 2) 5)
  (end_image)
)

(defun dcl-params-material ()
  (set_tile "err" (strcat "当前材料索引：" (get_tile "mat")))
)

(defun dcl-params-accept ( / thk)
  (setq thk (atof (get_tile "thk")))
  (cond
    ((<= thk 0.0)
     (set_tile "err" "料厚必须大于 0。")
     (mode_tile "thk" 2)
    )
    ((> thk 10.0)
     (set_tile "err" "料厚超过 10 mm，请确认输入。")
     (mode_tile "thk" 2)
    )
    (T
     (set_tile "err" "")
     (done_dialog 1)
    )
  )
)

(defun dcl-params-help ()
  (alert (strcat "冲压参数示例\n\n"
                 "· 材料：popup_list，运行时用 start_list/add_list 填充\n"
                 "· 料厚：edit_box，确定时校验范围\n"
                 "· 公差：slider 与 edit_box 双向同步\n"
                 "· 图层：list_box 多选\n"
                 "· 预览：image + vector_image\n"
                 "· 错误：errtile；帮助：ok_cancel_help"))
)

(defun c:DCLPARAM ( / dclId result saved)
  (setq dclId (load_dialog (dcl-params-path)))
  (if (< dclId 0)
    (progn
      (princ "\nDCLPARAM：load_dialog 失败，确认 dcl-params.dcl 在支持路径里。")
      (princ)
    )
    (progn
      (if (not (new_dialog "param_dialog" dclId))
        (progn
          (princ "\nDCLPARAM：new_dialog 失败。")
          (unload_dialog dclId)
        )
        (progn
          (dcl-params-fill)
          (dcl-params-preview)
          (set_tile "err" "修改参数后点确定；点帮助查看控件说明。")

          (action_tile "mat" "(dcl-params-material)")
          (action_tile "tol" "(set_tile \"tol_text\" $value)")
          (action_tile "accept" "(dcl-params-accept)")
          (action_tile "cancel" "(done_dialog 0)")
          (action_tile "help" "(dcl-params-help)")

          (setq result (start_dialog))
          (if (= result 1)
            (setq saved (list (get_tile "mat")
                              (get_tile "thk")
                              (get_tile "tol_text")
                              (get_tile "layers")
                              (get_tile "comp")
                              (get_tile "mode_auto")))
          )
          (unload_dialog dclId)

          (if (= result 1)
            (princ (strcat "\nDCLPARAM 结果：材料索引=" (nth 0 saved)
                           "，料厚=" (nth 1 saved)
                           "，公差%=" (nth 2 saved)
                           "，图层=" (nth 3 saved)
                           "，补偿=" (nth 4 saved)
                           "，自动=" (nth 5 saved)))
            (princ "\nDCLPARAM：用户取消。")
          )
        )
      )
      (princ)
    )
  )
)

(princ "\ndcl-params.lsp 已加载：DCLPARAM")
(princ)
