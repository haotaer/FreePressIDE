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

### 3.3 `FDCLFILE`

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

## 4. 全量控件示例

`fdcl-all-controls.lsp` 用 `FDC` 一次铺出 61 类控件；`FDCB` 只构建不显示，
用于确认运行时、主题和属性解析是否正常。控件清单与属性速查在文件头注释里。

## 5. 常见问题

- `load_dialog` 返回负数：`.dcl` 不在支持路径，或 `findfile` 找不到。
- `new_dialog` 返回 nil：表单名写错；本示例的表单名是 `all_tiles`、`param_dialog`。
- FDCL 命令不存在：没有 `NETLOAD` 运行时，或加载的是旧版 DLL。
- FDCL 回调不触发：检查函数名是否严格符合 `c:<项目key>/<表单>/<控件>#On<事件>`；
  动态界面则检查 `fdcl:ui-on` 的控件 key 与事件名。
- `.fdcl` 打不开：确认是 JSON 文本，且 `dialogs[].name` 与 `dcl-Form-Show` 的第二段一致。
