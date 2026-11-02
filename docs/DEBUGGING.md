# 调试链路审计（LISP 与 .NET）

审计目标：确认「断点 / 编译 / 运行 / 单步 / 变量 / 调用栈」在两条链路上都真的齐全，
而不是菜单上有个名字、按下去没反应。

审计方式：逐项看实现文件 + 跑一次真实断点会话 + 核对菜单/命令面板/快捷键三处入口一致。

---

## 1. 能力矩阵

| 能力 | AutoLISP | C#/.NET | 实现位置 |
|---|---|---|---|
| 设断点 | F9 / 边距点击 | F9 / 边距点击 | `CodeEditor.ToggleBreakpoint` |
| 条件断点 | ✅ 表达式 | ✅ 表达式 | `LispDebugger.SetBreakCondition` / `CSharpDebugger` |
| 命中计数 | ✅ | ✅ | `CodeEditor.BreakpointProps[line].HitCount` |
| 日志断点（不中断） | ✅ | ✅ | `BreakpointProps[line].LogMessage` |
| 开始 / 继续 | F5 | F5 | `StartOrContinueDebug` |
| 单步跳过 | F10 | F10 | `StepDebug` → `Next`/`Step` |
| 单步进入 | F11 | F11 | `StepInDebug` → `StepIn`/`Step` |
| 单步跳出 | Shift+F11 | Shift+F11 | `StepOutDebug` → `StepOut`/`Step` |
| 异常断点 | —（用 BreakOnError） | ✅ 动态开关 | `CSharpDebugger.SetExceptionBreakpoints` |
| 即时求值 | Ctrl+Enter | ✅ 调试窗口输入框 | `CSharpDebugWindow.DoEvaluate` |
| 停止 | Shift+F5 | Shift+F5 | `StopDebug` |
| 当前行高亮 | ✅ | ✅ | `CodeEditor.SetCurrentLine` |
| 局部变量 | ✅ 面板 | ✅ 面板 | `RefreshWatchList` / `FillCSharpDebugPanels` |
| 调用栈 | ✅ 面板 | ✅ 面板 | 同上 |
| 求值选中/当前行 | Ctrl+Enter | —（C# 用即时窗口） | `EvalSelection` |
| 附加到进程 | AutoCAD 说明页 | netcoredbg 启动即附加 | `ShowAttachHelp` |
| 出错时中断 | ✅ 开关 | —（异常默认中断） | `miBreakOnError` |

## 2. 本轮补的缺口

**C# 停下后，主窗口「局部变量 / 调用栈」两栏是空的。**
`CSharpDebugger` 明明有 `GetStack()` / `GetVariables(frameId)`，但 `OnDebugStopped` 只更新了
编辑器当前行和调试工具栏，没有把这两栏填上。已新增 `FillCSharpDebugPanels()`，
在 `OnDebugStopped` 的 `SafeUi` 里调用，取第一个栈帧的变量。

**断点属性（条件/命中/日志）**：C# 侧在调试中修改条件时，会把该文件的整份断点表重新下发
（`CSharpDebugger.SetBreakpoints`），不用重启会话；LISP 侧因为解释器逐 form 执行，
改条件会在下一次加载该文件时生效（已写进 README 的「已知边界」）。

### 2.1 2026-10-29 强化调试能力

**C# 调试窗口缺少即时求值（Immediate Window）**：`CSharpDebugger` 已有 `Evaluate()` 方法
但 UI 没接入。已在 `CSharpDebugWindow.xaml` 底部新增求值输入框 + 按钮，回车即可在当前栈帧
上下文求值表达式。

**C# 调试缺少异常断点开关**：`setExceptionBreakpoints` 初始传空 filters，无法在异常时中断。
已在工具栏新增「异常时中断」复选框，通过 `CSharpDebugger.SetExceptionBreakpoints()` 动态切换。

**C# 调试缺少步过/步入/步出的区分**：F10 统一调 `StepIn()`，没有 StepOver/StepOut。
已将 F10 改为 `Next()`（步过），新增 F11 → `StepIn()`（步入）、Shift+F11 → `StepOut()`（步出）。

**Pause 按钮在 threadId 未知时失效**：`_runningThreadId` 初始为 -1，`pause` 命令会失败。
已修正为在 threadId 未知时用 1 兜底，并在 `thread` 事件中主动捕获新线程 ID。

**C# 大纲用正则实现，项目已有 Roslyn 语法树版没用上**：
`MainWindow.Features.cs` 里有个本地 `CSharpOutline()` 方法用正则扫描，而 `CSharpOutline.cs`
已经有完整的 Roslyn 语法树实现。已改为优先用 Roslyn 版，正则做兜底。

## 3. 编译与运行

| 场景 | 入口 | 实际命令 |
|---|---|---|
| LISP 语法检查 | Ctrl+B | 内置 `LispSyntaxChecker`（不依赖 CAD） |
| LISP 运行（真实） | 工具栏「运行」 | 文件桥 → CAD 侧 `(load ...)` + 执行入口命令 |
| LISP 运行（本地预览） | 运行对话框选「否」 | 进程内 `LispInterpreter`，不碰 CAD |
| LISP 编译 FAS/VLX | Ctrl+Shift+B | `acad.exe /nologo /nossm /b build.scr` |
| C# 构建 | Ctrl+B | `dotnet build <csproj>` |
| C# 运行 | Ctrl+F5 | `dotnet run --no-build` |
| C# 调试 | F5 | `netcoredbg --interpreter=vscode` |

`netcoredbg` 查找顺序：程序集同目录 `netcoredbg\` → `D:\FreePress\packages\netcoredbg.3.2.0` → `D:\FreePress\DLL\netcoredbg`。

### 3.1 LISP「运行」为什么要走 CAD

进程内解释器只实现了 AutoLISP 语言子集，它能算出 `(+ 1 2)`，但：

- `(command ...)` 没有命令行可发；
- `entget` / `ssget` / `vlax-*` 没有图纸对象可操作；
- `(defun c:XXX)` 只是 IDE 内存里的一个函数，CAD 命令行敲 `XXX` 什么都不会发生。

所以"运行"必须是**在 CAD 进程里 load**，这就是 `src/Lisp/CadConnection.cs` 的作用：

```
IDE 写 %TEMP%\FreeLispDebugger\bridge\req_<id>.txt
        ↓  CAD 侧插件（Application.Idle）取走
CAD 执行 (load "<文件>")，把结果写 resp_<id>.txt
        ↓
IDE 读响应 → 解析 LoadOutcome → 状态栏/运行输出显示真实结果
```

不用 `acedInvoke`：它只在"由 AutoLISP 调进来"的上下文里可用，从 .NET 命令里调用时
连 `(princ)` 都返回 RTERROR(-5001)。文件桥只依赖普通文件读写，CAD 内窗口和独立编辑器能共用。

**验证方式**（不需要人看屏幕）：

```
FreePressIde.exe --cadtest 启动 --cadrun "D:\FreePress\.tmp\cadtest.lsp"
```

它会启动 CAD、等心跳、真实 load，然后用 `(member "C:FPTEST" (atoms-family 1))`
让 **CAD 自己回答**函数在不在。实测输出：桥连接 15 秒、加载 SUCCESS、`FOUND`。
这比"日志写加载成功"可信 —— 曾经就是因为只看日志，才出现"提示成功、CAD 里没有"。

### 3.2 调试为什么不走 CAD

断点、单步、局部变量、调用栈都靠解释器逐 form 求值来算，进程内做才能"住在 IDE 里"，
不用切窗口。代价是它不会改变 CAD 状态。所以：

- 想验证"这段代码在 CAD 里到底行不行" → 用**运行**；
- 想逐行看变量怎么变 → 用**调试**。

会话开始时日志会明确写"本地解释器调试：不进入 AutoCAD"，避免再次误解。

## 4. 结论

两条链路的「设断点 → 编译 → 启动 → 命中 → 单步 → 看变量/栈 → 停止」闭环都通。
唯一的已知限制是 LISP 断点只在顶层 form 命中（解释器逐 form 执行），
这是 LISP 调试器本身的语义边界，不是 IDE 的接线问题。
