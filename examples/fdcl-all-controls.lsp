;;; ============================================================================
;;; fdcl-all-controls.lsp —— 一次性铺出 FDCL 全部 61 类控件，每个控件都带自己的属性
;;;
;;; 准备：NETLOAD 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll
;;; 用法：
;;;   (load "fdcl-all-controls.lsp")
;;;   FDC   → 打开演示对话框（5 列 13 行，彩色 + 渐变/投影/发光）
;;;   FDCB  → 只构建不显示，命令行打印构建结果（自检 / 排错用）
;;;
;;; 外观属性速查（Fdcl 扩展，DCL/ODCL 没有）：
;;;   background=#RRGGBB        底色                foreground=#RRGGBB   文字色
;;;   gradient=#A|#B            渐变底色（两色）     gradient_angle=45   渐变角度
;;;   corner_radius=8           圆角                border_color=#CBD5E1 / border_thickness=1
;;;   shadow=#000000,10,0.35,4  投影：颜色,模糊,不透明度,偏移
;;;   glow=#22C55E,14,0.85      外发光：颜色,模糊,不透明度
;;;   font_size=12 / font_weight=bold / font_bold=true / font_italic=true / font_family=微软雅黑
;;;   accent=#2563EB            主色（按钮底色）    variant=primary|secondary
;;;   opacity=0.85              半透明            tooltip=提示文字
;;; 属性写成 "名=值"，多值用竖线 | 分隔；数字/布尔按字符串传，运行时自动转换。
;;; ============================================================================

;;; ---- 控件清单：(类型 显示文字 属性1 属性2 … 属性6) ----
(setq fdcl-demo:*cells*
  '(
    ;; ---------- 容器 9 ----------
    ("grid"         "网格容器"
     "columns=名称|数量" "background=#EFF6FF" "border_color=#93C5FD" "border_thickness=1" "corner_radius=8")
    ("stackpanel"   "栈面板"
     "orientation=Horizontal" "background=#F0FDF4" "corner_radius=8" "padding=6")
    ("tabcontrol"   "选项卡"
     "background=#FEF3C7" "border_color=#F59E0B" "border_thickness=1")
    ("tabitem"      "选项页"
     "header=页1" "background=#FFFBEB" "foreground=#92400E")
    ("groupbox"     "分组框"
     "header=分组标题" "foreground=#1D4ED8" "font_weight=bold" "font_size=13")
    ("expander"     "折叠组"
     "header=点我展开" "isexpanded=true" "foreground=#7C3AED" "font_bold=true")
    ("scrollviewer" "滚动视图"
     "background=#FAF5FF" "border_color=#C4B5FD" "border_thickness=1")
    ("canvas"       "画布"
     "background=#ECFEFF" "border_color=#22D3EE" "border_thickness=1")
    ("card"         "卡片"
     "header=卡片标题" "gradient=#FFFFFF|#E0F2FE" "gradient_angle=90"
     "corner_radius=10" "shadow=#0EA5E9,14,0.28,3")

    ;; ---------- 输入 6 ----------
    ("textbox"      "文本框"
     "text=100" "placeholder=请输入" "background=#FFFFFF" "border_color=#3B82F6"
     "border_thickness=1" "font_size=13")
    ("numeric"      "数字框"
     "value=12" "minimum=0" "maximum=100" "step=1" "foreground=#0F766E" "font_weight=bold")
    ("password"     "密码框"
     "placeholder=输入密码" "background=#FFF1F2" "border_color=#FB7185" "border_thickness=1")
    ("richtext"     "富文本框"
     "text=富文本内容" "background=#FFFBEB" "foreground=#78350F" "font_italic=true")
    ("combo"        "下拉框"
     "items=粗冲|精冲|折弯" "selectedindex=0" "background=#F5F3FF" "foreground=#5B21B6")
    ("autocomplete" "自动补全"
     "items=DX53D|S355MC|S135081" "text=S355MC" "foreground=#0369A1" "font_size=12")

    ;; ---------- 选择 8 ----------
    ("checkbox"     "复选框"
     "content=启用补偿" "ischecked=true" "foreground=#15803D" "font_bold=true")
    ("radio"        "单选钮"
     "content=模具 A" "ischecked=true" "foreground=#B91C1C")
    ("togglebutton" "开关"
     "content=自动计算" "ischecked=true" "background=#DCFCE7" "foreground=#166534" "corner_radius=14")
    ("listbox"      "列表框"
     "items=项一|项二|项三" "selectedindex=1" "background=#FFFFFF"
     "border_color=#A78BFA" "border_thickness=1")
    ("checkedlist"  "勾选列表"
     "items=尺寸|公差|材质" "checkedindices=0|2" "foreground=#1E40AF")
    ("listview"     "列表视图"
     "columns=名称|数量" "items=螺钉|4" "background=#F8FAFC")
    ("tree"         "树控件"
     "items=根节点" "foreground=#065F46" "font_size=12")
    ("datagrid"     "数据网格"
     "columns=名称|数量|备注" "background=#FFFFFF" "border_color=#94A3B8" "border_thickness=1")

    ;; ---------- 按钮 4（渐变 / 投影 / 发光） ----------
    ("button"       "按钮"
     "variant=primary" "gradient=#2563EB|#60A5FA" "gradient_angle=45"
     "corner_radius=8" "shadow=#1D4ED8,12,0.35,4" "foreground=#FFFFFF")
    ("imagebutton"  "图像按钮"
     "content=图标按钮" "gradient=#7C3AED|#C4B5FD" "gradient_angle=60"
     "corner_radius=8" "glow=#8B5CF6,14,0.75" "foreground=#FFFFFF")
    ("link"         "链接按钮"
     "content=打开帮助" "navigateurl=https://www.autodesk.com"
     "foreground=#0EA5E9" "font_underline=true" "font_size=12")
    ("splitbutton"  "分割按钮"
     "content=更多" "items=选项A|选项B" "gradient=#059669|#6EE7B7"
     "gradient_angle=45" "foreground=#FFFFFF" "corner_radius=8")

    ;; ---------- 数值 3 ----------
    ("slider"       "滑块"
     "value=40" "minimum=0" "maximum=100" "accent=#F97316")
    ("progress"     "进度条"
     "value=65" "maximum=100" "showtext=true" "gradient=#22C55E|#A3E635" "gradient_angle=0")
    ("rating"       "评分"
     "value=4" "maximum=5" "foreground=#F59E0B" "font_size=16")

    ;; ---------- 日期时间 3 ----------
    ("date"         "日期选择"
     "selecteddate=2026-12-08" "format=yyyy-MM-dd" "background=#EFF6FF" "border_thickness=1")
    ("time"         "时间选择"
     "value=08:30" "format=HH:mm" "foreground=#7C2D12" "font_weight=bold")
    ("calendar"     "日历"
     "selecteddate=2026-12-08" "background=#FFFFFF" "border_color=#FDA4AF" "border_thickness=1")

    ;; ---------- 文本装饰 4 ----------
    ("label"        "标签"
     "text=标签文字" "bold=true" "foreground=#DB2777" "font_size=14" "font_italic=true")
    ("textblock"    "文本块"
     "text=这一行是文本块，可自动换行" "textwrapping=Wrap"
     "foreground=#334155" "font_size=12")
    ("hyperlink"    "超链接"
     "text=访问官网" "navigateurl=https://www.autodesk.com"
     "foreground=#2563EB" "font_underline=true")
    ("badge"        "徽章"
     "text=NEW" "background=#EF4444" "foreground=#FFFFFF" "corner_radius=9"
     "shadow=#B91C1C,8,0.4,2")

    ;; ---------- 图像 2 ----------
    ("image"        "图像"
     "stretch=Uniform" "background=#F1F5F9" "border_color=#CBD5E1" "border_thickness=1")
    ("icon"         "图标"
     "iconsize=24" "foreground=#8B5CF6")

    ;; ---------- 交互 4 ----------
    ("color"        "颜色选择"
     "color=#2563EB" "border_color=#2563EB" "border_thickness=1" "corner_radius=6")
    ("file"         "文件选择"
     "filter=所有文件|*.*" "title=选择文件" "background=#FFFFFF" "foreground=#0F172A")
    ("folder"       "文件夹选择"
     "path=D:\\FreePressIDE" "foreground=#475569" "border_color=#E2E8F0" "border_thickness=1")
    ("font"         "字体选择"
     "fontname=宋体" "fontsize=10" "background=#FFFBEB" "foreground=#78350F")

    ;; ---------- 布局 2 ----------
    ("separator"    "分隔线"
     "background=#CBD5E1" "border_thickness=1")
    ("spacer"       "占位空白"
     "background=#F8FAFC")

    ;; ---------- 状态 2 ----------
    ("statusbar"    "状态栏"
     "text=就绪" "background=#E0E7FF" "foreground=#3730A3" "font_size=11")
    ("toolbar"      "工具条"
     "items=新建|打开|保存" "background=#F1F5F9" "border_color=#CBD5E1" "border_thickness=1")

    ;; ---------- 复合按钮行 4 ----------
    ("okonly"       "仅确定"
     "accepttext=确定" "accent=#22C55E")
    ("okcancel"     "确定/取消"
     "accepttext=确定" "canceltext=取消" "accent=#2563EB")
    ("okcancelhelp" "确定/取消/帮助"
     "accepttext=确定" "canceltext=取消" "helptext=帮助" "accent=#8B5CF6")
    ("okcancelerror" "确定/取消/错误行"
     "accepttext=确定" "canceltext=取消" "errortext=示例错误" "accent=#EF4444")

    ;; ---------- 高级 7 ----------
    ("propertygrid" "属性网格"
     "selectedobject=Line" "background=#FFFFFF" "border_color=#94A3B8" "border_thickness=1")
    ("transfer"     "穿梭框"
     "items=左侧一|左侧二" "rightitems=右侧一" "lefttitle=可选"
     "background=#F8FAFC" "foreground=#1E293B")
    ("stepbar"      "步骤条"
     "steps=选料|粗冲|精冲|检验" "current=2" "foreground=#0E7490" "font_size=11")
    ("timeline"     "时间线"
     "items=下料|冲孔|折弯" "foreground=#9333EA" "font_size=11")
    ("badge2"       "角标"
     "text=3" "background=#F97316" "foreground=#FFFFFF" "glow=#FB923C,12,0.8")
    ("shield"       "盾牌标识"
     "text=安全" "gradient=#047857|#34D399" "gradient_angle=45"
     "foreground=#FFFFFF" "corner_radius=10" "shadow=#065F46,10,0.35,3")

    ;; ---------- .NET 扩展 4 ----------
    ("webbrowser"   "浏览器"
     "url=about:blank" "border_color=#CBD5E1" "border_thickness=1")
    ("menu"         "菜单"
     "items=文件|编辑|帮助" "background=#F1F5F9" "foreground=#1E3A8A" "font_size=12")
    ("contextmenu"  "右键菜单"
     "items=复制|粘贴" "foreground=#7C2D12")
    ("notifyicon"   "托盘图标"
     "tooltip=FDCL 演示托盘")
  )
)

;;; ---- 网格：5 列，行高 78 ----
(setq fdcl-demo:col-width 248
      fdcl-demo:cell-width 238
      fdcl-demo:cell-height 68
      fdcl-demo:cols 5)

;;; ---- 句柄归一：AutoLISP 侧 fdcl:ui-new 返回的是 ("ui:1") 这样的表，取首元素 ----
(defun fdcl-demo:handle (v)
  (if (listp v) (car v) v)
)

;;; ---- 按索引算坐标 ----
(defun fdcl-demo:place (i / col row)
  (setq col (rem i fdcl-demo:cols)
        row (/ i fdcl-demo:cols))
  (list (+ 14 (* col fdcl-demo:col-width))
        (+ 14 (* row 78)))
)

;;; ---- 加一个控件（不用 apply：LispFunction 走 apply 会把整串参数当成一个 list，报“参数 0 类型错误”）----
(defun fdcl-demo:add (f type label x y props / n w h)
  (setq n (length props)
        w fdcl-demo:cell-width
        h fdcl-demo:cell-height)
  (cond
    ((= n 0) (fdcl:ui-add f type type x y w h label))
    ((= n 1) (fdcl:ui-add f type type x y w h label (nth 0 props)))
    ((= n 2) (fdcl:ui-add f type type x y w h label (nth 0 props) (nth 1 props)))
    ((= n 3) (fdcl:ui-add f type type x y w h label (nth 0 props) (nth 1 props) (nth 2 props)))
    ((= n 4) (fdcl:ui-add f type type x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props)))
    ((= n 5) (fdcl:ui-add f type type x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props)))
    (t       (fdcl:ui-add f type type x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props) (nth 5 props))))
)

;;; ---- 构建对话框，返回表单句柄 ----
(defun fdcl-demo:build ( / f i pos ok total)
  (setq f (fdcl-demo:handle
            (fdcl:ui-new "FDCL 全部控件演示（61 类 · 彩色 · 特效）" 1268 1040
                         "theme=light" "accent=#2563EB" "resizable=true"
                         "background=#F8FAFC" "corner_radius=12")))
  (setq i 0 ok 0 total 0)
  (foreach cell fdcl-demo:*cells*
    (setq pos (fdcl-demo:place i))
    (if (fdcl-demo:add f (car cell) (cadr cell) (car pos) (cadr pos) (cddr cell))
      (setq ok (1+ ok)))
    (setq total (1+ total) i (1+ i)))
  (princ (strcat "\nFDCL 构建：" (itoa total) " 类，成功 " (itoa ok) "，失败 "
                 (itoa (- total ok))))
  f
)

;;; ---- 事件回调示例（无参数，值用 fdcl:ui-value 取）----
(defun fdcl-demo:on-button ()
  (alert "FDCL 演示：普通按钮的回调已经触发。")
)

(defun fdcl-demo:on-accept ()
  (princ "\nFDCL 演示：点了确定（accept）。")
)

;;; ---- 命令：只构建不显示（自检用）----
(defun c:FDCB (/ f)
  (setq f (fdcl-demo:build))
  (princ (strcat "\n表单句柄：" f "（未显示，可直接 (fdcl:ui-show \"" f "\") 打开）"))
  (princ)
)

;;; ---- 命令：构建并显示 ----
(defun c:FDC (/ f)
  (setq f (fdcl-demo:build))

  ;; 事件：普通按钮 / 确定按钮
  (fdcl:ui-on f "button" "click" "fdcl-demo:on-button")
  (fdcl:ui-on f "okcancel" "accept" "fdcl-demo:on-accept")

  ;; 键位：Esc 触发「确定/取消」里的取消
  (fdcl:ui-key f "esc" "okcancel")

  (if (fdcl:ui-show f)
    (princ "\nFDCL 全部控件演示已打开：点任意「确定/取消」按钮关闭。")
    (princ "\n打开失败，先看命令行上面的 fdcl:ui-show 报错。"))
  (princ)
)

(princ "\nFDCL 全部控件演示已加载：FDC 打开对话框，FDCB 只构建。")
(princ)

