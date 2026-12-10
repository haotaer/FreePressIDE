;;; fdcl-file-demo.lsp
;;; FDCL 文件工程示例：加载 fdcl-file-demo.fdcl，走 dcl-Project-Load / dcl-Form-Show。
;;; 准备：NETLOAD 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll
;;; 命令：FDCLFILE
;;;
;;; 事件命名规则：c:<项目key>/<表单>/<控件>#On<事件>
;;; 本例显式把项目 key 定为 FDCLFILE，所以回调名是确定的。

(defun c:FDCLFILE ( / file key)
  (setq file (findfile "fdcl-file-demo.fdcl"))
  (if (null file)
    (progn
      (princ "\nFDCLFILE：找不到 fdcl-file-demo.fdcl（应与本 LSP 同目录，且在支持路径里）。")
      (princ)
    )
    (progn
      (setq key (dcl-Project-Load file T "FDCLFILE"))
      (if key
        (progn
          (if (dcl-Form-Show "FDCLFILE/FileDemo")
            (princ "\nFDCLFILE：文件工程已打开（非模态）。点确定/取消关闭。")
            (princ "\nFDCLFILE：dcl-Form-Show 失败，检查表单名 FDCLFILE/FileDemo。")
          )
        )
        (princ "\nFDCLFILE：dcl-Project-Load 失败，确认 .fdcl 是合法 JSON。")
      )
      (princ)
    )
  )
)

(defun c:FDCLFILE/FileDemo#OnInitialize ()
  (dcl-Control-SetText "FDCLFILE/FileDemo/lblStatus" "OnInitialize：文件工程加载完成。")
  (princ "\n[FDCLFILE] OnInitialize")
)

(defun c:FDCLFILE/FileDemo/btnOk#OnClicked ()
  (princ (strcat "\n[FDCLFILE] 名称=" (dcl-Control-GetText "FDCLFILE/FileDemo/txtName")
                 "，材料索引=" (dcl-Control-GetValue "FDCLFILE/FileDemo/cboMat")
                 "，补偿=" (dcl-Control-GetValue "FDCLFILE/FileDemo/chkComp")))
  (dcl-Form-Close "FDCLFILE/FileDemo" "ok")
)

(defun c:FDCLFILE/FileDemo/btnCancel#OnClicked ()
  (princ "\n[FDCLFILE] 用户取消。")
  (dcl-Form-Close "FDCLFILE/FileDemo" "cancel")
)

(defun c:FDCLFILE/FileDemo#OnClose ()
  (princ "\n[FDCLFILE] 表单已关闭。")
)

(princ "\nfdcl-file-demo.lsp 已加载：FDCLFILE")
(princ)
