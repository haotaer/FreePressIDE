;;; dcl-all-tiles.lsp
;;; 配套 dcl-all-tiles.dcl：标准 AutoLISP DCL 全瓦片演示。
;;; 命令：DCLALL      打开主对话框（全瓦片）
;;;       DCLALLONLY  只演示 ok_only
;;;       DCLALLCANCEL 只演示 ok_cancel
;;;       DCLALLERR   只演示 ok_cancel_ertile
;;; 依赖：dcl-all-tiles.dcl 与本文件在同一支持路径；不需要 FDCL 运行时。

(defun dcl-all-path ( / p)
  (setq p (findfile "dcl-all-tiles.dcl"))
  (if (null p)
    (setq p (strcat (getvar "dwgprefix") "dcl-all-tiles.dcl"))
  )
  p
)

(defun dcl-all-check ( / name width)
  (setq name (get_tile "eb_name")
        width (atof (get_tile "eb_width")))
  (cond
    ((= name "")
     (set_tile "err_msg" "名称不能为空。")
     (mode_tile "eb_name" 2)
    )
    ((<= width 0.0)
     (set_tile "err_msg" "宽度必须大于 0。")
     (mode_tile "eb_width" 2)
    )
    (T
     (set_tile "err_msg" "")
     (done_dialog 1)
    )
  )
)

(defun dcl-all-help ()
  (alert (strcat "DCL 全瓦片示例\n\n"
                 "本对话框演示：容器、输入、选择、按钮、文本、图像、占位、错误行。\n"
                 "点“确定”会校验名称与宽度；点“取消”直接返回。"))
)

(defun dcl-all-button ()
  (alert "普通 button 的 action_tile 回调已触发。")
)

(defun dcl-all-pick ()
  (alert "image_button 的 action_tile 回调已触发。\n实际项目里可在这里调用拾取函数。")
)

(defun dcl-all-fill-lists ()
  ;; start_list 的 2 = 追加；popup_list / list_box 都适用。
  (start_list "pl_material" 2)
  (add_list "SPCC")
  (add_list "S355MC")
  (add_list "HC800LA")
  (end_list)
  (set_tile "pl_material" "0")

  (start_list "lb_layers" 2)
  (add_list "0")
  (add_list "轮廓线")
  (add_list "中心线")
  (add_list "隐藏线")
  (end_list)
)

(defun dcl-all-draw-preview ( / w h)
  (setq w (dimx_tile "img_preview")
        h (dimy_tile "img_preview"))
  (start_image "img_preview")
  (fill_image 0 0 w h 7)
  ;; 画一个简单的“零件轮廓”：外框 + 两条中心线 + 一个圆（用折线近似）。
  (vector_image 2 2 (1- w) 2 1)
  (vector_image (1- w) 2 (1- w) (1- h) 1)
  (vector_image (1- w) (1- h) 2 (1- h) 1)
  (vector_image 2 (1- h) 2 2 1)
  (vector_image 2 (/ h 2) (1- w) (/ h 2) 3)
  (vector_image (/ w 2) 2 (/ w 2) (1- h) 3)
  (vector_image (/ w 3) (/ h 3) (/ (* 2 w) 3) (/ h 3) 5)
  (vector_image (/ (* 2 w) 3) (/ h 3) (/ (* 2 w) 3) (/ (* 2 h) 3) 5)
  (end_image)
)

(defun dcl-all-run (dialogName / dclId result saved)
  (setq dclId (load_dialog (dcl-all-path)))
  (if (< dclId 0)
    (progn
      (princ "\nDCLALL：load_dialog 失败，确认 dcl-all-tiles.dcl 在支持路径里。")
      (princ)
    )
    (progn
      (if (not (new_dialog dialogName dclId))
        (progn
          (princ (strcat "\nDCLALL：new_dialog 失败：" dialogName))
          (unload_dialog dclId)
        )
        (progn
          (cond
            ((= dialogName "all_tiles")
             (set_tile "eb_name" "FreePress")
             (set_tile "eb_width" "100")
             (set_tile "eb_boxed_row" "分组行里的编辑框")
             (set_tile "eb_concat" "拼接值")
             (set_tile "err_msg" "")
             (dcl-all-fill-lists)
             (dcl-all-draw-preview)
             (action_tile "accept" "(dcl-all-check)")
             (action_tile "cancel" "(done_dialog 0)")
             (action_tile "help" "(dcl-all-help)")
             (action_tile "btn_boxed_row" "(dcl-all-button)")
             (action_tile "ib_pick" "(dcl-all-pick)")
            )
            ((= dialogName "ertile_dialog")
             (set_tile "err_ertile" "这是 errtile 的初始提示。")
             (action_tile "accept" "(done_dialog 1)")
             (action_tile "cancel" "(done_dialog 0)")
            )
            (T
             (action_tile "accept" "(done_dialog 1)")
             (action_tile "cancel" "(done_dialog 0)")
            )
          )
          (setq result (start_dialog))
          (if (and (= dialogName "all_tiles") (= result 1))
            (setq saved (list (get_tile "eb_name")
                              (get_tile "eb_width")
                              (get_tile "pl_material")
                              (get_tile "sl_tolerance")))
          )
          (unload_dialog dclId)
          (if (= dialogName "all_tiles")
            (if (= result 1)
              (princ (strcat "\nDCLALL 返回：名称=" (nth 0 saved)
                             "，宽度=" (nth 1 saved)
                             "，材料索引=" (nth 2 saved)
                             "，公差=" (nth 3 saved)))
              (princ "\nDCLALL 返回：用户取消。")
            )
            (princ (strcat "\n" dialogName " 返回码：" (itoa result)))
          )
        )
      )
      (princ)
    )
  )
)

(defun c:DCLALL () (dcl-all-run "all_tiles") (princ))
(defun c:DCLALLONLY () (dcl-all-run "only_dialog") (princ))
(defun c:DCLALLCANCEL () (dcl-all-run "cancel_dialog") (princ))
(defun c:DCLALLERR () (dcl-all-run "ertile_dialog") (princ))

(princ "\ndcl-all-tiles.lsp 已加载：DCLALL / DCLALLONLY / DCLALLCANCEL / DCLALLERR")
(princ)
