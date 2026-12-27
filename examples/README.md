# FreePress 对话框示例（DCL / FDCL）

本目录的示例按“能直接加载、能直接看结果”组织。所有命令都不依赖示例目录中的其它工程文件；
DCL 示例需要标准 AutoCAD 的 DCL 支持，FDCL 示例需要先 `NETLOAD` 加载 `FreePressIde.Fdcl.dll`。

## 1. 文件清单

| 文件 | 类型 | 命令 | 覆盖内容 |
|---|---|---|---|
| `dcl-all-tiles.dcl` / `.lsp` | 标准 DCL | `DCLALL`、`DCLALLONLY`、`DCLALLCANCEL`、`DCLALLERR` | 全部标准瓦片、容器嵌套、列表/下拉、滑块、图像、错误行、复合按钮 |
| `dcl-params.dcl` / `.lsp` | 标准 DCL | `DCLPARAM` | 实战参数表单：校验、帮助、滑块同步、多选列表、预览图 |
| `fdcl-all-controls.lsp` | FDCL 动态界面 | `FDC`、`FDCB` | 61 类 FDCL 控件、颜色/渐变/投影/发光等外观属性 |
| `fdcl-ui-api-tour.lsp` | FDCL 动态界面 | `FDCLTOUR` 等 | `fdcl:ui-*` 全部 API、事件、items/grid/tree/progress、快捷键、主题 |
| `fdcl-practical-params.lsp` | FDCL 动态界面 | `FDCLPARAM` | 实战参数表单：校验、重置、状态、进度、表格预览 |
| `fdcl-file-demo.fdcl` / `.lsp` | FDCL 文件工程 | `FDCLFILE` | `.fdcl` JSON 加载、`dcl-Project-Load`、命名事件回调 |

## 2. 标准 DCL 示例

### 2.1 准备

把 `dcl-all-tiles.dcl`、`dcl-params.dcl` 和对应 `.lsp` 放到 AutoCAD 支持文件搜索路径，
或把本目录加入支持路径。然后：

```lisp
(load "dcl-all-tiles.lsp")
DCLALL
```

### 2.2 `DCLALL` 覆盖的瓦片

- 容器：`dialog`、`row`、`column`、`boxed_row`、`boxed_column`、
  `radio_row`、`radio_column`、`boxed_radio_row`、`boxed_radio_column`
- 输入/选择：`edit_box`、`list_box`、`popup_list`、`toggle`、`radio_button`、`slider`
- 按钮：`button`、`image_button`
- 文本/装饰：`text`、`paragraph`、`concatenate`、`text_part`、`image`、
  `spacer`、`spacer_0`、`spacer_1`、`errtile`
- 复合：`ok_only`、`ok_cancel`、`ok_cancel_help`、`ok_cancel_ertile`
- 多对话框：同一 `.dcl` 里还有 `second_dialog`

`DCLALL` 还演示：

- `load_dialog` / `new_dialog` / `start_dialog` / `unload_dialog`
- `set_tile` / `get_tile` / `mode_tile`
- `start_list` / `add_list` / `end_list`
- `action_tile`（确定校验、取消、帮助、普通按钮、图像按钮）
- `dimx_tile` / `dimy_tile` / `start_image` / `fill_image` / `vector_image` / `end_image`

### 2.3 `DCLPARAM` 实战表单

- `popup_list` 材料、`list_box` 多选图层
- `edit_box` 料厚校验（0 < 料厚 ≤ 10）
- `slider` 与 `edit_box` 公差同步
- `toggle` 回弹补偿、`radio_button` 自动/手工
- `image` 矢量预览、`errtile` 错误提示、`ok_cancel_help` 帮助

## 3. FDCL 动态界面示例

先加载运行时：

```lisp
(command "_NETLOAD" "D:\\FreePressIDE\\FreePressIde.Fdcl.dll")
(load "fdcl-ui-api-tour.lsp")
FDCLTOUR
```

### 3.1 `FDCLTOUR`

一张表单串起全部 `fdcl:ui-*` 能力：

- 建窗：`fdcl:ui-new`、`fdcl:ui-add`
- 取值/改值：`fdcl:ui-value`、`fdcl:ui-get`、`fdcl:ui-set`
- 事件：`fdcl:ui-on`（click / change / select / init / close）
- 数据：`fdcl:ui-items`、`fdcl:ui-grid`、`fdcl:ui-tree`
- 进度：`fdcl:ui-progress`
- 主题与键位：`fdcl:ui-theme`、`fdcl:ui-key`
- 显示/关闭/枚举：`fdcl:ui-show`、`fdcl:ui-close`、`fdcl:ui-list`
- 提示类命令：`FDCLTOAST`、`FDCLINPUT`、`FDCLWAIT`、`FDCLMSG`
- 默认值查询：`FDCLDEFAULTS`

### 3.2 `FDCLPARAM`

更接近项目的参数录入流程：

- 材料/工艺下拉、料厚数字框、公差滑块、补偿复选框
- `fdcl:ui-on` 的 change/select/click 回调
- 确定前校验，错误用 `fdcl:ui-message`
- 重置恢复默认值，`fdcl:ui-toast` 提示
- `fdcl:ui-grid` 实时显示当前参数，`fdcl:ui-progress` 显示进度
- Enter/Esc 快捷键

### 3.3 `FDCLSTATE`（状态层）

```lisp
(load "fdcl-ui-state-demo.lsp")
FDCLSTATE
```

演示动态界面 v2 扩展：`fdcl:ui-spec` 声明式建整张界面、`fdcl:ui-snapshot` /
`fdcl:ui-restore` 快照回填、`fdcl:ui-batch` 批量改值/改属性/置进度、
`fdcl:ui-values-save` / `ui-values-load` 值持久化、`fdcl:ui-layout-save` /
`ui-layout-restore` 窗口位置尺寸记忆、`fdcl:ui-file` 文件对话框、`fdcl:ui-clipboard` 剪贴板。
持久化文件在 `%AppData%\FreePress\ui-state\状态层演示.values.ini` 与 `.layout.ini`；
`FDCLSTATERESET` 清除这些记录。

### 3.4 `FDCLFILE`

文件工程示例，演示不把界面写死在 LISP 里：

```lisp
(load "fdcl-file-demo.lsp")
FDCLFILE
```

对应 `.fdcl` 是 JSON；`.lsp` 用 `dcl-Project-Load file T "FDCLFILE"` 指定项目 key，
再 `dcl-Form-Show "FDCLFILE/FileDemo"`。事件按命名规则：

```lisp
(defun c:FDCLFILE/FileDemo#OnInitialize () ...)
(defun c:FDCLFILE/FileDemo/btnOk#OnClicked () ...)
(defun c:FDCLFILE/FileDemo/btnCancel#OnClicked () ...)
(defun c:FDCLFILE/FileDemo#OnClose () ...)
```

### 3.5 `FDCAD`（CAD 互动扩展）

```lisp
(load "fdcl-cad-demo.lsp")
FDCAD        ; 打印图档信息 / 图层表
FDCADDEMO    ; 建图层 + 直线/圆/文字并读回属性（整组可 U 撤销）
FDCADPICK    ; 点选实体并打印句柄、类型、图层、颜色、范围、文字/块名
```

演示 `fdcl:cad-*` 基础扩展：`fdcl:cad-info` / `cad-var` / `cad-layers`、
`fdcl:cad-add-line` / `cad-add-circle` / `cad-add-text`、`fdcl:cad-entity` /
`cad-entity-set`、`fdcl:cad-pick`、`fdcl:cad-undo`、`fdcl:cad-zoom`。
### 3.6 `FDCADGEOM` / `FDCADXFORM` / `FDCADQUERY` / `FDCADX`（CAD 互动扩展 v2）

```lisp
(load "fdcl-cad-v2-demo.lsp")
FDCADGEOM     ; 创建多段线/圆弧/椭圆/多行文字/点并读回属性
FDCADXFORM    ; 复制、移动、旋转、缩放、镜像、分解演示（整组可 U 撤销）
FDCADQUERY    ; 条件查询 cad-find + 框选 + 块/符号表/布局/视图信息打印
FDCADX        ; 块定义、块属性读写与 XData 写入/读取/清除演示
```

覆盖 `fdcl:cad-find`、`cad-select-window`、`cad-add-mtext/polyline/arc/point/ellipse`、
`cad-move/copy/rotate/scale/mirror/explode`、`cad-block-*/attrib-*`、`cad-xdata-*`、
`cad-linetypes/textstyles/dimstyles`、`cad-layouts/layout/view/view-set/layer-rename`。
完整 API 见 `docs/FDCL-CAD-API.md`。

### 3.7 `FDCADV3` / `FDCADTEXT` / `FDCADXREF`（CAD 互动扩展 v3）

```lisp
(load "fdcl-cad-v3-demo.lsp")
FDCADV3       ; 几何辅助（距离/方向角/极坐标/中点）+ 线性/对齐/半径标注
FDCADTEXT     ; 批量替换文字、批量改图层、包围盒、块重命名、块内实体
FDCADXREF     ; 外部参照列表；设置 FDCL_XREF_FILE 后演示附着/拆离
```

覆盖 `fdcl:cad-geom-dist/angle/polar/mid`、`cad-add-dimlinear/dimaligned/dimradial`、
`cad-entity-bounds`、`cad-replace-text`、`cad-set-layer`、`cad-block-rename`、
`cad-block-entities`、`cad-xrefs/xref-attach/xref-detach`（第三批 15 个原语，累计 81 个）。
完整 API 见 `docs/FDCL-CAD-API.md`。

## 4. 全量控件示例

`fdcl-all-controls.lsp` 用 `FDC` 一次铺出 61 类控件；`FDCB` 只构建不显示，
用于确认运行时、主题和属性解析是否正常。控件清单与属性速查在文件头注释里。

## 4.5 `FDCLEXT`（扩展能力：真实滚动条 + 图层批量状态 + 图形范围）

```lisp
(load "fdcl-extension-tour.lsp")
FDCLEXT       ; 纵向/横向 ScrollBar（事件 scroll，实时回显取值）、
              ; 按模式批量打开/关闭/冻结/解冻图层、读取模型空间范围
```

覆盖本轮新增能力：

- `"scrollbar"` 控件（`orientation=Vertical|Horizontal`、`minimum/maximum/value/smallchange/largechange/viewportsize`，事件 `scroll`）；
- `fdcl:cad-layer-state`：通配/逗号列表批量状态切换，返回实际变更图层数（不冻结当前层与 `"0"` 层）；
- `fdcl:cad-extents`：返回 `(minx miny maxx maxy)`，空图返回 `nil`。

从 OpenDCL 迁过来的工程可先用 `tools\fdcl-migrate.ps1` 做体检与函数名规范化，
步骤与对照表见 `docs\FDCL-MIGRATION.md`。

## 5. 常见问题

- `load_dialog` 返回负数：`.dcl` 不在支持路径，或 `findfile` 找不到。
- `new_dialog` 返回 nil：表单名写错；本示例的表单名是 `all_tiles`、`param_dialog`。
- FDCL 命令不存在：没有 `NETLOAD` 运行时，或加载的是旧版 DLL。
- FDCL 回调不触发：检查函数名是否严格符合 `c:<项目key>/<表单>/<控件>#On<事件>`；
  动态界面则检查 `fdcl:ui-on` 的控件 key 与事件名。
- `.fdcl` 打不开：确认是 JSON 文本，且 `dialogs[].name` 与 `dcl-Form-Show` 的第二段一致。
