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
| 函数名总表（884 个运行时名，覆盖官方 877 个 dcl-*） | `OdclFunctionTable.g.cs`，同时注册 `dcl-Xxx-Yyy` 与 `dcl_Xxx_Yyy` 两种拼写；34 个顶层全局函数见第 23 节 | 公开帮助文档函数索引 |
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

## 4. 覆盖度（官方 877 个函数名 = 557 函数族名字 + 320 个 Control 属性访问器）

`DclCompatApi` 按族分派的 850 个运行时名字（官方 877 个 dash 名大小写/别名归一后）现已**全部有实现分支，无 `Unsupported` 兜底**：
原 530 个函数族动作与 320 个 `Control-Get<Prop>` / `Control-Set<Prop>` 属性访问器均可用
（属性访问器见第 19 节，实现于 `DclCompatProps.cs`）。

- 基础 42 个（Project/Form/Control/ComboBox/ListBox/Grid 常用项 + 消息开关）继续保持参数校验后执行；
- 其余按族补齐：Grid/Tree/ListView 行列与单元格级 API、Form/Control 位置尺寸/Z 序/Tooltip、
  DwgList/BlockList/OptionList、PictureBox/Html/TextBox、Calendar/Month/ProgressBar/Animation/
  Hatch/TabStrip/Tab/FileExplorer/FileDlg、BinFile/ImageList/Project 导出导入；
- 本轮新落地：`Grid-GetCurSel`、`Grid-InsertString`、`Grid-Set/GetItemDropList`、
  `ListView-GetRowItems`、`DwgList-GetDir/GetType`、`Hatch-SetPattern/Clear`（保存图案/比例/角度并可回读）、
  `AxControl-*` / `AxObject-*` 全部 16 个（COM 晚绑定：`GetOleObject/GetAxObject` 按控件的 ProgID 创建，
  `Get/GetProperty/SetProperty/Put/Invoke/DoMethod/Close/Release` 走反射调用 IDispatch，句柄形如 `ax:N`）；
  `BlockView-*`(15) 与 `DwgPreview-*`(5) 在 CAD 宿主内用 `Database.ReadDwgFile` 读块表与内嵌缩略图
  （`ThumbnailBitmap` → WPF `BitmapSource`），宿主外降级为状态保存；`SlideView-*`(8) 记录路径与
  高亮/缩放状态。
- 图形预览类（BlockView/DwgPreview/SlideView/Hatch）在无法取得位图时按"状态完整 + 占位显示"工作，
  所有函数都返回可用结果而不是 `nil` 空实现；`(fdcl:selftest)` 第 7 节 `covered=850/850` 不变。
- **本轮新增（属性访问器）**：官方 161 个控件属性对应的 320 个 `Control-Get<Prop>/Control-Set<Prop>`
  已全部接入（含通用 `Control-GetProperty/Control-SetProperty`）。可由 WPF 控件真实读写的
  `Text/Caption/Value/Enabled/Visible/Left/Top/Width/Height/BackColor/ForeColor/FontSize/FontBold/FontItalic/ReadOnly/TextLimit/List/CurrentSelection/ToolTip/MinValue/MaxValue/…`
  直接作用到控件；纯设计期属性（`TabStyle/BorderStyle/ColumnCaptionList/ShowOK/…`）按官方返回类型
  存控件级状态袋可 Get/Set 往返。`DclCompatProps.cs` 提供后端，`BuildDclShims()` 给属性访问器套
  `fdcl:_g` 拆外层表，返回标量/`T`/`nil` 与原版一致。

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
   `dcl-Form-StartTimer` 支持进程内和独立宿主两种模式，传 0 可停止。
   拖放的 `ToAutoCAD` 是通知语义，实际图元写入由 LISP 处理；`OnCancelClose` 仍是
   通知语义，需要同步拦截时可使用 `FdclFormHost.CloseGuard` 注入关闭校验。

## 14. 2026-12-18 独立界面宿主补齐与事件细分

1. **ui-set 全属性**：`FdclFormHost.SetProperty` 统一实现 `value/text` `enabled` `visible`
   `focus` `background` `foreground/color` `fontsize/font_size` `tooltip` `title`；
   独立宿主进程 `HostIpc` 的 `set` 命令直接转发到该方法，`fdcl:ui-set` 去掉了
   「独立界面模式下暂不支持属性」的限制；控件 key 不存在或属性不支持时返回 `nil`
   并记录 `; fdcl:ui-set: 宿主不支持属性或控件不存在：...`。
2. **ui-progress 宿主模式**：新增 IPC 命令 `progress`（值夹紧 0–100 后写
   `ProgressBar.Value`），`fdcl:ui-progress` 在独立界面模式下实时生效。
3. **关闭事件语义**：
   - `FdclIpc.TranslateHandler` 把 `#OnCancelClose` 单独映射为 `cancelclose`，不再并入 `close`；
   - 表单关闭时仅当该表单确实挂了 `#OnClose` 回调才派发关闭通知，避免动态/数据表单
     把空的关闭事件推到错误账本；
   - `FdclFormHost.OnClosed` 修正 `_closed` 提前置位导致关闭事件丢失的问题，
     定时器、去抖事件、会话注册统一收口。
4. **全局小窗全部走宿主**：`fdcl:ui-toast` / `fdcl:ui-message` / `fdcl:ui-input` / `fdcl:ui-wait` /
   `fdcl:ui-wait-end` 在独立界面模式下由宿主进程显示（新增 IPC 命令 `toast` `message` `input`
   `wait` `waitend`）；`input`/`message` 为宿主机模态窗，请求超时放宽到 10 分钟，取消用
   协议标记 `\u0001cancel` 回传为 nil；`fdcl:ui-theme` 会把新主题同步推给所有已打开的宿主表单
   与进程内表单；宿主断开时自动退回进程内实现，功能不丢。
5. **自检**：`FdclSelfTest` 新增第 17 节（`SetProperty` 全属性回归）并提供 `RunHeadless()`
   供无 CAD 宿主的 `UiPreview.exe selftest` 调用（跳过依赖 `ResultBuffer` 的第 5 节，
   该节需在真实 CAD 中用 `FDCLTEST` 验证）；修复第 10 节判空变量写错、无样本 `.odcl`
   时抛 `ArgumentNullException` 的问题。

## 15. 2026-12-19 动态界面状态层（v2 扩展）

`fdcl:ui-*` 从「建窗/设属性」扩到状态与持久化，新增原语在独立宿主与进程内两种模式下都可用：

| 原语 | 语义 | 宿主 IPC |
| --- | --- | --- |
| `fdcl:ui-spec` | 声明式一次建多个控件：`(("类型" "键" x y w h [文本] ["k=v" ...]) ...)`，返回新增个数 | 无需（纯模型） |
| `fdcl:ui-snapshot` | 读整张表单/指定控件的值，返回关联表 `(("键" "值") ...)`，只含带值控件 | `snapshot` |
| `fdcl:ui-restore` | 一次性回填多控件值，返回生效个数 | `restore` |
| `fdcl:ui-batch` | 批量 `set` / `value` / `progress`，合并为一趟请求，返回生效条数 | `batch` |
| `fdcl:ui-values-save` / `ui-values-load` | 值快照落盘/读回：`%AppData%\FreePress\ui-state\<名称>.values.ini`，换行/反斜杠转义 | 复用 snapshot/restore |
| `fdcl:ui-layout-save` / `ui-layout-restore` | 窗口位置尺寸与最大化状态：`<名称>.layout.ini`，恢复时夹到虚拟屏幕可见范围 | `bounds`（get/set） |
| `fdcl:ui-file` | 系统打开/保存/选目录对话框，返回路径或 nil；超时放宽到 10 分钟（模态） | `file` |
| `fdcl:ui-clipboard` | 无参读剪贴板文本；带参写入并返回 T | 进程内直接调用 |

实现要点：
- IPC 负载用 `\u001f` 分隔字段、`\u001e` 分隔记录，经 `Request` 外层 Base64 包裹，值里含换行/制表符/中文都安全；
- `snapshot` 按模型布局顺序遍历 `Dialog.Children`，用 `FdclFormHost.IsValueControlType` 统一判定带值控件
  （补了 `RichTextBox` 的读写，`ReadValue`/`WriteValue` 两端一致）；
- 宿主返回后 CAD 侧模型同步写入 `Value`/属性，表单关闭后再次 `ui-values-save` 仍能拿到最新值；
- `FdclSelfTest.RunHeadless()` 新增第 18 节回归：快照（含富文本/换行/反斜杠）、回填、值文件往返、几何串解析。

## 16. 2026-12-19 与 CAD 互动的基础扩展（fdcl:cad-*）

在动态界面与 ODCL 兼容层之外，新增 33 个 CAD 互动原语，三端同一套 ObjectARX 托管 API 实现：

| 类别 | 原语 |
| --- | --- |
| 图档 / 系统变量 | `cad-info`（图名、路径、版本、当前层、实体数、范围）`cad-var` `cad-setvar` `cad-docs` `cad-switch` |
| 命令 / 视图 | `cad-command` `cad-lisp`（SendStringToExecute 排队）`cad-echo` `cad-regen` `cad-undo` `cad-zoom`（extents/all/window/scale/object/previous）`cad-save`（仅已有文件名） |
| 命令行提示 | `cad-getstring` `cad-getpoint` `cad-getreal` `cad-getint` `cad-pick`（取消返回 nil） |
| 选择集 | `cad-select`（`pick` 交互 / `all` 模型空间 / `pickfirst` 预选；类型过滤同时认类名与 DXF 名、支持通配）`cad-entities` |
| 实体 | `cad-entity`（类型/图层/颜色/线型/可见/范围 + 文本、块、直线、圆、曲线专属属性）`cad-entity-set`（layer/color/linetype/visible/text/position/height/rotation/radius/start/end/scale）`cad-entity-delete`（单句柄或句柄表）`cad-add-line` `cad-add-circle` `cad-add-text` `cad-insert` |
| 图层 / 块 | `cad-layers` `cad-layer-info` `cad-layer-create` `cad-layer-current` `cad-layer-set` `cad-layer-delete` `cad-blocks` |

实现要点：
- 全部原语无活动文档/参数非法时返回 `nil` 并写 `[fdcl:cad] ...` 到命令行，不抛异常；
- 读写都走独立事务并提交/回滚；`cad-entity-set` 不认识的属性返回 `nil` 不静默成功；
- `PlatformUsings.cs` 三平台补齐 `CadHandle / CadLayerTable / CadLayerTableRecord / CadLinetypeTable /
  CadBlockTable / CadBlockTableRecord / CadBlockReference / CadLine / CadCircle / CadDBText / CadMText /
  CadCurve / CadPoint3d / CadScale3d / CadColor / CadColorMethod` 及 Prompt/Editor 选项类型别名；
- `FdclLisp.cs` 新增 `ToNestedList`（嵌套表构造）与 `TryReal`（数字/数字串宽容读取）；
- `FdclSelfTest.RunHeadless()` 新增第 19 节：点坐标/颜色/类型通配解析与无文档安全退化；
- 文档：新增 `docs/FDCL-CAD-API.md`、`examples/fdcl-cad-demo.lsp`、`FDCL-GUIDE.md` 9.6 节。

## 17. 2026-12-20 CAD 互动基础扩展 v2（fdcl:cad-* 补齐到 66 个）

在上一轮 33 个 CAD 原语基础上再新增 33 个，三端仍同一套 ObjectARX 托管 API：

| 类别 | 原语 |
| --- | --- |
| 查询 / 空间选择 | `cad-find`（`type=` `layer=` `text=` `color=` `space=model\|paper\|all` `limit=`，条件间为「与」，类型/图层/文字支持逗号通配）`cad-select-window`（window/crossing）`cad-select-polygon` |
| 图元创建 | `cad-add-mtext` `cad-add-polyline` `cad-add-arc`（起止角自动跨 0° 展开）`cad-add-point` `cad-add-ellipse`（短长比 (0,1] + 旋转角） |
| 几何变换 | `cad-move` `cad-copy`（克隆 + 位移，返回新句柄）`cad-rotate` `cad-scale` `cad-mirror`（可删原对象）`cad-explode`（子图元追加回原属主，默认删原对象） |
| 块 / 属性 | `cad-block-info` `cad-block-create` `cad-block-delete` `cad-attribs` `cad-attrib-set` |
| 扩展数据 | `cad-xdata-set`（自动注册 RegApp；字符串 1000 / 整数 1070|1071 / 实数 1040 / T,nil 1071 / 2~3 数字表 1010）`cad-xdata-get`（`(应用名 类型码 "值")`）`cad-xdata-clear` |
| 符号表 / 布局 / 视图 / 文件 | `cad-linetypes` `cad-linetype-load` `cad-textstyles` `cad-dimstyles` `cad-layer-rename` `cad-layouts` `cad-layout`（无参读 CTAB / 带参切换）`cad-view` `cad-view-set` `cad-open` `cad-saveas` |

同时扩展：
- `cad-entity` 补充多段线（closed/vertices/length）、圆弧（center/radius/startangle/endangle/length）、
  点（position）、块属性（tag/text/position/height）、椭圆（center/ratio/majorradius）、MText（height/width）；
- `cad-entity-set` 新增 `closed`、`width`、`startangle`、`endangle`，`position` 支持点对象与圆弧圆心，
  `radius` 同时支持圆弧。

实现要点：
- `PlatformUsings.cs` 三平台新增 `CadPolyline / CadArc / CadEllipse / CadDBPoint / CadAttributeReference /
  CadRegAppTable(Record) / CadDBDictionary / CadLayout / CadViewTableRecord / CadDBObject(Collection) /
  CadSymbolTable(Record) / CadDwgVersion / CadDxfCode / CadPoint2d / CadVector3d / CadMatrix3d / CadPlane /
  CadPoint3dCollection / CadSelectionFilter / CadDocumentCollectionExtension` 等别名；
- `CadOpen` 通过 `DocumentCollectionExtension.Open` 静态调用（项目不做命名空间 using，避免与 WPF 撞名）；
- `FdclCadApi` 新增纯辅助 `MatchesList` / `TryParseKeyValue` / `IsProtectedBlockName` /
  `TryNormalizeArcAngles`，以及 `AppendClone`（克隆 + 可选变换追加回原属主）与 `CollectSpaceIds`；
- 所有新原语无文档/参数非法仍返回 `nil` 并写 `[fdcl:cad] ...`；
- `FdclSelfTest.RunHeadless()` 新增第 20 节：key=value 解析、多模式通配、块名保护、圆弧角度规范化
  （含 350°→10° 跨零与 NaN），以及 33 个新原语无文档调用的安全退化；
- 文档：`docs/FDCL-CAD-API.md` 扩为 13 节 66 个原语，新增 `examples/fdcl-cad-v2-demo.lsp`，同步 `FDCL-GUIDE.md` 9.6。

## 18. 2026-12-20 CAD 互动扩展 v3（fdcl:cad-* 66 → 81）+ 运行时性能优化

**CAD 原语 v3（15 个）**：

| 类别 | 原语 |
| --- | --- |
| 几何辅助（纯计算，不依赖文档） | `cad-geom-dist`（距离）`cad-geom-angle`（方向角 0–360°，度）`cad-geom-polar`（极坐标点 `"x,y,z"`）`cad-geom-mid`（中点） |
| 标注 | `cad-add-dimlinear`（旋转/线性标注）`cad-add-dimaligned`（对齐标注）`cad-add-dimradial`（半径标注）——均使用当前标注样式，返回新句柄 |
| 查询 / 批量修改 | `cad-entity-bounds`（`"minx,miny,maxx,maxy"`）`cad-replace-text`（模型空间 DBText/MText 子串替换，可按类型/图层过滤，返回替换数）`cad-set-layer`（句柄或句柄表批量改图层，返回改动数） |
| 块 / 外部参照 | `cad-block-rename` `cad-block-entities` `cad-xrefs`（`(块名 路径 叠加 已卸载)`）`cad-xref-attach`（`Database.AttachXref` + 块参照）`cad-xref-detach`（`Database.DetachXref`） |

- `PlatformUsings.cs` 三平台新增 `CadRotatedDimension / CadAlignedDimension / CadRadialDimension / CadExtents3d` 别名。
- 全部新原语无文档/参数非法返回 `nil` 并写 `[fdcl:cad] ...`；实现细节见 `docs/FDCL-CAD-API.md` 第 12 节。

**性能优化**：

- **IPC 去掉每请求一线程**：`FdclIpc.Request` 以前每次请求都 `new Thread` + `ManualResetEventSlim` 读一行回执；
  现在每张表单一个常驻读线程（`FdclIpc.StartReplyPump`），`ReqIo` 串行化请求、`ReqGate` 上 `Monitor.Wait` 带超时等待回执。
  读线程是**按需读**：请求方先写完一整行再唤醒它 `ReadLine`——net48 的命名管道流不支持「一个读挂起的同时另一个线程写」，
  常驻阻塞读会让第二条请求直接卡死在 `WriteLine`（自检第 22 节专门覆盖：连续 50 次、错误回执、并发两线程各 30 次、断管即返、释放后线程退出）。
  读线程退出/管道断了置 `ReplyDead`，之后请求立刻返回 `nil`，不再白等 1.8s 超时；`Dispose` 同步置 `StopPump` 唤醒读线程退出。
- **CAD 通配匹配去正则**：`WildcardMatch` 改为双指针回溯线性匹配（语义与旧正则版一致：`*`/`?` 不跨换行、整串匹配、大小写不敏感），
  `MatchesType`/`MatchesList` 的逗号拆分结果进 `PatternCache`（上限 512 条），大图选择/查找不再逐实体 `Regex.IsMatch`。
- **`FindLiveIpc` 缓存**：`fdcl:ui-toast/message/input/wait` 等全局小窗入口缓存上一个仍存活的宿主连接，免去每次遍历 `Forms` 哈希表。

**自检**：

- `FdclSelfTest.RunHeadless()` 新增第 21 节（通配语义边界、几何辅助数值、15 个新原语无文档安全退化）与第 22 节（IPC 常驻读线程行为）。
- `UiPreview.exe selftest`：21) OK、22) OK（echo/err/parallel/closed/stopped 全 True），17–20 与 530/530 保持通过。

**文档与示例**：`docs/FDCL-CAD-API.md` 扩为 14 节 81 个原语，新增 `examples/fdcl-cad-v3-demo.lsp`
（`FDCADV3` / `FDCADTEXT` / `FDCADXREF`），同步 `FDCL-GUIDE.md` 9.6 与 `examples/README.md` 3.7。

## 19. 2026-12-20 OpenDCL 320 个 Control 属性访问器补齐（完善度 877/877）

官方函数索引共 877 个 `dcl-*`，此前运行时表是 530 个函数族动作（其中 `DwgList-*` 等 27 个名字仅大小写/别名归一）。
本轮把剩余 **320 个控件属性访问器**（161 个属性，`Get` 160 + `Set` 160；缺 `ToolTip-Get` 与 `ToolTipTitleColor-Set`）全部补齐：

1. **函数名表**：`tools/opendcl-functions.tsv` 530 → 850 行，`OdclFunctionTable.g.cs` 相应 850 项；
   `(fdcl:selftest)` 第 7 节断言 `table=850/850`、`covered=850/850`、`fdcl-* aliases=858（≥850）`。
2. **后端**：新增 `FdclControlProps`（`DclCompatProps.cs`），`DclCompatApi.ControlApi` 的 `default` 分支交给
   `TryControlProperty` 处理 `Get<Prop>` / `Set<Prop>`（并支持 `GetProperty/SetProperty` 通用入口）。
   属性清单按官方 Get 返回类型登记（Bool 59 / Int 58 / Float 1 / String 16 / Color 4 / List 17 / Picture 4 / ImageList 1 / Property 1）。
3. **真实联动 vs 状态袋**：
   - 直接读写 WPF：`Text`/`Caption`、`Value`、`Enabled`、`Visible`、`Left`/`Top`/`Width`/`Height`、
     `BackColor`/`ForeColor`、`FontSize`/`FontBold`/`FontItalic`/`FontUnderline`/`FontStrikeout`/`Font`、
     `ReadOnly`、`IsTabStop`、`TextLimit`、`List`（ComboBox/ListBox 灌入 `host.SetItems`）、
     `CurrentSelection`、`MinValue`/`MaxValue`/`LargeChange`/`SmallChange`/`TickFrequency`、`ToolTip`/`ToolTipMainText`；
   - 其余设计期属性按声明类型存入控件级 `ConditionalWeakTable` 状态袋（控件释放自动回收），Get 返回同类型默认值/回读值；
   - 数值非法（如 `SetFontSize "abc"`）返回 `nil`，未知属性不吞错（仍走 `Unsupported` 记账）。
4. **标量返回**：官方属性 Get/Set 是标量返回值。`BuildDclShims()` 对 `Control-Get/Set<Prop>` 生成的
   `dcl-*` / `dcl_*` 包装改为 `(fdcl:_g '(lambda () (fdcl:dcl "Control-…" a1…a12)))`，AutoLISP 侧直接拿到
   字符串/整数/布尔/列表/T/nil；已有 5 个手写实现（`Control-GetText/GetValue/SetText/SetValue/SetBackColor`）不重复生成。
   垫片固定 12 参下尾部 nil 会被裁掉，因此 Set 的缺值按 nil 处理（布尔关/字符串空/数值解析失败返回 nil）。
5. **控件路径解析修正**：`DclCompatApi.Resolve` 先按完整控件路径 `"Proj/Form/Tile"` 解析，再退到
   `(formPath key)` 两参写法与裸 key；新增 `ArgStart` 统一计算首个值实参下标。修复了此前
   `(dcl-Grid-SetCellText "P1/Main/grd1" 0 1 "值")` 这类「单串完整路径 + 多实参」调用会把第二个参数当成控件 key/值下标错位的问题。
6. **自检**：`FdclSelfTest` 新增第 23 节（`known` 161 属性、Text/Enabled/Visible/Color/Font/ReadOnly/TextLimit/Left/ToolTip、
   CheckBox Value、ComboBox List、Button Caption、状态属性 TabStyle/MultiRow/HatchScale/ColumnCaptionList/Picture、
   非法值拒绝、生成的属性垫片形态与 5 个手写名不重复生成），`UiPreview.exe selftest` 全部 OK（仅缺失 `D:\FreePress\Theme` 的环境项仍按设计 FAILED）。

**验证**：`dotnet build FreeFdclRuntime.csproj -c Release -f net48` 与 `-f net8.0-windows` 双目标 0 错误，
已部署 `D:\FreePressIDE\FreePressIde.Fdcl.dll` 与 `D:\FreePressIDE\net8\FreePressIde.Fdcl.dll`；
`UiPreview.exe selftest`：7) `table=850/850 covered=850/850 aliases=858` OK，23) OK。

## 20. 2026-12-21 显示层统一：ODCL 兼容层 / FDCL / 独立宿主 / IDE 设计器共用一套实现

此前 OpenDCL 兼容层（`dcl-*`）、FDCL 扩展（`fdcl:*` / `fdcl-*`）在 CAD 里已经走同一套
`FdclFormHost + FdclUiBuilder`，但 IDE 侧仍保留 `src/Fdcl` 的独立副本（`FdclRenderer` 727 行、
`FdclRuntime` 644 行、`FdclTheme` 等），已经与运行时分叉（历史审计 7.1 P0）。本轮彻底统一：

1. **唯一显示层源码**：`FreeFdclRuntime/src/AutoCAD/FdclUiBuilder.cs` + `FdclFormHost.cs` +
   `FdclKeyBinding.cs` + `FdclTitleBar.cs` + `src/Fdcl/{FdclModel,FdclDefaults,FdclTheme,FdclSharedTheme,OdclConverter}.cs`
   + `src/Dcl/{DclModel,DclTileTypes}.cs`。CAD 运行时、`FreeFdclHost.exe`、IDE（`FreePressIDE.csproj`，
   带 `FDCL_HOST` 定义）都直接源码链接这同一份文件，改渲染只改一处。
2. **`FdclRenderer` 变为薄适配层**：保留公开 `Render` / `FdclRenderOptions` / `DesignerControlProperty` 签名，
   内部直接建一个无窗口 `FdclFormHost` 调 `FdclUiBuilder.Build`，再遍历逻辑树用 `FdclUiBuilder.OwnerOf`
   挂回“元素 → FdclControl”映射（IDE 设计器点选/拖动/命中测试继续用 `FdclRenderer.GetDesignerControl`）。
   `FdclUiBuilder` 新增 `OwnerOf(DocumentObject)` 共用这份 `ConditionalWeakTable` 映射。
3. **`FdclRuntime` 改为走 `FdclFormHost.BuildCore`**：IDE 的“预览运行”不再自建 `Window`、手绑控件值和事件；
   通过 `FdclSession.DispatchHook`（新增的进程内事件出口，CAD 正常运行时为 null 行为不变）把
   `c:Proj/Form/Key#OnClicked` 等回调还原成 `onAction(key, event)`；`GetTileValue/SetTileValue/SetTileEnabled/SetTileVisible/Close`
   全部直连当前 `FdclFormHost`。CAD 相关代码隔离到 `DispatchEventCad`（`NoInlining`），
   非 CAD 进程加载运行时装了也只会走钩子、不会去解析 `accoremgd`。
4. **IDE 删除重复副本**：删除 `src/Fdcl/{FdclModel,FdclDefaults,FdclTheme,FdclSharedTheme,OdclConverter,FdclRenderer,FdclRuntime}.cs`
   与 `src/Dcl/{DclModel,DclTileTypes}.cs`（改为链接 `FreeFdclRuntime` 同文件）；新增 `src/Fdcl/FdclHostSession.cs`
   作为 IDE 进程的 `FdclSession` 替身（日志 + `DispatchHook`）。
5. **边界说明**：`src/Dcl/DclRenderer.cs` 仍是经典 DCL 设计器的瓦片画布渲染器（设计期预览用，
   不属于 `dcl-*` / `fdcl:*` 运行时显示路径）；`dcl-Form-Show` / `fdcl:ui-*` 打开的窗口全部来自统一显示层。

**回归**：

- `dotnet build`：`FreeFdclRuntime`（net48 + net8.0-windows）、`FreeFdclHost`、`FreePressIDE`（net9.0-windows）均 0 错误。
- `UiPreview.exe selftest`：7) 850/850、17–23 节全 OK（仅缺 `D:/FreePress/Theme` 的环境项按设计 FAILED）。
- IDE `--fdclaudit`：`ALL PASSED (pass=23 fail=0)`（含命中测试 `根=OK 子控件命中=2/2`、56 类控件全部可渲染）。
- IDE `--fdcltest`：PASS；`--wiringaudit`：`WIRING AUDIT: OK 25 / FAIL 0`。
- 独立冒烟（net8 运行时 dll）：`FdclRuntime.Show` 模态窗口可见、按钮点击回调 `ok:click`、`SetTileValue/GetTileString` 往返正确、`Close("accept")` 返回 `accept`。

## 21. 2026-12-21 显示与 CAD 交互流畅性优化（不卡顿）

目标：窗口打开、主题套用、控件查找、按键/连续事件、CAD↔宿主事件与空闲泵全链路去掉可避免的重复工作与分配。

1. **Idle 事件泵（`FdclIpc.cs`）**：`Drain()` 先看 `Pending` 是否为空，空队列直接返回，不再每次 Idle 调 `CMDACTIVE`；
   非空时 25ms 缓存 `CMDACTIVE`，延后日志 2s 限频；另挂 `DocumentCreated` 与每文档 `CommandEnded/CommandCancelled/CommandFailed → OnCommandBoundary()`，
   命令一结束立即清缓存并排水，点击回调不再等到下一次 Idle；未注册事件不再逐条写日志（最多 64 条汇总）。
   `FdclIpcForm.IsAlive` 对 `Process.HasExited` 做 250ms 缓存；`Request` 去 `Stopwatch.StartNew()` 分配，改用 `Stopwatch.GetTimestamp()`。
2. **宿主→CAD 事件推送（`HostIpc.cs`）**：`WriterLoop` 用 `Monitor.Wait/ PulseAll` 替代 `Thread.Sleep(100)` 轮询；
   按代次（`_gen`）丢弃上一张表单的残留，512 条合批一次 `Write/Flush`；`FlushNow` 一次 UTF-8 写；
   `ResetForNextForm`/`ConnectEvents` 立即 `PulseAll` 唤醒写线程；代次校验在写管道前完成，写管道不持 `EvtGate`，关窗不被慢管道阻塞。
3. **主题与画刷缓存（`FdclTheme.cs` / `FdclSharedTheme.cs`）**：样式表按 17 个配色/尺寸字段拼 `StyleKey` 跨实例缓存（同套配色不再反复 `XamlReader.Parse` 17 个模板）；
   冻结 `SolidColorBrush`（512）与 `FontFamily`（64）缓存；`Apply` 使用局部 `visited` 避免共享主题并发套用竞态，
   仅对 `Visual/Visual3D` 查 `VisualTreeHelper` 并兜异常，修掉逻辑树里 `Run` 等非 Visual 抛异常导致整棵主题漏刷；
   共享主题 `Get()` 在 2s 缓存期内不探盘，键相同直接复用实例；`TryNamed` 有 5s 命名缓存。
4. **建窗去重复遍历（`FdclFormHost.cs` / `FdclUiApi.cs`）**：`ShowCore` 先对空窗套主题（只处理窗口自身，不碰 `Content`）再赋 `Content`，
   去掉对已套主题整树再跑一遍 `Apply + ReapplyExplicitColors`；`UiShow` 兜底路径不再额外 `FdclTheme.Current.Apply`（也避免覆盖表单指定主题）。
5. **模型/控件索引**：`FdclControl` 属性改为按 `Properties.Count` 自动重建的 O(1) 字典索引（直接往 `Properties` Add/Remove 的旧调用方无需改）；
   `FdclUiApi` / `FdclUiState` 按 `UiForm.ControlIndex` 字典查控件（`UiAdd`/`UiSpec` 失效重建），替代每次深搜控件树。
6. **输入交互**：`FdclFormHost.DebounceContinuousEvent` 按 `key|suffix` 复用 `DispatcherTimer`（60ms 尾去抖，不再每次事件 new/Stop/Start 计时器）；
   `IsContinuousSuffix` 改为不分配字符串比较；`FdclKeyBinding.Attach` 空绑定列表不挂隧道事件，`IsTextInputFocused()` 只在按键命中绑定后才调用。
7. **图片加载（`OdclPictures.cs` / `FreeFdclHost/HostSession.cs`）**：按完整路径 + 文件时间/长度缓存冻结的 `BitmapSource`（上限 128），
   `FdclUiBuilder` 的 `ImageButton`/`Image`/`ImageIcon` 统一走缓存，同一图片在列表/多窗体复用不再反复解码。
8. **验证**：`FreeFdclRuntime`（net48 + net8）、`FreeFdclHost`、`FreePressIDE` 编译 0 错误；
   `UiPreview.exe selftest` 7) `850/850`、17–23 节全 OK（仅缺 `D:\FreePress\Theme`、`FREEPRESS_FDCL_KEY` 的环境项按设计 FAILED）；
   IDE `--fdclaudit` `ALL PASSED (pass=23 fail=0)`、`--fdcltest` PASS、`--wiringaudit` `OK 25 / FAIL 0`；
   net8 冒烟 `SMOKE PASS`；微基准（net8 Release）：200 属性控件 20 万次 `Get` 31ms、共享主题 1 万次取用 16ms 且同实例、90 控件树 `Theme.Apply` 30 次 3ms。

## 22. 2026-12-21 异常隔离加固：FDCL 任何异常不影响 CAD

1. **LISP 原语全量外壳**：CAD 侧 237 个注册名（205 个方法）全部有最外层 try/catch；捕获后走 `FdclGuard.LispError(name, ex)`
   （返回 nil、写 `; error: name: message`、记 FDCL 日志与错误计数；仅自家程序集异常写崩溃文件）。涉及 `FdclCadApi` 81、
   `FdclDclApi` 33（双注册 65）、`FdclUiApi` 25、`FdclUiState` 10、`DclCompatApi.Call` 1、`FdclLispApi` 55（原有 `Guard`）。
2. **调度器兜底**：`FdclGuard.IsOurCode` 支持异常类型/栈帧/内层异常/AggregateException，程序集判定收窄为 `FreePress*`/`FreeFdcl*`/`FreeDebugger*`；
   新增 `GuardDispatcher` 幂等挂载，`Initialize` 挂主调度器、`BuildCore` 挂窗口实际线程调度器。
3. **后台线程**：`FdclIpcForm.RaiseValue/RaiseClosed` 逐个订阅者捕获；`ReadEvents` 含 `finally` 全包；Idle/命令结束泵 `SafeDrain`/`OnCommandBoundary` 捕获；
   `Request/Close/CloseAll/Start` 保护；`FdclSession.LogLoop` 与 `Log` 不外抛；`DispatchEvent(s)`、`UnloadProject` 保护。
4. **窗口/命令入口**：`RaiseEvent/DispatchEventNow/window.Closed/TimerTick`、键位激活、`BuildCore/ShowCore` 建窗全过程与初始值应用均捕获；
   `FDCL*` 命令全走 `FdclGuard.Run`。
5. **专项验证 8/8 PASS**：后台事件订阅者抛异常不外溢且后续订阅者照常执行；`IsOurCode` 识别自家帧/内层包装且不误伤外部程序集；
   界面回调抛自家异常时 WPF 调度器异常被拦下、消息循环继续（`intercept 0→1`）。其余回归同第 21 节全部通过。

## 23. 2026-12-25 官方 34 个顶层全局 `dcl-*` 函数 + `dcl-GetFocus` 焦点链路

对照官方帮助文档 Functions 索引逐条核对，此前缺的 34 个顶层全局函数（不属于任何表单/控件族）现已全部补齐，
运行时函数表由 850 项增至 884 项（530 函数族动作 + 320 属性访问器 + 34 全局函数；`dcl-*` 与 `dcl_*` 双拼）。

1. **新增 `FreeFdclRuntime\src\AutoCAD\FdclOdclGlobalApi.cs`**：33 个原生 `[LispFunction]`：
   `dcl-MessageBox`（ButtonStyle/IconStyle 按官方映射到 Win32 `MessageBoxW`，返回按钮码）、`dcl-GetVersion/GetVersionEx`（9.2 / "9.2.0.0"）、
   `dcl-GetScreenSize/GetMouseCoords/GetDwgMouseCoords`、`dcl-GetFocus`、`dcl-GetOLEColorValue`（ACI/逻辑色/RGB/三元组 → COLORREF）、
   `dcl-XPixelsToTwips/XTwipsToPixels/YPixelsToTwips/YTwipsToPixels`（按 `LOGPIXELSX/Y` 换算）、
   `dcl-DirFiles/SelectFiles/SelectFolder/SelectLineType/SelectLineWeight`、`dcl-SendString/SetCmdBarFocus/ForceDwgRedraw`、
   `dcl-DelayedInvoke`（Idle 队列 + `CMDACTIVE` 保护 + 函数名白名单）、`dcl-UpdateVarNames`、
   `dcl-GetBlockSize/AttachXref/InsertBlock`（块/参照读写走 `Database` + 事务）、
   `dcl-GetProjects/GetHardDriveSize/ActivateEmail/NavigateToURL/RegisterActiveXCtrl/SetAutoUpdateCheck/UpdateCheck`。
   每个入口经 `Guard` 捕获异常交 `FdclGuard.LispError`（不牵连 CAD）；参数读取用独立 `OdclArgs`（不依赖 `ArgReader`）。
2. **`dcl-Invoke` 放 LISP 垫片**（`Fdcl.bootstrap.lsp`）：托管侧取不到「同步求值一个 LISP 符号」的返回值；
   垫片用 `read` 成符号 → `atoms-family` 探测存在（未定义直接返回 nil，避免拦不住的 `no function definition`）→ `vl-catch-all-apply` 无参调用，
   同时定义 `dcl_Invoke`；`BootstrapDclNames()` 自动收集并生成 `fdcl-Invoke` 别名。
3. **`dcl-GetFocus` 的焦点上报链路**：`FdclFormHost.HookFormEvents` 给窗口挂 `UIElement.GotKeyboardFocusEvent`（`handledEventsToo=true`，
   ComboBox 内嵌编辑框也能冒到外层），`ReportFocus/FocusKeyOf` 沿视觉树/逻辑树向上找 `Tiles` 里的控件 key（同 key 去重）；
   - 独立宿主：`HostSession.FdclSession.SetFocus` → `HostIpc.SendFocus` 发 `F\t表单\t控件`（不回调 LISP，不进事件队列）；
   - CAD 侧：`FdclIpc.ReadEvents` 处理 `F` 行写入 `FdclSession.SetFocus`，`D` 行（关闭）清焦点；`RemoveForm/CloseAll` 也清；
   - `dcl-GetFocus` 再用 `FindForm` 判活后返回 `(项目 表单 控件)`。
4. **表与自检**：`tools/opendcl-functions.tsv` 850 → 884 行，`OdclFunctionTable.g.cs` 同步重建（`Count=884`）；
   `src/Core/Data/OpenDclFunctions.tsv` 追加 34×2 行（`dcl-X` / `dcl_X`，分类「DCL · 全局函数」，含中英文描述/参数/示例/返回）；
   `FdclSelfTest` 第 7 节 `Expected 850 → 884`，新增第 24 节「odcl global functions」：校验 34 个名字在表且在册（原生或垫片）、
   版本号 9.2/9.2.0.0、`100px → 1500 twips → 100px` 往返、OLE 颜色（ACI 1 → `0x000000FF`、`(10 20 30)` → `10|20<<8|30<<16`）、
   焦点记录置位/异表单不清/清空。
5. **验证**：`FreeFdclRuntime`（net48 + net8）0 错误；`FreeFdclHost` 0 错误（仅原 WFAC010 提示）；浩辰平台工程 0 错误；
   `UiPreview.exe selftest` 7) `table=884/884 covered=884/884 aliases=891` OK、24) `table=34/34 registered=34/34` OK
   （6 节 `theme by format` 与 14 节运行时加密 FDCL 仍为缺环境项的老状态）。
   产物已部署：`D:\FreePressIDE\FreePressIde.Fdcl.dll`（net48）、`D:\FreePressIDE\net8\FreePressIde.Fdcl.dll`、
   `D:\FreePressIDE\cad\gstarcad\FreePressIde.Fdcl.dll`、`D:\FreePressIDE\FreeFdclHost.{exe,dll}`。
   中望平台工程在本机未安装 ZWCAD 时回退的 `packages\zwcad.netapi.20.20.0` 缺 `DocumentCollectionExtension`（历史遗留，非本次改动）。
   **顺带修掉一个构建竞态**：`FreeFdclRuntime.csproj` 关掉了 `AppendTargetFrameworkToOutputPath` 后，net48 与 net8 两个目标共用 `obj\Release\`，
   并行编译时会互相覆盖 `FreePressIde.Fdcl.dll`，偶发让 `D:\FreePressIDE\FreePressIde.Fdcl.dll` 变成 net8 版（UiPreview 随即 `FileNotFoundException`，
   并被 MSBuild 写进错误的 `System.Windows.Forms 8.0` 绑定重定向）。现已在工程里按目标框架拆分 `IntermediateOutputPath`
   （`obj\$(Configuration)\$(TargetFramework)\`），清掉旧 `obj` 与旧 `UiPreview.exe.config` 重建后，net48 产物引用 `mscorlib 4.0 /
   System.Windows.Forms 4.0`、net8 产物无 `mscorlib`，两者互不干扰。
6. **未做的取舍**：`dcl-UpdateCheck` 如实返回 `nil`（FDCL 无在线更新通道）；`dcl-SelectLineType/SelectLineWeight` 用进程内 WinForms 选择框
   （与既有 `FdclUiState.PickFileInProcess` 同级），未走独立宿主进程；`dcl-GetDwgMouseCoords` 客户端坐标口径按 ADN 惯例用 `doc.Window.Handle`，待真机复核。
