# UG BlockStyler（.dlx）界面设计器

适用：NX 8.0 ~ NX 2406（模板来自本机 NX 2406 + 现场工程的 **1020 个真实 .dlx**）。

---

## 1. .dlx 到底是什么

`.dlx` 不是二进制，而是 UTF-8 无 BOM 的 XML：`<Dialog NX="…"><item …/>…<PropertyList id="id">…</PropertyList><AutoGenData>…</AutoGenData></Dialog>`。
NX 自己保存成**单行**，属性表极多（一个组 30+ 个 `Property`）。

关键结构（决定了设计器怎么写）：

- 顶层块直接挂在 `<Dialog>` 下，位于对话框属性表**之前**。
- 块的子控件不是挂在 `Members` 地下，而是：
  `item/PropertyList/Property[id='Members']/PropertyList[id='ContainerItems']/Property[@type='uicomp'][@id=X]/item[@id=X]`
  即"槽 Property 包住 item"，槽带 `mask/type/class/hierarchy/presentation` 属性。
- 属性写法固定：文本 `value=`，枚举 `selected=` + 子 `<Option name value/>`，逻辑 `value="True|False"`，点 `value="0.0 0.0 0.0"`，附着 `source/target/offset`。

因此设计器的原则是：**只克隆真实块模板 + 改属性值，绝不自己造属性**。NX 写的其它字段原样带走，保存一次不会把文件改坏。

---

## 2. 怎么打开

| 入口 | 行为 |
| --- | --- |
| 菜单 → 设计 → **UG BlockStyler (DLX) 设计器**（`Ctrl+Alt+X`） | 当前文件是 .dlx 就打开它，否则新建空对话框 |
| 命令面板 | `UG BlockStyler (DLX) 设计器`（命令 id `view.dlxDesigner`） |
| 拖文件进 IDE | `.dlx` 拖入 → 直接进设计器 |
| 工程树双击 / 右键 | `.dlx` 默认进设计器；右键另有"用文本编辑器打开" |
| 新建文件模板 | "UG / NX → BlockStyler 对话框 (.dlx)"，生成的是真实结构 |
| 新建工程模板 | "BlockStyler 对话框（.dlx + C#）"，`.dlx` 同源生成 |

---

## 3. 界面与能力

- **左：块工具箱**。55 个真实块类型，按 容器 / 显示 / 输入 / 选择 / 表格 / 尺寸 分类，支持搜索。双击加到选中容器，或拖到画布/树上。
- **中上：画布**。按 NX 的排布自上而下画（这不是绝对坐标编辑器）。点击选中、拖到容器里改归属；不改变块顺序的东西一律不画。
- **中下：结构树**。完整块树，拖到容器节点上可改父级。
- **右：属性表**。按 `General / Block Specific / Attachments / Callbacks / Catalog` 分组折叠；顶部搜索框可按属性名过滤。
  - 枚举是下拉（选项就是文件里的 `<Option>`），逻辑是勾选框，整数/实数直接改文本。
  - **API Name** 单独一行，改名会同步容器槽的 `id/name`（不同步 NX 会丢控件），并做合法性 + 重名校验。
- **下：检查结果**。保存前体检，双击条目定位到块。
- **工具栏**：新建 / 打开 / 保存 / 另存为 / 撤销 / 重做 / 上移 / 下移 / 移入组 / 移出组 / 复制 / 粘贴 / 删除 / 校验 / 预览 / 生成代码。
- **快捷键**：`Ctrl+S` 保存、`Ctrl+Z/Y` 撤销重做、`Ctrl+C/V` 复制粘贴、`Del` 删除、`Ctrl+↑/↓` 调整顺序、双击工具箱添加。
- **预览**：按对话框的 `NavigationStyle` 画"确定/取消/应用"或"关闭"，用于核对整体观感。

撤销是整份文档快照（上限 80 步），任何结构改动、属性改动都可回退。

---

## 4. 保存前体检（DlxValidator）

| 代码 | 级别 | 含义 |
| --- | --- | --- |
| DLX001 | 警告 | `Dialog/@NX` 为空 |
| DLX002 | 警告 | 对话框标题为空 |
| DLX003 | 警告 | 没有任何块 |
| DLX010/011/012 | 错误 | 块缺 id / id 重复 / id 不是合法标识符 |
| DLX020/021/022 | 错误 | API Name 为空 / 非法 / 重复（NX 只认第一个，代码里 GetBlock 会拿空） |
| DLX030 | 警告 | 可见控件没有标题文字 |
| DLX031 | 提示 | 容器是空的 |
| DLX040 | 错误 | 枚举的 `selected` 不在选项里 |
| DLX050 | 警告 | 位图用绝对路径且文件不存在 |
| DLX060 | 警告 | 嵌套超过 8 层 |
| DLX070/071 | 错误 | 容器槽没有 item / 槽 id 与 item id 不一致 |

---

## 5. 代码生成

按 `.dlx` 里的 `AutoGenData` 开关（Initialize / Update / Apply / OK / Cancel / Close / Filter / Dialog Shown）生成回调骨架，默认语言取 `Automation Language`（C# / C++）：

- C#：`NXOpen.BlockStyler`，`CreateDialog("xxx.dlx")` → 每个块按 API Name 取成强类型字段（`Group` / `StringBlock` / `Toggle` / `Selection` …）→ 每个输入块生成 `ValueChanged` 处理函数 → `Main` + `GetUnloadOption`。
- C++：同样结构，`ufusr` 入口 + `theDialog->GetBlock("…")`。

生成的是**骨架**，业务逻辑留 `TODO`；目的是省掉"手抄 API Name"和"按错块类型"这两件最容易出错的事。生成前若有错误级问题会拦住。

---

## 6. 回归入口（可脚本跑）

| 命令 | 作用 |
| --- | --- |
| `--dlxaudit` | 设计器全功能体检 16 项：模板库/新建/加块/改属性/改名（含槽同步）/排序/撤销重做/复制粘贴/删除/移入移出/校验/树画布属性面板/保存重载/代码生成/真实文件。结论写 `logs\dlxaudit.log` |
| `--dlxdesigner [--openfile x.dlx] [--dlxselect API名]` | 打开设计器并截图到 `shots\dlx_designer_shot.png`，用于核对布局与配色 |
| `--dlxscan <目录>` | 把目录下所有 `.dlx` 逐个"读→存→再读"，比对块数与 API 名顺序，证明保存不失真 |
| `--selftest` | 含 3 项 DLX 用例（模板库、新建往返 + 代码生成、真实文件往返） |

本轮实测结果：

- `--dlxaudit`：**16 项全过**。
- `--dlxscan "D:\Program Files\Siemens\NX2406"`：**OK 496 / FAIL 0**，跳过块模板片段 24，块合计 5697。
- `--dlxscan "D:\ChaoFan\Application"`：**OK 276 / FAIL 0**，块合计 6364。
- `--selftest`：**ALL PASSED**。

---

## 7. 已知边界

1. **块模板片段不是对话框**：NX 里 `...\snapy\nx\gui\templates\*.dlx` 这类文件根节点是 `<item>` 或 `<Property>`，是"单个块的样板"。打开时会给明确提示，不当作损坏文件。
2. **画布是结构预览，不是像素级还原**：NX 用块类型 + 顺序 + `Group`/`Column` 等属性排版，没有 x/y 坐标；设计器按同一套规则画，尺寸细节以 NX 实跑为准。
3. **少数块只能占位显示**：树列表、表格、绘图区、收集器在画布上只画类型框，属性仍可编辑。
4. **不处理本地化文本表**：`Translated` / `ListItems` 等属性按原值编辑，不做多语言拆分。
5. **NX 的"块目录"（Catalog）** 相关属性可以改，但不会生成 `.dcf` 之类的目录文件。
