# FDCL 使用教程（本项目专属扩展）

FDCL 是 FreePress 自研的对话框运行时：**原有 `dcl-*` 调用一个不改照常跑**，另外提供
`fdcl-*` 全量别名、更多可调参数、以及不依赖任何界面文件的纯 LISP 建界面能力。

> **独立实现声明**
> FDCL 是 FreePress 独立开发并维护的实现，仅以“让既有 `dcl-*` 脚本能直接运行”为目的
> 提供同名接口。本项目与 OpenDCL 项目及其维护组织没有任何隶属关系，未获其授权、
> 认可或背书；运行时不包含、也不要求安装任何第三方运行时组件。
> 文中出现的第三方名称仅用于说明兼容范围（指名性使用），相关权利归其各自所有者。

- 兼容层能力面（函数/控件/事件/格式的完整清单）：见 `ODCL-COMPAT-FUNCTIONS.md`
- 纯 LISP 动态界面 API（`fdcl:ui-*` 全部函数）：见 `FDCL-UI-API.md`
- 可直接加载的 DCL / FDCL 示例与命令：见 [`examples/README.md`](../examples/README.md)

---

## 1. 三层名字，先搞清楚

| 前缀 | 数量 | 来源 | 用途 |
| --- | --- | --- | --- |
| `dcl-Family-Action` | 884 运行时名（覆盖官方 877 个 `dcl-*`） | OpenDCL 官方名 + `Control-Get/Set<Prop>` 320 个属性访问器 + 34 个顶层全局函数（`dcl-MessageBox`、`dcl-GetVersion`、`dcl-Invoke` 等） | 老代码原样保留 |
| `dcl_Family_Action` | 884 | 同上（下划线别名） | 只会打下划线的代码 |
| `fdcl-Family-Action` | 891 | **FDCL 新增** | 884 运行时名 + 额外手写名；转发到同名 `dcl-*`，尾部 nil 自动裁剪 |
| `fdcl:family-action` | 34 个 `ui-*` + 81 个 `cad-*` + 若干工具函数 | **FDCL 新增** | 动态界面/状态原语（`fdcl:ui-*`）、CAD 互动原语（`fdcl:cad-*`，见 9.6）与自检/诊断；**不是 OpenDCL 官方名**，老脚本不会用到 |

三层最终都落到同一套实现，行为一致。`fdcl-*` 的实现方式：

```lisp
(defun fdcl-Control-GetText (a1 … a12 / _fdclArgs)
  (setq _fdclArgs (list a1 … a12))
  (while (and _fdclArgs (null (last _fdclArgs))) (setq _fdclArgs (reverse (cdr (reverse _fdclArgs)))))
  (apply 'dcl-Control-GetText _fdclArgs))
```

即：**转发到同名 `dcl-*`，尾部 nil 裁掉**。所以 baseline 里 26 个手写包装
（`dcl-Control-GetText`、`dcl-Grid-GetCellText` 等）和 29 个 .NET 手写函数的
严格参数校验都保持一致，不会因为多传 nil 弹「参数太多」。

```lisp
(dcl-Form-Show "PowerCalcula/Power")     ; 传统写法
(fdcl-Form-Show "PowerCalcula/Power")    ; FDCL 写法，等价
```

---

## 2. 最小可运行流程（沿用 .odcl）

```lisp
;; 1) 载入运行时（只第一次需要）
(command "_NETLOAD" "D:\\FreePress\\FreePressIde.Fdcl.dll")

;; 2) 载入项目。第三个参数 T = 强制重载，第四个是项目 key
(setq key (dcl-Project-Load "D:\\FreePress\\ODCL\\PowerCalcula.odcl" T "PowerCalcula"))

;; 3) 写回调（命名规则：c:<项目>/<表单>[/<控件>]#On<事件>）
(defun c:PowerCalcula/Power#OnInitialize ()
  (dcl-Control-SetText (strcat key "/Power/txtLD") "100")
)

(defun c:PowerCalcula/Power/btnOK#OnClicked ()
  (princ (strcat "\n输入值 = " (dcl-Control-GetText (strcat key "/Power/txtLD"))))
)

;; 4) 显示
(dcl-Form-Show (strcat key "/Power"))
```

三个要点：

1. 控件路径一律 `项目key/表单名/控件key`，跟 `.odcl` 里的 Name 一致；
2. 回调名区分大小写里的 `#`，事件名以 `On` 开头（`#OnClicked`）；
3. 表单关闭后再 `Show` 需要重新 `dcl-Form-Show`，模型不会丢。

---

## 2.1 装载即自安装（启动组 / 支持路径 / 卸载）

第一次 `NETLOAD` 成功后，DLL 会顺手把"下次开 CAD 自动加载"这件事办完，不用再进
`APPLOAD` 的启动组手点一遍。

**自动做的四件事**

1. 写启动组项 `HKCU\Software\Autodesk\AutoCAD\<产品>\<版本>\Applications\FreePress.Fdcl`：
   `DESCRIPTION`、`LOADER`（自身 dll 全路径）、`MANAGED=1`、`LOADCTRLS=14`
   （14 = 2|4|8：随 CAD 启动 / 每次开图 / 命令按需）。产品根键取自
   `HostApplicationServices.Current.UserRegistryProductRootKey`，换版本、换机器自动跟随。
2. 把 DLL 所在目录（以及存在的 `Lisp` 子目录）加进"支持文件搜索路径"。
3. 把同一目录加进 `TRUSTEDPATHS`（CAD 2021+ 必需，否则启动组加载会被信任策略拦掉）。
4. 写 / 刷新 LISP 垫片 `%APPDATA%\FreePress\Fdcl.bootstrap.lsp`（858 个 `fdcl-*` 别名）。

命令行会多打两行：

```text
[Fdcl] 启动组：HKCU\...\Applications\FreePress.Fdcl（LOADER=D:\FreePress\FreePressIde.Fdcl.dll，LOADCTRLS=14） | 支持路径：已存在（1 条都在） | 受信任路径：已添加 D:\FreePress
[Fdcl] 卸载自启动：FDCLUNINSTALL　重装/修复：FDCLINSTALL
```

**两个命令**

| 命令 | 作用 |
| --- | --- |
| `FDCLINSTALL` | 重装 / 修复：重写注册表项、补齐两条路径，逐项打印结果 |
| `FDCLUNINSTALL`（别名 `FDCLUNINST`、`FREEPRESSFDCLUNINSTALL`） | 卸载自启动：删启动组项、从两条路径移除**本插件当初新增的**目录、删垫片 |

`FDCLINFO` 的"自启动"段给出四项当前状态与路径是否就绪。

**必须知道的几条**

- 安装时在启动组项里记一笔 `AddedPaths`，卸载只删这笔记录里的路径：你自己手工加过的
  `D:\FreePress` 不会因为卸载被抹掉。
- `NETLOAD` 的一瞬间 CAD 的 `Preferences` 常未就绪，路径写入会失败；实现里挂了
  `Application.Idle` 一次性补写，进命令状态后自动补齐。
- 卸载后本次会话照常能用（DLL 已在内存里），要彻底不自动加载得重启 CAD。
- 手工核对：`APPLOAD` → 启动组，或直接看上面那个注册表路径。

---

## 3. fdcl-* 别名怎么用

`fdcl-*` 与 `dcl-*` 一对一，覆盖官方全部 877 个 `dcl-*` 名字（运行时表 884 项 = 530 个函数族动作 + 320 个拆分出的 `Control-Get/Set<Prop>` 属性访问器 + 34 个顶层全局函数
如 `dcl-MessageBox`、`dcl-GetVersion`、`dcl-Invoke`）。生成位置：`%APPDATA%\FreePress\Fdcl.bootstrap.lsp`（NETLOAD 时自动写，勿手改）。

```lisp
(fdcl-Project-Load "D:\\x.odcl" T "P1")     ; = dcl-Project-Load
(fdcl-Form-Show "P1/Main")
(fdcl-Control-SetText "P1/Main/txt1" "abc")
(fdcl-Grid-SetCellText "P1/Main/grd1" 0 1 "值")
```

注意：

- **不要混用**同一函数的 `dcl-` 与 `fdcl-` 两套定义去 `defun` 覆盖，会互相顶掉；
- `fdcl-*` 未传的可选参数是 `nil`，后端按"未提供"处理，与 `dcl-*` 完全一致；
- 想确认某个名字在不在：`(fdcl:compat-info)` 打印函数名表数量，或看
  `tools\opendcl-functions.tsv`（884 行，覆盖官方 877 个 `dcl-*`）。
- `Control-Get<Prop>` / `Control-Set<Prop>` 属性访问器已返回标量：`(dcl-Control-GetBackColor "P1/Main/txt1")`
  直接得字符串，`(dcl-Control-SetVisible "P1/Main/txt1" nil)` 直接得 `nil`；无需再 `(car …)`。

---

## 4. FDCL 扩展参数（兼容目标没有，全都有默认值）

写在 `.fdcl` / `.odcl` 的属性里，或在 `fdcl:ui-*` 调用里以 `"k=v"` 传入。

| 参数 | 默认 | 作用范围 | 说明 |
| --- | --- | --- | --- |
| `corner_radius` | `-1` | 容器/按钮/输入框 | -1 = 跟随主题（Classic 为 0） |
| `padding` | 空 | 容器/控件 | `8` 或 `左,上,右,下` |
| `accent` | 空 | 按钮/滑块/进度条 | 空 = 用主题强调色 |
| `variant` | `primary` | 按钮 | `secondary` = 描边按钮 |
| `placeholder` | 空 | 输入框 | 空文本时的水印 |
| `font_size` / `font_weight` | `0` / 空 | 文本类 | 0 = 跟随主题；`bold`/`normal` |
| `opacity` | `1` | 任意控件 | 0~1 |
| `gap` | `6` | 流式布局 | 无坐标时的间距 |
| `theme` | 空 | 表单 | `classic` / `light` / `dark`，覆盖来源默认 |
| `resizable` / `topmost` | `0` | 表单 | 可缩放 / 置顶 |
| `shortcuts`（别名 `keys`/`keymap`/`hotkeys`/`accelerators`） | 空 | 表单 | 任意键 → 控件：`escape=cancel;mmb=ok;ctrl+s=save`，见第 5 节 |
| `on_clicked` | 空 | 控件 | 直连 LISP 函数，绕开 `#OnClicked` 命名约定 |
| `icon` / `IconFile` | 空 | 表单 | 标题栏图标文件（`.ico/.png/.bmp`） |
| `items` / `list` | 空 | 列表/下拉 | `A|B|C` 或换行分隔 |
| `value` | 空 | 输入/下拉 | 下拉写索引 |

颜色优先级（重要）：

1. `.odcl` / `.dcl` 写了颜色 → **用文件里的颜色**；
2. 没写 → 用运行时主题（`D:\FreePress\user\FreePress.ini` 的 `[ThemeManager] SkinTheme`
   + `D:\FreePress\Theme\<主题>.theme`）；
3. 只写了底色 → 文字色按对比度自动取黑/白。

标题栏与滚动条也跟主题：标题栏底 = 主题 `BackgroundColor`、字 = 对比色、边框 = `BorderColor`；
滚动条滑块 = `MutedForeground`（11px、透明槽、圆角）。

---

## 5. 事件绑定的两种写法

**A. OpenDCL 命名约定**（迁移零成本）

```lisp
(defun c:P1/Main/btnSave#OnClicked () ...)
(defun c:P1/Main#OnInitialize () ...)
(defun c:P1/Main#OnClose () ...)
```

**B. fdcl 直连**（推荐新代码，函数名可任意）

```lisp
;; .fdcl / .odcl 属性里写：on_clicked="c:MySave"
(defun c:MySave () (princ "saved"))
```

动态界面还有第三种（`fdcl:ui-on`）：

```lisp
(fdcl:ui-on *dlg* "ok" "click" "c:TestUI-OnOk")
```

已派发的事件清单见 `ODCL-COMPAT-FUNCTIONS.md` 第 6 节。`OnCancelClose` 只做通知，
不能取消关闭（异步派发拿不到返回值）。

表单级事件和控件事件使用同一套命名；表单级没有控件段：

```lisp
(defun c:P1/Main#OnSize () ...)              ; 窗口尺寸变化（60ms 去抖）
(defun c:P1/Main#OnMouseMovedOff () ...)     ; 鼠标离开表单
(defun c:P1/Main#OnKeyDown () ...)           ; 键盘按下
(defun c:P1/Main/list#OnColumnClick () ...)  ; ListView 列头
(defun c:P1/Main/tree#OnNodeClicked () ...)  ; Tree 节点点击
(defun c:P1/Main/tree#OnItemExpanded () ...) ; Tree 展开
```

动态界面可用短名：

```lisp
(fdcl:ui-on *dlg* "list" "columnclick" "c:OnColumn")
(fdcl:ui-on *dlg* "tree" "nodeclicked" "c:OnNode")
(fdcl:ui-on *dlg* "ok" "mousedblclick" "c:OnDouble")
```

`OnItemCollapsed` 是 FDCL 扩展（标准事件表只有 `ItemExpanded/ItemExpanding`）；
需要区分展开/折叠时再用它。

### 5.1 连续输入事件：实时但不去抖风暴

文本框的 `#OnEditChanged` 在内容变化时就会派发，不再等失焦；输入框、下拉选择、滚动条
这类连续事件会在最后一次变化后约 60ms 合并成一次回调。这样既能在输入过程中实时联动
（例如边输边过滤列表），又不会因为每敲一个字就向 CAD 命令队列塞一条 LISP。

点击、双击、初始化、关闭等离散事件仍然立即派发。回调里读取控件值时拿到的是当前最终值。

独立宿主会在事件到达前把该控件的当前值一起推回 CAD，`fdcl:ui-value` 命中缓存就直接返回；
缓存没有时才走一次同步管道请求。窗关闭后仍可从这份最终值缓存读取，兼容
"先 show、用户点确定、再读控件值"的写法。

如果业务确实需要"每个字符都回调一次"，用动态界面的 `fdcl:ui-on` + `AttachEvent`
自行绑定 `TextChanged`，并在回调里做轻量处理；不要在大表单里对每个输入框都这样做。

---

## 5.2 键位绑定：任意按键 / 鼠标键 → 按钮

表单属性 `shortcuts`（同义：`keys`、`keymap`、`hotkeys`、`accelerators`），一条一条写
`键=控件键`，用 `;`、`,` 或换行分隔：

```text
shortcuts="escape=cancel;mmb=ok;ctrl+s=save;f5=refresh;dblclick=edit"
```

命中即"等于用户点了这个控件"：按钮走 `ClickEvent`（`closes="1"` 的关窗语义、
`#OnClicked` 回调照常触发）；非按钮控件派发 `#OnClicked`。

**键盘键名**（大小写不敏感）

| 类别 | 可写 |
| --- | --- |
| 常用 | `enter`/`return`/`回车`、`escape`/`esc`、`tab`、`space`、`backspace`、`delete`/`del`、`insert` |
| 导航 | `home`、`end`、`pageup`/`pgup`、`pagedown`/`pgdn`、`up`/`down`/`left`/`right` |
| 功能键 | `f1` … `f24` |
| 字符键 | `a`…`z`、`0`…`9`（数字键与小键盘都命中） |
| 标点 | `plus`、`minus`、`comma`、`period`、`slash`、`semicolon`、`quote`、`backslash`、`lbracket`、`rbracket` |
| 小键盘 | `num0`…`num9`、`numadd`、`numsubtract`、`nummultiply`、`numdivide`、`numdecimal` |
| 组合 | `ctrl+`、`alt+`、`shift+`、`win+` 前缀，可叠加：`ctrl+shift+z`、`alt+f5` |

修饰键**严格匹配**：`ctrl+s` 不会在只按 `s` 时触发，也不会在 `ctrl+shift+s` 时误触发。

**鼠标键名**

| 可写 | 含义 |
| --- | --- |
| `lmb`/`left`/`左键`、`rmb`/`right`/`右键` | 左键 / 右键按下 |
| `mmb`/`middle`/`中键`/`鼠标中键` | **中键按下** |
| `x1`/`xbutton1`、`x2`/`xbutton2` | 鼠标侧键 |
| `wheelup`、`wheeldown` | 滚轮上 / 下（会拦掉该次滚动） |
| `dblclick` | 左键双击（`ClickCount>=2`） |

鼠标键也能带修饰：`shift+rmb`、`ctrl+mmb`。

**输入保护**：焦点在文本框 / 可编辑下拉里时，字母、数字、空格、退格、方向键这类
"打字要用的键"不会抢（否则用户打不了字）；带 `Ctrl`/`Alt` 的组合仍然生效。
`Enter`/`Esc`/`F1~F24`/鼠标键不受此限制。

**运行期追加**（表单已打开也能加）

```lisp
(fdcl-Form-BindKey "P1/Main" "mmb" "btnOK" "escape" "btnCancel" "ctrl+s" "btnSave")
(fdcl-Form-Keys "P1/Main")       ; → ("mmb=btnOK" "escape=btnCancel" "ctrl+s=btnSave")
```

参数是 `表单路径` + 任意组 `键 控件键`，返回 `T` 表示至少成功一条，失败原因写
`%APPDATA%\FreePress\fdcl.log`。同名 LISP 别名：`fdcl:form-bindkey` / `fdcl:form-keys`。

动态界面（`fdcl:ui-open` 那套）用 `fdcl:ui-key`，同样支持全部键名：

```lisp
(fdcl:ui-key *dlg* "esc" "cancel" "mmb" "ok" "f5" "refresh")
```

旧写法 `(fdcl:ui-key *dlg* "ok" "cancel")`（两个参数按 enter/escape 的目标）仍然有效。

**实测**（`UiPreview.exe keytest`，真实注入键盘与鼠标消息到 `InitForm.odcl`）：

```text
prop shortcuts = escape=btnCancel;mmb=btnCancel;f5=btnCancel
KeyBindings.Count(来自表单属性) = 3
   after f5: clicks+1    after mmb: clicks+1    after escape: clicks+1
```

`(fdcl:selftest)` 第 12 节另有 20 条解析/匹配断言（修饰键严格匹配、小键盘兼容、
`dblclick` 单击不触发、滚轮方向、非法键名拒绝）。

注意事项：

1. `dblclick` 绑到按钮上时，第一下点击本身也会点一次按钮（系统行为），实际会多一次；
   需要"双击才执行"的动作建议绑到非按钮控件。
2. `wheelup`/`wheeldown` 命中后该次滚动被吃掉，列表/表格不再滚；只在确实需要时绑。
3. 绑定 `lmb` 到按钮等于"点哪都算点它"，慎用。
4. 同键多绑时以**先解析到的为准**（属性里写在前面的优先）。

---

## 6. 纯 LISP 建界面（不写任何界面文件）

```lisp
(defun c:QuickUI (/ dlg)
  (setq dlg (fdcl:ui-new "快速设置" 420 240 "theme=dark"))
  (fdcl:ui-add dlg "label"   "lb"  18 18 240 22 "长度 (mm)：")
  (fdcl:ui-add dlg "textbox" "len" 18 44 200 30 "100" "placeholder=输入数字")
  (fdcl:ui-add dlg "checkbox" "chk" 18 86 200 26 "同时更新图层")
  (fdcl:ui-add dlg "combobox" "mat" 18 122 200 28 "" "items=SPCC|S355MC|HC800LA")
  (fdcl:ui-add dlg "button"  "ok" 220 190 92 34 "确定" "accent=#2563EB")
  (fdcl:ui-add dlg "button"  "cancel" 318 190 92 34 "取消" "variant=secondary")
  (fdcl:ui-on dlg "ok" "click" "c:QuickUI-OnOk")
  (fdcl:ui-show dlg)
  (princ)
)

(defun c:QuickUI-OnOk ()
  (princ (strcat "\n长度=" (car (fdcl:ui-value *dlg* "len"))
                 " 材料=" (car (fdcl:ui-value *dlg* "mat"))))
  (fdcl:ui-close *dlg* "ok")
)
```

可用控件类型、`fdcl:ui-*` 22 个函数、灌数据（`ui-items`/`ui-grid`/`ui-tree`）与提示
（`ui-toast`/`ui-wait`/`ui-input`）的完整参数见 `FDCL-UI-API.md`。

---

## 7. 标题栏图标

三种来源，按优先级：

```lisp
;; 1) .odcl 设计器里给表单设了 Icon（属性 135 TitleBarIcon）→ 自动显示
;;    兼容层会把项目图片表里的那张图解出来，赋给窗口图标

;; 2) .fdcl / .odcl 属性写文件路径
;;    icon="D:\logo.ico"   或   IconFile="...\logo.png"

;; 3) 运行期用 FDCL 扩展改（标准接口没有 SetIcon）
(fdcl-Form-SetIcon "P1/Main" "D:\\logo.ico")
(fdcl:form-seticon "P1/Main" "D:\\logo.ico")   ; 同义
```

表单还没显示时也能先设，`Show` 时会用上。支持 `.ico`（自动取最大帧）、`.png`、`.bmp`、`.jpg`。

---

## 8. 把界面数据写进 LSP（内嵌项目）

标准接口只支持 base64，FDCL 三种都吃。

```lisp
;; 一次性：把 .odcl 导出成 base64（可存进 LSP 源码）
(setq data (dcl-Project-Export "PowerCalcula"))
(princ data)                     ; 粘到 LSP 里

;; 运行时：导入（可多段字符串，会拼起来）
(setq key (dcl-Project-Import data nil "Embedded"))
(dcl-Form-Show (strcat key "/Power"))

;; 需要落盘成 .odcl：
(dcl-Project-SaveAs key "D:\\Temp\\Embedded.odcl")
```

图片也能取出来/换掉：

```lisp
(dcl-Project-GetPictures "P1")            ; → ("100" "101")
(dcl-Project-GetPictureSize "P1" 100)     ; → (400 180)
(dcl-Project-ExportPicture "P1" 100 "D:\\Temp\\p100.png")
(dcl-Project-SetPicture "P1" 200 "D:\\logo.ico")   ; 新增/替换
(dcl-Project-SetPicture "P1" 200)                  ; 删除
```

明文文本（fdcl XML / DCL / LSP 内嵌 DCL）也能直接 import：

```lisp
(dcl-Project-Import "myform : dialog { label = \"测试\"; ok_cancel; }")
```

> `OpenDCL Project` v9 明文格式暂不支持，导入时会明确提示，改用 base64 或 DCL。

### 8.7 二进制 `.fdb` 与一键内嵌（2026-12）

除了上面的 `dcl-Project-Import`，`工具 > FDCL 打包` 可以把设计器里的 `.fdcl` 编译成 FDB1 二进制（可 Deflate、可 AES-256 加密），CAD 运行时直接认 `.fdb`：

```lisp
(fdcl:project-load "D:/Proj/Panel.fdb" "Panel")
(fdcl:form-show "Panel/MainForm")
```

加密包在 CAD 进程里先设环境变量（或在 LSP 里用 `fdcl:set-key` 如果后续提供）：

```
set FREEPRESS_FDCL_KEY=你的密码
```

“导出内嵌 LSP”会生成只含一个原语的命令，不再需要单独分发文件：

```lisp
(defun c:MYPANEL ()
  (fdcl:embed-load (strcat "FDB1…" "…") "Panel" "MainForm")
  (princ))
```

`fdcl:embed-load` 会解码到 `%TEMP%\FreePress\fdcl-embed\` 后走正常加载，控件/事件/断点与普通项目一致。密码可作第 4 个参数传入（仅内部调试建议）。同一 CAD 进程重复加载同一份 base64 时直接复用临时文件，不再写盘。格式与安全细节见 `FDCL-BINARY-2026-12-09.md`。

打包窗口的“许可证”一行可选填到期天数、绑定本机、备注；填了许可证就必须设密码（签名需要密钥）。打开过期或换机器的 `.fdb` 会被拒绝，错误信息会说明是到期还是机器码不符。增量编译会在 `.fdb` 旁生成 `<name>.fdb.cache`，源文件没改时点“编译”直接跳过；想强制全量重编就删掉这个缓存文件。

---

## 8.5 FDCL Studio 设计器：复制、对齐、Z 序、Tab 序

设计器（`FDCL Studio`）本轮补齐下列直接操作，全部进撤销栈，可 Ctrl+Z 回退：

| 操作 | 入口 | 行为 |
| --- | --- | --- |
| 拷贝 / 粘贴 | `Ctrl+C` / `Ctrl+V`，或工具条「拷贝 / 粘贴」 | 整棵子树复制；粘贴到选中容器内，否则与选中项同级；位置自动偏移 12px；所有子控件的 Name / Key 重新取唯一值 |
| 就地复制 | `Ctrl+D` | 同级复制一份（同样整树改名，修掉了嵌套子控件键重复的旧问题） |
| 对齐 | 工具条「排列 → 左/右/顶/底/水平居中/垂直居中」 | 相对**父容器**对齐；容器还没排过版时按渲染实际尺寸计算 |
| Z 序 | 「排列 → 置顶 / 置底 / 上移一层 / 下移一层」 | 改同级顺序；Canvas 子项顺序 = 绘制顺序 = Tab 顺序 |
| Tab 序 | 「排列 → 按阅读顺序重排 Tab」 | 容器内按行（Top/12 取整）再按 Left 排序，适合表单类对话框一次性理顺 Tab 走位 |
| 拖动吸附 | 直接拖动 | 吸附到 8px 网格；按住 `Alt` 临时自由移动（1px） |
| 微调 | 方向键 / `Shift`+方向键 | 1px / 10px |

排列只改顺序与坐标，不动控件属性；导出的 `.fdcl`、生成的 `fdcl:ui-*` 代码都按新顺序输出，
所以“设计器里看到的 Tab 走位”和 CAD 里弹出来的一致。

---

## 8.6 FDCL Studio 设计器：控件类型与属性模板

### 8.6.1 属性模板是什么

以前设计器只知道「这个名字对应哪个属性」，新拖进来的控件是空的，属性面板一片空白，
要在 CAD 里看到东西还得手工一条条加。现在每种控件类型都有一份**出厂属性模板**
（`src/Fdcl/FdclControlSchema.cs`）：

- 拖入 / 粘贴 / 新建控件时，按类型自动灌模板里的默认值（`FdclControlSchema.Seed`）；
- 属性面板按模板顺序分组显示：`常用 / 数据 / 外观 / 行为 / 布局 / 范围 / 图像`；
- 模板里登记过的**枚举**属性一律渲染成下拉（例如 `Orientation` = Horizontal/Vertical、
  `Stretch` = Uniform/Fill/None、`Variant` = primary/secondary/danger/link）；
- 工具箱里 56 种控件，非容器类型的模板都至少 3 条（自检有硬闸门，低于 3 条即 FAIL）。

### 8.6.2 各类型属性表

| 类型 | 模板属性 |
| --- | --- |
| Dialog（对话框） | Width, Height, Header, Padding, Theme, Resizable, Topmost, Shortcuts |
| GroupBox | Header, Padding |
| Expander | Header, IsExpanded |
| TabControl | （纯容器，无专属属性） |
| TabItem | Header, IsSelected, ToolTip |
| StackPanel | Orientation, Gap |
| Card | Header, CornerRadius, Padding |
| ScrollViewer | VerticalScrollBarVisibility, HorizontalScrollBarVisibility |
| Canvas | （纯布局容器） |
| TextBox | Text, Placeholder, MaxLength, ReadOnly, Multiline, TextAlignment |
| NumericBox | Value, Minimum, Maximum, Step, Decimals, Placeholder |
| PasswordBox | PasswordChar, MaxLength, Placeholder |
| RichTextBox | Text, IsReadOnly, FontSize, AcceptsTab |
| ComboBox | Items, SelectedIndex, Editable |
| AutoCompleteBox | Items, Text, Placeholder |
| CheckBox | Content, IsChecked, IsThreeState, Foreground |
| RadioButton | Content, IsChecked, GroupName |
| ToggleButton | Content, IsChecked, Variant, Accent |
| ListBox | Items, SelectedIndex, MultiSelect |
| CheckedListBox | Items, CheckedIndices, MultiSelect |
| ListView | Columns, Items, View |
| TreeView | Items, ShowLines, AllowMultiSelect |
| DataGrid | Columns, RowHeight, CanUserAddRows, ReadOnly |
| Button | Content, Variant, Accent, IsDefault, Closes |
| ImageButton | Content, Image, ImageSize |
| LinkButton | Content, Variant, NavigateUrl |
| SplitButton | Content, Items |
| Slider | Minimum, Maximum, Value, TickFrequency, IsSnapToTick |
| ProgressBar | Minimum, Maximum, Value, ShowText |
| Rating | Value, Maximum, IsReadOnly |
| DatePicker | SelectedDate, Format, IsTodayHighlighted |
| TimePicker | Value, Format, MinuteIncrement |
| Calendar | SelectedDate, DisplayMode, ShowToday |
| Label | Text, FontSize, Foreground, Bold |
| TextBlock | Text, TextWrapping, FontSize |
| Hyperlink | Text, NavigateUrl, Foreground |
| Badge | Text, Background, Foreground |
| Image | Source, Stretch, CornerRadius |
| ImageIcon | Source, IconSize |
| ColorPicker | Color, ShowText, IsAlphaEnabled |
| FilePicker | Filter, Path, Title |
| FolderPicker | Path, Title, MustExist |
| FontPicker | FontName, FontSize, Bold |
| Separator | Orientation, Thickness, Color |
| Spacer | Width, Height, Grow |
| StatusBar | Text, FontSize, Background |
| ToolBar | Items, IconSize, ShowText |
| OkOnly | AcceptText, Variant, ShowIcon |
| OkCancel | AcceptText, CancelText, DefaultButton |
| OkCancelHelp | AcceptText, CancelText, HelpText |
| OkCancelError | AcceptText, CancelText, ErrorText |
| PropertyGrid | SelectedObject, ShowDescription, SortBy |
| Transfer | Items, RightItems, LeftTitle |
| StepBar | Steps, Current, Orientation |
| TimeLine | Items, Title, Orientation |
| WebBrowser | Url, ScriptErrorsSuppressed, ScrollBars |
| Menu | Items（`|` 分隔，同级平铺） |
| ContextMenu | Items（运行时挂到父控件的右键） |

### 8.6.3 列表类属性的写法

凡是 `Items / Columns / Steps / CheckedIndices` 这类多值属性，统一用竖线分隔：

```lisp
(fdcl:Control-SetProperty "dlg1/Combo1" "Items" "车削|铣削|钻孔")
(fdcl:Control-SetProperty "dlg1/List1"  "CheckedIndices" "0|2")
(fdcl:Control-SetProperty "dlg1/StepBar1" "Steps" "选料|粗冲|精冲|检验")
```

`CheckedListBox` 的每一项自带复选框，读回勾选状态用 `CheckedIndices`；
`Transfer` 右栏初值用 `RightItems`；`Menu` / `ContextMenu` 的每一项按 `|` 平铺成菜单项。

### 8.6.4 本轮新补的控件（CAD 运行时侧）

WPF 设计器与 AutoCAD 运行时（`FdclUiBuilder`）两侧同时补齐，行为尽量对齐：

| 控件 | CAD 侧实现 |
| --- | --- |
| `ToggleButton` | WPF `ToggleButton`，`IsChecked` 可读写 |
| `AutoCompleteBox` | 可编辑下拉 + 输入过滤 |
| `SplitButton` | 主按钮 + 下拉菜单（`Items`） |
| `FolderPicker` | `FolderBrowserDialog`，回填 `Path` |
| `StatusBar` | 底部细条 + 文本 |
| `ImageIcon` | 固定尺寸图标，按 `IconSize` 缩放 |
| `Card` | 带标题的分组容器 |
| `TimePicker` | 时分下拉，`MinuteIncrement` 控制步长 |
| `Rating` | 星级（★☆ 文本块，可点击） |
| `Badge` / `Badge2` / `Shield` | 圆角徽章 / 盾形标签 |
| `Transfer` | 左右两列 + 中间移动按钮 |
| `StepBar` | 序号步骤条，`Current` 高亮 |
| `TimeLine` | 竖向节点列表 |
| `OkOnly` / `OkCancel` / `OkCancelHelp` / `OkCancelError` | 标准按钮行，确定 = `IsDefault`，取消 = `IsCancel`，点击回调 `Close(role)` 并派发 `<key>/accept|`、`<key>/cancel`、`<key>/help`、`<key>/error` |
| `Menu` | 顶置菜单条，按 `Items` 建 `MenuItem` |
| `ContextMenu` | 运行时挂到父控件的右键菜单（设计器里是占位说明块，不能作为可视子元素） |
| `CheckedListBox` | 列表项自带复选框，读 `CheckedIndices` |
| `LinkButton` | 无边框蓝字按钮，点击按 `NavigateUrl` 打开链接 |
| `Calendar` | WPF 日历，支持 `DisplayMode`（Month/Year/Decade）、`ShowToday` |
| `ColorPicker` | 色块 + 十六进制输入 + `…` 调系统取色器 |
| `FilePicker` | 路径框 + 「浏览…」，走 `OpenFileDialog`，读 `Filter`/`Title` |
| `FontPicker` | 字体名 + 「选择…」，走 `FontDialog` |
| `ToolBar` | 横向按钮条，按 `Items` 逐项生成按钮 |
| `PropertyGrid` | 两列「属性 / 值」网格（`SelectedObject` 作为首行） |
| `WebBrowser` | WPF 浏览器控件，按 `Url` 导航 |
| `Grid` / `Canvas` | 都按子控件 `Left/Top` 绝对摆放（Grid 行列约束暂不做） |
| `NotifyIcon` | 托盘图标不是可视控件：给一个说明块，真正的托盘实例由宿主创建 |

> `ContextMenu` 有个 WPF 硬限制：它不能有逻辑或视觉父级，直接塞进 Canvas 会抛
> `InvalidOperationException: “ContextMenu”不能有逻辑或视觉父级`。所以两侧都渲染成占位块，
> 真正的菜单在宿主挂载时按 `Items` 生成。

### 8.6.5 动态类型名（`fdcl:ui-create` 的 type 参数）

除原有名字外，下面这些别名都能用（大小写不敏感）：

`togglebutton / switch`、`autocomplete`、`link / hyperlink`、`imagebutton`、`splitbutton`、
`time`、`calendar`、`rating`、`color`、`file`、`folder`、`font`、`statusbar`、`badge`、`icon`、
`card`、`stepbar`、`transfer`、`okonly`、`okcancel`、`okcancelhelp`、`okcancelerror`、
`expander`、`scrollviewer`、`canvas`。

### 8.6.6 怎么验证「类型真的都能建出来」

设计器侧自检（`tools/ide-selftest`）会遍历工具箱 56 类，逐个新建、加控件、渲染、
再校验属性模板条数；运行时侧另有 `tools/fdcl-runtime-check`：

```powershell
cd tools\fdcl-runtime-check
dotnet run -c Release     # 加载 D:\FreePressIDE\FreePressIde.Fdcl.dll，61 类逐个构造
```

它把每种类型都真造成 WPF 元素（不是看代码有没有分支），返回
`fdcl-runtime-check: PASS (pass=61 fail=0)`。两套加起来才是「工具箱有、设计器能画、
CAD 里能弹」的闭环。

> 这条检查故意放在独立宿主里跑：在 AutoCAD 的 LISP 上下文里批量建控件没有消息泵，
> 实测会把 CAD 进程带崩（同一份 DLL 在独立 STA 宿主里没问题）。

---

### 8.7 外观特效属性（渐变 / 投影 / 发光 / 边框）

LISP 里直接写进 `fdcl:ui-add` 的属性串，Studio 属性面板里也能填：

| 属性 | 写法 | 说明 |
| --- | --- | --- |
| `gradient` | `gradient=#2563EB|#60A5FA` | 两色线性渐变，`|` 分隔起止色 |
| `gradient_angle` | `gradient_angle=45` | 渐变方向（度），默认 45 |
| `shadow` | `shadow=#1D4ED8,12,0.35,4` | 投影：颜色,模糊,不透明度,偏移 |
| `glow` | `glow=#8B5CF6,14,0.75` | 外发光：颜色,模糊,不透明度（覆盖 shadow） |
| `border_color` / `border_thickness` | `border_color=#CBD5E1` `border_thickness=1` | 边框 |
| `corner_radius` | `corner_radius=8` | 圆角 |
| `opacity` | `opacity=0.85` | 整控件半透明 |
| `font_family` / `font_size` / `font_bold` / `font_italic` / `font_underline` | `font_size=13` `font_italic=true` | 字体 |

示例（渐变 + 投影的白字主按钮）：

```lisp
(fdcl:ui-add f "button" "ok" 20 20 120 38 "确定"
  "gradient=#2563EB|#60A5FA" "gradient_angle=45"
  "corner_radius=8" "shadow=#1D4ED8,12,0.35,4" "foreground=#FFFFFF")
```

---
## 9. 迁移现有 OpenDCL 工程（4 步）
1. **先不改代码**：`NETLOAD` 后直接 `(dcl-Project-Load ...)`，看命令行输出
   —— 解析失败会打印原因和旁路文件名提示。
2. **补事件**：把 `.odcl` 里配的事件名与代码里的 `defun` 对一遍；
   用到 `OnCancelClose` 的需要自己改成"关闭前检查"逻辑（兼容层只通知）。
3. **按需换前缀**：`dcl-` → `fdcl-` 逐个替换，可随时回退，行为不变。
4. **加外观**：需要现代观感时加 `theme`/`corner_radius`/`accent`；
   不需要就保持默认，`.odcl` 没写颜色的控件自然跟随运行时主题。

---

## 9.5 界面跑在独立进程（默认行为）

FDCL 的对话框默认不再在 CAD 进程里建 WPF 窗口，而是由 **`FreeFdclHost.exe`** 单独渲染：

```
AutoCAD ──req 管道（一问一答）──▶ FreeFdclHost.exe（WPF 窗口 + 全部控件）
        ◀──evt 管道（点击/取值/关闭 + 最终值）──
```

这样控件渲染、主题、XAML、第三方控件出任何问题，最多是这个宿主进程退出，AutoCAD 本体不受影响；
`FDC` 这类全控件演示再也不会把 CAD 带崩。LISP 写法完全不变：

```lisp
(setq f (fdcl:ui-new "参数" 760 520))
(fdcl:ui-add f "button" "ok" 640 470 90 32 "确定")
(fdcl:ui-on  f "ok" "click" "c:MyOk")      ; 回调照旧，宿主把事件推回 CAD 再转 LISP
(fdcl:ui-show f)                            ; 内部唤起宿主进程，返回 T
(fdcl:ui-get f "ok" "text")                 ; 走管道实时取值
(fdcl:ui-close f "ok")
```

约定与开关：

| 项 | 说明 |
| --- | --- |
| `(fdcl:ui-isolation)` | 查当前模式，返回 `"process"` |
| `(fdcl:ui-isolation "inline")` | 退回老行为：在 CAD 进程里建窗口（排查用；`"process"` 再切回来） |
| `(fdcl:ui-pump)` | 手动把宿主事件转成 LISP 回调（平时由 CAD 空闲事件自动泵，返回处理条数） |
| 宿主路径 | `<FDCL DLL 所在目录>\FreeFdclHost.exe`，随 `build-FreeFdclRuntime.ps1` 一起部署 |
| 宿主起不来 | 自动退回进程内显示，并在 `%APPDATA%\FreePress\Fdcl.log` 记一行"独立界面启动失败" |
| 宿主日志 | `%TEMP%\fdcl-host.log`（建窗失败、键位无效、事件管道断开都在这） |
| 支持面 | `ui-show / ui-close / ui-get / ui-set / ui-value / ui-key / ui-on / ui-toast / ui-message / ui-input / ui-wait / ui-wait-end / ui-theme / ui-progress / ui-items / ui-grid / ui-tree / ui-spec / ui-snapshot / ui-restore / ui-batch / ui-values-save / ui-values-load / ui-layout-save / ui-layout-restore / ui-file / ui-clipboard` 全通（`ui-set` 支持 `value/text` `enabled` `visible` `focus` `background` `foreground/color` `fontsize` `tooltip` `title`；`ui-theme` 同步已打开的宿主表单；快照/回填/批量/几何/文件对话框在独立宿主模式下都经 IPC 由宿主执行，CAD 侧模型同步） |

事件名对应用 `fdcl:ui-on` 的短名（`click` / `change` / `select` / `dblclick` / `scroll`），
宿主内部的 ODCL 事件名（`#OnClicked` 等）由 CAD 侧翻译回短名再调你的函数。

---

## 9.6 与 CAD 互动（`fdcl:cad-*`）

除了界面，FDCL 还提供一组直接操作当前图档的基础原语（AutoCAD / 中望 / 浩辰同一套写法），
不依赖 `vlax` / `vla-*`，共 81 个。完整参数表见 [`FDCL-CAD-API.md`](FDCL-CAD-API.md)，
示例见 `examples/fdcl-cad-demo.lsp`（`FDCAD` / `FDCADDEMO` / `FDCADPICK`）、
`examples/fdcl-cad-v2-demo.lsp`（`FDCADGEOM` / `FDCADXFORM` / `FDCADQUERY` / `FDCADX`）与
`examples/fdcl-cad-v3-demo.lsp`（`FDCADV3` / `FDCADTEXT` / `FDCADXREF`）。

| 类别 | 原语 |
| --- | --- |
| 图档 / 系统变量 | `cad-info` `cad-var` `cad-setvar` `cad-docs` `cad-switch` |
| 命令 / 视图 | `cad-command` `cad-lisp` `cad-echo` `cad-regen` `cad-undo` `cad-zoom` `cad-save` |
| 命令行提示 | `cad-getstring` `cad-getpoint` `cad-getreal` `cad-getint` `cad-pick` |
| 选择与查询 | `cad-select` `cad-entities`、`cad-find`（key=value 条件查询）、`cad-select-window`、`cad-select-polygon` |
| 实体 | `cad-entity` `cad-entity-set` `cad-entity-delete` `cad-add-line` `cad-add-circle` `cad-add-text` `cad-insert`、`cad-add-mtext` `cad-add-polyline` `cad-add-arc` `cad-add-point` `cad-add-ellipse` |
| 几何变换 | `cad-move` `cad-copy` `cad-rotate` `cad-scale` `cad-mirror` `cad-explode` |
| 图层 / 块 | `cad-layers` `cad-layer-info` `cad-layer-create` `cad-layer-current` `cad-layer-set` `cad-layer-delete` `cad-layer-rename` `cad-blocks`、`cad-block-info` `cad-block-create` `cad-block-delete` `cad-attribs` `cad-attrib-set` |
| 资源与数据 | `cad-xdata-set` `cad-xdata-get` `cad-xdata-clear`、`cad-linetypes` `cad-linetype-load` `cad-textstyles` `cad-dimstyles`、`cad-layouts` `cad-layout` `cad-view` `cad-view-set` `cad-open` `cad-saveas` |
| 几何 / 标注 / 批量 | `cad-geom-dist` `cad-geom-angle` `cad-geom-polar` `cad-geom-mid`、`cad-add-dimlinear` `cad-add-dimaligned` `cad-add-dimradial`、`cad-entity-bounds`、`cad-replace-text` `cad-set-layer`、`cad-block-rename` `cad-block-entities`、`cad-xrefs` `cad-xref-attach` `cad-xref-detach` |

```lisp
(setq info (fdcl:cad-info))
(princ (cdr (assoc "name" info)))
(setq h (car (fdcl:cad-add-line 0 0 100 0)))
(fdcl:cad-entity-set h "layer" "0")
(princ (cdr (assoc "length" (fdcl:cad-entity h))))
```

---

## 10. 排错

| 现象 | 原因 | 处理 |
| --- | --- | --- |
| `no function definition: DCL-FORM-SHOW` | 垫片没加载 | `(load (strcat (getenv "APPDATA") "\\FreePress\\Fdcl.bootstrap.lsp"))` |
| 命令行刷"给保护符号赋值" | 手写了与 .NET 同名的 `defun` | 删掉自己的重复定义，用 `fdcl-*` 前缀 |
| 窗口全深色但系统是浅色 | ini 段头带注释解析失败（旧版本 bug） | 已修；确认 `%APPDATA%\FreePress` 没有多余 `FreePress.ini` 干扰根目录 |
| 图标不显示 | 135 指向的图片是 bitmap 之外的格式 | 看 `odcldump` 的 `pic-warn`；改用 `fdcl-Form-SetIcon` 给文件路径 |
| 事件不触发 | 控件 key 与 `.odcl` 的 Name 不一致 | `(fdcl:selftest)` 看控件列表；或 `odcldump` 打印 key |
| Import 返回 nil | base64 被换行/引号破坏，或明文 v9 | 用 `(dcl-Project-Export)` 重新导出；明文改 DCL/fdcl |
| 弹「参数太多 / 函数: dcl-Control-SetValue / 参数: 1」 | 旧版：`SetValue` 只取了控件路径，第二参没被消费 | 已修（同时修了"重建参数时把值丢掉"，导致设值不生效） |

诊断三件套：

```lisp
(fdcl:selftest)      ; 13 节全量自检
(fdcl:compat-info)   ; 函数名表数量 + 错误显示设置
(fdcl:ui-defaults)   ; 专有参数默认值
```


### 1.1 显示层只有一份（运行时 / 独立宿主 / IDE 设计器共用）

`FreePressIde.Fdcl.dll`、`FreeFdclHost.exe` 与 IDE 的 Fdcl 设计器/预览运行现在编译**同一份显示层源码**
（`FreeFdclRuntime/src` 下的 `FdclUiBuilder`、`FdclFormHost`、`FdclRenderer`、`FdclModel`、`FdclTheme` 等），
所以设计器里看到的控件树、主题、布局就是 CAD 里弹出时的样子，改渲染只需改一处。

- `FdclRenderer` 只是给设计器保留的薄适配层：调 `FdclUiBuilder.Build` 后给元素挂 `DesignerControlProperty`
  供点选/命中测试；`FdclRenderOptions` 的 `UseHandyControl` 等旧字段只为源码兼容保留。
- IDE 的“预览运行”走 `FdclRuntime` → `FdclFormHost.BuildCore`（与 `dcl-Form-Show` / `fdcl:ui-*` 同一路径），
  事件经 `FdclSession.DispatchHook` 回到 `onAction(key, event)`，不再自己画窗口、绑控件。
- 经典 DCL 设计器的画布（`src/Dcl/DclRenderer.cs`，瓦片模型 `DclTile`）仍是设计期专用预览；
  `dcl-*` / `fdcl:*` 运行时窗口不使用它。

### 1.2 显示与交互性能要点（2026-12-21）

- **空闲泵不空转**：CAD Idle 事件在 IPC 事件队列为空时直接返回；队列非空才查 `CMDACTIVE`（25ms 缓存），
  命令结束时（`CommandEnded/Cancelled/Failed`）立即清缓存并排水，点击回调实时派发到 LISP。
- **宿主事件合批**：`FreeFdclHost`→CAD 事件按代次 512 条合批推送，`Monitor.Wait/PulseAll` 替代 100ms 轮询，关窗不被慢管道阻塞。
- **主题/画刷复用**：样式表按配色字段跨实例缓存，画刷/字体族冻结缓存；共享主题 2s 缓存期内不探盘；建窗只套一次主题。
- **索引查找**：`FdclControl` 属性 O(1) 字典；`ui-*` 查控件按 `UiForm.ControlIndex` 缓存；图片按路径+时间戳缓存解码结果。
- **按键与连续事件**：无绑定的窗口不挂键盘隧道事件；文本输入框保护只在命中绑定后才判断焦点；连续事件（滑块/滚动/拖拽）60ms 尾去抖复用同一个 `DispatcherTimer`。

### 1.3 第二轮性能优化与基准（2026-12-25）

先建可复现的基准再改：`UiPreview.exe perf`（源码 `FreeFdclRuntime/src/AutoCAD/FdclPerfBench.cs`）跑一份 120 控件表单
（2 个 300 项下拉框 + 1 个 300 项列表框），每项取多轮最小值。优化前后（本机 net48、Release，单次耗时）：

| 项目 | 优化前 | 优化后 | 说明 |
| --- | --- | --- | --- |
| 加载期垫片生成（dcl 包装+fdcl 别名+名称扫描） | ≈ 6.5 ms | ≈ 0 ms | `FdclExtension` 结果缓存，只生成一次 |
| 120 控件表单构建 `FdclUiBuilder.Build` | 17.4 ms | 13–14 ms | 默认值缓存、去掉 `params` 数组、批量灌列表 |
| 整窗创建 `FdclFormHost.BuildCore`（建树+主题+初始值+窗口） | 22.0 ms | 17–20 ms | 同上 |
| 300 项灌入 ComboBox / ListBox `SetItems` | 1.09 / 1.03 ms | 0.10 / 0.11 ms | `Items.BeginInit/EndInit` 包住逐项 Add，约 10 倍 |
| 焦点上报（聚焦最后一个控件时） | 0.81 µs | 0.13 µs | `RegisterTile` 同步维护 `元素→key` 反查字典，不再每层扫整张 `Tiles` |
| 属性设置/读取（SetProperty/ReadValue） | 0.4–0.9 µs | 不变 | 本就不是瓶颈 |
| 事件派发 / 连续事件去抖 | 0.2 µs / 0.7 µs | 不变 | 纯派发开销，已很低 |

做法与边界：

- **垫片/名称缓存**：`BuildDclShims / BuildFdclShims / NativeDclNames / BootstrapDclNames` 只取决于函数表和嵌入资源，
  首次算完存静态字段；`WriteBootstrapFile` 整份垫片文本也只拼一次。之前每次写垫片都要反射全部类型 + 正则扫基础垫片 + 拼 1700 多个 defun。
- **列表批量灌入** `FdclFormHost.FillItemsBulk(ItemsControl, items, clear)`：`BeginInit → Items.Clear/Add → EndInit`，
  之后 `Items` 仍是普通集合（`Add/Insert/RemoveAt/IndexOf` 照常可用，不锁 `ItemsSource`，OpenDCL 的 AddString/DeleteString 语义不变）。
  用在 `SetItems`、`FillItems`（文件里 `items=` 初值）、`dcl-ComboBox-AddList/AddPath`、`dcl-ListBox-AddList/Dir`、`fdcl:ui-items`、`fdcl:list-add`。
- **焦点反查**：`Tiles` 仍只在 `RegisterTile` 写入，同时更新 `_tileKeys`；ComboBox 内嵌编辑框、DataGrid 单元格这类内层元素
  往上一层就能命中所属控件，不再 O(控件数 × 树深)。
- **构建器**：`FdclDefaults.GetReal("corner_radius"/"opacity")` 提升为静态字段；`HasValue` 不再为每个控件分配 `params` 数组。
- **已知地板（WPF 自身开销，未继续硬抠）**：`Panel.Children.Add` 每加一个控件约 25–35 µs（120 控件约 3.4 ms）、
  裸控件构造 120 个约 2.6 ms、主题套用 120 控件仅 0.11 ms。120 控件的纯构建 13 ms 里约 7 ms 是 WPF 地板，
  再往下压需要牺牲 `Items` 行为了（改 `ItemsSource`，会影响 `dcl-ComboBox-AddString` 等兼容接口），不值得。
- 基准里的分阶段计时（创建元素 / ApplyCommon / 事件挂载 / Canvas 循环 / 主题 / 回刷显式颜色）由 `FdclUiBuilder.FdclPerf`
  静态计数器提供，`Profiling=false` 时每个控件只多一次静态 bool 判断。
