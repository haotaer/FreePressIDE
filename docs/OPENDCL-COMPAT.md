# ODCL 兼容层（.NET）实现说明

本文件记录 FreePressIde.Fdcl 运行时的兼容口径、已实现范围与差距清单。
口径来源：公开帮助文档的「函数 / 控件 / 事件 / 属性」章节，加上真实工程文件样本的行为验证。

> **独立实现声明**
> 兼容层为 FreePress 独立开发：接口清单按公开帮助文档整理，二进制容器结构由样本逆向比对得出；
> 不包含第三方源码，分发物中也不携带第三方源码副本。与 OpenDCL 项目及其维护组织无隶属关系，
> 未获其授权、认可或背书；第三方名称仅用于说明兼容范围（指名性使用）。

## 1. 兼容面的六个环节

| 环节 | 本项目实现 | 口径来源 |
| --- | --- | --- |
| 函数名总表（530 项，含历史别名） | `OdclFunctionTable.g.cs`，同时注册 `dcl-Xxx-Yyy` 与 `dcl_Xxx_Yyy` 两种拼写 | 公开帮助文档函数索引 |
| 参数解析与报错 | `OdclCompat.cs` 的 `ArgReader` 槽位读取器 + 六类判定（`ArgFault`） | 各函数参数表（必选 / 可选 / 类型） |
| 错误提示文案 | `OdclError`（本项目自有措辞） | —— |
| 消息抑制 | `dcl-SuppressMessages` / `dcl-HideErrorMsgBox` / `dcl-ShowErrorMsgBox` | 公开帮助文档 |
| 表单显示语义 | `FdclFormHost.Show / Close`（找不到表单静默返回 nil） | 帮助文档 + 黑盒验证 |
| 项目加载语义 | `FdclProjectLoader`（失败弹提示并返回 nil） | 帮助文档 + 样本验证 |

## 2. 两条用户可见错误（本项目措辞）

**参数异常（模态框，标题 `FDCL 运行时错误`）**

```
FDCL 参数处理异常！

错误: 参数太多
函数: dcl-Form-Show
参数: 2
```

六类错误：`不允许NIL值 / 参数太少 / 参数类型错误 / 参数太多 / 参数无效 / 没有对象实例`。
英文环境对应 `NIL value not allowed / Expected more arguments / Invalid argument type / Too many arguments / Invalid argument / No object instance`。

**项目加载失败（`acedAlert`）**

```
项目加载失败!
文件未找到 或读取时发生错误.

[D:\xxx\xxx.odcl]
```

两者都受 `(dcl-SuppressMessages)` / `(dcl-HideErrorMsgBox)` 抑制，抑制时不弹窗、不打命令行。

## 3. 参数语义对齐要点（易错的几条）

- `GetIntArgument`：整数直收；`2.0` 收，`1.5` 报"参数无效"；字符串/表 → "参数类型错误"。
- `GetStringArgument`：`nil` 视为空串（不报错）。
- `GetBoolArgument`：只认 `T` / `nil`，`"X"` 报"参数类型错误"。
- `AssertOutOfArgs`：末尾还有实参 → "参数太多"，参数序号是 **0 基**。
- 表单参数：字符串必须是"项目名 + 表单名"两段；本层额外兼容 `"Proj/Form"` 单串（垫片把裸符号绑成这种串）。
- 找不到表单/控件：参数错误框报"没有对象实例"，函数返回 `nil`。

## 4. 覆盖度（官方 530 个函数名）

已实现 **42** 个，均按参数表规则校验后再执行：

- Project: `Load`、`Unload`
- Form: `Show`、`Close`、`Hide`、`SetTitle`、`IsActive`
- Control: `SetValue`、`SetText`、`GetValue`、`GetText`、`SetBackColor`、`Enable`、`Visible`、`SetFocus`、`IsEnabled`、`IsVisible`
- ComboBox: `AddString`、`InsertString`、`Clear`、`SetCurSel`、`GetCurSel`、`GetEBText`、`FindString`
- ListBox: `AddList`、`AddString`、`Clear`、`SetCurSel`、`GetCurSel`、`GetCount`、`DeleteString`
- Grid: `AddRow`、`Clear`、`SetCellText`、`GetCellText`、`SetCellCheckState`、`GetCellCheckState`、`SetCellStyle`、`GetRowCount`
- 消息开关: `SuppressMessages`、`HideErrorMsgBox`、`ShowErrorMsgBox`

未实现 **488** 个（含别名），按类别：

| 类别 | 缺口 | 说明 |
| --- | --- | --- |
| Grid / Tree / ListView | 58 / 43 / 40 | 列、行、节点、子项级 API，需要先补齐 WPF 控件的列模型 |
| ListBox / ComboBox / ImageComboBox | 25 / 23 / 24 | 剩下的多选、Tab 停靠、图像列表等 |
| Form / Control | 23 / 23 | 位置尺寸、Z 序、Tooltip、属性通配 |
| DwgList / DwgPreview / BlockList / BlockView / SlideView | 24 / 5 / 12 / 15 / 8 | 依赖 DWG 缩略图与块表 |
| OptionList / PictureBox / Html / TextBox | 19 / 18 / 16 / 14 | 含图片、HTML 面板 |
| Calendar / Month / ProgressBar / Animation / Hatch / TabStrip / Tab / FileExplorer / FileDlg | 11+11+2+5+2+7+7+9+9 | 专用控件 |
| AxControl / AxObject / BinFile / ImageList / Project 其它 | 8+8+5+3+9 | ActiveX 宿主、二进制文件、导出导入 |

## 5. 验证方式

- 单元级：`tools\compat-harness`（net48 控制台，反射调用 `ArgReader` / `OdclError`），
  当前 13 项断言全过（文案、NIL 当字符串、1.5 当整数、T 当布尔、路径两段、多余实参）。
- CAD 内：`(fdcl:selftest)` 第 5 节输出同样的断言语义；`(fdcl:compat-info)` 回报
  当前错误显示状态、语言与函数名表条目数。

## 6. 与"兼容口径无提示"保持一致的地方

- `dcl-Form-Show` 表单创建/激活失败：兼容口径只返回 `nil`，不打印。本层改为只写
  `%LOCALAPPDATA%\FreePressIde\logs`，不再往命令行刷中文。
- 内部异常：兼容口径会冒到 AutoLISP `*error*`，本层打印 `; error: <函数>: <消息>`，不再用中文前缀。

## 7. 显示效果一致性（布局 / 字体 / 控件外观）

兼容口径把每个控件按 `Left/Top/Width/Height`（DIP）绝对定位，字体取
`"MS Shell Dlg"` + `lfHeight=-10`（≈10px）—— 系统对话框的经典取值。
本层此前用 `StackPanel` 纵向堆叠且不读 `Left/Top`，所以"能弹但不像"。

现在的对齐方式：

| 项 | 兼容口径 | 本层 |
| --- | --- | --- |
| 定位 | 绝对坐标 DIP | 子控件带 `Left/Top` 时用 `Canvas` 绝对定位；无坐标的老 DCL 才退回流式 |
| 字体 | `MS Shell Dlg` / 10 | `FdclTheme.Classic()`：同名 10px，圆角 0 |
| 底色 | `COLOR_BTNFACE` | `SystemColors.ControlColor` |
| 尺寸 | 按表单 `Width/Height` | 窗口 `SizeToContent` + Canvas 显式宽高 |
| 可调整 | 默认固定 | 默认 `NoResize`，`resizable=1` 才放开 |

三套主题：`classic`（= 上表兼容口径观感）、`light`、`dark`（本项目现代化皮肤：圆角、
强调色、悬停/按下态、深色下拉浮层、圆角滑块与进度条）。LISP 里 `(fdcl:ui-theme "dark")` 即可切换。

验证：`tools\ui-preview`（net48 WPF，反射调用真实构建路径）可把同一个表单渲染成 PNG：

```
UiPreview.exe light   %TEMP%\fdcl_light.png
UiPreview.exe dark    %TEMP%\fdcl_dark.png
UiPreview.exe classic %TEMP%\fdcl_classic.png
UiPreview.exe form    %TEMP%\fdcl_form.png     # 走 FdclFormHost.Show 真实弹窗
UiPreview.exe selftest                          # 自检 1-6 节
```

`(fdcl:selftest)` 新增第 6 节断言：Classic 主题参数、三主题可用、绝对定位画布生效
（`ok` 按钮落在 180,150）、`fdcl:ui-*` 原语已注册。

## 8. 兼容口径没有的参数 → 默认值

FDCL 专有参数（`accent` `variant` `corner_radius` `padding` `placeholder` `opacity`
`font_size` `font_weight` `theme` `resizable` `topmost` `gap` `anchor` `columns`）
统一登记在 `FdclDefaults`，缺省值固定，缺失时不会出现 NaN / 空样式：

- 来源 `.dcl / .odcl / .xml / .lsp-dcl` → 强制 Classic 主题，等于经典主题观感
  （`MS Shell Dlg` 10px、系统对话框底色、直角、表单固定大小）——兼容口径没有的现代样式
  一个都不套；
- 来源 `.fdcl` 或 LISP 动态建界面 → 当前主题（默认 Light），专有参数按表取默认；
- `(fdcl:ui-defaults)` 直接打印这张默认值表，`(fdcl:selftest)` 第 6 节断言
  `corner_radius=-1 / variant=primary / gap=6 / resizable=0` 与
  `theme by format: dcl->Classic fdcl->Light -> OK`。

新增数据/窗体原语（纯 LISP 调用，不需要文件）：
`fdcl:ui-items` `fdcl:ui-grid` `fdcl:ui-tree` `fdcl:ui-progress` `fdcl:ui-toast`
`fdcl:ui-input` `fdcl:ui-wait` / `fdcl:ui-wait-end` `fdcl:ui-key` `fdcl:ui-defaults`。

## 9. 530 个官方 dcl-* 全量落地

兼容函数表 `tools/opendcl-functions.tsv` 共 530 行，现在**逐个都有可调用入口**：

| 层 | 数量 | 说明 |
| --- | --- | --- |
| `[LispFunction]` 直实现 | 29 | `FdclDclApi.cs` 里逐字对齐参数的入口（Project/Form/Control/ComboBox/ListBox/Grid 等） |
| 基础垫片 LISP 实现 | 9 | `Fdcl.bootstrap.lsp` 里手写的 `dcl-*`（含 `dcl_` 下划线别名） |
| 自动生成包装 | 501 | 运行时按名字生成 `(defun dcl-Family-Action (a1..a12) (fdcl:dcl "Family-Action" a1 ...))` |

合计 **530/530**，`(fdcl:selftest)` 第 7 节断言 `covered=530/530 -> OK`、
`missing entry: none`。包装在 `FdclExtension.WriteBootstrapFile()` 里生成，
已实现的名字会自动排除，不会覆盖手写实现。

分派后端 `DclCompatApi.Call`（`fdcl:dcl` 单一入口）：

- 按族分派：Form / Control / ComboBox / ImageComboBox / ListBox / OptionList /
  DwgList / BlockList / TextBox / Grid / Tree / ListView / Tab / TabStrip /
  ProgressBar / Calendar / Month / PictureBox / Html / FileDlg / FileExplorer /
  BinFile / Project / ImageList / ConfigTab / Animation；
- 尾部未用的形参按“未传”裁掉，调用方显式传的中间 nil 保留；
- 真做不到的动作（BlockView / SlideView / DwgPreview / AxControl / AxObject 等
  需要 ActiveX 或 DWG 矢量渲染）返回 nil 并写 `dcl-unsupported.log`，不静默假成功；
- Grid 用 `DataTable` 承载（`ItemsSource=DefaultView`），Tree 维护 handle→节点映射，
  ListView 子项用旁挂表存（WPF 的 `ListViewItem` 没有 `SubItems`）。

## 10. 真实 .odcl 二进制解析（不再靠猜）

`.odcl` 是 `akz` 容器：`61 6B 7A` + 标志 + 解压后长度 + CRC，正文是 XOR 0x7E 后的
zlib 流，解出来是 MFC CArchive 序列化流。OdclArchiveReader 由样本逆向，StreamParser 按「工程段 → 表单段 → 控件段 → 属性段」逐段推进游标、
逐字段读出下列结构：

| 结构 | 所在层次 |
| --- | --- |
| 项目头（版本/密码/lisp 名/项目键/表单数） | 段 1：项目头 |
| 表单（类型/唯一名/父名/tab/ uuid/控件数） | 段 2：表单表 |
| 控件（类型/ID/图像列表/ActiveX/属性表） | 段 3：控件表 |
| 属性（版本/ID/类型/flags/hidden/值） | 段 4：属性表 |
| `CString` = `0xFF 0xFE 0xFF` + 长度 + UTF-16LE | MFC 归档流的标准字符串 |

读出来的 `Left/Top/Width/Height`、`Caption`、`Text`、`List` 直接映射成 Fdcl 控件，
渲染就与 Studio 里画的一致；每个控件自带的 `ControlBrowser`（PropActiveXMethods）
是空的接口描述，按 `AxInterfaceDescriptor` 规则跳过。

回归（用户在用的 5 个界面，`D:\FreePress\ODCL`）：

```
FilterConverter.odcl -> 1 form, 18 controls
HZQB.odcl            -> 1 form, 24 controls
InitForm.odcl        -> 1 form, 12 controls
PowerCalcula.odcl     -> 1 form, 36 controls
RYCalcula.odcl       -> 1 form, 16 controls
parsed=5 failed=0 controls=106 -> OK        # (fdcl:selftest) 第 8 节
```

命令：

```
UiPreview.exe odcldump "D:\FreePress\ODCL"      # 打印每个文件解析出的表单/控件与坐标
UiPreview.exe odclform "D:\FreePress\ODCL\HZQB.odcl" %TEMP%\hzqb.png   # 真实弹窗截图
```

解析失败时才退回“按名字生成骨架”的旧路径，并在 `Warnings` 里写明原因。

---

## 11. ODCL 主题支持（兼容口径没有，运行时接入共享主题）

兼容目标没有主题概念：控件不写颜色就是系统灰白，写了就是死色。现在 `.odcl` 表单接入
`D:\FreePress\C#net4.8FreePresstools\src\Shared` 的主题引擎，规则三条：

1. **没指定控件色** → 用当前运行时主题（`user\FreePress.ini` 的 `[ThemeManager] SkinTheme`，例如 `深色`）；
2. **指定了控件色或文字色** → 用文件里的颜色（`BackgroundColor=127`、`ForegroundColor=186`、`FontColor=112`）；
3. **只指定控件色、没指定文字色** → 文字按底色自动取黑/白中对比度更高者（WCAG 相对亮度），保证看得清。

### 11.1 主题来源（不引第二份配色算法）

新增 `FreeFdclRuntime\src\Fdcl\FdclSharedTheme.cs`：

- 优先**反射**调宿主已加载的 `FreePress.Theme.ThemeManager`（`LoadTheme("ThemeManager","SkinTheme","深色")` → `LoadThemeParamsCached(name)`），
  这样拿到的一定是同一次运行正在用的主题，不会和界面其它部分串色；
- 反射失败则**文件兜底**：读 `<FreePress>\user\FreePress.ini` 的 `[ThemeManager] SkinTheme`（截掉 `;` 后的注释），
  再解析 `<FreePress>\Theme\<名>.theme` 的 `key=value` 文本（`BackgroundColor/CardColor/TextColor/ForegroundColor/BorderColor/DisabledColor/AccentColor/CornerRadius/SkinType`）；
- 都不行才退回内置 Light。结果缓存 2 秒（按 ini 的修改时间失效），CAD 里改主题不必重启。
- 这样运行时**不链接 HandyControl**，ODCL 表单也不会出现第二套配色。

`FreePress` 根目录的定位：从 DLL 所在目录向上找带 `Theme` 子目录的那一级，找不到就用 `D:\FreePress`，
再不行用 `%APPDATA%\FreePress`。

### 11.2 主题落到哪里

| 环节 | 位置 | 行为 |
|---|---|---|
| 格式 → 主题 | `FdclDefaults.ThemeFor()` | `dcl`→Classic（兼容口径观感不变）；`odcl`/`odcl-binary`→共享主题；其它→当前皮肤 |
| 表单级主题 | `FdclFormHost.Show()` | 先定 `host.Theme`（表单自写 `theme` 属性 > 格式默认），窗口和内容共用同一实例 |
| 表底色 | `FdclUiBuilder.Build()` | 根容器铺主题 `Background`，控件不写色就是主题底色 |
| 控件/文字色 | `OdclArchiveReader` → `FdclUiBuilder.ApplyControlColors()` | 解析 `PropOLEColor`（OLE_COLOR `0x00BBGGRR`，BGR→RGB，`0xFFFFFFFF`/`0x8000000x` 视为未指定）；主题先刷、显式色最后落，避免被样式覆盖 |
| 可读性 | `FdclSharedTheme.ContrastText()` | 只给底色时按 WCAG 相对亮度在黑/白里取对比更高者（21:1 上限） |

字体仍固定 `MS Shell Dlg` / 10：`.odcl` 的坐标是按像素排的，套主题字号（如 13）会把绝对布局撑坏；
只取主题的颜色与圆角。

### 11.3 顺带修掉的深色主题视觉缺陷

主题样式表补了子部件，否则深色下会露白：

- `DataGridColumnHeader` / `GridViewColumnHeader`：列头默认是系统白底（深色主题下一条大白带），改为主题底色 + 主题文字色；
- `DataGridCell` / `DataGridRow`：单元格透明 → 行底色跟主题，选中态用强调色 + 白字；
- 按钮底色单独抽成 `ButtonFill`（token `#BF#`）：默认跟强调色，主题化 ODCL 用面底色 + 自动对比文字，避免整屏蓝块。

### 11.4 验证

```
(fdcl:selftest) 第 6 节
   explicit colors: bg#000->text#FFFFFF(21.0:1) bg#FFF+fg#CC0000->text#CC0000 + => OK
   theme styles: Button,ButtonSecondary,CheckBox,ComboBox,DataGrid,DataGridCell,
                 DataGridColumnHeader,DataGridRow,GridViewColumnHeader,ListBox,
                 ProgressBar,RadioButton,Slider,TabItem,TextBox -> OK
   theme by format: dcl->Classic fdcl->Light odcl->Shared:深色 -> OK
   odcl theme colors: bg=#1E1E1E fg=#FFFFFF button=#2A2A2E/#FFFFFF contrast(bg,fg)=16.7
```

5 个真实 odcl 的深色渲染：`InitForm`（12 控件）、`PowerCalcula`（36）、`HZQB`（24）、
`RYCalcula`（16）、`FilterConverter`（18，含 DataGrid 列头）全部统一深底白字，无白带残留。

诊断命令：`UiPreview.exe tree <file.odcl> [n]`（打印元素树、实际尺寸、位置、前景/背景色、是否挂样式）。

### 11.5 标题栏与滚动条（补充）

**标题栏**（`FdclTitleBar.cs`）：ODCL 表单是普通 `Window`，标题栏由系统画。现在：

- 先反射共享 `FreePress.Theme.ThemedTitleBar.Apply(window, caption, text, isDark)`——
  Win11 走 `DWMWA_CAPTION_COLOR`，老系统走它成熟的自绘 WindowChrome，全站观感一致；
- 反射不到就自己调 DWM：`DWMWA_USE_IMMERSIVE_DARK_MODE(20)` / `CAPTION_COLOR(35)` / `TEXT_COLOR(36)` / `BORDER_COLOR(34)`；
  句柄还没创建时挂到 `SourceInitialized` 上补设；
- 取色口径跟 `ThemeManager.GetTitleBarColor` 一致：**标题栏底 = 主题 BackgroundColor，文字 = 对比色，边框 = 主题边框色**
  （不用强调色，避免"内容深色 + 标题栏亮蓝"的割裂，深色主题下实测标题栏 #1E1E1E、文字 #FFFFFF）。

**滚动条**（`FdclTheme.ScrollBarXaml`）：11px 宽、槽透明、滑块圆角 4px，颜色取主题 `MutedForeground`
（深色 #7A7A7A），悬停更亮、拖动用强调色；水平/垂直由 `Orientation` 触发器切换尺寸与方向。

关键点：滚动条是**模板内部生成**的，`ApplyRecursive` 遍历时往往还不存在。因此除了逐个赋 `Style`，
还把样式注册成 `root.Resources[typeof(ScrollBar)]` 和 `window.Resources[typeof(ScrollBar)]` 的隐式样式，
这样 DataGrid/ListBox/TextBox/ComboBox 下拉里后创建的滚动条也自动套用。

### 11.6 一个必须记住的 ini 解析坑

`user\FreePress.ini` 是 **UTF-8 带 BOM**，且段头写法是带行内注释的：

```
[ThemeManager]   ;主题
SkinTheme=深色;界面主题: 深色 / 浅色
```

早期的解析用 `line.Trim('[',']')` 取段名，得到 `ThemeManager]   ;主题`，与实际段名不相等 →
永远读不到 `SkinTheme`，一路回落到默认"深色"。表现就是：**用户切成浅色，ODCL 表单仍是深色**。
现在改成：先按 `]` 截断段头，再按 `;` 截断注释，按 UTF-8 读，值也按 `;` 截断。
`(fdcl:selftest)` 会打印诊断行，一眼能看出取的是哪个根目录/主题：

```
theme source: root=D:\FreePress ini=yes name=深色 theme=yes
```

另外主题**名字以 ini 为准**，颜色优先读 `Theme\<名>.theme`：共享引擎的 ini 路径是按它自己程序集位置推的，
插件跑在别的进程时可能指错目录（引擎于是回落到内置默认色），文件解析反而更可靠；文件不存在才问引擎。

## 12. 2026-12-03 新增：图标 / 内嵌项目 / 事件补齐 / 全量别名

本节是第 11 节之后的能力扩展，细节与函数级清单见 **`ODCL-COMPAT-FUNCTIONS.md`**，
FDCL 用法见 **`FDCL-GUIDE.md`**。

1. **表单图标（属性 135 TitleBarIcon）**
   - `PropertyIds.h`：`TitleBarIcon = Icon = 135`，类型 `PropPicture`（7），值是项目图片表的 long id，`-1` = 无。
   - 兼容口径没有 `dcl-Form-SetIcon`，`OnApplyIcon` 只做 `FindPicture(id)->CloneIcon()->SetIcon`。
   - 兼容层：解析 `CProject::Serialize` 尾部图片表（`U32 数量 + (版本,id,类型,数据)`）。
     bitmap(1) 在 COleVariant 流里定位 `BM` 头按 `bfSize` 精确切片；icon(5) 用
     `CreateStreamOnHGlobal + ImageList_Read + ImageList_GetIcon` 还原；统一转 PNG。
   - `ToDocument` 把 PNG 落到 `%TEMP%\fdcl_icons\`，表单 `IconFile` 指向它，`FdclFormHost` 赋 `Window.Icon`。
   - 新增 LISP 入口 `fdcl-Form-SetIcon` / `fdcl:form-seticon`（给文件路径，运行期改图标）。

2. **内嵌项目数据（dcl-Project-Import / Export）**
   - 兼容口径机制是 base64（裸 `CArchiveEx` 流，与 dcl-Project-Export 的产物一致），
     **没有明文 odcl 文本入口**；明文只存在于旧版 `.odcl` 文件的 `"<产品名> Project"` v9 变体，
     兼容层只识别不解析。
   - 兼容层 `Project` 族 11 个动作全部实现：`Import / Export / SaveAs / GetPictures /
     GetPictureSize / SetPicture / ExportPicture / Load / Unload / GetForms / Dump`。
   - `OdclBinary.TryEncodeContainer` 反写 akz 容器（zlib + XOR 0x7E + Adler32 校验），
     实测 `decode → encode → 再解析` 往返通过（`projectio` 命令可复验）。

3. **事件补齐与检测**
   - 新增 Grid 的 `#OnSelChanged / #OnDblClicked / #OnButtonClicked`、表单 `#OnCancelClose`（通知语义）。
   - `UiPreview.exe events <dir>` 统计真实项目事件：5 个 odcl / 106 控件用到 11 种组合，
     其中 `OnClicked(39) / OnSelChanged(10) / OnInitialize(5) / OnClose(4) / OnButtonClicked(1)`
     全部有派发。
   - 缺口（右双击、拖放、树节点、Tab 切换、ListView 列点击、resize/scroll）已在功能文档列明。

4. **FDCL 全量别名**
   - `BuildFdclShims()` 为 530 个官方名各生成一个 `fdcl-Family-Action`，转发到同名 `dcl-*`，
     尾部 `nil` 自动裁剪（`apply`），因此 baseline 手写包装与 .NET 手写函数的参数校验全部保留。
   - `(fdcl:selftest)` 第 7 节新增 `fdcl-* aliases=530/530` 断言。

5. **自检扩展**：selftest 新增第 9 节（图片表/图标）、第 10 节（导入导出往返）、第 11 节（事件覆盖）。

## 13. 2026-12-11 新增：OpenDCL 版权声明与事件兼容扩展

1. **版权与许可**：新增 `LICENSES/OpenDCL.txt`，并在 `NOTICE.md` / `NOTICE.en.md` /
   `docs/THIRD-PARTY-NOTICES.md` 记录 OpenDCL Consortium 的
   `Copyright (C) 2009 OpenDCL Consortium` 与 GPL-2.0-or-later 许可。
   本仓库仍不包含 OpenDCL 源码、二进制、安装包、帮助正文或示例。
2. **事件扩展**：表单 Size/Move/鼠标/键盘/焦点，控件通用鼠标/右键/滚轮事件，
   Tab 切换、ListView 列点击、Tree 节点点击/展开/折叠、ComboBox 下拉、TextBox 回车、
   Slider 值变化全部接入；高频事件沿用 60ms 尾部去抖。
3. **命名规则**：表单级路径仍是 `c:<项目>/<表单>#On<Event>`，控件级是
   `c:<项目>/<表单>/<控件>#On<Event>`；IPC 侧按路径中斜杠数量判断表单级，
   不再只认 Close/Init 两个事件。
4. **动态 API**：`fdcl:ui-on` 的新事件名通过 `FdclFormHost.AttachEvent` 统一挂接，
   不再需要为每个事件单独写一套 WPF 接线。
5. **本轮补齐**：拖放 `DragnDropBegin/FromControl/FromOther/ToAutoCAD`、`SplitterMove`、
   `Paint`、`Timer`、`Scrolled`、`OptionsApply/OptionsCancel/OptionsOk` 均已接入；
   `dcl-Form-StartTimer` 支持进程内和独立宿主两种模式，`StopTimer` 可停止。
   拖放的 `ToAutoCAD` 是通知语义，实际图元写入由 LISP 处理；`OnCancelClose` 仍是
   通知语义，需要同步拦截时可使用 `FdclFormHost.CloseGuard` 注入关闭校验。
