# 调试异常捕获能力审计（2026-12-10）

结论：**不是“所有异常都能完整拿到”**。托管 C# 与 LISP 已经能拿到类型/消息、栈和源码位置；其中 LISP 在 IDE 解释器和插桩调试会话里可精确到文件、行、列，只有 CAD 标准 `load` 受 AutoLISP `*error*` 本身限制；C++/ARX/NX 没有内置源码级异常捕获，仍要靠 VS 附加。

## 1. 能力矩阵

| 场景 | 异常类型/消息 | 内部异常 | 调用栈 | 文件:行 | 列 | 备注 |
|---|---|---|---|---|---|---|
| IDE 调试 C# 插件（netcoredbg） | ✅ 类型 + 消息 | ✅ 本轮补齐 | ✅ DAP 帧 + exceptionInfo 完整栈 | ✅ 第一处有源码的帧 | ❌ | 默认 `filters=all`，first-chance 与未处理都停 |
| IDE 内 LISP 解释器 | ✅ | ❌（LISP 无此概念） | ✅ 函数/文件/行 | ✅ 本轮精确到嵌套表达式 | ✅ | 不再固定报 defun 起始行 |
| AutoCAD 内 AutoLISP（调试会话） | ✅ `*error*` 消息 | ❌ | ✅ `LispFrameRuntime` | ✅ 最后执行行 | ❌ | 依赖插桩轨迹 `LispBreakpointRuntime` |
| AutoCAD 内 AutoLISP（普通加载） | ✅ | ❌ | 部分 | ⚠️ 只有最后加载文件，行号常为 0 | ❌ | `*error*` 本身不提供行号 |
| AutoCAD 内 .NET 插件（未处理） | ✅ 类型 + 消息 | ✅ 本轮补齐 | ✅ `Exception.StackTrace` | ✅ 第一处有 PDB 的帧 | ❌ | 仅未处理异常或主动 `ReportException` |
| ARX C++ / NXOpen C++ / NX .NET | ❌ | ❌ | ❌ | ❌ | ❌ | IDE 只负责构建/启动/加载，源码级调试用 VS 附加 |
| FDCL 窗体事件异常 | ✅ 消息 | ❌ | ❌ | ❌ | ❌ | 目前只写 `Fdcl.log`，未并入“运行期错误”页 |

## 2. 本轮修掉的三个硬缺口

### 2.1 C# 异常只剩一句 “Exception thrown…”

netcoredbg 的 `stopped.text` 只有 `Exception thrown: 'MyEx' in ThrowApp.dll`，没有 message、内部异常和完整栈。现在停止后追加 DAP `exceptionInfo`：

- `details.message` → 真正的异常消息；
- `details.innerException` → 内部异常链；
- `details.stackTrace` → 完整栈（含 `Program.cs:line 4`）；
- 失败时保持原 `stopped.text`，不影响断点流程。

自测样例（真实 netcoredbg + 故意抛 `MyEx("outer-boom", inner "inner-boom")`）：

```text
BEFORE: Exception thrown: 'MyEx' in ThrowApp.dll
AFTER : MyEx: outer-boom
STACK : at P.Boom() in Program.cs:line 4
INNER : InvalidOperationException: inner-boom
```

### 2.2 LISP 函数体内错误只报 defun 行

解释器原来不保留嵌套列表的行号，`(/ x 0)` 在函数第 3 行也会报第 1 行。现在解析出的列表节点带 `Line/Column`，求值时取最内层节点：

```text
(defun fp:bad (x)      ; 1
  (setq y 1)           ; 2
  (/ x 0))             ; 3 ← 现在报 3:3，原来报 1:1
```

### 2.3 CAD 内 .NET 未处理异常没有位置

`CadErrorMonitor` 原来只拼 `Type: Message`。现在补：

- 内部异常链；
- `Exception.StackTrace` 文本；
- `new StackTrace(exception, true)` 找第一处有 PDB 的文件/行，直接写进桥记录，IDE 可跳转。

## 3. 仍然拿不到的内容

- C# 自定义异常字段、`HResult`、线程/进程信息、异步逻辑栈、native 帧；局部变量只取 DAP `scopes[0]`，没有 Arguments/`this` 的独立分组。
- AutoLISP 没有异常对象，`*error*` 只有消息；被 `vl-catch-all-apply` 捕获的错误不会触发 `*error*`，IDE 看不到。
- **LISP 的位置能力本身是够的**：IDE 解释器精确到嵌套表达式的行列，CAD 插桩调试会话精确到最后执行行和函数栈；唯一例外是 CAD 里直接标准 `load` 未插桩源码时，`*error*` 不提供行号，只能拿到消息和最后加载文件。要精确位置，走调试会话即可。
- ARX/NX 的 C++ 异常、访问冲突、NXOpen 内部异常不在 IDE 捕获范围；只能 VS 附加或看宿主日志。
- FDCL 事件处理里的异常目前只进日志，没有统一上报。

## 5. 统一诊断中心（2026-12-10 第二轮）

异常详情补全后，新的问题是“错误散落在三个面板”：C# 异常在“运行期错误”，构建错误在“输出”，
语法问题在“问题”。跨语言排查仍要来回切。现在新增 `DiagnosticHub` + “诊断中心”窗口：

- 统一字段：级别、语言、宿主、阶段、代码、文件/行/列、消息、函数、栈、内部异常、建议、工程路径、重复次数。
- 来源：
  - 构建：`dotnet build` / MSBuild（C#、C++/ARX/GRX、NX C++、NX C#）、AutoLISP 语法检查、FDCL 编译；
  - 运行：AutoCAD/ZWCAD/GstarCAD 回传的 LISP/.NET 错误、IDE 本地 LISP 解释器错误；
  - 调试：netcoredbg 异常（含 `exceptionInfo`）、FDCL 打包异常、DCL 解析失败。
- 构建覆盖：C#、C++/ARX/GRX、NX C++、NX C#、AutoLISP 语法检查、FDCL 编译、DCL 解析。
- 多宿主构建：同一套 `FreeDebugger` / `FreeFdclRuntime` 已能分别编译 AutoCAD、ZWCAD、GstarCAD 三个平台；
  `BuildAndCopy.ps1 -Mode 2` 三平台全部成功并部署。
- 去重：同文件/行/列/代码/消息/宿主只保留一条，`RepeatCount` 累加，避免构建循环刷屏。
- 过滤：级别、语言、宿主、关键字；双击跳源码；可复制详情、导出 Markdown。
- 入口：菜单“调试 → 诊断中心（全语言 / 全宿主）”，命令 `diagnostics.center`。

当前覆盖矩阵：

| 语言 / 技术栈 | 构建诊断 | 运行诊断 | 源码定位 |
|---|---|---|---|
| C# / .NET | ✅ CS/MSB/NU | ✅ netcoredbg + CAD 未处理异常 | ✅ PDB 文件行 |
| C++ / ARX / GRX / NX Open C++ | ✅ C/LNK/MSB | ⚠ 仅宿主日志/崩溃日志，需 VS 附加 | ✅ 编译错误文件行 |
| AutoLISP | ✅ LSP 语法 | ✅ `*error*` + 插桩轨迹 | ✅ 文件:行:列（IDE 解释器） |
| FDCL | ✅ 编译/许可证 | ⚠ 回调错误进 `FdclErrorLog`，未统一带行号 | ⚠ 表单/控件名，无源码行 |
| DCL | ✅ 解析错误进诊断中心 | — | ⚠ 解析器给的行列有限 |
| UG NX（C# / C++） | ✅ MSB/CS/C++ | ⚠ 无内置运行时桥，靠 NX 日志 | ✅ 编译错误文件行 |

## 6. 自测

- IDE `--selftest` **45 条全通过**；其中：
  - `LISP 异常带位置` 现在断言函数体内 `Line=2` 且 `Column>1`；
  - `C# 调试器异常停机解析` 新增 `exceptionInfo` 的消息/内部异常/完整栈断言；
  - `统一诊断总线` 覆盖 C#/C++/LISP/链接错误、异常上报、去重、Markdown 导出。
- 真实 netcoredbg 样例验证通过（上节输出）。
- `BuildAndCopy.ps1 -Mode 2 -NoPause`：IDE + FreeDebugger（AutoCAD/ZWCAD/GstarCAD）+ FreeFdclRuntime
  （net48/net8、三平台）+ FreeFdclHost 全部构建成功，部署 `D:\FreePressIDE`，应用 Smoke 启动成功。
- `ProjectMgmtCheck` 输出 `PROJECT-MGMT: ALL PASSED`。
- `--menutest` 输出 `MENUTEST: ALL PASSED`，其中新增“诊断中心窗口可构造/布局”一项，防止窗口构造时才暴露的 XAML/绑定错误。

## 7. 建议的后续优先级

1. C# 异常详情面板：把 `exceptionInfo` 的 `details` 结构化显示（类型/消息/内部异常/栈），而不是拼进一行。
2. LISP 错误暂停时带变量快照（现在错误中断只有错误文本，没有当时的局部变量）。
3. FDCL 事件异常接入 `CadErrorMonitor`，与 LISP/.NET 错误同页显示。
4. ARX/NX 只做“构建 + 启动 + 命令注入”，不承诺源码级异常捕获；需要时明确提示用 VS 附加。
