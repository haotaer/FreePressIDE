# 加载到 CAD：插件位置、自动 NETLOAD 与多实例

这篇说的是"IDE 怎么把工程放进 CAD"这条链：插件放哪、怎么装进已经在跑的 CAD、
为什么装一次就能覆盖所有图纸、多个 CAD 同时开着时请求怎么不串。

AutoCAD / 中望 / 浩辰三家的平台差异（编译符号、SDK 来源、注册表根键、LISP 求值通道）
集中在 [MULTI-CAD.md](MULTI-CAD.md) 里，本文的机制三家通用。

---

## 一、插件统一位置

CAD 侧插件只有一份来源，跟 IDE 一起发版：

```
<IDE目录>\
  FreePressIDE.exe
  cad\
    acad\       FreeDebugger.dll   （net48，2016–2024 原生；2025 需 2025.1+）
                System.Data.SQLite.dll、ICSharpCode.AvalonEdit.dll、x64\SQLite.Interop.dll
    gstarcad\   FreeDebugger.dll   同上依赖
    zwcad\      FreeDebugger.dll   同上依赖
```

- 由 `FreeDebugger\build-FreeDebugger.ps1` 产出：编译完把 `FreeDebugger.dll`
  连同运行期依赖复制到仓库 `cad\<flavor>\`，再同步到 `bin\Release\net9.0-windows\cad\<flavor>\`。
- IDE 工程用 `<Content Include="cad\**\*">` 把它带进输出与发布目录，所以部署版自带插件。
- 不再需要往 CAD 安装目录塞 dll；`FindBridgeDll()` 优先读 `cad\<flavor>\`，老位置只作兜底。

依赖必须跟 dll 放同一目录：`NETLOAD` 只加载这一个程序集，缺 `System.Data.SQLite.dll`
或 `x64\SQLite.Interop.dll` 时 `IExtensionApplication.Initialize` 会抛异常，
表现是"NETLOAD 没报错，但插件就是不工作"。

---

## 二、为什么 NETLOAD 一次就够（以及为什么还不够）

**.NET 程序集是进程级的。** AutoCAD 一个进程只有一个托管 AppDomain，`NETLOAD` 装进去之后，
这个进程里所有已打开图纸都能调用它注册的命令——不需要、也无法逐文档加载。

**但 AutoLISP 的命名空间是按文档隔离的。** `*error*`、`(setq ...)` 的变量、加载过的 `defun`，
都只属于那张图纸。所以"插件装好了"与"每张图纸都能捕到错误"是两件事：

- 程序集：进程级，一次 NETLOAD；
- `*error*` 监视：每张图纸各一份，必须逐文档装。

插件的做法是：`AcApp.Idle` 里每轮最多给一个文档补装（`Document.SendStringToExecute`，
`activate=false`，不抢焦点），装过的记时间；新开/切换的图纸自动补；脚本重新定义过 `*error*`
（加载工程时很常见）后会把时间线推后，下一轮再包一层——包装本身是幂等的。

---

## 三、往已经在跑的 CAD 里装

`NETLOAD` 没有命令行参数，`FILEDIA=1` 时会弹"选择 .NET 程序集"对话框，自动化就卡住了。
所以 IDE 通过 COM 往目标 CAD 的文档里塞一条 LISP：

```lisp
(progn
  (setvar "TRUSTEDPATHS" (strcat (getvar "TRUSTEDPATHS") ";<插件目录>"))
  (setq fd (getvar "FILEDIA") sl (getvar "SECURELOAD"))
  (setvar "FILEDIA" 0)
  (vl-catch-all-apply 'setvar (list "SECURELOAD" 0))
  (command "_.NETLOAD" "<插件路径>")
  (vl-catch-all-apply 'setvar (list "SECURELOAD" sl))
  (setvar "FILEDIA" fd)
  (princ))
```

- `FILEDIA=0`：把文件对话框换成命令行提示，`(command "_.NETLOAD" "路径")` 才能吃参数；
- `TRUSTEDPATHS`：把插件目录登记为受信任位置，避免"不受信任的程序集"安全框；
- `SECURELOAD=0`：给没配受信任路径的机器兜底，装完立刻还原；
- 整条脚本是单行：`SendCommand` 按命令行输入解析，多行会被拆成多条命令。

COM 入口用 `oleaut32!GetActiveObject`（按 ProgID 拿 ROT 里的实例），
再 `ActiveDocument.SendCommand`。三个必须处理的现实问题：

1. **RPC_E_CALL_REJECTED**：CAD 刚启动或正忙时会拒绝呼叫。这不是失败，隔一秒重发，最多 40 次。
2. **单实例交接**：同一个 `acad.exe` 已经在跑时，再启动只会把请求交给已有进程然后自己退出。
   所以先查同 exe 的进程：有就地对它注入，没有才启动。
3. **同版本多开无法精确指定**：ROT 只暴露"某一个"实例。装完用"新出现的插件心跳"校正目标，
   心跳里的 pid 才是真正装了插件的那个进程。

### 版本可用性

.NET Framework 4.8 编出来的插件在 AutoCAD 2024 及更早版本上是原生支持的；**2025 需要 2025.1 及以上**
（Autodesk 在 2025.1 恢复了 net48 插件支持），2025.0 的净版宿主采用不同运行时，NETLOAD 可能不生效。

选择框对此只做提示，不做拦截：AutoCAD 2025 那一项后面会带一句"需 2025.1 及以上"，具体补丁装没装、
能不能用，用户自己的机器上试一次比程序猜更准。列表按版本从新到旧排，默认选中"没有附加说明的最高版本"，
避免默认目标落到一个还需要额外条件的老版本上。

另外：AutoCAD 2016 已被 Autodesk 停用（本机已从磁盘移除，仅注册表残留），发现逻辑会跳过没有 `acad.exe`
的注册项，它不会出现在列表里，也不会被启动。

---

## 四、多实例与桥目录分流

桥是文件桥，以前所有进程共用一个请求目录：两个 CAD 同时开着时，谁先空闲谁把请求领走——
用户点"加载到 2024"，结果装进了 2020。现在按进程分流：

```
%TEMP%\FreeLispDebugger\
  hosts\p<pid>\   req_*.txt / resp_*.txt / err_*.txt / dbg_*.txt / cad_host.heartbeat
  bridge\         旧版共享目录，只用于兼容读取
```

- 插件启动时把自己的 pid 写进 `LispBridge.HostProcessId`，之后所有文件都在自己的目录里；
- 心跳格式 `pid|ticks|protocol|product`，`product` 形如 `acad 24.3`，IDE 用来在多实例里区分；
- IDE 侧 `CadHosts.DiscoverHosts()` 扫 `hosts\p*` 读心跳，`CadHosts.Use(host)` 切目标；
- 状态栏每 3 秒探测一次，会自动接上唯一/最新的实例；错发不会发生，因为目标 pid 决定了目录。

---

## 五、加载顺序

1. 选目标：已安装产品（注册表 + 常见路径）或已在跑的实例（含未装插件的）；
2. `CadBootstrap.EnsurePlugin`：确认插件就位 → 已在跑就直接 COM 注入，否则启动再注入 →
   等该进程的心跳出现（协议 3）；
3. 选内容：勾了"优先编译产物"就找工程目录及 `bin/dist/build/output` 下**比源码新**的
   `.vlx` / `.fas`，找不到退回源码；
4. 逐文件 `load`（表单级调试时走插桩请求），最后执行工程入口命令。

---

## 六、排错

| 现象 | 原因 | 处理 |
|---|---|---|
| `加载到 CAD` 说"没有 acad 版插件" | IDE 目录缺 `cad\acad\FreeDebugger.dll` | 跑 `FreeDebugger\build-FreeDebugger.ps1` |
| 启动后立即退出 | 许可证失效、被策略禁用、或单实例交接 | 先手工确认这个 CAD 能独立新建图纸 |
| COM 一直没就绪 | 停在许可证/登录/安全提示窗口 | 关掉提示窗口再看日志；仍不行就手工 NETLOAD |
| NETLOAD 发了但没心跳 | 安全框/文件框拦住，或依赖缺失 | 看 CAD 命令行；补齐同目录依赖 |
| 提示"桥插件是旧版" | .NET 程序集在进程内换不掉 | 关掉该 CAD 重开，或用「新开实例」 |
| 只有一张图纸能捕到错误 | 该图纸是后开的、监视还没补上 | 等一两秒（空闲时补装），或切回该图纸触发一次空闲 |
| 断点暂停后 IDE 不能继续 | 暂停窗口是模态的，在 CAD 进程里 | 在 CAD 的暂停窗口里点继续/单步 |

---

## 七、自测覆盖

`FreePressIde.exe --selftest` 里与本条链相关：

- `CAD 桥目录按进程分流`：`RootDirectory` 随 `HostProcessId` 变成 `hosts\p4321`，
  心跳/请求路径都在该目录下，清零后回到旧共享目录；
- `CAD 自动 NETLOAD 脚本`：含 `_.NETLOAD`、路径转正斜杠、处理 `FILEDIA`/`TRUSTEDPATHS`、
  单行、括号平衡，并且能过编辑器自己的语法检查器。
