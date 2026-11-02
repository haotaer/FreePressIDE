;;; ============================================================================
;;; FreePress IDE — CAD 侧加载器（FreeDebugger.lsp）
;;; ----------------------------------------------------------------------------
;;; 作用：加载 CAD 侧调试器（FreeLispDebugger.dll）与 FDCL 运行时（FreePressIde.Fdcl.dll）。
;;; 规则：只判断 dll 文件是否存在，存在即加载；不判断 .NET 版本（两者均为 net4.8）。
;;;
;;; dll 目录解析顺序：
;;;   1) 环境变量 FREEPRESS_DLL_DIR（推荐：把两个 dll 拷到同一目录并指向它）
;;;   2) 未设置时回退到本文件所在目录（需要本文件已在 CAD 支持搜索路径中）
;;;
;;; 默认 dll 构建位置（调试用，拷贝到统一目录前可直接引用）：
;;;   D:\FreePressIDE\FreeDebugger\bin\Release\FreeLispDebugger.dll
;;;   D:\FreePressIDE\FreeFdclRuntime\bin\Release\FreePressIde.Fdcl.dll
;;;
;;; 用法：
;;;   (load "FreeDebugger.lsp")   ; 首次载入
;;;   FREEPRESSLOAD               ; 加载调试器 + FDCL 运行时
;;; ============================================================================

;; 去掉尾部反斜杠/斜杠
(defun FreePress:TrimTrailingSlash ( s / n )
  (setq n (strlen s))
  (while (and (> n 0) (member (substr s n 1) '("\\" "/")))
    (setq s (substr s 1 (1- n)) n (1- n)))
  s
)

;; 解析 dll 目录
(defun FreePress:ResolveDllDir ( / dir lf )
  (setq dir (getenv "FREEPRESS_DLL_DIR"))
  (cond
    ((and dir (/= dir "")) (FreePress:TrimTrailingSlash dir))
    (T
      (setq lf (findfile "FreeDebugger.lsp"))
      (if lf (FreePress:TrimTrailingSlash (vl-filename-directory lf)) nil)
    )
  )
)

;; 加载单个 net4.8 dll：存在才 NETLOAD
(defun FreePress:LoadDll ( dir name / path )
  (if dir
    (progn
      (setq path (strcat dir "\\" name))
      (if (findfile path)
        (progn
          (vl-catch-all-apply
            (function (lambda () (command "_.NETLOAD" path))))
          (princ (strcat "\n[FreePress] 已加载 " name)))
        (princ (strcat "\n[FreePress] 未找到 " name "：" path))))
    (princ "\n[FreePress] 无法定位 dll 目录")
  )
)

;; 加载调试器 + FDCL 运行时
(defun C:FREEPRESSLOAD ( / dir )
  (setq dir (FreePress:ResolveDllDir))
  (FreePress:LoadDll dir "FreeLispDebugger.dll")
  (FreePress:LoadDll dir "FreePressIde.Fdcl.dll")
  (princ)
)

(princ "\n[FreePress] 加载器已就绪。输入 FREEPRESSLOAD 加载调试器与 FDCL 运行时。")
(princ)
