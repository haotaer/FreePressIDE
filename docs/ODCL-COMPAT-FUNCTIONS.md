# ODCL 兼容层功能说明（全量）

本文件是 `FreePressIde.Fdcl.dll` 中 **ODCL 兼容层**的功能总账：覆盖哪些函数、哪些控件类型、
属性与事件怎么解析、项目与图片怎么读写、哪些地方与兼容目标不一致。

> **独立实现声明**
> 兼容层为 FreePress 独立实现：接口清单按公开帮助文档的函数索引整理，二进制容器结构由
> 真实工程文件样本逆向比对得出，不包含任何第三方源码，也不在分发物中携带第三方源码副本。
> 与 OpenDCL 项目及其维护组织无隶属关系，未获其授权、认可或背书；第三方名称仅用于
> 说明兼容范围（指名性使用），相关权利归其各自所有者。

- 功能口径依据：公开帮助文档的「函数 / 控件 / 事件 / 属性」章节 + 真实 `.odcl` 样本的行为验证
- 运行时工程：`FreeFdclRuntime\FreeFdclRuntime.csproj`（net48 / net8.0-windows / 中望 / 浩辰）
- 历史主题说明见 `OPENDCL-COMPAT.md`（参数报错、错误文案、主题）；本文关注**能力面**

---

## 1. 总览

| 项目 | 数量 | 说明 |
| --- | --- | --- |
| 官方函数名 | 877 | 运行时表 884 项（含 320 个 `Control-Get/Set<Prop>` 属性访问器 + 34 个顶层全局函数）；注册 `dcl-Family-Action` 与下划线别名 `dcl_Family_Action` |
| 函数族 | 11 主族 + 15 小族 | 见第 3 节 |
| 控件类型 | 36 | `Common/ControlTypes.h` 的 1~36，映射见第 4 节 |
| 控件事件 | 13 类已派发 | 见第 6 节 |
| 回归样本 | 5 个 odcl / 106 控件 | `D:\FreePress\ODCL\*.odcl`，解析 0 失败 |
| 控件属性访问器 | 161 属性 / 320 访问器 | `Control-Get<Prop>` / `Control-Set<Prop>`，见第 3.1 节 |
| FDCL 别名 | 891 | 每个 `dcl-*` 都有 `fdcl-*` 版本（884 运行时名 + 额外手写名） |

调用链三层，任何一层出问题都能从另外两层看出来：

```
LISP  (dcl-Form-Show / fdcl-Form-Show / fdcl:form-show)
  ↓  垫片 %APPDATA%\FreePress\Fdcl.bootstrap.lsp（自动生成，勿手改）
(fdcl:dcl "Form-Show" a1 … a16)          ← 唯一的 .NET 入口，变参
  ↓
DclCompatApi.Call()  按 "族-动作" 分派 → XxxApi(action, args)
  ↓
FdclSession / FdclUiBuilder / OdclArchiveReader / OdclPictures（真正干活）
```

---

## 2. 函数族统计（官方 557 个函数族名字 + 320 个属性访问器 = 877 个 dcl-*）

| 族 | 数量 | 族 | 数量 | 族 | 数量 |
| --- | --- | --- | --- | --- | --- |
| Grid | 66 | ListBox | 32 | Calendar / Month | 11 / 11 |
| Tree | 43 | ComboBox | 30 | Project | 11 |
| ListView | 40 | Form | 27 | FileExplorer / FileDlg | 9 / 9 |
| Control | 24 | DwgList | 24 | SlideView | 8 |
| ImageComboBox | 24 | OptionList | 19 | AxObject / AxControl | 8 / 8 |
| PictureBox | 18 | Html | 16 | TabStrip / Tab | 7 / 7 |
| BlockView | 15 | TextBox | 14 | DwgPreview / BinFile / Animation / Animate | 5 / 5 / 5 / 5 |
| BlockList | 12 | ImageList | 3 | ProgressBar / Hatch / ConfigTab | 2 / 2 / 2 |
| 单函数 | 6 | `FlushGraphicButtons`、`GetOlePictureFromId`、`GetOlePictureFromFile`、`OpenBin`、`CloseBin`、`CheckBin`、`ReadBin`、`WriteBin` | | | |

---

## 3. 每族已实现动作

下面是从 `DclCompatApi` 直接读出来的真实实现清单。**表里没有的动作名，调用时返回 `nil`
并记进 `UnsupportedNames`（`(fdcl:selftest)` 会打印条数）**。

| 族 | 已实现动作 |
| --- | --- |
| Form（27） | show, close, closeall, hide, isactive, isvisible, isfloating, enable, isenabled, settitlebartext, gettitlebartext, center, setpos, getrectangle, resize, setminmaxsizes, setdialogminmaxsizes, getcontrolarea, getcontrols, getuuid, gethwnd, setfocus, recalclayout, starttimer, isapplyenabled, setapplyenabled, dump |
| Control（24） | getname, getcontroltype, gethwnd, getpos, getcurpos, setpos, setfocus, redraw, forceupdatenow, showtooltip, taborder, zorder, get/setAlternateColor, get/setUrlAddress, get/setEditLabel, get/setLimitText, get/setSingleExpanded, getproperties, dump |
| ComboBox（34） | addstring, insertstring, deletestring, deleteitem, clear, clearedit, addlist, addpath, dir, addcolor, findcolor, findlineweight, findstring, findstringexact, selectstring, getcount, getcursel, setcursel, getlbtext, getitemtext, gettext, gettbtext, getebtext, get/setitemdata, get/settopindex, get/setdroppedwidth, get/seteditsel, getdir, getitem, setitem |
| ListBox（51） | addstring/additem, insertstring/insertitem, delete*, clear, addlist, dir, find*, selectstring, getcount, get/setcursel, get/setfocusindex, getitemtext/getlbtext/gettext, isitemselected, selectitem, getselcount, getselecteditems, getselectednths, selitemrange, get/setanchorindex, get/settopindex, get/setitemdata, hitpointtest, getsel/setsel, addbutton, deletebutton, insertbutton, getbuttoncaption, setbuttonenabled, setbuttontooltip, setttttitle, setenabled, arrange, reset, sorttextitems, sortnumericitems, loaddwg, getfilename |
| TextBox（17） | getline, getlinecount, getlinelength, getfirstvisibleline, get/setfilter, isedited, ismodified, getmodify, getsel/setsel, replacesel, linescroll, settabstops, undo |
| Grid（64） | addrow/addstring, insertrow, deleterow, addcolumns, insertcolumn, deletecolumn, clear, getrowcount, getcolumncount, set/getCellText, set/getColumnCaption, set/getColumnWidth, set/getCellCheckState, set/getCellStyle, set/getCellDropList, set/getCellImages, set/getCurCell, sort*, startcelledit, cancelcelledit, filllist, calccolumnwidth, hitpointtest, get/setRowData, getColumnCells, set/getColumnImage, set/getItemData, set/getItemImage, set/getItemText |
| Tree（45） | addchild, addparent, addsibling, insertafter, deleteitem, clear, getcount, countitems, getvisiblecount, getrootitem, getfirstvisibleitem, getfirstchilditem, getparentitem/getparent, getnext/prevSiblingItem, getnext/prevVisibleItem, getselecteditem, selectitem, selectsetfirstvisible, ensurevisible, expanditem, isitemexpanded, itemhaschildren, set/getItemText, set/getItemLabel, getitemkey, getitemhandle, get/setitemdata, set/getitemimages, get/setexpandedimage, sortchildren, startlabelededit, canceleditlabel |
| ListView（40） | addcolumns, additem/addstring, insertitem, deleteitem/deleteitems, clear, deletecolumn(s), getcount, get/setcursel, getselcount, getselecteditems, getselectednths, set/getItemText, getcolumnitems, getcolumncount, set/getColumnWidth, sort*, arrange, filllist, startlabelededit, canceleditlabel, calccolumnwidth, hitpointtest, set/getItemData, set/getItemImage, set/getColumnImage |
| Tab（8） | getcursel, setcursel, getrowcount, settabtext, settabcaption, hidetab, showtab, getcontrolarea |
| ProgressBar（2） | setpos, reset |
| Calendar / Month（12） | getcursel, gettoday, setcursel, setrange, getrangestart/end, getselrange*, getmonthrange* |
| PictureBox（18） | loadpicturefile, refresh, storeimage, clear, gettextextent, drawarc, drawcircle, drawedge, drawfocusrect, drawhatchrect, drawline, drawpoint, drawrect, drawsolidrect, drawtext, drawwrappedtext, paintpicture, drawfillrect |
| ImageList（3） | getcount, setat, getsize |
| ConfigTab（2） | isapplyenabled, setapplyenabled |
| Animation（5） | load, play, stop, seek, close |
| Html（17） | navigate, goback, goforward, gohome, gosearch, refresh, stop, getbusy, getlocationurl, getlocationname, getfullname, gethtmldocument, get/setoffline, replacetext, updatehtmlcode |
| FileDlg / FileExplorer（16） | getfilename, getfiletitle, getfileext, getfoldername, getpathname, getfolderpath, getselectioncount, getfilenamelist, setokbuttontext, getselcount, open, close, check, isinbin, read, write |
| Project（11） | **load, unload, getforms, getpictures, getpicturesize, setpicture, exportpicture, export, import, saveas, dump（全部实现）** |

`BinFile / OpenBin / CloseBin / CheckBin / ReadBin / WriteBin` 由 `BinApi` 处理（二进制文件句柄表），
`FlushGraphicButtons` 直接返回 `T`，`GetOlePictureFromId / GetOlePictureFromFile` 走图片字段（AxObject 相关）。

### 3.1 Control 属性访问器（320 个，2026-12-20 补齐）

官方 161 个控件属性各有一对 `dcl-Control-Get<Prop>` / `dcl-Control-Set<Prop>`
（`Get` 160 + `Set` 160；`ToolTip` 只有 Set、`ToolTipTitleColor` 只有 Get），另有通用入口
`dcl-Control-GetProperty` / `dcl-Control-SetProperty`。实现位置：`FreeFdclRuntime/src/AutoCAD/DclCompatProps.cs`
（`FdclControlProps`），`DclCompatApi.ControlApi` 的 `default` 分支交给 `TryControlProperty`。

- **直接联动 WPF 控件**：`Text/Caption`、`Value`、`Enabled`、`Visible`、`Left/Top/Width/Height`、
  `BackColor/ForeColor`、`FontSize/FontBold/FontItalic/FontUnderline/FontStrikeout/Font`、`ReadOnly`、
  `IsTabStop`、`TextLimit`、`List`（ComboBox/ListBox）、`CurrentSelection`、`MinValue/MaxValue/LargeChange/SmallChange/TickFrequency`、`ToolTip/ToolTipMainText`。
- **控件级状态袋**：纯设计期属性（`TabStyle`、`BorderStyle`、`ColumnCaptionList`、`ShowOK`…）按官方
  Get 返回类型（Bool 59 / Int 58 / Float 1 / String 16 / Color 4 / List 17 / Picture 4 / ImageList 1 / Property 1）
  存在 `ConditionalWeakTable<FrameworkElement, Dictionary<string,object>>`，Get/Set 同类型往返，控件释放自动回收。
- **返回值**：`BuildDclShims()` 给属性访问器生成的 `dcl-*` 包装套 `fdcl:_g`，AutoLISP 侧直接得到标量
  （字符串/整数/实数/列表/T/nil），与 `(strcat (dcl-Control-GetBackColor …) …)` 这类老代码一致。
- **已有手写名不重复**：`Control-GetText/GetValue`（垫片手写）、`Control-SetText/SetValue/SetBackColor`（.NET 手写）
  继续由原实现负责，生成器自动跳过。
- **路径解析**：`Resolve` 先按完整控件路径 `"Proj/Form/Tile"` 解析，再退到两参 `(form key)` 与裸 key；
  `ArgStart` 统一算值实参下标，使「单串完整路径 + 多实参」的调用（如 `dcl-Grid-SetCellText`、`dcl-Control-SetProperty`）参数不再错位。

### FDCL 别名层

`BuildDclShims()` 生成 **816 个** `dcl-*` 通用包装（884 个运行时名减去 68 个已有 .NET/垫片手写实现，其中 33 个全局函数是原生 `[LispFunction]`、`dcl-Invoke` 是 LISP 垫片）；
属性访问器包装经 `fdcl:_g` 拆成标量。再生成 **891 个** `fdcl-*` 别名（884 运行时名 + 额外手写名，如 `Control-SetText`）：

```lisp
(defun fdcl-Form-Show (a1 … a12 / _fdclArgs)
  (setq _fdclArgs (list a1 … a12))
  (while (and _fdclArgs (null (last _fdclArgs)))
    (setq _fdclArgs (reverse (cdr (reverse _fdclArgs)))))   ; 裁掉尾部 nil
  (apply 'dcl-Form-Show _fdclArgs))                          ; 转发到同名 dcl-*
```

- 转发目标是**同名 `dcl-*`**，所以 baseline 的 26 个手写包装和 29 个 .NET 手写函数
  （`dcl-Control-GetText` 之类）都保持一致，不会绕过去调到空实现；
- 尾部 `nil` 自动裁掉，参数个数与目标一致（中间显式 `nil` 保留），不会触发「参数太多」；
- 老代码 `dcl-*` 不动，新代码可以逐步换 `fdcl-*`，两者行为等价。

需要 FDCL 专有扩展时，用属性（第 5 节）和 `fdcl:ui-*` 原语（见 `FDCL-GUIDE.md`）。

---

## 4. ODCL 控件类型映射（36 种）

| id | 目标类型 | 兼容层渲染 | id | 目标类型 | 兼容层渲染 |
| --- | --- | --- | --- | --- | --- |
| 1 | Form | Dialog | 19 | SpinButton | NumericBox |
| 2 | Label | Label | 20 | Hyperlink | Hyperlink |
| 3 | TextButton | Button | 21 | AngleSlider | Slider |
| 4 | GraphicButton | ImageButton | 22 | BlockView | Image |
| 5 | Frame | GroupBox | 23 | SlideView | Image |
| 6 | TextBox | TextBox | 24 | Html | WebBrowser |
| 7 | CheckBox | CheckBox | 25 | DwgPreview | Image |
| 8 | OptionButton | RadioButton | 26 | ListView | ListView |
| 9 | ComboBox | ComboBox | 27 | BlockList | ListBox |
| 10 | ListBox | ListBox | 28 | OptionList | ListBox |
| 11 | ScrollBar | ScrollBar（真实滚动条） | 29 | ActiveX | Label（占位） |
| 12 | Slider | Slider | 30 | DwgList | ListBox |
| 13 | PictureBox | Image | 31 | Animation | Image |
| 14 | TabStrip | TabControl | 32 | ImageComboBox | ComboBox |
| 15 | Calendar | Calendar | 33 | Grid | DataGrid |
| 16 | Tree | TreeView | 34 | Splitter | Separator |
| 17 | Rectangle | Separator | 35 | Hatch | Image |
| 18 | ProgressBar | ProgressBar | 36 | FileExplorer | FilePicker |

说明：
- ScrollBar(11) 已是真实滚动条控件（横向/纵向、值域、SmallChange/LargeChange/ViewportSize、Scroll 事件）；12/21 仍映射 Slider；17/34 只作分隔线；
- ActiveX(29) 只给占位，`dcl-AxControl-*` 系列返回 `nil`；
- DwgPreview(25)/BlockView(22)/SlideView(23)/Hatch(35) 只显示项目图片表里的位图，不做 DWG 实时预览。

---

## 5. 属性解析

### 5.1 读取方式

`.odcl` 里每个控件是一串 `CPropertyObject`：`版本 + id + 类型 + flags + hidden + 值`。
`OdclArchiveReader` 属性取值（`StreamParser.ValueOf`）支持的类型：

| type | 名称 | 值 | 用途 |
| --- | --- | --- | --- |
| 1 | PropLong | i32 | 宽高、图片 id（含 135） |
| 2 | PropString | CString | 标题、文字、列表串 |
| 3 | PropDouble | f64 | 尺寸的小数形式 |
| 4 | PropBool | i32 | 可见/启用/可调整 |
| 5 | PropEnum | i32 | 对齐、样式 |
| 6 | PropEvent | CString | 事件回调名 `c:Proj/Form#OnClicked` |
| 7 | PropPicture | i32 | **项目图片表 id**（135 TitleBarIcon 用它） |
| 9 | PropImageList | i16 | 图像列表索引 |
| 10 | PropOLEColor | u32 | `0x00BBGGRR`，`0xFFFFFFFF`/≥0x80000000 视为未指定 |
| 11 / 12 | 字符串/整型数组 | 计数 + 元素 | 列表、列宽 |
| 19 / 20 | 二维数组 | 行×列 | Grid 数据 |

### 5.2 常用属性 id

| id | 名称 | 代码常量 | 说明 |
| --- | --- | --- | --- |
| 1 | Name | `PName` | 控件 key（事件路径的一段） |
| 6 | Caption | `PCaption` | 表单标题/按钮文字 |
| 18 / 21 / 37 / 40 | Height / Left / Top / Width | `PHeight/PLeft/PTop/PWidth` | 绝对布局 |
| 22 | List | `PList` | 列表项（`\n` 分隔） |
| 33 / 38 | Text / Value | `PText/PValue` | 编辑框内容、初值 |
| 112 / 186 | FontColor / ForegroundColor | `PFontColor/PForegroundColor` | 文字色 |
| 127 | BackgroundColor | `PBackgroundColor` | 控件底色 |
| 233 | AlternatingColor | `PAlternatingColor` | 表格隔行色 |
| **135** | **TitleBarIcon / Icon** | `PTitleBarIcon` | **表单标题栏图标，值是项目图片表 id，-1 = 无** |
| 118 / 119 / 156 | FormEventClose / Initialize / CancelClose | — | 表单级事件 |

颜色规则（`FdclUiBuilder.ApplyControlColors`）：

1. `.odcl` 没写颜色 → 用运行时共享主题（`user\FreePress.ini` 的 `[ThemeManager] SkinTheme` + `Theme\*.theme`）；
2. 写了控件色/文字色 → 用文件里的颜色（分组框不往下串色）；
3. 只写底色 → 文字色按 WCAG 相对亮度自动取黑/白（实测黑底→白字 21:1）。

---

## 6. 事件体系

### 6.1 命名与派发

事件命名规则：

```
c:<项目key>/<表单名>[/<控件key>]#On<事件名>
例：c:PowerCalcula/Power#OnInitialize    c:PowerCalcula/Power/btnOK#OnClicked
```

兼容层 `FdclFormHost.RaiseEvent(key, "#OnClicked")` 拼的正是这个串，然后
`FdclSession.DispatchEvent(handler, formPath, closeReason)` 用 `SendStringToExecute`
执行 `(fdcl:_ev "c:…")` / `(fdcl:_evbtn …)`，LISP 侧直接写：

```lisp
(defun c:PowerCalcula/Power#OnInitialize (/) ...)
(defun c:PowerCalcula/Power/btnOK#OnClicked (/) ...)
```

### 6.2 已派发事件（真实实现）

| 控件 | 事件 | 触发时机 |
| --- | --- | --- |
| 表单 | `#OnInitialize` | 窗口显示后（`SuppressEvents` 关闭后） |
| 表单 | `#OnClose` | 窗口已关闭（`closeReason` 可为 CLOSE/取消） |
| 表单 | `#OnCancelClose` | 关闭前通知（**只通知，不能取消关闭**，异步派发） |
| 表单 | `#OnSize` / `#OnMove` | 窗口尺寸/位置变化（约 60ms 尾部去抖） |
| 表单 | `#OnMouseMove` / `#OnMouseDown` / `#OnMouseUp` / `#OnMouseWheel` | 表单区域鼠标事件（Move 去抖） |
| 表单 | `#OnMouseEntered` / `#OnMouseMovedOff` | 鼠标进入/离开表单 |
| 表单 | `#OnMouseDblClick` / `#OnRightClick` / `#OnRightDblClick` | 左双击/右键/右双击 |
| 表单 | `#OnKeyDown` / `#OnKeyUp` / `#OnSetFocus` / `#OnKillFocus` | 键盘与激活状态 |
| TextButton / GraphicButton | `#OnClicked` | 单击（key 为 accept/ok/cancel/close 时带 CLOSE） |
| CheckBox / OptionButton | `#OnClicked` | 单击（先同步 Value） |
| ComboBox | `#OnSelChanged` / `#OnDropDown` | 选中项变化 / 展开下拉 |
| ListBox | `#OnSelChanged` / `#OnDblClicked` | 选中项变化 / 双击 |
| ListView | `#OnSelChanged` / `#OnDblClicked` / `#OnColumnClick` | 选中 / 双击 / 列头点击 |
| TreeView | `#OnSelChanged` / `#OnDblClicked` / `#OnNodeClicked` / `#OnItemExpanded` / `#OnItemCollapsed` | 选中 / 双击 / 点击节点 / 展开 / 折叠 |
| TextBox | `#OnEditChanged` / `#OnReturnPressed` | 内容变化（60ms 去抖）/ 回车 |
| Slider | `#OnChanged` / `#OnScroll` | 值变化（60ms 去抖）/ 左键抬起 |
| Grid | `#OnSelChanged` / `#OnDblClicked` / `#OnButtonClicked` | 选中变化 / 双击 / 单元格按钮 |
| 通用控件 | `#OnMouseEntered` / `#OnMouseMovedOff` / `#OnMouseMove` / `#OnMouseDown` / `#OnMouseUp` / `#OnMouseWheel` / `#OnRightClick` / `#OnRightDblClick` / `#OnMouseDblClick` / `#OnKeyDown` / `#OnKeyUp` / `#OnSetFocus` / `#OnKillFocus` | 所有控件通用；Move 去抖 |

### 6.3 已补齐与语义边界

已补齐：表单 Size/Move/鼠标/键盘/焦点、Tab 切换、ListView 列点击、Tree 节点点击与展开/折叠、
控件通用鼠标/右键/滚轮事件，以及：

- 拖放系列（`DragnDropBegin/AllowBegin/AllowDrop/FromControl/FromOther/ToAutoCAD`）：
  通过 `DragnDropAllowBegin` / `DragnDropAllowDrop` 控制是否启动、是否接收；
  `ToAutoCAD` 发出通知，真正写图元由 LISP 处理。
- `SplitterMove`：ODCL type 34 建为可拖动 `Thumb`，拖动时调整前一个兄弟区域高度，结束派发。
- `Scrolled`：表单和控件的 `ScrollChanged` 均派发，高频滚动走 60ms 尾部去抖。
- `Paint`：在首次呈现和尺寸变化时派发通知，LISP 收到后可调用 `redraw` 更新内容，
  实际绘制仍由 WPF 完成。
- `Timer` 回调：`dcl-Form-StartTimer` 支持进程内和独立宿主，触发 `#OnTimer` 后自动停止；
  再次调用可做周期任务，传 0 可提前停止。
- `OptionsApply/OptionsCancel/OptionsOk`：属性页系统按钮点击时派发表单级事件；
  `Form-IsApplyEnabled/SetApplyEnabled` 与 `ConfigTab` 共用 Apply 开关。

`OnItemCollapsed` 是 FDCL 扩展名（WPF 有独立折叠事件；ODCL 官方只列
`ItemExpanded/ItemExpanding`），用于让 LISP 区分展开与折叠；标准代码可忽略它。
`OnNodeClicked` 只在点到 `TreeViewItem` 时触发，点空白区不触发。
`OnCancelClose` 仍是通知语义；需要同步拦截关闭时，可由宿主设置
`FdclFormHost.CloseGuard` 返回 false 阻止本次关闭。
独立界面宿主的中继翻译已把 `#OnCancelClose` 与 `#OnClose/#OnClosed` 拆成两个独立事件名
（`cancelclose` / `close`），点 X 时不会再误把"即将关闭"当成"已关闭"回调；
动态/数据表单只有在确实挂接了 `#OnClose` 时才派发关闭通知。

### 6.4 真实项目用到的事件（5 个 odcl / 106 控件统计）

| 控件 | 事件 | 次数 | 覆盖 |
| --- | --- | --- | --- |
| TextButton | OnClicked | 26 | ✅ |
| CheckBox | OnClicked | 8 | ✅ |
| ComboBox | OnSelChanged | 7 | ✅ |
| 表单 | OnInitialize | 5 | ✅ |
| 表单 | OnClose | 4 | ✅ |
| GraphicButton | OnClicked | 3 | ✅ |
| OptionButton | OnClicked | 2 | ✅ |
| ListBox | OnSelChanged | 2 | ✅ |
| Grid | OnSelChanged | 1 | ✅ |
| Grid | OnButtonClicked | 1 | ✅ |
| 表单 | OnCancelClose | 1 | ⚠️ 通知 |

即：**现有工程实际用到的事件 100% 有派发**，只有 `OnCancelClose` 是通知语义。

### 6.5 键位绑定（FDCL 扩展，标准接口没有）

标准接口只有表单属性 `shortcuts`（且只认 enter/escape），兼容层把它扩成通用键位表：
键盘全键、`ctrl/alt/shift/win` 组合、鼠标左/中/右/侧键、滚轮上下、左键双击，
统一映射到某个控件键；命中即"等于用户点了它"（按钮走 `ClickEvent`，其它控件派 `#OnClicked`）。

| 入口 | 形态 | 说明 |
| --- | --- | --- |
| 表单属性 | `shortcuts="escape=cancel;mmb=ok;ctrl+s=save"` | 别名 `keys`/`keymap`/`hotkeys`/`accelerators`；`;` `,` 换行分隔 |
| LISP | `(fdcl-Form-BindKey "P1/Main" "mmb" "ok" …)` | 运行期追加，返回 T/nil；别名 `fdcl:form-bindkey` |
| LISP | `(fdcl-Form-Keys "P1/Main")` | 列出当前绑定 `("mmb=ok" …)`；别名 `fdcl:form-keys` |
| LISP | `(fdcl:ui-key *dlg* "esc" "cancel" "mmb" "ok")` | 动态界面，任意组 `键 目标` |

实现要点：

- 解析与匹配在 `FdclKeyBinding`（`TryParse` / `ParsePairs` / `Matches` / `MatchesMouse` / `MatchesWheel`），
  修饰键**严格相等**，数字键与 `NumPad` 互通；宿主只挂一次 `PreviewKeyDown` + `PreviewMouseDown` +
  `PreviewMouseWheel`，绑定表按引用读，追加立即生效。
- 表单宿主 `FdclFormHost.KeyBindings` 表 + `ActivateTile(键)`；`BindKey` 会校验目标控件存在。
- **输入保护**：焦点在 `TextBox`/`RichTextBox`/`PasswordBox`/可编辑 `ComboBox` 时，
  字母、数字、空格、退格、方向键等"打字键"不抢（带 Ctrl/Alt 的组合仍生效），
  避免绑了单键导致输入框打不了字。
- 实测（`UiPreview.exe keytest`，向真实窗口注入系统键盘/鼠标消息）：
  `InitForm.odcl` 上 `escape`、`mmb`（中键）、`f5`、`ctrl+shift+z`、滚轮、双击各触发一次按钮点击；
  `(fdcl:selftest)` 第 12 节 20/20 解析与匹配断言通过。

---

## 7. 项目与图片

### 7.1 项目加载

```
(dcl-Project-Load "D:\\FreePress\\ODCL\\PowerCalcula.odcl" T "PowerCalcula")
```

- 二进制 `.odcl`（akz 容器）→ `OdclArchiveReader` 真解析 → 表单/控件/尺寸/颜色/图片表；
- 解析失败 → 回退骨架（字符串抽取），并在命令行打印原因 + 三种旁路文件名；
- 文本旁路优先级：同名 `.fdcl` > `.dcl` > `.xml` > `.lsp`（老项目零改码迁移）。

akz 容器格式（实测，`OdclBinary` 双向支持）：

```
61 6B 7A | 03 | U32 解压后长度 | U32 Adler32(压缩并 XOR 后的字节)
之后：zlib(78 9C + raw deflate + adler32 大端)，逐字节 XOR 0x7E
```

### 7.2 内嵌项目数据（LSP 里写死界面）

标准接口没有"明文 odcl 文本"入口，内嵌方式是 **base64**：

| 函数 | 语义 | 兼容层状态 |
| --- | --- | --- |
| `dcl-Project-Import data [password] [projectKey]` | data 为 base64 串或字符串列表，返回项目 key | ✅ 已实现（base64 或明文文本） |
| `dcl-Project-Export project` | 返回 base64（裸 CArchive 流） | ✅ 已实现 |
| `dcl-Project-SaveAs project file` | 另存为 `.odcl`（akz 容器） | ✅ 已实现 |
| `dcl-Project-GetPictures project` | 图片 id 列表 | ✅ 已实现 |
| `dcl-Project-GetPictureSize project id` | 返回 `(宽 高)` | ✅ 已实现 |
| `dcl-Project-ExportPicture project id file` | 导出图片（PNG） | ✅ 已实现 |
| `dcl-Project-SetPicture project id [file]` | 设置/删除图片（支持 ico/png/bmp/jpg） | ✅ 已实现 |

导入支持三种输入：
1. `.odcl` 的 akz 容器字节（自己的 Export 输出）；
2. 裸 CArchive 流（对端 Export 直接输出的二进制流）；
3. 明文文本（fdcl XML / DCL / LSP 内嵌 DCL）。

**明文 `OpenDCL Project` v9 文本格式目前只识别、不解析**（实现方按格式规范重新解析，未移植对端代码），
导入时会给出明确提示，引导改用 base64 或 fdcl/DCL 文本。

用法示例（把项目数据写进 LSP）：

```lisp
(setq *proj* "YWt6AwAAAJCu...")          ; dcl-Project-Export 的结果
(setq key (dcl-Project-Import *proj* nil "MyProj"))
(dcl-Form-Show (strcat key "/MainForm"))
```

### 7.3 图片表与标题栏图标

- 项目图片表位于容器流尾部（按字节结构逆向确认，未参考对端源码）：`U32 数量 + 每项 (版本, id, 类型, 数据)`；
- 类型实测分两种：`bitmap`（type=1，变体流里嵌完整 BMP）与 `icon`（type=5，ImageList 流）；
- 兼容层对 bitmap：在流里定位 `'BM'` 读 `bfSize` 精确切片 → WPF 解码 → PNG；
  对 icon：`CreateStreamOnHGlobal + ImageList_Read + ImageList_GetIcon` → PNG；
- 属性 135（`TitleBarIcon`）的 long 值 = 图片 id，加载时解出 PNG 落到 `%TEMP%\fdcl_icons\`，
  表单显示时赋给 `Window.Icon`；
- 标准接口没有 `dcl-Form-SetIcon`，要在 LISP 里改只能用 FDCL 扩展：

```lisp
(fdcl-Form-SetIcon "PowerCalcula/Power" "D:\\logo.ico")   ; 也认 (fdcl:form-seticon ...)
```

优先级：`IconFile`（odcl 属性 135 解出的图）> `Icon/TitleBarIcon`（fdcl 属性里的文件路径）> 系统默认。

---

## 8. 输入格式支持矩阵

| 格式 | 识别 | 解析 | 说明 |
| --- | --- | --- | --- |
| `.odcl`（akz 二进制） | ✅ | ✅ 真实结构 | 106 控件回归通过 |
| 裸 CArchive 流（Import/Export） | ✅ | ✅ | 内嵌项目数据 |
| `OpenDCL Project` v9 明文 | ✅ | ❌ | 仅识别并报明确错误 |
| `.fdcl`（XML） | ✅ | ✅ | Fdcl 设计器格式 |
| OpenDCL XML | ✅ | ✅ | `OdclConverter` |
| DCL 文本 | ✅ | ✅ | `FromDclText` |
| LSP 内嵌 DCL | ✅ | ✅ | `ExtractDclFromLsp`（动态拼接行无法还原） |

---

## 9. 限制清单（明确不做的）

> 本轮补齐（不再是空实现）：`Grid-GetCurSel`、`Grid-InsertString`、`Grid-SetItemDropList/GetItemDropList`
> （候选项按单元格 `row,col` 保存并可回读）；`ListView-GetRowItems`（返回整行单元格）；
> `ListView-CancelLabelEdit` 返回 `T`。
> `DwgList-GetDir/GetType`（记录 `dir` 设置的目录并返回条目扩展名）；
> `Hatch-SetPattern`（图案名/比例/角度写入模型与悬停提示）、`Hatch-Clear`；
> `AxControl-*` / `AxObject-*` 全部接入（COM 晚绑定，见下）；
> `BlockView-*`(15)、`DwgPreview-*`(5) 在 CAD 宿主内读 DWG 块表与内嵌缩略图，
> 宿主外保留状态；`SlideView-*`(8) 记录路径/高亮/缩放。**557/557 个函数族名字 + 320/320 个属性访问器均有实现分支。**

> 兼容层自检口径：`DclCompatApi.Call` 的所有族分派均已覆盖官方全部 `dcl-*`（运行时表 884 项 = 530 函数族动作 + 320 属性访问器 + 34 顶层全局函数，
> 覆盖官方 877 个 dash 名）；第 7 节断言 `table=884/884`、`covered=884/884`、`fdcl-* aliases=891`，
> 不再有动作落到 `UnsupportedNames`；此前文档第 4 节“未实现 488 个”的旧统计已作废。

1. **ActiveX(29)**：视觉仍是占位控件（WPF 不内嵌 ActiveX），但 `dcl-AxControl-*` / `dcl-AxObject-*`
   函数可用：`GetOleObject/GetAxObject` 按控件 ProgID 创建 COM 对象返回 `ax:N` 句柄，
   `Get/GetProperty/Put/SetProperty/Invoke/DoMethod/Close/Release` 走 .NET 反射调用 IDispatch。
2. **DWG 实时预览**：`DwgPreview(25)`/`BlockView(22)` 在 CAD 宿主内通过 `Database.ReadDwgFile`
   读取块表并取 `ThumbnailBitmap` 显示缩略图；无法取得缩略图（或宿主外）时保留路径/块名/
   缩放/高亮状态，不绘制矢量图；`SlideView(23)` 不解析 `.sld` 矢量记录，只记录路径与状态；
   `Hatch(35)` 不重绘填充，保存图案/比例/角度并显示在悬停提示。
3. **明文 odcl v9 反序列化**：未实现（见 7.2）。
4. **事件语义边界**：拖放、SplitterMove、Paint、Timer、Scrolled、Options* 已接入；
   `DragnDropToAutoCAD` 是通知，图元写入仍由 LISP 完成；Paint 是重绘通知而非 LISP 直接绘制。
5. **`OnCancelClose` 默认仍是通知**：`SendStringToExecute` 异步拿不到返回值；
   宿主可设置 `FdclFormHost.CloseGuard` 做同步拦截（返回 false 取消关闭）。
6. **滚动条控件(11)** 已升级为真实 WPF `ScrollBar`（`orientation`/`minimum`/`maximum`/`value`/`smallchange`/`largechange`/`viewportsize`，读写走通用 `RangeBase` 通路，`scroll` 事件真实派发），不再用 Slider 近似。
7. **MetaFile/EMF 图片**（type=2/3）：能识别类型，不解析（无法安全跳过变长数据）。
8. **项目图片表里 bitmap 之外的格式**：遇到就停止解析后续图片，并写 `PictureWarnings`。
9. **主题**：只在 `.odcl` 没写颜色时生效；写死了颜色就按文件来（这是刻意行为）。

---

## 10. 自检

CAD 里执行 `(fdcl:selftest)`，或命令行：

```
tools\ui-preview\bin\Release\net48\UiPreview.exe selftest
```

会依次打印 0–25 节：启动注入、LISP 原语、DCL 解析、WPF 构建、参数语义、主题、动态 API、
dcl 覆盖（第 7 节：`table=884/884`、`covered=884/884`、`fdcl-* aliases=891`）、真实 odcl 解析、
图片表与图标、项目导入导出、事件覆盖、键位绑定、自启动安装、宿主属性设置、
动态状态层、CAD 互动（19–21）、IPC 常驻读线程（22）、Control 属性访问器（23）、
顶层全局函数（24：`table=34/34 registered=34/34`、版本 9.2/9.2.0.0、缇换算往返、OLE 颜色、焦点记录）、扩展能力（25：真实 ScrollBar 控件属性/取值/夹紧 + `fdcl:cad-layer-state` / `fdcl:cad-extents` 参数与空文档安全）。

第 13 节（自启动）依赖 CAD 宿主，在 `UiPreview.exe selftest` 下会打印 `skip：非 CAD 进程`；
要在 CAD 里看真实值，命令行执行 `FDCLTEST` 或 `(fdcl:selftest)`。

其他诊断命令：

```
UiPreview.exe odcldump <目录|文件> [trace]   # 每个文件的表单/控件/颜色/图片表
UiPreview.exe events <目录>                  # 统计 odcl 里真实配置的事件
UiPreview.exe projectio <file.odcl>          # 解包→重封→再解析 + base64 往返
UiPreview.exe iconshot <ico|png> <out.png>   # 真实窗口截图，看标题栏图标
UiPreview.exe perf                           # 运行时性能基准（构建/主题/属性/列表/焦点/事件/垫片）
```

`perf` 的结果与优化记录见 `docs/FDCL-GUIDE.md` 1.3 节。

---

## 11. 自启动注册（NETLOAD 自安装）

`NETLOAD` 成功后由 `FdclInstaller` 自动完成，无需手点 `APPLOAD` 启动组。

**注册表项**（`<ProductRoot>` = `HostApplicationServices.Current.UserRegistryProductRootKey`，
本机实测为 `HKCU\Software\Autodesk\AutoCAD\R24.3\ACAD-7101:804`）：

```
<ProductRoot>\Applications\FreePress.Fdcl
    DESCRIPTION  REG_SZ    "FreePress FDCL - ODCL/DCL 兼容层"
    LOADER       REG_SZ    D:\FreePress\FreePressIde.Fdcl.dll
    MANAGED      REG_DWORD 1
    LOADCTRLS    REG_DWORD 14          ; 2=随CAD启动 4=开图 8=命令按需
    AddedPaths   REG_SZ    D:\FreePress ; 卸载时的删除凭据，只记本插件新增的目录
```

**同步维护的两处路径**

- 支持文件搜索路径：`Application.AcadApplication → Preferences → Files → SupportPath`
  （COM 后期绑定，`Files` 是 `System.__ComObject`，必须 `InvokeMember` 读属性）
- `TRUSTEDPATHS` 系统变量：CAD 2021+ 不写这条，启动组加载会被信任策略拦掉

**命令**

| 命令 | 说明 |
| --- | --- |
| `FDCLINSTALL` | 重装 / 修复，逐项输出 |
| `FDCLUNINSTALL` / `FDCLUNINST` / `FREEPRESSFDCLUNINSTALL` | 删注册表项、按 `AddedPaths` 移除路径、删垫片 |
| `FDCLINFO` | 含"自启动"段：注册表四项 + 两条路径是否就绪 |

**时序坑**：`NETLOAD` 阶段 `Preferences` 与 `TRUSTEDPATHS` 常不可用，`Initialize()` 里只尽力写，
失败的项挂 `Application.Idle` 首次回调补一次（`_pendingPaths`）。

---

## 12. 顶层全局函数（34 个 `dcl-*`，2026-12-25 补齐）

官方「Functions」索引里不属于任何控件族/表单族的顶层全局函数，之前只有 `dcl-SuppressMessages`，
现已全部实现并进表（`OdclFunctionTable` 850 → 884）。33 个是 `FreeFdclRuntime\src\AutoCAD\FdclOdclGlobalApi.cs`
里的原生 `[LispFunction]`（同时注册 `dcl-X` / `dcl_X`），`dcl-Invoke` 由 `Fdcl.bootstrap.lsp` 实现
（托管侧无法同步求值 LISP 符号，放 LISP 里用 `read + atoms-family + vl-catch-all-apply` 做）。

| 函数 | 参数 | 返回 | 行为 |
| --- | --- | --- | --- |
| `dcl-MessageBox` | `message [title] [buttonStyle] [iconStyle] [showHelp] [langId]` | 按钮码 | Win32 `MessageBoxW`；ButtonStyle 按官方表映射：1/11/21=中止重试忽略（默认 Abort/Retry/Ignore），2=确定，3/13=确定取消（默认 OK/Cancel），4/14=重试取消，5/15=是/否，6/16=是/否/取消；IconStyle 0 无 1 警告 2 信息 3 问号 4 错误；返回 1 OK…7 No。`showHelp/langId` 官方注明不支持，忽略 |
| `dcl-GetVersion` / `dcl-GetVersionEx` | 无 | `9.2` / `"9.2.0.0"` | 报 OpenDCL 9.2 兼容版本，让老脚本的版本判断走新路径 |
| `dcl-GetScreenSize` | 无 | `(宽 高)` | 主显示器工作区像素（`Screen.PrimaryScreen.WorkingArea`） |
| `dcl-GetMouseCoords` | 无 | `(x y)` | 光标虚拟屏幕像素坐标（`GetCursorPos`） |
| `dcl-GetDwgMouseCoords` | 无 | `(x y z)` | `GetCursorPos` → 绘图窗口客户区 → 反射 `Editor.PointToWorld` 得图纸坐标 |
| `dcl-GetFocus` | 无 | `(项目 表单 控件)` 或 `nil` | 读焦点记录：独立宿主里 `FdclFormHost` 监听 `GotKeyboardFocus` 找到所属控件 key，经 IPC `F\t表单\t控件` 行上报，`FdclIpc.ReadEvents` 记账到 `FdclSession.SetFocus`；进程内表单直接记；表单关闭/`RemoveForm`/`CloseAll` 清空 |
| `dcl-GetOLEColorValue` | `acadColor` | OLEColor 整数 | ACI 1~7 固定色、8~255 取 `Color.FromColorIndex(ByAci)` RGB、256 取当前图层色（无文档时白）、>256 取低 24 位、负逻辑色 -1..-21 用 `GetSysColor`、-22 黑、-23 白、-24 透明，支持 `(R G B)` 列表；按 COLORREF `0x00BBGGRR` 打包 |
| `dcl-XPixelsToTwips` / `dcl-XTwipsToPixels` / `dcl-Y*` | 数值 | Long | 按屏幕 DC 的 `LOGPIXELSX/Y`（`GetDeviceCaps` 88/90）互换像素与缇（1 缇 = 1/1440 英寸） |
| `dcl-DirFiles` | `folder [filter]` | 路径列表 | `Directory.GetFiles`，过滤串支持 `*.lsp;*.dcl` 分号多模式，返回完整路径排序列表 |
| `dcl-SelectFiles` | `[types] [title] [dir]` | 路径列表 / `nil` | WinForms 多选文件框，`types` 为 `"名称|*.ext"` 列表 |
| `dcl-SelectFolder` | `title [dir] [root] [flags]` | 路径 / `nil` | WinForms 文件夹框，`flags` bit9(512) 隐藏“新建文件夹” |
| `dcl-SelectLineType` | `[allowMeta]` | 线型名 / `nil` | 列出图形线型表（`allowMeta` 非 nil 时前置 ByLayer/ByBlock），自绘单选对话框 |
| `dcl-SelectLineWeight` | `[default] [allowMeta]` | 线宽整数 / `nil` | 官方线宽档位（-3 默认 / -2 ByBlock / -1 ByLayer / 0…211，mm×100）选择框 |
| `dcl-SendString` | `string` | `T` | `Document.SendStringToExecute(s, true, false, false)` 立即返回 |
| `dcl-SetCmdBarFocus` | 无 | `T` | 反射找 `*.Internal.Utils` 的 `SetFocusToCommandLine`→`SetFocusToDwgView`，都没有则向命令行送回车兜底 |
| `dcl-ForceDwgRedraw` | 无 | `T` | `Editor.UpdateScreen()`（不重生成） |
| `dcl-DelayedInvoke` | `delayMs name` | `T` | 入队，首次调用挂 `Application.Idle` 泵出；到点后若 `CMDACTIVE` 非 0 则 200ms 后再排，空闲时向命令行送 `(if (atoms-family 1 (list "NAME")) (vl-catch-all-apply (read "NAME") nil))`；函数名白名单校验，只允许字母数字 `_-:!?` |
| `dcl-Invoke` | `name` | 函数返回值 / `nil` | LISP 垫片：字符串或符号 → `read` → `atoms-family` 探存在 → `vl-catch-all-apply` 无参调用；函数不存在或抛错安静返回 `nil`（不炸 `no function definition`） |
| `dcl-UpdateVarNames` | 无 | `T` | 对每个已加载项目重跑 `FdclLispApi.BindSymbols`（重绑 `项目/表单/控件` 句柄符号） |
| `dcl-GetBlockSize` | `blockName` | `(宽 高)` / `nil` | 遍历块记录内实体累积 `GeometricExtents`，块不存在返回 `nil` |
| `dcl-AttachXref` | `dwg [blockName] [insPt] [rotation]` | `T` / `nil` | `Database.AttachXref` + 块参照入模型空间；重名校验 |
| `dcl-InsertBlock` | `dwg [insPt] [rotation] [blockName]` | `T` / `nil` | 已有同名块直接插入，否则临时 `Database.ReadDwgFile` → `db.Insert` → 往当前空间追加块参照；旋转为弧度 |
| `dcl-GetProjects` | 无 | 项目键列表 | `FdclSession.LoadedProjects` 的键 |
| `dcl-GetHardDriveSize` | `driveLetter` | 字节数（实数）/ `nil` | `DriveInfo.TotalSize`，`"C"` 自动补 `:` |
| `dcl-ActivateEmail` | `address [params]` | `T` | 起 `mailto:` 进程（参数去前导 `?`） |
| `dcl-NavigateToURL` | `url` | `T` | 起默认浏览器；没写协议自动补 `https://` |
| `dcl-RegisterActiveXCtrl` | `filePath` | `T` | 隐藏调 `regsvr32.exe /s`，最多等 60 秒 |
| `dcl-SetAutoUpdateCheck` | `[enable]` | `T` | 写 `HKCU\Software\FreePress\FDCL\AutoUpdateCheck` DWORD |
| `dcl-UpdateCheck` | 无 | `nil` | FDCL 没有自建在线更新通道，如实返回 `nil`（文档口径：`nil` = 发起失败），只记一行日志 |
| `dcl-SuppressMessages` | `[suppress]` | `T` | 原有原生实现，本次补入函数表 |

**验证**：`UiPreview.exe selftest` 7) `table=884/884 covered=884/884 aliases=891` OK，
新增第 24 节 `table=34/34 registered=34/34` OK（版本/缇往返/OLE 颜色/焦点记录断言），
宿主编译 0 错误；`FreePressIde.Fdcl.dll`（net48/net8/浩辰）与 `FreeFdclHost.exe` 已部署到 `D:\FreePressIDE`。



