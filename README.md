# FreePressIde — AutoLISP / C#.NET 双工程 IDE（net9.0-windows）

**简体中文** | [English](README.en.md)

[![license](https://img.shields.io/badge/license-GPL--2.0-blue.svg)](LICENSE)
[![build](https://github.com/haotaer/FreePressIDE/actions/workflows/build.yml/badge.svg)](https://github.com/haotaer/FreePressIDE/actions/workflows/build.yml)
[![Gitee](https://img.shields.io/badge/Gitee-mirror-c71d23.svg)](https://gitee.com/haotaer/FreePressIDE)

> **开源说明**
> 1. 本项目以 **GPL-2.0** 发布（全文见 [LICENSE](LICENSE)），衍生作品需同样开源。
> 2. 代码**绝大部分由 AI 编程助手生成**，作者负责提出需求、审阅与实测，详见 [NOTICE.md](NOTICE.md)。
> 3. 用到的开源组件（AvalonEdit / Roslyn / HandyControl / SQLite / netcoredbg 等）与许可证列在 [NOTICE.md](NOTICE.md)。
> 4. 若认为仓库内容侵犯你的权益，请在 Issues 提出，核实后 **48 小时内删除或改写**。

同一个窗口里同时管理、编辑、构建、调试两类工程：

| 工程类型 | 入口 | 构建 | 调试 |
|---|---|---|---|
| C#/.NET | `*.sln` / `*.csproj` / 目录 | `dotnet build`（sln 级） | netcoredbg（DAP），条件/命中/日志断点 |
| AutoLISP | `*.fplisp` / Visual LISP `*.prj` / 目录 | 全工程语法检查（LspCore 检查器） | 内置解释器：按工程顺序加载、F9 断点、F10 单步、变量/调用栈 |
| 混合 | 一个 `sln` 里同时挂 csproj 与 prj，或同目录两类文件 | 按当前目标分发 | 按当前目标分发 |

工程类型由 `src/Project/IdeProjectInfo.cs` 统一判定，不再靠扩展名临时猜；两条链路共用同一套菜单、工程树、编辑器、输出面板与快捷键。

## 目录结构

```
FreePressIde/
├── src/
│   ├── UI/Wpf/        App.xaml、MainWindow（工程树/编辑/构建/调试统一入口）、PromptDialog、BreakpointEditDialog
│   ├── Editing/       AvalonEdit 编辑器封装：CodeEditor（C#/XAML/AutoLISP 高亮·补全·波浪线）、Roslyn 补全/诊断、断点渲染
│   ├── Debug/         C# 断点调试：CSharpDebugger（netcoredbg DAP 客户端）、CSharpDebugWindow（控制/变量/栈）
│   ├── Lisp/          LispDebugSession（工程级 LISP 调试会话：多文件加载、断点、单步、局部变量/栈）
│   ├── Project/       IdeProjectInfo（统一工程模型）、ProjectLoader（sln/csproj/fplisp/prj/目录 → 树）、
│   │                  LispBuildService（LISP 工程检查，输出格式与 dotnet build 一致）、BuildRunServices
│   ├── Xaml/          XAML 预览窗口、WPF 拖拽设计器、图片资源查看器
│   ├── Dcl/           DCL 解析/序列化（DclModel、DclTileTypes）、离屏渲染（DclRenderer）、
│   │                  预览窗口（DclPreviewWindow）、可视化设计器（DclDesignerWindow）、
│   │                  .lsp 内嵌 DCL 提取（DclExtractor）、`--dcltest` 回归
│   ├── Ai/            AI 接入层：IdeTools（37 个 ide_* 工具 + JSON Schema）、McpServer（stdio JSON-RPC）、
│   │                  LspServer（AutoLISP/DCL 语言服务器）、ApiServer（HTTP JSON API）、
│   │                  CliRunner（命令行）、SkillLibrary（技能库）、AiAgent（模型+工具回环）、
│   │                  OpenAiClient（函数调用）、AiChatWindow（IDE 内面板）、AiSelfTest
│   ├── Features/      GitService（git CLI 服务层）、GitWindow（源代码管理面板）、IdeCommand（命令面板/快速打开/大纲）、
│   │                  ListPickerWindow（QuickPick）、GitSelfTest
│   └── SelfTest.cs    `--selftest` 无界面回归
├── tools/handshake_test.py   真实进程握手测试（LSP/MCP/HTTP API/CLI 各起一个子进程跑协议）
├── FreePressIde.csproj
├── BuildAndCopy.bat   编译脚本入口（调用 .ps1）
├── BuildAndCopy.ps1   编译/发布/部署/冒烟
└── app.manifest
```

依赖的纯托管 Lisp 核心库位于 `D:\FreePress\LispCore`（net9.0：解析/检查/补全/自研求值器）。

## 构建与部署

```
BuildAndCopy.bat          # 1 仅编译 / 2 发布并部署到 D:\FreePressIDE（默认，仓库外）
dotnet build FreePressIde.csproj -c Release
```

### 在线编译（GitHub Actions）

仓库自带解决方案 [`FreePressIDE.sln`](FreePressIDE.sln)，只收**不依赖 AutoCAD 程序集**的工程，
所以在一台干净的 Windows 机器或托管 runner 上就能整份编过：

```
dotnet build FreePressIDE.sln -c Release
```

| 解决方案里的工程 | 框架 | 说明 |
|---|---|---|
| `FreePressIDE.csproj` | net9.0-windows | IDE 主体 |
| `FreeFdclHost/FreeFdclHost.csproj` | net8.0-windows | FDCL 独立 UI 宿主 |
| `tools/ide-selftest` | net9.0-windows | 81 项功能自检 |
| `tools/odcl-ide-check` | net9.0-windows | DCL 补全/诊断检查 |
| `tools/cpp-ide-check` | net9.0-windows | C++ 二次开发检查 |
| `tools/fdcl-runtime-check` | net48 | 61 类控件运行时检查 |

`FreeFdclRuntime`、`FreeDebugger` 需要 AutoCAD 的 `AcMgd/AcDbMgd/AcCoreMgd` 与 ObjectARX SDK，
**不在这个 sln 里**：它们各自单独编，CI 里作为可选 job（见 [GIT-GUIDE.md](GIT-GUIDE.md) 第六节）。

流水线 [`.github/workflows/build.yml`](.github/workflows/build.yml)：

- `sln`：`windows-latest` 上编译整个解决方案并跑 `ide-selftest`，产物上传；
- `fdcl`：设置仓库变量 `CAD_SDK_ROOT` 后才跑，编 `FreeFdclRuntime`（net48 + net8）；
- `debugger`：设置仓库变量 `OBJECTARX_ROOT` 后才跑，编 `FreeDebugger`。

后两个默认跳过是设计如此：托管 runner 上没有 AutoCAD 程序集，硬编必然失败。

## 命令行

```
FreePressIde.exe --open "D:\FreePress\BuildVLX\FreePress.prj"   # 启动即打开该工程
FreePressIde.exe --open <工程> --openfile <文件>                 # 打开工程并直接打开某个源码文件
FreePressIde.exe --check "D:\FreePress\BuildVLX\FreePress.prj"  # 无界面做一次 LISP 检查，写 ide_check.log
FreePressIde.exe --selftest                                     # 无界面回归，写 ide_selftest.log
FreePressIde.exe --menutest                                     # 菜单/命令/快捷键有效性核对，写 ide_menutest.log
FreePressIde.exe --open <工程> --openfile <lsp> --uitest          # 跑一遍 GUI 调试链路并截图（回归用）
FreePressIde.exe --autoshot [--open <文件>]                      # 2 秒后离屏截图 autoshot.png（渲染验证）
FreePressIde.exe --diag                                         # 渲染诊断（帧率/尺寸/定时截图）
FreePressIde.exe --mcp [--cwd <目录>]                            # MCP 服务器（stdio）
FreePressIde.exe --lsp [--cwd <目录>]                            # LSP 服务器（stdio）
FreePressIde.exe --api [端口] [--token <口令>]                    # HTTP JSON API（默认 8737，只监听 127.0.0.1）
FreePressIde.exe --cli <子命令> ...                              # 命令行入口（help 里列全部子命令）
FreePressIde.exe --gittest / --gitshot [--repo <目录>]           # Git 回归 / 打开 Git 面板并截图
FreePressIde.exe --aichat / --dcldesigner                        # 打开 AI 面板 / DCL 设计器并截图
FreePressIde.exe --dcldesigner --dclselect 4                     # DCL 设计器：选中第 4 个控件，验证属性表填充
FreePressIde.exe --designer --designerfile <xaml> --dsselect TextBox   # XAML 设计器：按类型选中，验证"点控件出属性"
FreePressIde.exe --autoshot --actbar 3                           # 截图前先点活动栏第 3 格（扩展入口）并记录结果
FreePressIde.exe --cadtest [启动] [--cadrun <lsp>]               # CAD 连接诊断（可选真启动 + 真加载验证），写 ide_cadtest.log
FreePressIde.exe --singlefile <x.cs>                             # 验证"单文件也能构建运行"，写 ide_singlefile.log
FreePressIde.exe --open <工程A> --open2 <工程B> --switch <工程A>   # 多工程并存与切换（回归用）
FreePressIde.exe --open <文件> --caret 12,8                      # 把光标放到指定行列（截图验证括号高亮）
```

## DCL：预览与可视化编辑

编辑器打开 `.dcl` 后，右键或「工具」菜单里有两个入口：

- **DCL 预览**（`DclPreviewWindow`）：按 DCL 的 row/column 流式规则离屏排版，画成位图，不启动 AutoCAD 就能看效果；可切缩放。
- **DCL 设计器**（`DclDesignerWindow`）：左工具箱（dialog/row/column/boxed_*/radio_*/edit_box/list_box/popup_list/toggle/radio_button/button/image_button/slider/text/paragraph/image/spacer/errtile/ok_cancel 等）、中间画布（选中即高亮）、右上结构树、右下属性表、底部源码页；增删改控件后回写 DCL 源码。

`.lsp` 里用 `(write-line "...")` 拼出来的 DCL（本工程 `Free_Circles.lsp` / `Free_Filter.lsp` / `Free_Environment_Init.lsp` / `Free_LayerBatchConvert.lsp` 都是这种写法）同样支持：`DclExtractor` 会把静态段拼回整段 DCL、把 `(strcat ...)` 动态段标注为"动态"并给出行号，再交给同一个预览/设计器。

可直接加载的 DCL / FDCL 全功能示例（全瓦片、参数表单、`fdcl:ui-*`、`.fdcl` 文件工程）见 [`examples/README.md`](examples/README.md)。

### DCL 设计器能做什么

| 能力 | 入口 | 说明 |
|---|---|---|
| 选中控件看属性 | 画布上单击 | 属性表 `属性 / 值 / 类型` 三列；未选中时显示空态说明 |
| 改属性 | 双击值单元格 | 改完自动回写 DCL 源码；「添加」「删除」增删属性行 |
| 加控件 | 工具箱双击 / 拖到画布 | 按 dialog 类型过滤 |
| 调层级 | 上移 / 下移 / 包一层行 / 包一层分组列 / 移出容器 | 直接改 `column` / `row` / `boxed_column` 结构 |

> 拖动已有控件改绝对位置在 DCL 里没有意义（DCL 是行列流式布局），所以不做拖拽，
> 换位置靠上面这几个结构操作。

## XAML 设计器（`WpfDesignerWindow`）

双击 `.xaml` 或 `Ctrl+Alt+X` 打开：左结构树 / 中画布 / 右属性 / 顶部工具带。

- **点任意控件都出属性**：挂在 `PreviewMouseLeftButtonDown`（隧道阶段）而不是 `MouseLeftButtonDown`
  —— `TextBox` / `Button` / `CheckBox` / `ComboBox` 的类处理器会把冒泡阶段的事件标成 Handled，
  以前点 TextBox 右边永远空白就是这原因。选中同时 `e.Handled = true`，避免在画布误输入。
- **几何编辑带**：`X` `Y` `宽` `高` 四个输入框。`Canvas.Left/Top` 是附加属性，属性网格反射不到，
  所以单独做一条；Enter/失焦写回，拖动和方向键时实时同步。
- **排布**：左/右/水平居中、上/下/垂直居中（单选对齐画布，多选对齐组边界）、
  水平/垂直等距（按实际宽高算间隙，首尾不动）、等宽/等高（以第一个选中为准）、
  置顶/置底/上移一层/下移一层、删除。
- **多选**：`Ctrl` / `Shift` 追加选择；方向键整体平移（`Shift` 步长 10px），撞边一起停。
  选中框靠 `Canvas.LayoutUpdated` 同步，避免"选中那一刻 `ActualWidth` 还是 0"缩成小点。
- **工程里的 xaml 也能开**：`x:Class` 先剥掉（否则 `XamlReader` 报「类名称与实际类型不匹配」）；
  事件处理器（`Click="Btn_Click"`）按 `XamlParseException` 的 `LineNumber/LinePosition` 逐个剥掉
  再重试（否则报「无法从文本创建 Click」），状态栏写「已忽略 N 处」；
  根元素是 `Window` / `UserControl` 时取其 `Content` 当画布（外壳不参与设计）。
  `DockPanel`/`Grid` 子元素没有 `Canvas.Left/Top`，按各自高度**纵向顺排**落位，不是叠在一起。
  引用了当前程序集不存在的资源/自定义控件的 xaml 仍会失败，红字会说明。

## AI 接入（MCP / LSP / HTTP API / CLI）

四个入口能力完全一致，底层都是同一份 `IdeTools`（37 个 `ide_*` 工具），所以模型/客户端换一个不用重写：
AI 客户端走 MCP，编辑器走 LSP，CAD 插件 / Python / 网页这类"非 AI 客户端"走 HTTP API，脚本与 CI 走 CLI。

**1) MCP** — 给 Claude Desktop / Cursor / Cline 等客户端：

```json
{ "mcpServers": { "freepress": {
    "command": "D:\\FreePress\\IDE\\FreePressIde.exe",
    "args": ["--mcp", "--cwd", "D:\\FreePress"] } } }
```

**2) LSP** — 给 VS Code / Neovim / Zed / Emacs：

```
FreePressIde.exe --lsp --cwd D:\FreePress
```

支持 `completion` / `hover` / `definition` / `references` / `prepareRename` / `rename` / `signatureHelp` / `formatting` / `rangeFormatting` / `foldingRange` / `documentSymbol` / `workspace/symbol` / `semanticTokens/full` / `codeAction` / `publishDiagnostics`，`autolisp` 与 `dcl` 两种文档都走同一套（DCL 走 DclParser：大纲、折叠、诊断、补全瓦片/属性）。打开即索引，未保存的新文件也能跳定义。

`codeAction` 给三类修复：**补右括号**（按缺几个补几个）、**加 `*error*` 保护**（生成现场保存/恢复骨架并插到 defun 里）、**生成未定义函数存根**（把调用了但没定义的函数按调用点参数列表补 `(defun ...)`）。

VS Code 侧（任意 LSP 客户端扩展均可，例如 vscode-languageclient 模板）：

```json
{ "language": "autolisp", "command": "D:\\FreePress\\IDE\\FreePressIde.exe",
  "args": ["--lsp", "--cwd", "${workspaceFolder}"] }
```

**3) HTTP API** — 给 CAD 插件（.NET/COM/VBA）、Python、网页这些非 AI 客户端：

```
FreePressIde.exe --api 8737 [--token 口令]
```

| 方法 | 路由 | 说明 |
|---|---|---|
| GET | `/health`（或 `/ping`） | 存活检查，返回工具数/技能数 |
| GET | `/tools` | 工具清单与参数 schema |
| POST | `/tools/{name}` | 调用任意 `ide_*` 工具，body 即工具参数 |
| POST | `/chat` | 走模型（需在 AI 面板里配好端点与 Key） |
| GET/POST | `/skills`、`GET/DELETE /skills/{name}`、`POST /skills/{name}/apply` | 技能管理 |
| POST | `/lsp/diagnostics`、`/dcl/render` | 直接取诊断 / 渲染 DCL 成 PNG |
| GET | `/openapi.json` | OpenAPI 3.0.3，可直接导进 Postman / 生成客户端 |

默认只监听 `127.0.0.1`（CAD 与 IDE 同机时最省事）；要跨机必须先加 `--token`，客户端带 `X-Api-Token: <口令>` 或 `Authorization: Bearer <口令>`。所有路由都带 CORS 头，网页里可直接 fetch。

**4) CLI** — 给脚本 / CI / agent：

```
FreePressIde.exe --cli check <工程|目录|文件> [--json]    全工程 LISP 检查（CI 用；单文件也支持）
FreePressIde.exe --cli format <文件> [--wide] [--write]
FreePressIde.exe --cli outline <文件> [--json]
FreePressIde.exe --cli eval "(+ 1 2)"
FreePressIde.exe --cli dcl-parse <dcl> [--json]
FreePressIde.exe --cli dcl-extract <lsp|目录> [--json]
FreePressIde.exe --cli dcl-format <dcl> [--write]
FreePressIde.exe --cli dcl-png <dcl> --out x.png [--scale 2]
FreePressIde.exe --cli skill-list / skill-show / skill-new / skill-apply
FreePressIde.exe --cli git-status / git-diff / git-log / git-stage / git-commit / git-branch
FreePressIde.exe --cli tools
FreePressIde.exe --cli call <工具> --json "{...}"
```

**5) IDE 内 AI 面板** — 「工具 > AI 助手」（`AiChatWindow`）：可勾选"带上当前文件"/"允许调用 IDE 工具"，模型通过函数调用直接读写工程、跑语法检查、渲染 DCL；工具栏「技能」按钮把技能渲染成提示词填进输入框。`OpenAiClient` 兼容任何 OpenAI 协议端点（含本地 Ollama / vLLM，端点里带 `localhost` 时按本地处理，可不填 Key）。设置存在 `~/.freepress/ai.json`。

AI 菜单里还有三个内联动作（对选中代码）：**解释 Ctrl+Alt+E** / **改写** / **加注释**。

## 技能（Skill）

一个技能就是一个目录下的 `SKILL.md`：

```
<技能名>/SKILL.md
---
name: autolisp-error-guard
description: 给 AutoLISP 命令补 *error* 保护与现场恢复
tools: ide_read_file, ide_lisp_check
---
正文（可写步骤、约束、示例；支持占位符 {file} {selection} {project} {args} {kind}）
```

三级优先级，同名覆盖：工程级 `<工程根>/skills` > 用户级 `~/.freepress/skills` > 内置。
也支持 `<根>/*.md` 扁平写法（一个 md 就是一个技能，取文件名当技能名）。

- 内置 5 个：`autolisp-error-guard`、`autolisp-dcl-dialog`、`autolisp-review`、`csharp-autocad-command`、`git-commit-message`。
- 创建：`--cli skill-new <名字> [--desc ...] [--from <已有技能>] [--scope 工程|用户]`；也可让 AI 调 `ide_skill_new`（`from=` 复制已有技能再改）。
- 套用：`--cli skill-apply <名字> [--args 补充要求]` 输出渲染后的提示词；MCP 客户端则走 `prompts/list` / `prompts/get`（Claude Desktop 的斜杠命令、Cursor 的 @ 命令就是这两个方法）。
- 删除：`ide_skill_delete` / `DELETE /skills/{name}`，内置技能不可删。

## Git

「Git」菜单或 Ctrl+Alt+G 打开源代码管理面板（`GitWindow`）：分支栏（切换/刷新/拉取）、左变更列表（`● 暂存` / `○ 未跟踪`，鼠标悬停看完整路径）、右差异预览与提交日志、底部提交框（`提交` 只提交暂存区 / `全部提交` 相当于 `git commit -a`）、状态栏。

服务层是 `src/Features/GitService.cs`，直接调 git CLI（不引 LibGit2Sharp）。几个 Windows 上必须处理的点：`-c core.quotepath=false`（中文路径不乱码）、`-c i18n.commitEncoding=UTF-8 -c i18n.logOutputEncoding=UTF-8`（中文提交信息不乱码）、`GIT_PAGER=cat`、`GIT_TERMINAL_PROMPT=0`（不会卡在凭据输入）、`--` 分隔路径（防参数注入）、`status --porcelain=v1 -z`、`commit -F -`（多行提交信息走 stdin）。

AI 侧对应 10 个工具：`ide_git_status`、`ide_git_diff`、`ide_git_log`、`ide_git_stage`、`ide_git_commit`、`ide_git_branch`、`ide_git_checkout`、`ide_git_blame`、`ide_git_history`、`ide_git_sync`（pull/push/stash/stash-pop/init）。

仓库结构、提交信息规范、GitHub + Gitee 双远端推送、`gitee.com:443` 超时等常见问题，
见 [GIT-GUIDE.md](GIT-GUIDE.md)。

## 回归自测

全部是无界面的，退出码 0 即通过：

```
FreePressIde.exe --selftest    # 工程识别/建树/LISP 检查/多文件求值/断点      -> ide_selftest.log
FreePressIde.exe --exttest     # VS Code 兼容层：插件扫描/tmLanguage→XSHD/主题  -> ide_exttest.log
FreePressIde.exe --dcltest     # DCL 解析/往返/内嵌提取/离屏渲染 PNG           -> ide_dcltest.log
FreePressIde.exe --aitest      # 37 个工具 schema/MCP 握手+prompts/技能库/LSP 全方法 -> ide_aitest.log
FreePressIde.exe --gittest     # 临时仓库跑 init/status/stage/commit/diff/blame/分支 -> ide_gittest.log
FreePressIde.exe --menutest    # 右键菜单/命令面板/快捷键提示的有效性        -> ide_menutest.log
FreePressIde.exe --projtest    # CAD lsp/arx/c#/dcl/opendcl/fdcl + UG grx/c#/C++/NXOpen
                               # 全流程：新建→识别→建树→体检→真编译→调试方案 -> ide_projtest.log
python tools\handshake_test.py # 真实子进程握手：LSP/MCP/HTTP API/CLI 四通道
```

`--aitest` 里的 MCP 与 LSP 用内存流跑完整交互，`handshake_test.py` 则真的把 exe 当服务器起进程、按 Content-Length 帧收发，两条路都过了才算"客户端能接上"。断言一律按响应 `id` 取帧（`FrameById`）——早先用"整段里出现某个 uri"判断，`definition` 返回空数组时也会误报 PASS。

`--menutest` 专治"看着有、点了没反应"，核对四件事：

1. 七种工程节点（工程根 / 文件夹 / `.lsp` / `.cs` / `.xaml` / `.dcl` / 已删除）都能构造出右键菜单，Header 非空、无重复、无相邻分隔线；
2. 大纲 / 构建输出 / 查找引用 / 监视四个面板都有非空右键菜单；
3. 命令面板 Id 唯一、都有标题，并按来源分组统计（内置 104 条 + 各扩展贡献）；
4. **界面声明的每个 `InputGestureText` 都真的在按键表里实现**。

截图类回归：`--autoshot`（主界面）、`--gitshot`（Git 面板）、`--dcldesigner`（DCL 设计器）、`--aichat`（AI 面板），产物是 `D:\FreePress\*_shot.png` + 同名 `.log`（`.log` 里那行 `DumpUiState()` 用来分辨"没渲染"还是"没数据"）。`DumpUiState()` 现在还会打印 `wrap=` / `fontSize=` / `recent=` / `panel=`，用来确认界面偏好真的被读进来了。

三条**交互类**回归（光看截图看不出"点了有没有反应"，所以日志里回写结论）：

| 命令 | 日志里看什么 |
|---|---|
| `--autoshot --actbar 3` | `actbar 3: clicked=3 label=… tabs=… selected=…` |
| `--designer --designerfile <xaml> --dsselect TextBox` | `handled=True selected=True panel=visible`（五种控件都要这样） |
| `--dcldesigner --dclselect 4` | `select 4: selected=… attrs=N rows=N` |

`--dsselect` / `--dclselect` 的点击**必须放在截图那一拍**执行：设计器 `Loaded` 里还会
`LoadExample()` 重建画布，早一拍选中会被覆盖掉。

## 快捷键

| 键 | 作用 |
|---|---|
| F5 | 开始调试 / 继续（按当前工程类型自动选 LISP 或 C#） |
| F10 | 单步 |
| Shift+F5 | 停止调试 |
| Ctrl+F5 | 运行（LISP：加载工程并执行入口命令；C#：dotnet run） |
| Ctrl+Shift+F5 | 在 CAD 中调试运行（断点生效，暂停窗口在 AutoCAD 内） |
| Ctrl+Alt+F5 | 加载到 CAD：选版本、新开或附加，自动 NETLOAD 后加载工程 |
| Ctrl+B | 构建 / 检查 |
| F9 | 切换断点（.cs 与 .lsp 通用） |
| Ctrl+Enter | 求值选中 / 当前行 |
| Ctrl+O / Ctrl+S / Ctrl+Shift+S | 打开 / 保存 / 全部保存 |
| Ctrl+N / Ctrl+W | 新建文件 / 关闭当前标签页 |
| Ctrl+P / Ctrl+Shift+P | 快速打开文件 / 命令面板 |
| Ctrl+Shift+O / Ctrl+Shift+F / Ctrl+Shift+H | 大纲 / 在工程中查找 / 在工程中替换 |
| Ctrl+Tab / Ctrl+Shift+Tab | 下一个 / 上一个标签页 |
| Ctrl+1 … Ctrl+9 | 跳到第 N 个标签页 |
| Ctrl+Alt+G | 源代码管理（Git）面板 |
| Ctrl+Alt+A | AI 助手面板 |
| Ctrl+Alt+E | AI 解释选中代码 |
| Ctrl+Alt+D / Ctrl+Alt+P / Ctrl+Alt+X | DCL 设计器 / DCL 预览 / XAML 设计器 |
| Ctrl+Alt+F | 函数库 |
| Ctrl+G / F12 / Shift+F12 / F2 | 转到行 / 转到定义 / 查找引用 / 重命名符号 |
| Ctrl+F / Shift+Alt+F / Ctrl+/ | 查找替换 / 格式化文档 / 切换行注释 |
| Alt+↑ / Alt+↓ | 上移 / 下移当前行（或选中行） |
| Shift+Alt+↓ | 向下复制当前行 |
| Ctrl+Shift+K | 删除当前行 |
| Alt+Z | 切换自动换行 |
| Ctrl+= / Ctrl+- / Ctrl+0 | 放大 / 缩小 / 重置字号 |

快捷键的显示与实现必须一致：菜单上写出来的组合键，`MainWindow_PreviewKeyDown` 里都要有分支，
`--menutest` 的第 4 项就是这条的自动化回归（`Ctrl+Z`/`Ctrl+Y` 由 AvalonEdit 内置处理，视为已实现）。

## 右键菜单

工程树与四个面板都支持右键，右键会先选中目标再操作，避免"右键 A 却操作了 B"。

**工程树**（按节点类型给不同项）

| 节点 | 菜单项 |
|---|---|
| 工程根 | 在资源管理器中显示 / 复制完整路径 / 新建文件 / 新建文件夹 / 刷新 / 构建此工程 / 工程属性 |
| 文件夹 | 在资源管理器中显示 / 复制完整路径 / 新建文件 / 新建文件夹 / 刷新 |
| `.lsp` | 打开 / 用文本编辑器打开 / 在 CAD 中加载 / 显示 / 复制路径 / 加入工程 / 从工程移除 / 重命名 / 删除 |
| `.cs` | 打开 / 用文本编辑器打开 / 显示 / 复制路径 / 加入工程 / 从工程移除 / 重命名 / 删除 |
| `.xaml` | 打开 / **在 XAML 设计器中打开** / 用文本编辑器打开 / 显示 / 复制路径 / 加入工程 / 移除 / 重命名 / 删除 |
| `.dcl` | 打开 / 用文本编辑器打开 / **在 DCL 设计器中打开** / 显示 / 复制路径 / 加入工程 / 移除 / 重命名 / 删除 |
| 已删除的节点 | （该项没有可用操作） |

**面板**

- 大纲：转到定义 / 复制名称 / 查找引用 / 重命名符号
- 构建输出：复制选中行 / 复制全部输出 / 跳到对应位置 / 清空
- 查找引用：复制选中行 / 跳到该引用 / 清空结果
- 监视：重新求值 / 复制表达式 / 删除这一项 / 添加监视 / 清空全部

删除走回收站（`Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile`），不是直接抹掉。

## 主题与界面偏好

主题选择、面板分页、自动换行、字号、最近文件/工程都记在 `%USERPROFILE%\.freepress\ide.json`，
重启自动恢复。以前这几项要么硬编码浅色（切深色重启就丢）、要么只在内存里（"打开最近"永远说没有），
现在统一走 `src/UI/Wpf/IdeSettings.cs`。

主题实现细节（资源键、`IdeTheme` 用法、为什么 TabItem/ListBoxItem 必须换模板）见
[`docs/THEMING.md`](docs/THEMING.md)。

## 文档在哪

| 文件 | 给谁看 | 内容 |
|---|---|---|
| [`docs/USER-GUIDE.md`](docs/USER-GUIDE.md) / `.html` | 使用者 | 完整操作流程：打开→编辑→构建→运行→调试，含空态说明与排错表（IDE 里按 `F1` 直接打开 HTML 版） |
| [`docs/FLOW-CHECK.md`](docs/FLOW-CHECK.md) | 维护/交接 | 22 条主流程的核对清单：命令、判定标准、已知限制 |
| [`docs/THEMING.md`](docs/THEMING.md) | 改界面的人 | 主题三层结构、踩过的坑、视觉回归入口 |
| [`docs/DEBUGGING.md`](docs/DEBUGGING.md) | 排查问题 | 日志位置、CAD 桥、调试引擎 |
| [`docs/DEBUG-ENGINE.md`](docs/DEBUG-ENGINE.md) | 维护调试器的人 | 插桩格式、函数调用栈帧、运行期错误中心与错误文件格式 |
| [`docs/CAD-LOAD.md`](docs/CAD-LOAD.md) | 维护 CAD 集成的人 | 插件统一位置、自动 NETLOAD、多实例桥分流、按文档装 *error* |

命令面板默认只列**本 IDE 能执行的 104 条内置命令**；装了 VS Code 扩展后它们声明的几百条界面命令
依赖扩展的 Node 运行时、本 IDE 跑不了，统一收在「扩展 → 扩展提供的命令（仅查看）」里，
点了会说明原因，不再把可用命令埋在噪音里。


## 运行 LISP：跑在 AutoCAD 里，还是只跑在 IDE 里

这两件事以前是混在一起的：点「运行」走的是 IDE 进程内的解释器，日志写"加载成功"，
但 AutoCAD 里什么都不会发生 —— 没有定义命令、没改图纸，用户自然认为"提示成功、实际没生效"。

现在的规则：

| 入口 | 实际执行位置 | 会不会改 CAD |
|---|---|---|
| 运行（`F5`/工具栏「运行」） | **AutoCAD 进程内**（文件桥 → CAD 侧插件执行 `(load ...)`） | 会 |
| 调试（断点/单步） | IDE 内解释器（断点、变量、调用栈都在 IDE 里算） | 不会 |
| 本地预览（运行时的「否」分支） | IDE 内解释器 | 不会 |

点「运行」时如果 CAD 没开，会弹三选一：**是**＝启动 AutoCAD 并在其中加载、**否**＝本地预览、
**取消**＝不做。状态栏右侧常驻一个 CAD 指示灯（已连接 / 已启动但未加载桥 / 未启动），
每 3 秒刷新一次，不会再出现"以为连上了其实没连"。

CAD 侧的桥插件是 `FreeDebugger.dll`。IDE 会：

1. 沿目录向上找这个 DLL（部署时它在 `D:\FreePress`，开发时在仓库根）；
2. 往 `HKCU\Software\Autodesk\AutoCAD\<版本>\<产品>\Applications` 登记自动加载
   （`LOADCTRLS=2`），下次 CAD 启动自动挂桥；
3. 已经启动但没挂桥时，用「工具 > AutoCAD 连接 > 复制 NETLOAD 命令」把
   `(command "_.NETLOAD" "...")` 粘到 CAD 命令行即可。

「工具 > AutoCAD 连接」里还有检查连接、启动并连接、登记自动加载三个入口。

### 桥插件版本握手（为什么"改了没生效"）

`FreeDebugger.dll` 一旦被 AutoCAD NETLOAD 就被锁在进程里，**换不掉**：升级 IDE 后必须
关掉 CAD → 重开 → 重新 NETLOAD。为了不让用户以为"改动没生效"，心跳文件里带了协议号：

- CAD 侧每次心跳写 `pid|ticks|协议版本`（当前 `2`，代表脚本文件名带源文件名）；
- IDE 侧 `CadConnection.Probe()` 比对心跳版本与自己的 `LispBridge.ProtocolVersion`，
  对不上就置 `CadProbe.StalePlugin`，状态栏显示 `CAD：已连接 (PID x) · 桥插件旧版`（警告色），
  首次点「运行」再弹一次说明并给出重启步骤。

临时脚本名现在是 `script_<id>__<源文件名>.lsp`（`LispScriptRunner.ScriptPath(id, friendlyName)`），
所以 AutoCAD 命令行里那行 `(load ...)` 一眼能看出加载的是哪个文件；结果文件仍按 id 命名。

## 活动栏（最左 48px 竖条）

`MainWindow.ActivityBar.cs`。主窗口第一列就是它，第二列才是「工程 / 大纲」页签容器。

| 项 | 来源 | 行为 |
|---|---|---|
| 工程 / 大纲 | 内置 | 切左侧页签，带文字标签与选中竖条 |
| 扩展图标 | 扩展 `contributes.viewsContainers` 的 `activitybar` 分组 | 点开在左栏新增 `ext:<id>` 页签 |

- 图标解析：`.svg` 用 `XDocument` 遍历 `<path d="...">` → `Geometry.Parse` → `GeometryGroup`
  （`FillRule.Nonzero`）单色填充；`.png`/`.jpg` 直接 `BitmapImage`；`$(codicon-id)` 或文件不存在时退化成首字。
- 扩展项**不显示文字**（标题常长到被截成 `AutoLIS...`），只留 ToolTip；同 id 去重。
- `ReloadExtensions` 之后调 `RebuildActivityBarExtensions()`，图标随扩展增减刷新。
- 点开的页签里不伪造视图内容，而是写：来自哪个扩展 / 声明了哪些视图 / 为什么是空的 / 可用命令前 8 条
  （视图能用自带面板替代的，直接给替代入口）。
- 回归：`--autoshot --actbar <n>` 会先点第 n 格再截图，日志写 `clicked= label= tabs= selected=`。

## 文件选项卡

每个打开的文件一个标签，标签右边有 `✕`；未保存时标题前多一个 `●`。

| 操作 | 入口 |
|---|---|
| 关闭当前 | `✕` / `Ctrl+W` / `Ctrl+F4` / 鼠标中键点标签 |
| 关闭其他 / 右侧 / 全部 | 右键标签，或「文件」菜单同名项 |
| 切换 | `Ctrl+Tab` / `Ctrl+Shift+Tab` / `Ctrl+PageDown` / `Ctrl+PageUp` |
| 跳到第 N 个 | `Ctrl+1` … `Ctrl+9` |
| 复制路径 / 在资源管理器里显示 | 右键标签 |

批量关闭时如果有多个未保存文件，只弹**一次**询问（保存 / 不保存 / 取消）。
关闭逻辑收敛在 `CloseTabsCore`，菜单、右键、快捷键走同一条路径，
所以"关闭其他"不会绕过未保存确认。

标签头是 `StackPanel(TextBlock + Button)` 而不是字符串：以前 `tab.Header = "● " + title`
会把整个头替换成字符串，关闭按钮就没了 —— 改标题必须走 `UpdateTabHeader`。

## 多工程并存与切换

一个 IDE 里可以同时开 LISP 工程和 .NET 解决方案：

- 「工程 > 已打开的工程」列出全部已打开工程，当前项前面是 `●`，点一下就切过去；
- 左侧工程树**同时显示所有已打开工程**：两个以上时套一层「🧱 解决方案（N 个工程）」，
  当前工程带 `●` 且加粗（`_projectRoots` 缓存每个工程解析出的根，重建树时全部挂上 ——
  以前 `PopulateTree` 每次只挂最后一个，打开第二个工程时第一个会从树上消失）；
- 切换后**构建目标、运行目标、调试目标、查找范围、AI 工作区根目录**全部跟着换
  （它们都读同一个"当前工程"）；
- 「关闭工程」只关当前这个，如果还有别的会自动切过去，不会把界面清空；
- 状态栏工程指示会写「共 N 个工程」，避免看着像只有一个。

## 单独的文件（不属于任何工程）

- `.lsp`：直接打开就能运行/调试/检查；运行按上表走 CAD 或本地预览，文件集合就是当前文件。
- `.cs`：构建/运行/调试时会在 `%TEMP%\FreePressIde\singlefile\<hash>_<名字>\` 生成一个最小
  `csproj`（用 `<Compile Include="绝对路径">` 直接引用原文件，不复制源码），
  然后照常 `dotnet build` / `dotnet run` / netcoredbg。改了源码立即生效，删掉临时目录也无副作用。
- 其它类型（`.dcl` / `.xaml` / 文本）：有各自的预览/检查入口，不参与"运行"。

### 怎么一眼看出按钮作用在谁身上

状态栏第三格是「目标」，它就是构建/运行/调试真正作用的对象，三种取值：

| 状态栏显示 | 含义 | 按钮实际做什么 |
|---|---|---|
| `目标：工程 C# · Foo → Bar.cs` | 当前文件属于某个 `.csproj` | 构建该 csproj / `dotnet run` 它 |
| `目标：工程内 LISP · xxx.lsp` | 当前文件属于当前 LISP 工程 | 全工程语法检查 / 送 CAD 执行 |
| `目标：AutoLISP · APP（未打开文件，按工程）` | 没开文件，但有选中工程 | 按整个工程处理 |
| `目标：单文件 LISP · xxx.lsp` | 只是**打开的文件**，不属于任何工程 | 只处理这一个文件 |
| `目标：单文件 C# · xxx.cs（自动建临时工程）` | 同上，C# 侧 | 为它生成临时 csproj 再编译 |
| `目标：不可构建 · xxx.txt（纯文本）` | 纯文本 | 按钮禁用/提示原因 |
| `目标：—（未打开文件或工程）` | 什么都没有 | 明确提示，不静默失败 |
| 尾巴带 `· 类库，不能运行` | 目标是 `OutputType=Library`（如 `FreePresstools`） | 「运行」给说明并问是否改为构建，不执行 `dotnet run` |

区分规则（`DescribeTarget` / `IsLispTarget` / `ResolveBuildTarget`）：

1. 当前选中工程 → 工程优先，工程类型决定走 LISP 还是 .NET；
2. 没有工程 → 看当前编辑器文件：`.lsp` 是单文件 LISP，`.cs` 是单文件 C#；
3. 当前文件在磁盘上能找到对应的 `.csproj` → 用那个 csproj（比构建整个 `.sln` 快），
   状态栏仍归到"工程"，因为按钮作用的是工程；
4. 都没有 → `目标：—`，按钮会给出明确提示而不是静默失败。

"单文件"状态用**强调色**显示，切换标签页/切换工程时会实时刷新；
把鼠标悬停在「构建 / 运行 / 调试」按钮上，ToolTip 也会带上同一个目标描述。

## 两类工程的日常流程

**AutoLISP**

1. 「工程 > 打开解决方案/工程」选 `.fplisp` / `.prj`，或「打开文件夹」选 `D:\FreePress\APP` 这类目录。
2. 工程树按工程声明顺序展示文件，★ 为启动文件；`Ctrl+B` 做全工程语法检查，双击诊断跳到出错行列。
3. 在 `.lsp` 里 `F9` 设断点，`F5` 开始调试：底部「调试」页显示局部变量与调用栈，编辑器高亮当前行。
4. 「工程 > 保存为 LISP 工程…」可把当前打开的一组 `.lsp` 打包成 `.fplisp`。

**C#/.NET**

1. 打开 `.sln` / `.csproj`（或「新建 C# 工程」）。
2. `Ctrl+B` 调 `dotnet build`，错误双击跳转；`F5` 自动构建 + 启动 netcoredbg。
3. 断点支持条件表达式 / 命中计数 / 日志断点（调试中增量同步）。命中后底部「调试」页会填出
   局部变量与调用栈（此前 C# 停下后这两栏是空的）。

**类库工程（`OutputType=Library`）**

`FreePresstools` / `LispCore` / `FreePressUG` 这类工程没有程序入口点，`dotnet run` 会失败并弹出
SDK 原文「无法继续进行项目……当前 OutputType 为 'Library'」。现在 `ProjectTargetInfo`
会先读 csproj 判断（`OutputType` / `TargetFramework` / 是否 SDK 风格 / 是否 CAD 插件），
不可运行时不启动进程，而是把结论写进「运行输出」并问是否改为「构建」：

- **CAD 插件类库**：构建后用 `工具 → AutoCAD 连接 → NETLOAD` 加载 DLL，在 CAD 里执行命令验证；
- **.NET Framework 的 exe**：`dotnet run` 不支持，IDE 改为直接启动 `bin\<配置>\` 下最新的 exe；
- **.sln**：自动改用其中的启动工程（`_project.CsprojPath`），不把 sln 交给 `dotnet run`。

回归入口：`FreePressIde.exe <工程> --runcheck`，结论写 `%LOCALAPPDATA%\FreePressIde\logs\ide_runcheck.log`。

## 二次开发工程模板（CAD / UG）

「工程 > 新建工程 > 二次开发工程模板」按下面的类型建工程。模板不只是生成文件：建完会**自动打开工程和首个源码/设计器**，目录识别、工程树、构建按钮都按对应类型工作。

| 平台 | 类型 | 工程文件 | 构建方式 |
|---|---|---|---|
| CAD | AutoLISP（可带 DCL/FDCL 对话框） | `.prj` / `.fplisp` | `Ctrl+B` 全工程 LISP 语法检查，`F5` 送 CAD 调试 |
| CAD | DCL 对话框 | `.prj` | 不需要编译，运行时由 AutoLISP 加载 `dcl` |
| CAD | OpenDCL | `.prj` | 不需要编译；`.odcl` 用 OpenDCL Studio 建（IDE 只读/预览/转 FDCL） |
| CAD | FDCL | `.prj` | 不需要编译，IDE 内可视化编辑 `.fdcl` |
| CAD | ObjectARX C++ | `.vcxproj` | MSBuild x64，需 `AcadSdkRoot`；产出 `.arx` |
| CAD | C# .NET（AutoCAD 插件） | `.csproj` | `dotnet build`，按 `AcadVersion` 输出到 `bin\Release\<版本>\` |
| UG/NX | GRIP / GRX | 无（目录工程） | 由 `gripnc` 编译；IDE 执行目录里的 `build*.ps1`，没有则给出说明 |
| UG/NX | NXOpen C# | `.csproj` | `dotnet build`，`NXOpen` 从 `NXBIN\managed` / `UGII\managed` / `UGOPEN` 自动探测 |
| UG/NX | NXOpen C++（UFUN） | `.vcxproj` | MSBuild x64，`UgRoot` 指向 NX 根，链接 `libufun/libnxopencpp/libugopenint` |
| UG/NX | BlockStyler | `.csproj` + `.dlx` | `dotnet build` 后把 dll + dlx 复制到 `application`（NX 2306+ API） |

几条容易踩的：CAD C# 要选 `AcadVersion`（2015–2026），工程会去 `AcadSdkRoot` 找对应 `AcCoreMgd/AcDbMgd/AcMgd`；ARX/UG C++ 直接用工程文件也能单独 `msbuild`（不再依赖脚本传参）；GRIP 目录没有工程文件，构建按钮走目录脚本而不是报"没有可构建目标"。

自测：`tools\project-mgmt-check\ProjectMgmtCheck.exe` 会把 10 个模板全建一遍并做真编译，输出 `PROJECT-MGMT: ALL PASSED`；IDE 内置 `--selftest` 也含同一条链路。

## 工程文件管理（改文件不再只动磁盘）

以前在工程树里新建/改名/删除，只改磁盘，工程文件（`.prj`、`.csproj`、`.vcxproj`）里的 `file=` / `<Compile Include>` / `<ClCompile Include>` 不会跟着变，下次构建就少文件。现在所有入口（工程树右键、新建文件、命令面板、AI 工具）都走同一层 `ProjectFileEditor`：

- **加文件**：`.prj` 写 `file=相对路径`；老式 csproj 写 `<Compile Include>`；vcxproj 按扩展名落到 `ClCompile`/`ClInclude`/`None`；SDK 风格 csproj 自动包含，只提示不重复写。
- **改名/移动**：同时改所有已打开工程里的引用；跨盘保留绝对路径，同盘写相对路径。
- **删除**：先摘掉工程文件里的引用，再送回收站，不留“指向不存在文件”的条目。
- **规范路径**：`工程 > 规范工程文件路径` 把绝对路径批量改成相对路径，工程可整目录拷贝。
- **工程体检**：`工程 > 工程体检`（`PreflightWindow`）检查失效引用、CAD 各版本 SDK、`AcadSdkRoot` 声明、ARX inc/lib、NX 托管程序集、`UGOPEN\uf.h`、GRIP 编译器、MSBuild，并支持一键修复（清引用 / 切到本机已装 CAD 版本 / 补 SDK 路径）。
- **多版本构建**：工程属性里勾选的 CAD 版本会真正展开成多条 `dotnet build -p:AcadVersion=... -p:AcadSdkRoot=...`，逐版本统计成功/失败；没勾选时回退 csproj 里的 `AcadVersion`。
- **构建失败诊断**：MSB4019/1006、LNK1104/2019、C2664、C4819、CS0246 等直接给“改哪里”的建议，输出在构建日志对应错误行下面。
- **工作区恢复**：退出时记住已打开工程与活动工程，下次启动自动恢复；工程目录用 `FileSystemWatcher` 监听（700ms 节流，忽略 bin/obj/.git/.vs），外部改名/新增会自动刷树。
- **模板下一步**：建完模板弹出“需要什么 / 产出什么 / 怎么加载 / 下一步”，并可一键构建或打开目录；CAD 目标列表直接显示本机 SDK 有没有。
- **AI 工具**：`ide_project_add_files` / `ide_project_remove_files` / `ide_project_rename_file` / `ide_project_preflight`，AI 改工程结构和人点右键走同一套逻辑。

已知边界：`.odcl` 仍是 OpenDCL Studio 私有格式（不伪造）；GRIP 本机没有 `gripnc.exe` 时只能验证模板与脚本；DCL/OpenDCL/FDCL 未做宿主 CAD 内的 UI 级自动化。

详见 `docs/PROJECT-MGMT-2.0-2026-12-09.md`。

## FDCL 二进制 / 加密 / 内嵌 LSP

FDCL 不再只能是明文 `.fdcl`：

- **FDB1 二进制**：Deflate + 可选 AES-256-CBC，HMAC-SHA256 先验后解；密码来自参数或 `FREEPRESS_FDCL_KEY`。
- **CAD 运行时直接读**：`FdclProjectLoader` 识别 `.fdb`，`FdclJsonReader` 在 net48 下也能解析设计器 JSON（以前读 `.fdcl` 是 0 个对话框）。
- **内嵌 LSP**：`工具 > FDCL 打包 > 导出内嵌 LSP`，生成 `(fdcl:embed-load base64 key form)`，不用再单独分发文件；运行时落到临时目录后走正常加载，事件/断点一致；同一进程重复加载复用缓存，不重复写盘。
- **许可证（FDB2）**：可选到期天数、绑定本机、备注，签名段跟在主 MAC 之后；过期/换机拒绝加载，`FdclReadOptions.EnforceLicense=false` 仅供排障。
- **增量编译**：`.fdb.cache` 按对话框记 SHA-256，源文件没变直接跳过；改一个窗体只报告并复用其余 JSON。
- **入口**：`工具 > FDCL 打包`、工程树双击 `.fdb`、命令 `fdcl.pack`。

## 工程调试（CAD / UG 联动）

工程属性新增“调试（CAD / UG 联动）”：宿主 exe、启动命令、联动 FDCL、FDCL 键、环境变量、启动参数。

- `工具 > 工程调试方案`（`project.debugPlan`）按工程类型给出宿主、构建步骤、`NETLOAD`/`arxload`/`(load)`/`NX Open` 命令和 FDCL 加载命令，可一键构建/启动宿主/复制命令，并可生成 AutoCAD `.scr` 启动脚本+报告文件。
- C# 异常停止时补 `exceptionInfo`：类型/消息、内部异常、完整栈；AutoLISP 错误精确到嵌套表达式的行/列；CAD 内 .NET 未处理异常带 StackTrace 与第一处 PDB 行号。能力边界见 `docs/DEBUG-EXCEPTION-AUDIT-2026-12-10.md`。
- **诊断中心**（`调试 > 诊断中心` / `diagnostics.center`）：把 C#、C++/ARX/GRX/NXOpen、AutoLISP、FDCL 的构建/运行/调试错误汇总到一张表，带语言/宿主/阶段/文件行列/栈，支持过滤、双击跳转、复制和 Markdown 导出。
- F5 插件调试会采用工程属性里的宿主与环境变量，不再只存不用。

详见 `docs/FDCL-BINARY-2026-12-09.md`。


## 编辑器能力（对标 LispDebugger 的迁入清单）

LispDebugger 里的编辑能力已全部并入 `src/Editing/CodeEditor.cs`，语法高亮与补全链路保持原样
（AvalonEdit 高亮定义 + Roslyn/Handy 补全 + LISP 内置函数库 + 悬停签名 + 波浪线诊断）。本轮补齐的是：

| 能力 | 入口 | 说明 |
|---|---|---|
| 括号高亮 + 配对 | 光标落在括号上 | 独立渲染层画 1 字符圆角块，字符串/注释里的括号不参与匹配 |
| 跳配对括号 | `Ctrl+Shift+\` | 找不到配对时状态栏提示，不静默 |
| 当前行底色 | 自动 | 跟随光标，深浅主题各自取色 |
| 当前单词其它出现 | 自动 | 同屏标出同一标识符的所有位置 |
| 书签 | `Ctrl+F2` / `Shift+F2` / `Ctrl+Shift+F2` | 切换 / 下一个 / 上一个 |
| 选区整块缩进 | `Tab` / `Shift+Tab` | 无选区时仍是普通 Tab |
| 在下方插入一行 | `Ctrl+Shift+Enter` | 沿用当前行缩进 |
| 折叠状态 | 自动 | 重算折叠区后按原状态恢复，不会被输入打断 |
| 按括号扩选 / 收缩 | 命令面板 `edit.extendSelection` | 逐层往外、往里 |
| 文档内重命名 | 命令面板 `edit.renameInDocument` | 词边界整体替换（工程级跨文件重命名仍是 `F2`） |

## 加密与混淆

「工具 > 加密 / 混淆」两个页签，等级都可在界面上调。

**.NET（ConfuserEx）**

- 等级 1 轻：只重命名，公共成员不动；等级 2 标准：+ 控制流；等级 3 强：+ 引用代理 / 反调试 / 防篡改。
- 会自动把**目标框架对应的 .NET 运行时与参考程序集目录**挂成 `probePath`。不挂的话 net5+ 的程序集
  会在 Name analysis 阶段因为解析不到 `System.Runtime 9.0.0.0` 的 `RefSafetyRulesAttribute` 整批失败。
- **不启用 `constants` / `resources`**：这两个保护在本机 ConfuserEx 1.7.0-alpha + .NET 5+ 上会写出
  无法加载的程序集（运行时 `BadImageFormatException: Enclosing type(s) not found`），实测必现。
  所以工程里也不写 `preset`（`normal` 预设会带上它们），改成逐个列举可用的保护项。
- 产物目录会附带拷贝 `*.runtimeconfig.json` / `*.deps.json`，否则 net5+ 的 dll 拷出去跑不起来。
- 无界面校验入口：`FreePressIde.exe --obftest <模块> [1|2|3] [输出目录]`，退出码 0 表示成功。

**AutoLISP（`LispPacker`）**

- 三级：只去注释 / 再压缩空白 / 再改形参名。第三级会做等价校验：语法诊断不增加、`defun` 名字集合一致、
  字符串常量逐字节一致、括号骨架指纹一致，任何一项不符就中止，不会产出"看着加密了但跑不通"的文件。

**AutoLISP 编译（`LispVlxBuilder`，`Ctrl+Shift+B`）**

- 生成 `.prj` + `.scr`，再调 `acad.exe /nologo /nossm /b <scr>` 走 `MAKELISPAPP` 出 VLX；没有 `.prv`
  时只逐文件 `vlisp-compile` 出 FAS，并在日志里说明怎么补 `.prv`。
- 实测结论：`accoreconsole /s` 里 `vlisp-compile` **不产生 FAS**（交互命令没被消费），必须用完整 `acad.exe /b`；
  `MAKELISPAPP` 还要求 `LISPSYS=1`。

## 本机 AI 探测与扩展管理

- 「工具 > AI 软件探测」：扫描 MCP 客户端（Claude Desktop / Cursor / Windsurf / VS Code / CodeBuddy / Trae /
  Cline / Continue）与本地推理服务（Ollama / LM Studio / Jan / LocalAI / GPT4All），可一键把本 IDE 的 MCP 条目
  写进对方配置（先备份 `.bak`，只动同名条目），或把探测到的端点设为 IDE 自己的 AI 端点。
- 「工具 > 扩展管理」：左栏列扩展，右栏三页 ——
  **详情**（版本/入口/错误/贡献）、**设置**（由 `contributes.configuration` 自动生成控件：
  布尔=勾选框、`enum`=下拉、数字/字符串=输入框，改完即写 `~/.freepress/extensions.json` 的 `values`，
  只记录与默认值不同的项，可一键恢复默认）、**功能项**（命令/视图/语言/语法/片段/主题清单，
  命令标题会先按 `package.nls*.json` 把 `%key%` 展开成中文再进命令面板）。
  启用/禁用（写进 `~/.freepress/extensions.json`，重启后仍生效）、重新加载、打开目录也在这里。
- 扩展视图（`contributes.viewsContainers`）**不会**在界面上伪造图标：视图内容要靠扩展的 JS 渲染，
  本 IDE 没有 Node 运行时，所以只在「功能项 → 视图」里列出 id 与标题。

## 持久化

主题、最近工程（8 个）与最近文件（10 个）、面板分页、字号/换行、断点设置都写在
`~/.freepress/ide.json`（`FREEPRESS_IDE_CONFIG` 可重定向）。导入的主题会**复制**到
`~/.freepress/themes/<名字>.json`，启动时扫这个目录注册，所以重启后仍是上次用的主题；
找不到时会明确提示并回退，不再静默变浅色。

## 已知边界

- LISP 断点只在**顶层 form** 命中（解释器逐 form 执行），函数体内部暂不支持逐行单步。
- LISP 断点在加载该文件时生效，调试中修改断点需重新开始调试。
- 每个 `.sln` 里的多个 C# 工程，构建/运行/调试使用第一个 csproj（可在工程树双击切换到具体工程）。
- LSP040（函数体内重定义同名函数）在 IDE 构建里降级为警告：AutoLISP 允许该写法，命令内重定义 `*error*` 很常见。
- DCL 预览按字符宽/行高估算（`width`/`edit_width`/`height` 的 DCL 语义），不等同 AutoCAD 里的真实字体度量，极端紧排布局会有几像素差。
- DCL 里 `(strcat ...)` 动态拼的控件（如 `Free_Filter.lsp` 的孔径列表）在提取结果中标记为"动态"，预览只渲染可静态解析的部分。
- LSP 的 `workspace/symbol` 上限 200 条，避免大工程一次吐出上万条把客户端噎住。
- **扩展活动栏只出图标，不出视图内容**：视图由扩展 JS 渲染，本 IDE 没有 Node 运行时；
  点开的页签会说明来源/视图/为什么空/可用命令，不伪造内容（见「活动栏」一节）。
- **两个设计器都没有撤销栈**：批量调排布前先保存一版；改错了到右下角源码页用编辑器自己的
  `Ctrl+Z` 回退，再「重新生成源码」/重新载入。
- **DCL 设计器不支持拖动改位置**：DCL 是行列流式布局，不是绝对坐标，换位置用
  上移/下移/包一层/移出容器。

## 系统要求

- Windows 10/11 x64
- .NET 9 Desktop Runtime
- netcoredbg 优先从程序集同目录 `netcoredbg\` 加载，回退到 `D:\FreePress\DLL\netcoredbg`

## 许可证与声明

- 许可证：**GNU General Public License v2.0**，全文见 [LICENSE](LICENSE)。
- 纯 AI 编程声明、第三方组件清单、商标说明、侵权处理方式：见 [NOTICE.md](NOTICE.md)。
- OpenDCL 兼容层的版权与 GPL-2.0-or-later 声明：见 [LICENSES/OpenDCL.txt](LICENSES/OpenDCL.txt)；本项目不包含其源码或二进制。
- 仓库操作（分支、提交规范、双远端、常见报错）：见 [GIT-GUIDE.md](GIT-GUIDE.md)。

