# Fdcl 动态界面 API（纯 LISP 建界面）

不写 `.odcl` / `.dcl` / `.fdcl` 文件，直接在 AutoLISP 里建窗口、摆控件、绑回调。
底层是 `FreePressIde.Fdcl.dll` 的 `fdcl:ui-*` 原语，坐标单位是 DIP（1/96 英寸），与 OpenDCL 一致。

## 最小例子

```lisp
(defun c:TestUI (/ )
  (setq *dlg* (fdcl:ui-new "参数设置" 420 260 "theme=light"))
  (fdcl:ui-add *dlg* "label"   "lb1" 18 18 200 22 "长度 (mm):")
  (fdcl:ui-add *dlg* "textbox" "len" 18 44 200 30 "100")
  (fdcl:ui-add *dlg* "button"  "ok"  220 200 92 34 "确定" "accent=#2563EB")
  (fdcl:ui-add *dlg* "button"  "cancel" 318 200 92 34 "取消" "variant=secondary")
  (fdcl:ui-on *dlg* "ok" "click" "c:TestUI-OnOk")
  (fdcl:ui-show *dlg*)
  (princ)
)

(defun c:TestUI-OnOk ()
  (princ (strcat "\n长度 = " (car (fdcl:ui-value *dlg* "len"))))
  (fdcl:ui-close *dlg* "ok")
  (princ)
)
```

## 句柄与返回值形态（容易踩的坑）

`fdcl:ui-new` 内部返回的是 ResultBuffer，AutoLISP 侧看到的是**表**：`("ui:1")`，不是裸字符串。

- 取句柄要 `(car v)`；新版 `ArgReader` 已会自动拆掉「只有一个元素的表」，
  所以把 `("ui:1")` 直接传给 `fdcl:ui-add` 也能用，老代码不用改。
- 布尔返回值同理表现成 `(T)`，在 `if` / `when` 里仍为真；要严格比较请用 `(equal ... '(T))` 或先 `(car ...)`。
- 取值类函数（`fdcl:ui-value`、`fdcl:ui-get`）返回的也是表，比较前记得取 `(car ...)`。

现成范例：`examples/fdcl-all-controls.lsp`，一条 `FDC` 命令铺出全部 61 类控件，
`FDCB` 只构建不显示（用来验证环境和看属性），`FDCC` 关闭已经打开的演示窗口。
界面是明亮高饱和风：窗口浅灰底（`theme=light`），5 列对应 5 个色系（紫罗兰 / 天青 /
翠绿 / 琥珀 / 玫红），每格都是同色系浅→深渐变 + 描边 + 外发光或投影；字色按控件类型分：
卡片、文本块这类整块上色的用白字，按钮、输入框、下拉框这类白底控件用同色系深色字，
所以不会出现白字压白底看不清。底部一条青蓝渐变状态条 + 玫红渐变「关闭对话框」按钮。
脚本给每个控件都起了唯一的键（`t01`…`t61`）并各自绑了回调：点按钮、改输入框，
底部状态条和命令行会同时报出「点到了谁、它现在是什么值」，可以直接照着抄事件写法。
窗口重复打开只会有第二层保险——`FDC` 发现已经开着就只把那张切到前面，不会另开一张。

## 函数表

| 函数 | 说明 |
| --- | --- |
| `(fdcl:ui-new "标题" 宽 高 ["k=v" ...])` | 建表单，返回表单句柄（字符串，如 `"ui:1"`）。可带任意 `属性=值` |
| `(fdcl:ui-add 表单 "类型" "键" x y w h "标签" ["k=v" ...])` | 加控件；容器内的子控件同样用绝对坐标 |
| `(fdcl:ui-show 表单)` | 非模态显示，返回 T |
| `(fdcl:ui-close 表单 ["原因"])` | 关闭，原因会传给 `#close` 回调 |
| `(fdcl:ui-hide 表单)` | 只隐藏窗口，控件、已填的值、键位全部保留；`ui-show` 可原样显示回来（"拾取对象"必须先腾开窗口时用） |
| `(fdcl:ui-set 表单 "键" "属性" "值")` | 运行期改属性：`value` `text` `enabled` `visible` `focus` `background` `foreground`/`color` `fontsize`/`font_size` `tooltip` `title`；进程内与独立宿主模式均生效，控件不存在或属性不支持时返回 nil |
| `(fdcl:ui-get 表单 "键" ["属性"])` | 取值，默认取 `value`；也支持 `enabled` `visible` |
| `(fdcl:ui-value 表单 "键")` | 取控件当前值（字符串），等价 `ui-get` 的 `value` |
| `(fdcl:ui-on 表单 "键" "事件" "c:回调")` | 绑定 LISP 回调，键用 `*` 表示表单级事件 |
| `(fdcl:ui-theme ["classic|light|dark"])` | 切换/查询主题，返回主题名 |
| `(fdcl:ui-message "内容" ["标题"])` | 现代风格提示框 |
| `(fdcl:ui-list)` | 列出当前由 LISP 建的表单：`"句柄|标题|是否显示"` |
| `(fdcl:ui-items 表单 "键" '("A" "B") [索引])` | 给 ComboBox / ListBox 灌选项；**独立滤镜模式下同样有效**（走宿主），索引用来默认选中 |
| `(fdcl:prewarm)` | 预热独立界面宿主。命令一开始就调用，等 `ui-show` 时窗口 200~300ms 就出来 |
| `(fdcl:ui-grid 表单 "键" '("列A" "列B") '(("a" "b") ("c" "d")))` | 一次性灌表头 + 行 |
| `(fdcl:ui-tree 表单 "键" '("根" ("子1" ("孙1")) "子2"))` | 递归灌树 |
| `(fdcl:ui-progress 表单 "键" 62.5)` | 设进度 0–100（自动夹紧；进程内与独立宿主模式均可用） |
| `(fdcl:ui-toast "已保存")` | 右下角自动消失提示（1.8s）；独立宿主模式下在宿主进程显示，不抢 CAD 焦点 |
| `(fdcl:ui-input "提示" ["默认值"])` | 单行输入框，返回字符串；取消返回 nil；独立宿主模式由宿主显示模态窗，CAD 侧等待回执 |
| `(fdcl:ui-wait "处理中…")` / `(fdcl:ui-wait-end)` | 无按钮等待窗；独立宿主模式在宿主进程显示，`ui-wait-end` 经 IPC 关闭 |
| `(fdcl:ui-message "内容" ["标题"])` | 提示框；独立宿主模式在宿主进程居中于当前表单显示 |
| `(fdcl:ui-theme "dark")` | 切换主题并同步已打开的宿主表单与进程内表单 |
| `(fdcl:ui-key 表单 "enter" "ok" "escape" "cancel")` | 键位映射到按钮 |
| `(fdcl:ui-spec 表单 '((类型 键 x y w h [文本] ["k=v" ...]) ...))` | 声明式一次建多个控件，等价批量 `ui-add`；返回新增个数 |
| `(fdcl:ui-snapshot 表单 ["键" ...])` | 读整张表单（或指定控件）的当前值，返回关联表 `(("键" "值") ...)`；只含带值控件 |
| `(fdcl:ui-restore 表单 '(("键" "值") ...))` | 一次性回填多个控件的值，返回生效个数 |
| `(fdcl:ui-batch 表单 '(("set" "键" "属性" "值") ("value" "键" "值") ("progress" "键" 40)))` | 一次调用批量操作；独立宿主模式下合并成一趟 IPC，返回生效条数 |
| `(fdcl:ui-values-save 表单 [名称或路径])` | 把当前所有值保存到 `%AppData%\FreePress\ui-state\<名称>.values.ini`（缺省用窗口标题），返回文件路径 |
| `(fdcl:ui-values-load 表单 [名称或路径])` | 读回上次保存的值并回填，返回生效个数；文件不存在返回 nil |
| `(fdcl:ui-layout-save 表单 [名称或路径])` | 记住窗口位置/尺寸（含最大化状态），需在 `ui-show` 后调用，成功返回 T |
| `(fdcl:ui-layout-restore 表单 [名称或路径])` | 把上次记住的位置/尺寸套回窗口（自动夹到当前屏幕可见范围） |
| `(fdcl:ui-file 表单 "open"\|"save"\|"folder" ["标题"] ["过滤器"] ["初始路径"])` | 弹系统文件/目录对话框；独立宿主在线时由宿主进程显示（CAD 主线程不被模态阻塞），返回路径或 nil；过滤器形如 `"LISP 文件\|*.lsp\|所有文件\|*.*"` |
| `(fdcl:ui-clipboard ["文本"])` | 无参读剪贴板文本（空返回 `""`）；带参写入剪贴板并返回 T |
| `(fdcl:ui-defaults)` | 列出专有参数默认值（兼容目标没有的那些） |

事件名：`click` `change` `select` `dblclick`；表单级：`init` `close`。
回调在主线程同步派发，可直接读控件值、关窗。

## 控件类型（`fdcl:ui-add` 的第二个参数）

`button` `label` `textbox` `numeric` `password` `richtext` `combobox` `listbox` `checkedlist`
`listview` `tree` `grid` `checkbox` `radio` `slider` `scrollbar` `progress` `date` `image` `separator`
`group` `tab` `spacer`

### 扩展类型（大小写不敏感，可带别名）

| 分类 | 类型名（含别名） |
| --- | --- |
| 输入 | `autocomplete`（自动补全）、`time`（时间选择）、`color`（颜色）、`file`（文件）、`folder`（文件夹）、`font`（字体） |
| 选择 | `togglebutton` / `switch`、`rating`、`calendar`、`checkedlist`（项自带复选框） |
| 滚动 | `scrollbar`（真实滚动条：`orientation=Vertical`\|`Horizontal`，属性 `minimum` `maximum` `value` `smallchange` `largechange` `viewportsize`，事件 `scroll`；ODCL 控件类型 11 也映射到它） |
| 按钮 | `imagebutton`、`link` / `hyperlink`、`splitbutton` |
| 装饰 | `textblock`、`badge`、`icon`（固定尺寸图标） |
| 容器 | `card`、`expander`、`scrollviewer`、`canvas` |
| 复合 | `okonly`、`okcancel`、`okcancelhelp`、`okcancelerror` |
| 高级 | `statusbar`、`stepbar`、`transfer`、`propertygrid`、`menubar` / `menu` |

列表类属性（`items`、`columns`、`steps`、`checkedindices`）统一用 `|` 分隔；
复合按钮行点击后回调 `Close(role)`，同时派发 `accept` / `cancel` / `help` / `error` 事件。

## 外观属性（`属性=值`，Fdcl 专有，DCL/ODCL 没有）

| 属性 | 说明 |
| --- | --- |
| `left` `top` `width` `height` | 位置与尺寸（DIP），绝对定位 |
| `accent` | 强调色，如 `accent=#22C55E`；按钮/滑块/进度条生效 |
| `variant` | 按钮层级，`primary`（默认）/`secondary`（描边）；`cancel`/`close` 键自动次要 |
| `corner_radius` | 圆角像素 |
| `padding` | 内边距，`8` 或 `左,上,右,下` |
| `placeholder` | 输入框占位提示 |
| `font_size` `font_weight` | 字号、字重（`bold`） |
| `background` | 背景色，`#RRGGBB` 或颜色名 |
| `enabled` `visible` | 可用/可见 |
| `theme` | 表单级主题（`classic`/`light`/`dark`） |
| `resizable` `topmost` | 表单级：可调整大小、置顶 |

## 兼容目标没有的参数：一律有默认值

FDCL 专有参数集中登记在 `FdclDefaults`（运行时与设计器共用同一份）：

| 参数 | 默认值 | 说明 |
| --- | --- | --- |
| `accent` | 空 | 空 = 跟随主题强调色 |
| `variant` | `primary` | `cancel`/`close` 自动 secondary |
| `corner_radius` | `-1` | -1 = 跟随主题（Classic 为 0 直角） |
| `padding` | 空 | 空 = 跟随主题 |
| `placeholder` | 空 | 空 = 不显示占位提示 |
| `opacity` | `1` | 需要时才写 |
| `font_size` | `0` | 0 = 跟随主题字号 |
| `font_weight` | 空 | 空 = Normal |
| `theme` | 空 | 空 = 按来源格式选 |
| `resizable` | `0` | 兼容口径表单默认固定大小 |
| `topmost` | `0` | |
| `gap` | `6` | 无坐标时的流式间距 |
| `anchor` | 空 | |
| `columns` | 空 | |

来源决定观感：`.dcl / .odcl / .xml / .lsp-dcl` → 强制 **Classic**（= OpenDCL 默认：`MS Shell Dlg` 10px、系统底色、直角、固定大小）；`.fdcl` 与 LISP 动态建界面 → 当前主题（默认 Light）。
`(fdcl:ui-defaults)` 可在 CAD 里直接打印这张表。

## FDCL 文件级扩展（标准 DCL / ODCL 没有）

| 属性 | 作用 |
| --- | --- |
| `theme` | 表单主题，覆盖来源默认 |
| `resizable` / `topmost` | 表单行为 |
| `shortcuts="enter=ok;escape=cancel"` | 回车/Esc 投给指定按钮，已有回调照常触发 |
| `on_clicked="c:MyFunc"` | 控件主事件直连 LISP 函数，不再套 `c:<项>/<形>/<键>#OnClicked` 约定 |
| `items="A|B|C"` / `list` | ComboBox/ListBox 初始项 |
| `value` | 初始值（下拉写索引） |
| `placeholder` | 输入框占位提示 |

## 主题与经典观感对齐

- `classic` = 经典对话框观感：字体 `MS Shell Dlg`、字号 10、系统对话框底色、直角。
  取值就是 Windows 系统对话框的常规配置（`MS Shell Dlg` / `lfHeight=-10`）。
- `light` / `dark` = 本项目现代皮肤：圆角、强调色、悬停/按下态、深色下拉浮层。
- **不写 `theme=`、也不给颜色属性时，自动跟随 FreePress（FreePresstools）当前主题**：
  读 `user\FreePress.ini` 的 `[ThemeManager]SkinTheme` 与 `Theme\<主题名>.theme` 里的
  `BackgroundColor` / `CardColor` / `ForegroundColor|TextColor` / `BorderColor` / `AccentColor`。
  只借它的颜色，字号/圆角等排版仍是 Fdcl 自己的，所以不会变成小字号老界面。
- 主题只影响外观，不改变控件尺寸与坐标，所以同一个表单切主题不会串位。

## 独立进程与「秒开」

- 对话框默认在 `FreeFdclHost.exe` 里渲染，CAD 只持有数据与回调：宿主崩了最多窗没了，CAD 不受影响。
- 宿主是**热复用**的：第一次拉起后常驻待命，窗口关掉进程不退，下次开窗直接建窗（实测 200~300ms，
  63 控件的大表单 600ms 左右）。CAD 退出时它跟着退。
- 冷启动（进程 + WPF 初始化）约 1 秒。命令一开始就调 `(fdcl:prewarm)`，
  用户选图/填参数那几秒足够宿主起完，真正 `ui-show` 时走的都是热路径。
- `fdcl:ui-add` 之后、`fdcl:ui-show` 之前的所有属性都只是模型改动，不产生进程通信；
  `ui-show` 一次性把整张表单交给宿主。

## 状态、布局与文件对话框（v2 扩展）

```lisp
(defun c:TestState (/ dlg)
  (setq dlg (fdcl:ui-new "参数设置" 420 260 "theme=light"))
  (fdcl:ui-spec dlg
    '(("label"  "lb1" 18 18 200 22 "长度 (mm):")
      ("textbox" "len" 18 44 200 30 "100")
      ("checkbox" "lock" 18 84 120 24 "锁定")
      ("progress" "bar" 18 120 200 10)
      ("button"  "ok"  220 200 92 34 "确定" "accent=#2563EB")))
  (fdcl:ui-show dlg)
  (fdcl:ui-layout-restore dlg)        ; 有记录就套回上次位置/尺寸
  (fdcl:ui-values-load dlg)           ; 有记录就回填上次的值
  ;; 批量：一次 IPC 改属性 + 进度 + 值
  (fdcl:ui-batch dlg '(("value" "len" "120")
                       ("set" "lb1" "enabled" "0")
                       ("progress" "bar" 40)))
  ;; 快照 / 回填
  (setq snap (fdcl:ui-snapshot dlg))  ; (("len" "120") ("lock" "0") ("bar" "40"))
  (fdcl:ui-restore dlg snap)
  ;; 持久化
  (fdcl:ui-values-save dlg)           ; → ...\FreePress\ui-state\参数设置.values.ini
  (fdcl:ui-layout-save dlg)           ; → ...\FreePress\ui-state\参数设置.layout.ini
  ;; 文件选择 / 剪贴板
  (setq f (fdcl:ui-file dlg "open" "选择 LISP" "LISP 文件|*.lsp|所有文件|*.*" "D:\\"))
  (fdcl:ui-clipboard "已复制")
  (princ (fdcl:ui-clipboard))
  (princ)
)
```

- 持久化文件默认落在 `%AppData%\FreePress\ui-state\`：`<名称>.values.ini`（键=值，换行/反斜杠转义）
  与 `<名称>.layout.ini`（`左,上,宽,高,窗口状态`）；「名称」省略时用窗口标题，也可传
  `名称` 或显式文件路径（含 `\` 或 `.ini` 尾巴）。
- 快照只含「带值控件」：`textbox` `numeric` `password` `richtext` `combobox` `listbox`
  `checkedlist` `checkbox` `radio` `togglebutton` `autocomplete` `slider` `progress`
  `date` `time`；按钮、标签、图片不参与。
- 独立宿主模式下 `ui-snapshot / ui-restore / ui-batch / ui-layout-*` 都走 IPC：
  宿主返回后 CAD 侧模型也会同步更新，表单关闭后重新保存值仍然正确。

## 设计器联动

Fdcl 设计器（工具栏「FDCL设计器」）底部新增「LISP 调用代码」页：
按当前设计生成上面这套 `fdcl:ui-*` 代码，可直接「复制到剪贴板」贴进命令行运行。
画布支持拖拽定位与方向键微调（Shift 加速 10px），移动时自动把整层控件归一成 `Left/Top` 绝对坐标。
