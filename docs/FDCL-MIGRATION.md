# OpenDCL → FDCL 迁移指南

面向已有 OpenDCL 工程（`.odcl` + `dcl-*` 语法的 LISP）的用户：说明迁移步骤、自动化工具、
`dcl-*` 与 FDCL 原生 `fdcl:*` 的对应关系，以及当前兼容层明确不支持的项。

> 原则：**先能跑，再变好。** 兼容层已经实现了 OpenDCL 官方 877 个 `dcl-*` 名字，
> 大多数工程不需要改一行代码就能加载；下面的工具和对照表用于规范化命名、排查风险、
> 按需把界面切到 FDCL 原生 API（独立进程宿主、主题、`fdcl:cad-*` 等能力）。

---

## 1. 三步迁移

1. **直接加载验证**
   - 把 `FreePressIde.Fdcl.dll` 用 `NETLOAD` 加载，或 `APPLOAD` 启动组（首次加载会自安装）。
   - 打开原 `dcl-Project-Load` / `dcl-Form-Show` 流程，看命令行是否出现解析失败提示。
   - `.odcl` 为二进制（akz）时可直接加载；**明文 v9 `.odcl` 目前不支持**，需在 OpenDCL Studio
     另存为二进制，或在 FDCL Studio（IDE 内 `FDCLSTUDIO` / 设计器）重建为 `.fdcl`。
2. **跑迁移助手做体检**

   ```powershell
   # 预演（不写盘），同时输出 Markdown 报告
   pwsh -File tools\fdcl-migrate.ps1 -Path D:\MyProject -Report D:\migrate-report.md

   # 确认无误后写回（原文件保留 .bak）
   pwsh -File tools\fdcl-migrate.ps1 -Path D:\MyProject -Apply
   ```

   助手做三件事：
   - 把 LSP 里 `dcl_Form_Show`、`dcl-Control_SetText`、`fdcl_ui-show` 这类下划线/手写拼写，
     按内置函数表（`OpenDclFunctions.tsv` + `FdclFunctions.tsv`，共 1063 个官方名字）规范成
     `dcl-Form-Show`、`dcl-Control-SetText`、`fdcl:ui-show`；不认识的 `dcl_*` / `fdcl_*` 只报告不改；
   - 扫描 `.odcl` 文件头：二进制 `akz` 判为可直接加载；其它判为疑似明文 v9 并提示处理；
     统计 `.dcl` 文本文件（原生支持）；
   - 标出含 `OnCancelClose` 的位置，提醒人工改成关闭前检查逻辑。
3. **按需切换到 FDCL 原生 API**
   - 见第 3 节对照表。注意参数顺序不完全相同的函数（表里已标注），不要全量替换。
   - 切换后可用 `docs\FDCL-UI-API.md` 的 `fdcl:ui-*` 能力（独立进程宿主、`theme`、`accent`、
     批量 `ui-spec`/`ui-batch`、值持久化 `ui-values-save` 等）和 `docs\FDCL-CAD-API.md` 的
     80+ 个 `fdcl:cad-*` 交互原语。

---

## 2. 迁移前后用到的工具

| 工具 | 用途 |
| --- | --- |
| `tools\fdcl-migrate.ps1` | 函数名规范化、`.odcl` 体检、`OnCancelClose` 提示、Markdown 报告 |
| `tools\gen-fdcl-functions.ps1` | 从运行时源码 `[LispFunction]` 注释 + `docs` 函数表生成 `src\Core\Data\FdclFunctions.tsv` |
| `tools\odcl-ide-check` | IDE 函数库回归（OpenDCL 与 FDCL 两套表、补全、调用提示、LSP101/LSP104/LSP107） |
| `UiPreview.exe selftest` | FDCL 运行时自检（0–25 节，含滚动条控件与新 CAD API） |
| `FDCLSTUDIO`（IDE） | 可视化设计/编辑 `.fdcl`，查看属性模板（含 `scrollbar` 等扩展类型） |

---

## 3. `dcl-*` → FDCL 原生 `fdcl:*` 对照（常用子集）

控件参数统一用完整路径字符串（如 `"项目/表单/控件"`）；命名空间与顺序一致的可以直接替换：

| OpenDCL | FDCL 原生 | 说明 |
| --- | --- | --- |
| `(dcl-Form-Show path)` | `(fdcl:form-show path)` | 支持可选 x/y 的调用不要换 |
| `(dcl-Form-Close path [status])` | `(fdcl:form-close path [原因])` | 原因透传给 `#close` 回调 |
| `(dcl-Form-Hide path)` | `(fdcl:form-hide path)` | |
| `(dcl-Form-IsActive path)` | `(fdcl:form-active path)` | `T` / `nil` |
| `(dcl-Control-GetValue path)` | `(fdcl:control-getvalue path)` | |
| `(dcl-Control-SetValue path v)` | `(fdcl:control-setvalue path v)` | 返回写入后的值 |
| `(dcl-Control-GetText path)` | `(fdcl:control-gettext path)` | |
| `(dcl-Control-SetText path s)` | `(fdcl:control-settext path s)` | |
| `(dcl-ListBox-AddString path s)` | `(fdcl:list-addstring path s)` | |
| `(dcl-ListBox-Clear path)` | `(fdcl:list-clear path)` | |
| `(dcl-ListBox-GetCurSel path)` | `(fdcl:list-getcursel path)` | |
| `(dcl-ListBox-SetCurSel path i)` | `(fdcl:list-setcursel path i)` | |
| `(dcl-ListBox-GetCount path)` | `(fdcl:list-getcount path)` | |
| `(dcl-ListBox-DeleteString path i)` | `(fdcl:list-deletestring path i)` | |
| `(dcl-ComboBox-AddString path s)` | `(fdcl:combo-addstring path s)` | |
| `(dcl-ComboBox-InsertString path idx s)` | `(fdcl:combo-insertstring path s [idx])` | **参数顺序不同**：FDCL 是 文本在前、索引在后 |
| `(dcl-ComboBox-FindString path s [after])` | `(fdcl:combo-findstring path s)` | OpenDCL 的 `StartAfter` 暂不支持 |
| `(dcl-ComboBox-Clear path)` | `(fdcl:combo-clear path)` | |
| `(dcl-ComboBox-GetCurSel path)` | `(fdcl:combo-getcursel path)` | |
| `(dcl-ComboBox-SetCurSel path i)` | `(fdcl:combo-setcursel path i)` | |
| `(dcl-ComboBox-GetEBText path)` | `(fdcl:combo-getebtext path)` | |
| `(dcl-Grid-GetCellText path r c)` | `(fdcl:grid-getcell path r c)` | |
| `(dcl-Grid-SetCellText path r c s)` | `(fdcl:grid-setcell path r c s)` | |
| `(dcl-Grid-Clear path)` | `(fdcl:grid-clear path)` | |

不确定是否兼容时，**保留 `dcl-*` 即可**——兼容层与原生层共用同一套显示与事件实现。

### ODCL 控件类型 11（ScrollBar）

类型 11 已从「Slider 近似」升级为真实 WPF `ScrollBar`：

- 属性：`orientation`（Vertical/Horizontal）、`minimum`、`maximum`、`value`、`smallchange`、
  `largechange`、`viewportsize`，走通用 `RangeBase` 读写/夹紧；
- 事件：`scroll` 真实派发（拖动或点击滚动条时触发，`fdcl:ui-get ... "value"` 取当前值）；
- 在 FDCL 原生界面里类型名写 `"scrollbar"`（别名 `scroll_bar` / `hscrollbar` / `vscrollbar`），
  示例见 `examples\fdcl-extension-tour.lsp`（命令 `FDCLEXT`）。

### 新增 CAD 互动原语（迁移后常用）

| 函数 | 说明 |
| --- | --- |
| `(fdcl:cad-layer-state "WALL*,DOOR*" "freeze")` | 批量开/关/冻结/解冻/锁定/解锁，返回实际变更图层数；不冻结当前图层与 `"0"` 层，不锁定 `"0"` 层 |
| `(fdcl:cad-extents)` | 模型空间范围 `(minx miny maxx maxy)`；空图返回 `nil` |

---

## 4. 迁移检查清单

- [ ] `NETLOAD FreePressIde.Fdcl.dll` 成功；`(fdcl:info)` 有返回。
- [ ] `tools\fdcl-migrate.ps1` 跑过一遍，报告里「疑似明文 ODCL v9」「未收录名字」「`OnCancelClose`」均已处理。
- [ ] 每个表单都能打开、关闭、重复打开（推荐默认的独立进程宿主 `FreeFdclHost.exe`，
      弹窗/控件渲染异常不会连带 CAD；`(fdcl:ui-isolation)` 可查当前模式）。
- [ ] 事件回调名严格匹配 `c:<项目key>/<表单>/<控件>#On<事件>`；`OnCancelClose` 改为业务侧确认逻辑。
- [ ] 图片表里的 EMF/MetaFile 图片按第 5 节限制处理（换 PNG/BMP 位图）。
- [ ] `OnCancelClose`、`MsgBox`、`dcl-MessageBox` 的提示文案在新主题下可读（没写颜色的控件跟随主题）。
- [ ] 需要 CAD 沙盒的界面动作，逐步换成 `fdcl:cad-*` 原语或 `fdcl:ui-file`/`ui-input` 等宿主内对话框。
- [ ] IDE 里打开 LSP：`fdcl:*` 有补全/悬停/参数检查；拼错会报 LSP107 并给出候选。

---

## 5. 当前明确不支持 / 需要注意

| 项 | 现状 | 处理建议 |
| --- | --- | --- |
| 明文 ODCL v9 反序列化 | 只支持二进制 `akz` 容器与 `dcl-Project-Export` 的裸流 | OpenDCL Studio 另存为二进制，或在 FDCL Studio 重建 `.fdcl` |
| MetaFile / EMF 图片（type=2/3） | 能识别类型但不解析 | 换成 PNG / BMP 位图进项目图片表 |
| ActiveX(29) | 视觉为占位控件；`dcl-AxControl-*` 走 COM 晚绑定可用 | 复杂 ActiveX 界面建议用 FDCL 原生控件替代 |
| DWG 实时预览 / Slide / Hatch | 只显示缩略图或保存状态，不绘制矢量内容 | 需要真实预览时改用 `fdcl:cad-*` 或外部窗口 |
| `OnCancelClose` 同步拦截 | 默认仅通知；宿主可设 `FdclFormHost.CloseGuard` 拦截 | LSP 业务侧改成显式确认/取消 |
| `dcl-ComboBox-FindString` 的 `StartAfter` | 未实现 | 改成 FDCL 原生 `fdcl:combo-findstring` 后在 LISP 里自己截取列表 |

更多细节见 `docs\FDCL-GUIDE.md`、`docs\FDCL-UI-API.md`、`docs\FDCL-CAD-API.md` 与
`docs\ODCL-COMPAT-FUNCTIONS.md`。