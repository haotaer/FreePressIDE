# 异常处理与防崩溃设计（FreeDebugger / FreeFdclRuntime）

目标只有一条：**任何一处业务代码出错，都不能让 CAD 进程消失**。用户正在画的图往往还没存盘，
进程一没就全丢了；而且 CAD 三家（AutoCAD / 中望 ZWCAD / 浩辰 GstarCAD）都没有 .NET 的
"未处理异常"对话框兜底，托管异常逃到宿主就是直接退出。

实现分三层，每层都假设下面一层会失手。

---

## 1. 全局兜底（最外层）

| 位置 | 类 | 装的钩子 |
| --- | --- | --- |
| FreeDebugger | `Core/CrashGuard.cs` | `AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`、`Dispatcher.UnhandledException` |
| FreeFdclRuntime | `AutoCAD/FdclGuard.cs` | 同上 |

关键约定：

- **只接自家的异常**。`Dispatcher.UnhandledException` 里先看栈帧里有没有
  `FreePress*` / `FreeFdcl*` / `FreeDebugger*` 程序集，没有就把 `Handled` 留给 CAD。
  替 CAD 掩盖它自己的 bug 只会让问题更难查。
- `AppDomain` 级别只落盘，不改行为（那一步已经注定要退出，改也没用）。
- `TaskScheduler` 级别调 `SetObserved()`，避免后台任务异常升级成进程级错误。
- 崩溃日志：FreeDebugger 写 `%TEMP%\FreeLispDebugger\crashes\crash-yyyyMMdd.log`，
  FDCL 写 `%APPDATA%\FreePress\crashes\crash-yyyyMMdd.log`，单文件 2MB 自动换序号。
  崩溃路径上**不调 CAD API**（避免二次崩溃）。

## 2. 入口包裹（中间层）

凡是 CAD 命令、LISP 原语、WPF 事件、Idle 回调这类"外部可以直接打进来"的入口，都包一层：

- FreeDebugger：`CrashGuard.Run(context, Action)` / `Run<T>(context, Func<T>, fallback)`。
  `LispBreakpointRuntime` 的 `BreakPoint` / `TracePoint` / `RulePoint` / `RaisePause`
  全部是"公开外壳 + `*Core` 实现"，外壳捕获异常写崩溃日志。
- FreeFdclRuntime：`FdclGuard.Run/Run<T>/Handle`；
  `FdclLispApi.Guard(name, func)` 兜住所有 `[LispFunction]`；
  `FdclExtension.OnFirstIdle` 的 catch 以前是空的，现在会记日志并进 `FdclGuard.Handle`。

只有一个例外必须往外抛：调试器的"停止"信号（`InvalidOperationException` 且消息为
`FREE_LSP_DEBUG_STOP`），否则停止命令失效。`LispBreakpointRuntime.IsStopMessage` 负责识别。

## 3. 对话框回调（最里层，FDCL 专有）

FDCL 的一次点击是这样走的：WPF 事件 → `host.RaiseEvent` → `SendStringToExecute` →
LISP 处理函数 `c:Proj/Form/Tile#OnClicked`。原来的实现只 `princ` 一行
`[Fdcl] handler failed`，三个问题：说不清哪个控件、坏回调会被回环刷屏、按"确定"失败时表单照样关掉。

现在的规则：

1. **回调失败必须留痕**：`FdclErrorLog` 记处理函数名、消息、表单、时间，保留最近 20 条，
   同时写 FDCL 主日志。
2. **连续失败 5 次的回调暂停使用**（`FdclErrorLog.DisableThreshold`），派发时直接跳过并提示；
   成功一次就清零，`(fdcl:clear-errors)` 手动复位。这样"点击 → 校验 → 校验不通过 → 再点击"
   的死循环不会把 CAD 拖住。
3. **按钮回调失败时表单不关**。`fdcl:_evbtn` 只在处理函数成功返回后才
   `(fdcl:form-close form "accept")`。以前是无论成败都关，用户看到"点了确定、界面没了、
   数据没保存、也没报错"。

> AutoLISP 的一个坑（实测，写在这里免得后人再踩）：`vl-catch-all-apply` **拦不住
> "无函数定义"**，那个错误会直接把错误抛到顶层、整条表达式作废。所以派发前要用
> `(eval sym)` 判断符号有没有绑定（`fdcl:_fnp`），不能拿 `vl-catch-all-apply` 去试。

## 4. 错误现场与排错入口

| 入口 | 作用 |
| --- | --- |
| `LSPDBG_ERRINFO` | 打印最近一次 CAD/LISP 错误快照：时间、来源、分类、友好说明、建议、文件行、命令、栈、图纸名、平台、ERRNO、现场变量、最近轨迹 |
| `LSPDBG_ERRBREAK` | 开关"出错即暂停"，仅在调试会话（`LispBreakpointRuntime.Enabled`）内生效 |
| `FDCLINFO` | 现在包含"回调异常"段：累计次数、被停用的回调、最近 5 条错误、内部异常拦截次数、崩溃日志目录 |
| `(fdcl:error-report)` | 同上摘要的字符串版，脚本可读 |
| `(fdcl:last-error)` / `(fdcl:error-count)` / `(fdcl:clear-errors)` | 最近一条 / 次数 / 复位 |
| `(fdcl:callback-enabled "名")` / `(fdcl:note-callback-ok "名")` | 查询是否被停用 / 手工标记成功 |

用户还可以绑 `*fdcl-error-handler*` 接管错误提示：

```lisp
(defun my-error-handler (name msg)
  (princ (strcat "\n[我的插件] " name " 出错：" msg))
)
(setq *fdcl-error-handler* 'my-error-handler)
```

钩子自己抛异常也会被吞掉，不会反过来影响派发。

## 5. 无界面宿主（accoreconsole / 批处理）

`FdclInstaller` 里所有会碰 `Application.AcadApplication`、`Preferences.Files`、
`GetSystemVariable("TRUSTEDPATHS")` 的调用，在"没有主窗口"的宿主里**直接跳过**。

这不是洁癖：这些调用在 accoreconsole 里的失败形式是**访问违例（0xC0000005）**，
`try/catch` 拦不住，整个进程直接消失（实测 AutoCAD 2025 的 accoreconsole，NETLOAD 后崩在
`Install → EnsurePaths`）。判定结果会缓存，判定前不清空；自启动加载时若窗口还没建好，
第一次 Idle 会 `ClearHeadlessVerdict()` 重新判定。

无界面下仍然可用的：`FREEPRESS_FDCL_SELFTEST_FILE=<路径>` + `FDCLTEST`，会把自检报告写成文件，
适合放进 CI 做回归。

## 6. 验证方式（真实执行过）

在 AutoCAD 2025 的 `accoreconsole` 里 NETLOAD `FreePressIde.Fdcl.dll` 并手工 `load` 垫片：

| 场景 | 结果 |
| --- | --- |
| 正常回调 | 执行、打印、无报错 |
| 回调内 `(car 1)` 报错 | 记录一条、命令行一行提示、CAD 存活 |
| 回调未定义 | 记录 "no function definition"、CAD 存活 |
| 同一回调连错 5 次 | 第 5 次后停用；第 6 次直接跳过、计数不再增长 |
| `(fdcl:clear-errors)` | 回调恢复可用 |
| 按钮回调失败 | 表单保持打开，提示 "handler did not complete; form stays open." |
| 退出码 | 全过程 0（无崩溃） |

## 7. 2026-12-21 加固：所有入口与后台线程都不许漏异常

目标：FDCL 自身的任何异常（参数错误、界面事件异常、后台线程异常、宿主通信异常）都只能在 FDCL 日志里出现，不能抛回 CAD 主线程/消息循环/其他线程。

1. **`[LispFunction]` 全量入口外壳**：CAD 侧 237 个注册名（205 个方法）全部有最外层 `try/catch`：
   `FdclLispApi` 55 个沿用 `Guard()`；`FdclCadApi` 81、`FdclDclApi` 33（双注册 65 名）、`FdclUiApi` 25、`FdclUiState` 10、`DclCompatApi.Call` 1
   统一捕获并调用新增的 `FdclGuard.LispError(name, ex)`：返回 nil、计数、写 `; error: name: message`、记 FDCL 主日志；
   只有异常栈/类型属于自家程序集时才写崩溃文件，普通 LISP 调用参数错误不刷盘。
2. **调度器兜底增强（`FdclGuard`）**：
   - `IsOurCode` 现在识别：自家程序集异常类型、异常栈帧、内层异常链（`TargetInvocationException` / `TypeInitializationException`）以及 `AggregateException`；
   - 程序集判定收紧为 `FreePress*` / `FreeFdcl*` / `FreeDebugger*` / `FreePressIde.Fdcl`，不再把任意 `Fdcl*` 程序集当成自己人；
   - 新增 `GuardDispatcher(dispatcher)`（幂等）：`Initialize` 挂 CAD 主调度器，`FdclFormHost.BuildCore` 挂窗口实际所在线程的调度器（宿主/预览线程也不是漏洞）。
3. **后台线程（.NET Framework 下线程上未处理异常会直接终止进程）**：
   - `FdclIpcForm.RaiseValue/RaiseClosed` 用 `GetInvocationList()` 逐个订阅者 try/catch，一个坏订阅者不再阻断后面的订阅者，也不外溢；
   - `FdclIpc.ReadEvents` 整个循环 + `finally` 里的关闭/回收全部包住；`ReadReplies`/`Watchdog`/`Prewarm` 线程主体均已有兜底；
   - `FdclIpc.Drain()` 被 Idle 与文档 `CommandEnded/Cancelled/Failed` 调用时走 `SafeDrain/OnCommandBoundary` 捕获并 2s 限频记日志；`DispatchEvents` 外再包一层；
   - `FdclIpc.Request` 整方法捕获异常返回 nil；`Close/CloseAll/Start` 对线程启动与半开进程做清理与保护；
   - `FdclSession.LogLoop` 循环体整体 try/catch（异常后 250ms 继续），`Log()` 自身也不外抛；`UnloadProject` 逐个关窗 try/catch；`DispatchEvent/DispatchEvents` 兜底。
4. **窗口与界面事件**：`FdclFormHost.RaiseEvent/DispatchEventNow`、`window.Closed`、`TimerTick` 的 `RaiseEvent` 捕获并记日志；
   `BuildCore/ShowCore` 包住建窗全过程，`Content` 装载、`HookFormEvents`、`ApplyInitialValues` 单步失败只记日志不让异常外抛；
   `FdclKeyBinding` 三个按键/鼠标/滚轮处理器调用激活函数时捕获（并保护日志委托）。
5. **CAD 命令入口**：`FDCLINIT/FDCLINFO/FDCLCOM/FDCLCOMREG/FDCLTEST/FDCLINSTALL/FDCLUNINSTALL` 全部改为 `FdclGuard.Run(name, ...)`。

**验证**：上述改造后 `FreeFdclRuntime`（net48 + net8）、`FreeFdclHost`、`FreePressIDE` 均 0 错误；
专项隔离验证（net8，反射构造内部 `FdclIpcForm`）8/8 PASS：
`RaiseClosed/RaiseValue` 订阅者抛异常不外溢且后续订阅者仍执行、`IsOurCode` 识别自家帧与内层包装且不误伤外部/测试程序集、
界面回调抛自家异常时 `DispatcherUnhandledException` 被拦下（`intercept 0→1`）且调度器继续执行下一个回调；
`UiPreview selftest` 7) `table=850/850 covered=850/850 aliases=858`、17–23 全 OK；IDE `--fdclaudit` 23/23、`--fdcltest` PASS、`--wiringaudit` `OK 25 / FAIL 0`；net8 冒烟 `SMOKE PASS`。
