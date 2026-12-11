;;; ============================================================================
;;; fdcl-all-controls.lsp —— 一次性铺出 FDCL 全部 61 类控件，明亮高饱和风：
;;;                         五色渐变卡片 + 浅底窗口 + 每格外发光/投影，每个控件都带
;;;                         自己的属性，并且每个控件都能"点出反应"：点了/改了会在
;;;                         状态条和命令行报出「控件键、类型、当前值」。
;;;
;;; 准备：NETLOAD 加载 D:\FreePressIDE\net8\FreePressIde.Fdcl.dll
;;; 用法：
;;;   (load "fdcl-all-controls.lsp")
;;;   FDC   → 打开演示对话框（5 列 13 行 + 底部霓虹状态条）
;;;   FDCB  → 只构建不显示，命令行打印构建结果（自检 / 排错用）
;;;   FDCC  → 关闭演示对话框（等价于点「关闭对话框」）
;;;
;;; ★ 配色规则（想改成自己的色系，只动 fdcl-demo:*cells* 那张表）：
;;;   5 列 = 5 个色系（紫罗兰 / 天青 / 翠绿 / 琥珀 / 玫红），每格都是「同色系
;;;   浅色→深色」渐变；字色按类型分：卡片/文本块这种整块上色的用白字，按钮、
;;;   输入框、下拉框这种白底控件用同色系深色字，避免白字压白底看不见；
;;;   逐行换渐变角度（45→90→135→180），偶数行加 glow（外发光）、奇数行加
;;;   shadow（投影）。窗口底色 #F1F5F9 浅灰，整片因此显亮而不刺眼。
;;;
;;; ★ 关不掉的说明（2026-12 修复）：窗口关掉又冒出来，是「独立界面宿主启动慢 →
;;;   CAD 侧误判超时 → 又补开一个进程内窗口」造成的双窗叠加，不是关不掉。
;;;   运行时已改成：宿主先立管道再建窗，CAD 连上后等 "loaded" 握手，不再回落；
;;;   本脚本另外加了单实例保护：上一张没关就再敲 FDC，只会把那张激活，不会新开。
;;;   另外不再把 Esc 绑成关窗，避免「Esc 关窗 + 命令重复」叠在一起。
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
;;; 注意：渐变只对 Control / Border 生效（文本框、按钮、标签都吃），
;;;       TextBlock 类控件用 background + glow 出效果。
;;; ============================================================================
;;; ---- 控件清单：(类型 显示文字 属性1 属性2 … 属性9) ----
;;; 注意：整张表是「引用」回来的数据，必须写成 '( (…) (…) )；
;;;      写成 (list (…)) 时每个 ("grid" …) 都会被求值，AutoLISP 会把 "grid" 当函数调用，
;;;      报「函数错误: "grid"」。改配色只动下面这张表，别动开头的 '( 。
(setq fdcl-demo:*cells* '(
    ("grid"         "网格容器"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=45" "border_color=#DDD6FE" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("stackpanel"   "栈面板"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=45" "border_color=#BAE6FD" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("tabcontrol"   "选项卡"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=45" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("tabitem"      "选项页"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=45" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("groupbox"     "分组框"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=45" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("expander"     "折叠组"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=90" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("scrollviewer" "滚动视图"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=90" "border_color=#BAE6FD" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("canvas"       "画布"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=90" "border_color=#A7F3D0" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("card"         "卡片"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=90" "border_color=#FEF3C7" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("textbox"      "文本框"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=90" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("numeric"      "数字框"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=135" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("password"     "密码框"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=135" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("richtext"     "富文本框"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=135" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("combo"        "下拉框"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=135" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("autocomplete" "自动补全"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=135" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("checkbox"     "复选框"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=180" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("radio"        "单选钮"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=180" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("togglebutton" "开关"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=180" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("listbox"      "列表框"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=180" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("checkedlist"  "勾选列表"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=180" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("listview"     "列表视图"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=45" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("tree"         "树控件"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=45" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("datagrid"     "数据网格"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=45" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("button"       "按钮"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=45" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("imagebutton"  "图像按钮"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=45" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("link"         "链接按钮"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=90" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("splitbutton"  "分割按钮"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=90" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("slider"       "滑块"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=90" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("progress"     "进度条"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=90" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("rating"       "评分"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=90" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("date"         "日期选择"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=135" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("time"         "时间选择"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=135" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("calendar"     "日历"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=135" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("label"        "标签"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=135" "border_color=#FEF3C7" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("textblock"    "文本块"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=135" "border_color=#FECDD3" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("hyperlink"    "超链接"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=180" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("badge"        "徽章"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=180" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("image"        "图像"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=180" "border_color=#A7F3D0" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("icon"         "图标"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=180" "border_color=#FEF3C7" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("color"        "颜色选择"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=180" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("file"         "文件选择"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=45" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("folder"       "文件夹选择"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=45" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("font"         "字体选择"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=45" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("separator"    "分隔线"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=45" "border_color=#FEF3C7" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("spacer"       "占位空白"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=45" "border_color=#FECDD3" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("statusbar"    "状态栏"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=90" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("toolbar"      "工具条"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=90" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("okonly"       "仅确定"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=90" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("okcancel"     "确定/取消"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=90" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("okcancelhelp" "确定/取消/帮助"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=90" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("okcancelerror" "确定/取消/错误行"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=135" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
    ("propertygrid" "属性网格"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=135" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "glow=#38BDF8,16,0.6")
    ("transfer"     "穿梭框"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=135" "border_color=#A7F3D0" "border_thickness=1" "foreground=#022C22" "font_weight=bold" "corner_radius=12" "glow=#34D399,16,0.6")
    ("stepbar"      "步骤条"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=135" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "glow=#FBBF24,16,0.6")
    ("timeline"     "时间线"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=135" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "glow=#FB7185,16,0.6")
    ("badge2"       "角标"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=180" "border_color=#DDD6FE" "border_thickness=1" "foreground=#2E1065" "font_weight=bold" "corner_radius=12" "shadow=#C4B5FD,20,0.4,3")
    ("shield"       "盾牌标识"
                    "background=#0EA5E9" "gradient=#7DD3FC|#0284C7" "gradient_angle=180" "border_color=#BAE6FD" "border_thickness=1" "foreground=#082F49" "font_weight=bold" "corner_radius=12" "shadow=#38BDF8,20,0.4,3")
    ("webbrowser"   "浏览器"
                    "background=#10B981" "gradient=#6EE7B7|#059669" "gradient_angle=180" "border_color=#A7F3D0" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "shadow=#34D399,20,0.4,3")
    ("menu"         "菜单"
                    "background=#F59E0B" "gradient=#FDE68A|#D97706" "gradient_angle=180" "border_color=#FEF3C7" "border_thickness=1" "foreground=#451A03" "font_weight=bold" "corner_radius=12" "shadow=#FBBF24,20,0.4,3")
    ("contextmenu"  "右键菜单"
                    "background=#F43F5E" "gradient=#FDA4AF|#BE123C" "gradient_angle=180" "border_color=#FECDD3" "border_thickness=1" "foreground=#4C0519" "font_weight=bold" "corner_radius=12" "shadow=#FB7185,20,0.4,3")
    ("notifyicon"   "托盘图标"
                    "background=#7C3AED" "gradient=#A78BFA|#6D28D9" "gradient_angle=45" "border_color=#DDD6FE" "border_thickness=1" "foreground=#FFFFFF" "font_weight=bold" "corner_radius=12" "glow=#C4B5FD,16,0.6")
))
;;; ---- 网格：5 列，行高 68；浅底窗口 + 五色渐变，底部留一行放状态条与关闭按钮 ----
(setq fdcl-demo:col-width 248
      fdcl-demo:cell-width 238
      fdcl-demo:cell-height 60
      fdcl-demo:cols 5
      fdcl-demo:rows 13
      fdcl-demo:pad-x 14
      fdcl-demo:pad-y 12
      fdcl-demo:pitch-y 68
      fdcl-demo:win-w 1268
      fdcl-demo:win-h 1004)

;;; ---- 当前打开的表单句柄（单实例保护用）----
(setq *fdcl-demo:form* nil
      *fdcl-demo:last*  "")

;;; ---- 句柄归一：AutoLISP 侧 fdcl:ui-new 返回的是 ("ui:1") 这样的表，取首元素 ----
(defun fdcl-demo:handle (v)
  (if (listp v) (car v) v)
)

;;; ---- 第 i 个控件的键名：t01 … t61（唯一的键，事件才绑得上）----
(defun fdcl-demo:key-of (i)
  (strcat "t" (if (< i 10) "0" "") (itoa i))
)

;;; ---- 按索引算坐标 ----
(defun fdcl-demo:place (i / col row)
  (setq col (rem i fdcl-demo:cols)
        row (/ i fdcl-demo:cols))
  (list (+ fdcl-demo:pad-x (* col fdcl-demo:col-width))
        (+ fdcl-demo:pad-y (* row fdcl-demo:pitch-y)))
)

;;; ---- 加一个控件：key 是控件名，type 是类型 ----
;;; 不用 apply：LispFunction 走 apply 会把整串参数当成一个 list，报「参数 0 类型错误」
(defun fdcl-demo:add (f key type label x y props / n w h)
  (setq n (length props)
        w fdcl-demo:cell-width
        h fdcl-demo:cell-height)
  (cond
    ((= n 0) (fdcl:ui-add f type key x y w h label))
    ((= n 1) (fdcl:ui-add f type key x y w h label (nth 0 props)))
    ((= n 2) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props)))
    ((= n 3) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props)))
    ((= n 4) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props)))
    ((= n 5) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props)))
    ((= n 6) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props) (nth 5 props)))
    ((= n 7) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props) (nth 5 props) (nth 6 props)))
    ((= n 8) (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props) (nth 5 props) (nth 6 props) (nth 7 props)))
    (t       (fdcl:ui-add f type key x y w h label (nth 0 props) (nth 1 props) (nth 2 props) (nth 3 props) (nth 4 props) (nth 5 props) (nth 6 props) (nth 7 props) (nth 8 props))))
)

;;; ---- 底部：青蓝渐变状态条 + 玫红关闭按钮（尺寸单独给，不走单元格）----
(defun fdcl-demo:footer-y ()
  (+ fdcl-demo:pad-y (* fdcl-demo:rows fdcl-demo:pitch-y))
)

(defun fdcl-demo:add-footer (f / y)
  (setq y (fdcl-demo:footer-y))
  (fdcl:ui-add f "textblock" "status"
               fdcl-demo:pad-x y 972 54
               "点任意按钮 / 改任意输入框，这条会实时告诉你：点到了谁、它现在是什么值"
               "background=#0891B2" "gradient=#67E8F9|#0891B2" "gradient_angle=0"
               "foreground=#FFFFFF" "font_size=13" "font_weight=bold" "corner_radius=12"
               "border_color=#CFFAFE" "border_thickness=1" "padding=10"
               "glow=#22D3EE,18,0.6")
  (fdcl:ui-add f "button" "closebtn"
               1000 y 254 54
               "关闭对话框"
               "accent=#F43F5E" "background=#F43F5E" "gradient=#FB7185|#BE123C" "gradient_angle=45"
               "border_color=#FECDD3" "border_thickness=1"
               "foreground=#FFFFFF" "font_size=14" "font_weight=bold"
               "corner_radius=12" "shadow=#FB7185,16,0.5,2"
               "tooltip=调用 fdcl:ui-close，点了就真的关掉")
)

;;; ---- 构建对话框，返回表单句柄 ----
(defun fdcl-demo:build ( / f i pos ok total key cell)
  (setq f (fdcl-demo:handle
            (fdcl:ui-new "FDCL 61 类控件 · 明亮高饱和版（渐变 · 发光 · 点击有反应）"
                         fdcl-demo:win-w fdcl-demo:win-h
                         "theme=light" "accent=#7C3AED" "background=#F1F5F9" "resizable=true"
                         "corner_radius=12")))
  ;; 立刻记下句柄：万一后面某个控件参数出错，外层还能把它关掉、顺带杀掉宿主进程
  (setq *fdcl-demo:build-form* f)
  (setq i 0 ok 0 total 0 *fdcl-demo:keys* nil)
  (foreach cell fdcl-demo:*cells*
    (setq key (fdcl-demo:key-of i)
          pos (fdcl-demo:place i))
    (if (fdcl-demo:add f key (car cell) (cadr cell) (car pos) (cadr pos) (cddr cell))
      (setq ok (1+ ok)))
    ;; 记下 key / 类型 / 显示文字，事件回来时用来报"点到了谁"
    (setq *fdcl-demo:keys* (cons (list key (car cell) (cadr cell)) *fdcl-demo:keys*))
    (setq total (1+ total) i (1+ i)))
  (fdcl-demo:add-footer f)
  (setq *fdcl-demo:keys* (reverse *fdcl-demo:keys*))
  (princ (strcat "\nFDCL 构建：" (itoa total) " 类，成功 " (itoa ok) "，失败 "
                 (itoa (- total ok)) "，另加底部状态条与关闭按钮"))
  f
)

;;; ---- 控件类型 → 该绑哪个事件（没列的类型是静态展示，不绑）----
(defun fdcl-demo:events-for (type)
  (cond
    ((member type '("button" "imagebutton" "link" "splitbutton" "togglebutton"
                    "checkbox" "radio" "badge" "badge2" "shield" "icon"))
     '("click"))
    ((member type '("textbox" "numeric" "password" "richtext" "autocomplete"
                    "slider" "rating" "date" "time" "color" "file" "folder" "font"))
     '("change"))
    ((member type '("combo" "listbox" "listview" "tree" "datagrid" "checkedlist"
                    "propertygrid" "transfer" "tabcontrol" "menu"))
     '("select"))
    (T nil)
  )
)

;;; ---- 把「表单 + 状态条」的当前值刷新到状态条上 ----
(defun fdcl-demo:status (txt / r)
  (if (and *fdcl-demo:form* (fdcl-demo:alive *fdcl-demo:form*))
    (progn
      (setq r (vl-catch-all-apply 'fdcl:ui-set
                                  (list *fdcl-demo:form* "status" "text" txt)))
      ;; 独立界面模式下 text 走 WriteValue；万一属性名不认，再退一步试 value
      (if (vl-catch-all-error-p r)
        (vl-catch-all-apply 'fdcl:ui-set
                            (list *fdcl-demo:form* "status" "value" txt)))
    )
  )
  txt
)

;;; ---- 取某个键在表里的类型与显示名 ----
(defun fdcl-demo:meta-of (key / pair hit)
  (foreach pair *fdcl-demo:keys*
    (if (and (not hit) (= (car pair) key)) (setq hit pair)))
  hit
)

;;; ---- 表单是否还开着（关掉后 form-active 返回 nil）----
(defun fdcl-demo:alive (f / r ok)
  (if (null f)
    nil
    (progn
      (setq ok (vl-catch-all-apply 'eval (list 'fdcl:form-active)))
      (if (or (vl-catch-all-error-p ok) (null ok))
        nil
        (progn
          (setq r (vl-catch-all-apply 'fdcl:form-active (list f)))
          (if (vl-catch-all-error-p r) nil (if (fdcl-demo:handle r) T nil))
        )
      )
    )
  )
)

;;; ---- 点中某个控件时的统一处理：报键名 / 类型 / 当前值 ----
(defun fdcl-demo:hit (key / f meta v txt)
  (setq f *fdcl-demo:form*
        meta (fdcl-demo:meta-of key))
  (if (fdcl-demo:alive f)
    (progn
      (setq v (vl-catch-all-apply 'fdcl:ui-value (list f key)))
      (if (vl-catch-all-error-p v) (setq v nil))
      (setq v (fdcl-demo:handle v))
      (if (and v (= (type v) 'STR) (= v "")) (setq v nil))
      (setq txt (strcat key "  " (if meta (caddr meta) "?")
                        " [" (if meta (cadr meta) "?") "]"
                        (if v (strcat "  当前值：" v) "")))
      (setq *fdcl-demo:last* txt)
      (princ (strcat "\n[FDCL] " txt))
      (fdcl-demo:status txt)
    )
    (princ (strcat "\n[FDCL] " key " 事件到达，但表单已关闭。"))
  )
  (princ)
)

;;; ---- 给每个控件生成自己的回调：AutoLISP 不能建闭包，就按 key 现造 defun ----
(defun fdcl-demo:make-on (key / sym)
  (setq sym (read (strcat "fdcl-demo:on-" key)))
  (eval (list 'defun sym nil (list 'fdcl-demo:hit key)))
  (strcat "fdcl-demo:on-" key)
)

;;; ---- 绑定全部事件 + 关闭按钮 ----
(defun fdcl-demo:wire (f / pair h ev)
  (foreach pair *fdcl-demo:keys*
    (setq h (fdcl-demo:make-on (car pair)))
    (foreach ev (fdcl-demo:events-for (cadr pair))
      (fdcl:ui-on f (car pair) ev h)
    )
  )
  (fdcl:ui-on f "closebtn" "click" "fdcl-demo:on-close")
  (princ)
)

;;; ---- 关闭：只走 fdcl:ui-close，不再触发任何重开逻辑 ----
(defun fdcl-demo:on-close (/ f)
  (setq f *fdcl-demo:form*)
  (setq *fdcl-demo:form* nil)
  (if f (fdcl:ui-close f "cancel"))
  (princ "\n[FDCL] 演示窗口已关闭。")
  (princ)
)

;;; ---- 命令：只构建不显示（自检用；构建完仍可用 fdcl:ui-show 打开）----
(defun c:FDCB (/ f)
  (setq f (fdcl-demo:build-safe))
  (if f
    (progn
      (setq *fdcl-demo:form* f)
      (fdcl-demo:wire f)
      (princ (strcat "\n表单句柄：" f))
      (princ (strcat "\n要显示它，输入 (fdcl:ui-show " (chr 34) f (chr 34) ")")))
    (princ "\n[FDCL] 构建失败：fdcl:ui-new 返回 nil，先看上面的报错。"))
  (princ)
)

;;; ---- 建窗的安全外壳：任何一步抛错都把半成品窗关掉（宿主进程随之退出），绝不留残窗 ----
(defun fdcl-demo:build-safe ( / r)
  (setq *fdcl-demo:build-form* nil)
  (setq r (vl-catch-all-apply 'fdcl-demo:build nil))
  (if (vl-catch-all-error-p r)
    (progn
      (princ (strcat "\n[FDCL] 建窗出错：" (vl-catch-all-error-message r)))
      (if *fdcl-demo:build-form*
        (vl-catch-all-apply 'fdcl:ui-close (list *fdcl-demo:build-form* "error")))
      (setq *fdcl-demo:build-form* nil)
      nil)
    (fdcl-demo:handle r))
)

;;; ---- 命令：构建并显示（单实例：已经开着就把那张激活）----
(defun c:FDC ( / f)
  (cond
    ((fdcl-demo:alive *fdcl-demo:form*)
     (fdcl:ui-show *fdcl-demo:form*)
     (princ "\n[FDCL] 演示窗口已经开着，已切到那一张；要重开先点「关闭对话框」。"))
    (T
     (setq f (fdcl-demo:build-safe))
     (if f
       (progn
         (vl-catch-all-apply 'fdcl-demo:wire (list f))
         (setq *fdcl-demo:form* f)
         (if (vl-catch-all-apply 'fdcl:ui-show (list f))
           (princ "\n[FDCL] 已打开：点按钮 / 改输入框看状态条，点「关闭对话框」关闭。")
           (progn
             (vl-catch-all-apply 'fdcl:ui-close (list f "error"))
             (setq *fdcl-demo:form* nil)
             (princ "\n[FDCL] 打开失败，先看命令行上面的 fdcl:ui-show 报错。"))))
       (princ "\n[FDCL] 构建失败：先看命令行上面的报错。")))
  )
  (princ)
)

;;; ---- 命令：关闭 ----
(defun c:FDCC ()
  (if (fdcl-demo:alive *fdcl-demo:form*)
    (fdcl-demo:on-close)
    (princ "\n[FDCL] 当前没有打开的演示窗口。"))
  (princ)
)

(princ "\nFDCL 全部控件演示已加载：FDC 打开，FDCB 只构建，FDCC 关闭。")
(princ)


