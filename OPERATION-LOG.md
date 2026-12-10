# FreePress IDE 合并重构 · 操作记录

日期：2026-10-30
工程根：`D:\FreePressIDE`

本文档记录 FreePressIde 从多工程分散状态合并为"IDE 内统一管理"的过程与本次操作，供后续维护参考。

---

## 一、目录结构现状

```
D:\FreePressIDE\
├── FreePressIde.csproj          # net9.0-windows 主工程（IDE）
├── src\                         # IDE 源码（SDK 自动包含，见下）
│   ├── Core\                    # 合并进来的 LispCore（net9 版，命名空间 FreePress.Debugger.Core/.Plugins）
│   ├── Fdcl\                    # net9 的 Fdcl 运行时/渲染/转换/设计器（在用，供 FDCL 设计器）
│   ├── Dcl\  Editing\ Project\  Lisp\ Ai\ UI\ Xaml\ Themes\ Security\ Plugins\ Debug\ Features\ Infrastructure\
├── FreeDebugger\                # net4.8 调试器子工程（由原 Debugger 改名）
│   ├── FreeDebugger.csproj      # （由 FreeLispDebugger.csproj 改名）
│   ├── src\AutoCAD\  src\Core\  src\UI\     # 仅调试器相关源码
│   ├── build-FreeDebugger.ps1   # 编译脚本
│   ├── FreeDebugger.lsp         # CAD 侧加载器（加载调试器 + FDCL 运行时）
│   └── bin\Release\FreeLispDebugger.dll
└── FreeFdclRuntime\             # net4.8 FDCL 运行时子工程（由原 Fdcl 改名）
    ├── FreeFdclRuntime.csproj   # （由 FdclRuntime.csproj 改名）
    ├── src\Fdcl\  src\Dcl\      # 仅运行时源码
    ├── build-FreeFdclRuntime.ps1
    └── bin\Release\FreePressIde.Fdcl.dll
```

产物命名（dll 名保持不变，不随工程名改动，以维持 CAD 桥契约）：
- 调试器 dll：`FreeLispDebugger.dll`（net4.8，CAD NETLOAD；`CadConnection.cs` 的 `BridgeDllName` 与此绑定）
- FDCL 运行时 dll：`FreePressIde.Fdcl.dll`（net4.8）
- IDE 主程序：`FreePressIde.exe / .dll`（net9.0-windows）

---

## 二、本阶段完成事项

### 1. 子工程重命名（文件夹 + 项目文件）
- `Debugger\` → `FreeDebugger\`；`FreeLispDebugger.csproj` → `FreeDebugger.csproj`
- `Fdcl\` → `FreeFdclRuntime\`；`FdclRuntime.csproj` → `FreeFdclRuntime.csproj`

### 2. 子工程 csproj 删除排除列表 → 自动包含 src
- `FreeDebugger.csproj`：删除整个排除 ItemGroup（原 tests/Standalone/PluginApi/bin/obj 的 Compile/None Remove）；SDK 自动包含 `src\**` 全部 .cs，bin/obj 由 SDK 默认排除。同时移除已无引用的 `AvalonEdit` 包（裁剪后代码不再使用），保留 `System.Data.SQLite.Core`。
- `FreeFdclRuntime.csproj`：无排除列表，SDK 自动包含 `src\**` 全部 .cs。

### 3. net9 主工程排除路径同步
`FreePressIde.csproj` 末尾排除 ItemGroup 由 `Debugger\**`/`Fdcl\**` 改为 `FreeDebugger\**`/`FreeFdclRuntime\**`（六类 Remove：Compile/Page/ApplicationDefinition/Resource/EmbeddedResource/None），否则 net9 SDK 会把 net4.8 源码 glob 进 IDE 导致类型冲突。

### 4. CAD 侧加载器 `FreeDebugger.lsp`
- 只判断 dll 是否存在、存在即 `_.NETLOAD`；不判断 .NET 版本。
- 加载 `FreeLispDebugger.dll` 与 `FreePressIde.Fdcl.dll`。
- dll 目录解析：优先环境变量 `FREEPRESS_DLL_DIR`，未设置回退到本文件所在目录。
- 命令：`FREEPRESSLOAD`。

### 5. ps1 编译脚本（无加密/混淆）
- `FreeDebugger\build-FreeDebugger.ps1` → 产出 `bin\Release\FreeLispDebugger.dll`
- `FreeFdclRuntime\build-FreeFdclRuntime.ps1` → 产出 `bin\Release\FreePressIde.Fdcl.dll`
- 均使用 `C:\Program Files\dotnet\dotnet.exe`（dotnet 不在 PATH），`-c Release --nologo`。

### 6. 构建验证（重命名后全量）
| 工程 | 目标 | 结果 |
|---|---|---|
| FreeDebugger | FreeLispDebugger.dll | 0 警告 0 错误 |
| FreeFdclRuntime | FreePressIde.Fdcl.dll | 0 警告 0 错误 |
| FreePressIde (net9) | FreePressIde.dll | 0 错误，3 个既有警告（SYSLIB0021 ×2、CS0414 ×1，非本次引入） |

ps1 脚本实测运行通过（退出码 0，均输出"构建完成"）。

---

## 三、核查结论

### src 内是否残留运行时代码？
- `src\Fdcl\` 的 Fdcl 运行时（`FdclRuntime.cs`、`FdclRenderer.cs`、`FdclModel.cs`、`OdclConverter.cs`、`FdclSerializer.cs`、`FdclPropertyCatalog.cs`）是 **net9 版、在用**：被 IDE 的 `FdclDesignerWindow.cs`（Render/ConvertFromFile/实例化 FdclRuntime）与 `MainWindow.Features.cs:3203` 引用。**不是残留死代码**。
- `src\Core\` 是合并进来的 LispCore（net9 版），在用。
- net4.8 运行时代码不在 `src\` 内，位于 `FreeDebugger\src` 与 `FreeFdclRuntime\src`（独立子工程，已排除在 net9 编译外）。
- **重复情况**：net9 的 `src\Fdcl` 与 net4.8 的 `FreeFdclRuntime\src\Fdcl` 是同一批运行时代码的两个框架版本——双目标框架（net9 进程内 IDE + net4.8 CAD 宿主）的必然重复，非误留。

### FreePressIde.csproj 是否自动包含 src 的代码与 xaml？
- **是**。SDK-style 工程默认 glob `src\**\*.cs`（Compile）与 `src\**\*.xaml`（Page）；csproj 无显式 Compile Include。
- 仅 `App.xaml` 显式声明为 `<ApplicationDefinition>`；`MainWindow.xaml`、`BreakpointEditDialog.xaml`、`CSharpDebugWindow.xaml` 由 SDK 自动按 Page 包含。
- 排除项只有根目录的 `FreeDebugger\**` 与 `FreeFdclRuntime\**`（不在 `src\` 下），因此 `src\` 全部自动编入。

---

## 四、既有背景（更早轮次完成）

- **编译修复**：`FdclColorPreviewBox.cs` 缺 `using System.Collections.Generic`；`OdclConverter.cs` 缺 `using FreePressIde.Dcl`；`FdclRuntime.cs` 缺 `System.Windows.Controls.Primitives`；`FdclRenderer.cs` 的 Background/Foreground 按 Control/Panel/TextBlock 分支；`MainWindow.ActivityBar.cs` 的 `IdeCommand.Action` 改为 `Execute()`。
- **目录迁移**：`D:\FreePress\FreePressIde` → `D:\FreePressIDE`；同步修正 4 处引用（slnx、docs、tools\handshake_test.py、SelfTest.cs）。
- **LispCore 合并**：`LispCore\Core\*.cs`（24 个）+ tsv + `PluginContracts.cs` 并入 `src\Core\`；删 ProjectReference、加 SQLite 包与 tsv EmbeddedResource。
- **调试器源码并入 IDE 并裁剪**：`C#net4.8LispDebugger\src`（仅调试器相关 39 个 .cs）复制到 `FreeDebugger\src`；删除编辑器（LispIdeWindow 系列、LispEditorWpf、LispIdeHost、各功能窗、主题）与插件系统（PluginApi、LispIdePlugin、LispIdeSettings）；`LispIdeCommands.cs` 重写解耦（移除 `_form`/`ShowIde`/`LSPEDIT`，`InstallHost` 只启文件桥 + 错误监视器，调试记录经 `LispBridge.WriteDebugEvent` 上报）。dll 由 1,267,712 → 1,011,200 字节，反射确认调试器类型齐全、编辑器/插件类型消失。
- **Fdcl 运行时最小化**：删除 `FdclPropertyCatalog.cs`、`FdclRuntime.cs` 中 `FdclControlCatalog` 工具箱类。

---

## 五、注意事项 / 待办

- `FreePress.slnx`（位于 `D:\FreePress\`）未包含两个 net4.8 子工程；若需随 slnx 一起构建，可将 `FreeDebugger.csproj`、`FreeFdclRuntime.csproj` 加入。
- `LspServer.cs`（net9）与 CAD 侧加载器无关，未做任何修改，符合约定。
- ~~dll 名刻意保持不变（`FreeLispDebugger.dll` / `FreePressIde.Fdcl.dll`），避免改动 `CadConnection.cs` 的桥 DLL 名与 `%TEMP%\FreeLispDebugger` 桥目录。~~ **已于 2026-12-01 撤销**：调试器程序集统一改名为 `FreeDebugger`，见第六节。

---

## 六、程序集改名 FreeLispDebugger → FreeDebugger（2026-12-01）

工程名、目录名都已是 `FreeDebugger`，只有 `AssemblyName` 还是 `FreeLispDebugger`，产物名与工程名长期不一致。本轮统一为 `FreeDebugger`。

### 改动
| 位置 | 改动 |
|---|---|
| `FreeDebugger\FreeDebugger.csproj` | `<AssemblyName>FreeLispDebugger</AssemblyName>` → `FreeDebugger` |
| `src\Lisp\CadConnection.cs` | `BridgeDllName` = `FreeDebugger.dll`；探测路径 `C#net4.8LispDebugger\bin\{Release,Debug}` → `FreeDebugger\bin\{Release,Debug}` |
| `src\Core\LispIdePlugin.cs` | 插件扫描跳过名单 `FreeLispDebugger` → `FreeDebugger`（否则改名的桥 DLL 会被当第三方插件反射） |
| `src\Core\LispBridge.cs` 与 `FreeDebugger\src\Core\LispBridge.cs` | 桥根目录 `%TEMP%\FreeLispDebugger\bridge` → `%TEMP%\FreeDebugger\bridge`，并加一次性目录迁移（`MigrateLegacyTempRoot`），首次访问把旧目录整棵 Move 过来，保住已有断点与桥状态 |
| `FreeDebugger.lsp`（IDE 与 `D:\FreePress\` 两份） | `FREEPRESSLOAD` 加载名改 `FreeDebugger.dll` |
| `build-FreeDebugger.ps1` | 产物校验路径改 `bin\Release\FreeDebugger.dll` |
| 调试器全部 UI/命令行文案 | 标题、`[FreeLispDebugger]` 前缀、启动提示统一为 `FreeDebugger` |
| `README.md`、`docs\*`、`USER-GUIDE.html` | 文档同步 |
| `D:\FreePress\FreePress.lsp` | 注释掉的加载行改为 `FreeDebugger.dll`（仍保持注释） |

### 验证
- 两个工程 Release 构建 0 错误；程序集标识 `FreeDebugger, Version=1.0.0.0`。
- Cecil 比对改名前备份：**类型无缺失**，AutoCAD 命令集完全一致（`LSPCHECK LSPCOMPILE LSPDBG LSPDBGLOAD LSPDIAG`）；类型数 79 → 83 是 10-30 之后源码新增的断点条件/日志功能（`LispBreakpointSpec`、`LispHitCondition`、`LispLogMessage`、`LispBreakpointEditDialog`），非改名引入。
- IDE 产物二进制内已无 `FreeLispDebugger.dll` 字样。

### 部署
- `D:\FreePress\FreeDebugger.dll` + `D:\FreePress\IDE\FreeDebugger.dll`（985,600 B）；旧 `D:\FreePress\FreeLispDebugger.dll` 与旧 IDE 三个文件备份在 `D:\FreePress\BACKUP\Debugger_rename_20261201\` 后替换/删除。

### 升级影响
- CAD 里 NETLOAD 过旧 `FreeLispDebugger.dll` 的会话必须**重启 CAD** 再 `FREEPRESSLOAD`；旧插件写的是旧桥目录，新 IDE 读新目录，不重启会显示"Cad 未连接"。
- 命名空间当时仍是 `FreePress.LispDebugger`（未动，避免 37 个文件 using 与嵌入资源 LogicalName 全线返工）。随后同日按要求统一改为 `FreePress.Debugger`，见第七节。

---

## 七、命名空间统一 FreePress.LispDebugger → FreePress.Debugger（2026-12-01，同日第二轮）

程序集名改成 `FreeDebugger` 后，命名空间仍挂着 `LispDebugger`，决定一并统一。目标字面取 `FreePress.Debugger`（不是 `FreePress.FreeDebugger`，避免 `FreePress.Free…` 重复）。

### 改动
| 范围 | 数量 |
|---|---|
| `.cs` / `.csproj` / `.xaml` 替换 `FreePress.LispDebugger` → `FreePress.Debugger` | **116 处 / 79 文件** |
| 嵌入资源名（两份 csproj 的 `LogicalName` + `LispFunctionDatabase.ResourceName`） | 3 处同步为 `FreePress.Debugger.Core.Data.AutoLispFunctions.tsv` |
| 图标资源 `LogicalName` | `FreePress.Debugger.FreePress.ico` |
| 文档（`OPERATION-LOG.md`） | 2 处 |

替换后命名空间分布：`FreePress.Debugger.Core` 47、`.AutoCAD` 11、`.UI` 3、`.Plugins` 2（net9 侧插件契约）。旧命名空间残留 **0**。

### 自测（`tools\selftest-debugger-core.ps1`，Windows PowerShell 5.1 / .NET Framework 4.8）
16 项全 PASS：

- 程序集名 `FreeDebugger`、无 `FreePress.LispDebugger*` 残留、Core/AutoCAD/UI 三类类型可达
- 桥目录 `%TEMP%\FreeDebugger\bridge`，旧目录整棵迁移成功、旧目录消失
- `LispSyntaxChecker.Check` 返回 `FreePress.Debugger.Core.LispCheckResult`，顶层表单计数 2，未闭合括号被检出
- `LispFormatter.Format` 可运行
- 内嵌资源名 `FreePress.Debugger.Core.Data.AutoLispFunctions.tsv` 与常量一致，`princ`/`strcat` 查得到（资源真的读出来了，不只是名字对）

脚本会在 `D:\ObjectARX\ObjectARX 2015\inc` 存在时预加载 AcCoreMgd/AcDbMgd/AcMgd——`LispCheckResult.Diagnostics` 的类型链到 AcDbMgd，不预加载读不了集合。

### 构建
- `FreeDebugger` 0 错误；`FreePressIDE` 0 错误（56 条历史警告：CS0169×24、CS0219×6、CS0414×6、CS0067×4、CS0108×4、CS0649×4、NU1900×4、SYSLIB0021×4 等，均为既有的未使用字段/过时 API，与本次替换无关）
- 部署：`D:\FreePress\FreeDebugger.dll`、`D:\FreePress\IDE\FreeDebugger.dll`（985,600 B）、`D:\FreePress\IDE\FreePressIde.*`

### 升级影响
- 类型全名变了，CAD 里若还netload着旧 dll，新 dll 的命令名相同会撞车，**必须重启 CAD**。
- 桥协议与文件格式未变，断点文件、设置文件不受影响（里面不含类型名）。

---

## 八、归档两个已合并的旧目录（2026-12-01）

| 目录 | 去向 | 依据 |
|---|---|---|
| `D:\FreePress\C#net4.8LispDebugger`（272 文件 / 55.8 MB） | `BACKUP\C#net4.8LispDebugger_20261201\` | 调试器源码已裁进 `FreeDebugger\src`，无任何工程引用 |
| `D:\FreePress\LispCore`（82 文件 / 10.6 MB） | `BACKUP\LispCore_20261201\` | 24 个 `Core\*.cs` 已整体并入 `src\Core`，无任何工程引用，且内容已落后现役 36 行 |

两处均 `git rm -r --cached` 后物理移动，历史提交保留；目录内附 `README_ARCHIVED.md` 说明现役位置与恢复方式。

---

## 九、2026-12-05 调试与错误处理扩展

### 新增能力
- **CAD 真机调试**（`Ctrl+Shift+F5` / 调试菜单）：IDE 侧插桩后按顶层表单送进 CAD，断点在 AutoCAD 内暂停，IDE 同步显示命中行、变量与调用栈。
- **函数调用栈帧**：插桩器在每个 `defun` / `lambda` 体入口插入 `(__freelsp_frame ...)`；宿主 `LispFrameRuntime` 用"当前行是否仍在函数行区间内"做剪枝出栈，报错时输出 `函数 (文件:行)` 形式的多层调用栈。
- **运行期错误中心**：新增底部「运行期错误」页，轮询 `err_*.txt` / `dbg_*.txt`，汇总 CAD 与本地解释器的错误，支持双击跳到调用栈最内层位置、复制详情、按条数计数的页签。
- **错误文件新增 `stack=` 字段**（旧宿主不写也可用）。

### 代码位置
| 位置 | 内容 |
|---|---|
| `FreeDebugger/src/AutoCAD/LispFrameRuntime.cs` | 调用栈帧运行时（新增） |
| `FreeDebugger/src/Core/LispBreakpointInstrumenter.cs` | 帧登记插桩（CAD 侧副本） |
| `src/Core/LispBreakpointInstrumenter.cs` | 帧登记插桩（IDE 侧） |
| `src/Lisp/CadErrorCenter.cs` | 错误/调试事件轮询与条目模型（新增） |
| `src/Lisp/CadConnection.cs` | `TryDebugLoad`：插桩 + 逐表单调试请求 |
| `src/UI/Wpf/MainWindow.xaml(.cs)` | 运行期错误页、菜单、`Ctrl+Shift+F5`、CAD 调试流程 |

### 验证
- `FreePressIde.csproj`（net9）：0 错误；`FreeDebugger.csproj`（net4.8，AutoCAD 目标）：0 错误 0 警告。
- `FreePressIde.exe --selftest`：新增 3 条用例全部通过（插桩帧、错误文件往返、错误定位与建议）。
  既有「混合解决方案」用例仍失败，原因是测试里硬编码的 `D:\FreePress\LispCore\LispCore.csproj` 在本机不存在（与本次改动无关）。
- `docs/DEBUG-ENGINE.md` 记录插桩格式、栈剪枝策略、错误文件格式与使用/排错。
- **条件断点在两条路径上都生效**：`__freelsp_break` 的第 4 个参数为运行期条件结果，无规则注册（编辑器直发插桩）时同样先判条件，为假只留轨迹不暂停。
- **`Shift+F5` 收尾**：本地停解释器；由 IDE 发起的 CAD 调试会话会顺带向宿主发 `stop`，关闭断点与轨迹回调（CAD 停在断点窗口时无法打断，属已知限制）。

## 十、2026-12-05 插件统一位置与自动 NETLOAD

### 新增能力
- **插件统一到 IDE 目录**：`cad\acad|gstarcad|zwcad\`，由 `build-FreeDebugger.ps1` 产出并同步到 `bin\Release\net9.0-windows\cad\`；IDE 工程用 `<Content Include="cad\**\*">` 随输出/发布带走。`FindBridgeDll()` 优先这里，老位置（程序目录、仓库根、调试器 bin）仅兜底。
- **加载到 CAD**：`Ctrl+Alt+F5` 或 工具 → AutoCAD 连接 →「加载到 CAD」，可选已安装产品（注册表 + 常见路径）、新开实例或附加到已打开实例，自动 NETLOAD 后再加载源码或编译产物。
- **按进程分流桥目录**：`%TEMP%\FreeLispDebugger\hosts\p<pid>\`，心跳 `pid|ticks|protocol|product`；IDE 侧 `CadHosts.DiscoverHosts/Use` 选定目标，多开不再互相抢请求。
- **按文档装 *error***：AutoLISP 命名空间按文档隔离，`LispBridgeHost` 在空闲时逐文档 `SendStringToExecute` 安装监视（`activate=false`），新开图纸自动补装；一次 NETLOAD 覆盖整个进程的所有图纸。
- **NETLOAD 自动化**：COM `GetActiveObject` + `ActiveDocument.SendCommand`，脚本内 `FILEDIA=0`、登记 `TRUSTEDPATHS`、临时关 `SECURELOAD` 并还原；对 `RPC_E_CALL_REJECTED` 重试 40 次，单实例交接与启动即退出都能给出明确提示。
- **加载编译产物**：勾选后按"工程目录及 bin/dist/build/output 下、比源码新"的 `.vlx`/`.fas` 加载，找不到退回源码。

### 代码位置
| 位置 | 内容 |
|---|---|
| `src/Lisp/CadHosts.cs` | 产品枚举、运行进程枚举、实例心跳发现、目标切换（新增） |
| `src/Lisp/CadBootstrap.cs` | 插件路径、NETLOAD 脚本、COM 注入、启动/附加主流程（新增） |
| `src/UI/Wpf/CadLaunchWindow.cs` | 选择框：版本 / 新开或附加 / 编译产物（新增） |
| `src/Core/LispBridge.cs`、`FreeDebugger/src/Core/LispBridge.cs` | `HostProcessId`、`HostsRoot/HostRoot`、心跳增加 product |
| `FreeDebugger/src/AutoCAD/LispBridgeHost.cs` | 每文档 *error* 安装、心跳带产品名 |
| `src/Lisp/CadConnection.cs` | Probe 走实例列表、`FindBridgeDll` 指向 `cad\`、新增 `TryStopDebug` |
| `src/UI/Wpf/MainWindow.xaml(.cs)`、`MainWindow.Features.cs` | 菜单项、`Ctrl+Alt+F5`、`LoadToCad`、编译产物查找 |
| `FreeDebugger/build-FreeDebugger.ps1`、`FreePressIde.csproj` | 产物部署、随发布复制 |

### 验证
- `FreePressIde.csproj`、`FreeDebugger.csproj`：0 错误。
- `--selftest`：新增「CAD 桥目录按进程分流」「CAD 自动 NETLOAD 脚本」「CAD 产品列表排序与版本提示」三条全部通过；既有「混合解决方案」仍失败（硬编码的 `D:\FreePress\LispCore\LispCore.csproj` 不存在，与本次无关）。
- 实机：本机识别出 AutoCAD 24.3 / 25.0（`AutoCAD.Application.24.3/25.0`）。2025 只做提示"需 2025.1 及以上"，不再拦截——net48 插件在 2025.1+ 可正常 NETLOAD。列表按版本从新到旧，默认选"无附加说明的最高版本"（本机为 24.3）。
- 2016：已被 Autodesk 停用，本机已从磁盘移除（`C:\Program Files\Autodesk\AutoCAD 2016\acad.exe` 不存在，只剩注册表项 R16.1），发现逻辑按"注册项必须有 exe"过滤，因此不会出现也不会被启动；端到端联调改用 2024/2025。
- 自动 NETLOAD 的 COM 注入路径按真实反馈补了 `RPC_E_CALL_REJECTED` 重试与单实例交接处理。

---

## 十一、2026-12-09 CAD / UG 工程管理与项目文件支持复核

对 10 类二次开发工程（CAD：AutoLISP / ObjectARX C++ / C# .NET / DCL / OpenDCL / FDCL；UG：GRIP / NXOpen C# / NXOpen C++(UFUN) / BlockStyler）把"新建工程 → 工程文件 → 目录识别 → 工程树 → 构建"逐条跑通。

### 修复（都能复现，不是推测）
1. ARX / UG C++ 的 `.vcxproj` 用 `$(VCToolsPath)` 导入 Cpp 属性，MSBuild `MSB4019` 工程打不开 → 改 `$(VCTargetsPath)` + `$(DefaultPlatformToolset)`。
2. vcxproj 只认脚本传参 → 补 `AcadSdkRoot` 派生 inc/lib，工程文件可独立 msbuild。
3. ARX 源码 `_T()` 与 `ACHAR` 宽度不符（C2664）→ `ACRX_T`。
4. ARX 链接缺 `ac1st<ver>.lib`、`accore.lib`（LNK2019）→ 库表补齐。
5. ARX/UG C++ 缺 `/utf-8`，936 代码页下中文注释报 C4819 → 补选项。
6. UG C++ 链接 `libnxopen.lib`（NX 2306+ 已无，LNK1104）→ `libnxopencpp.lib;libugopenint.lib`。
7. UG C# 用 `UI`/`NXMessageBox` 但未引用 NXOpenUI（NX8 直接编不过）→ 改用 `Session` + `ListingWindow`。
8. UG 托管程序集路径写死 `UGOPEN` → 自动探测 `NXBIN\managed` → `UGII\managed` → `UGOPEN`，脚本同步找 NX 根。
9. BlockStyler 只有 `.cs` 没有工程文件 → 补 `.csproj` + 构建/部署脚本；回调改 NX 2306+ API（`TopBlock.FindBlock` / `UIBlock` / `Launch`）。
10. 生成 `.dlx` 声明 `utf-16` 却按 UTF-8 落盘 → 改 UTF-16LE+BOM，设计器不再报 "no Unicode byte order mark"。
11. 目录识别把 `.grip/.grx/.dcl/.odcl/.fdcl/.dlx` 目录当"空 AutoLISP 工程" → 新增 `ProjectKind.Other`、`MixedCpp` 与 `Flavor`。
12. 工程树看不到 `.csproj/.vcxproj/.def/build*.ps1/.dlx` 与 LISP 工程的对话框 → 统一补支持文件扫描。
13. 从模板新建后不打开新工程、把 `.csproj` 当文本开 → 按 `sln > vcxproj > csproj > prj` 打开工程并打开首个源码/设计器；预览改用用户输入名。
14. GRIP 工程构建报"没有可构建目标" → `BuildOtherProject()` 执行目录内 `build*.ps1`，无脚本时给明确说明。
15. CAD 多版本表缺 2015–2017 → 补齐版本与 `acdb/acge` 库映射。
16. 新增 DCL / OpenDCL / FDCL 三个工程模板与两个文件模板。

### 自测
- 新增 `tools/project-mgmt-check`：10 模板真建工程 + 结构校验 + 真编译（ARX 2015、NX 2406），输出 `PROJECT-MGMT: ALL PASSED`。
- 内置 `--selftest`：新增「CAD/UG 全类型模板工程（建工程 + 识别 + 建树）」，源码与部署目录（`D:\FreePressIDE`）均为 `SELFTEST: ALL PASSED`。
- `BuildAndCopy.ps1 -Mode 2` 重新发布部署，Smoke 启动成功。

### 已知限制
- `.odcl` 为 OpenDCL Studio 私有二进制，模板不伪造，只给调用骨架与说明。
- GRIP 无 `gripnc.exe`（NX 2306 起移除，本机 NX 8 也没装），只验证模板与脚本，不做真编译。
- BlockStyler 模板适配 NX 2306+；NX 8 托管 API 缺类。
- DCL/OpenDCL/FDCL 在宿主 CAD 内的实际显示与回调未做 UI 级自动化。

详见 `docs/PROJECT-MGMT-2026-12-09.md`。

### 附带修复
- `OPERATION-LOG.md` 末段残留 Git 冲突标记（`<<<<<<< Updated upstream` / `=======` / `>>>>>>> Stashed changes`），两份 12-01 与 12-05 的同号章节并存。已合并去重：12-01 三节保留为六/七/八，12-05 两节顺延为九/十，并补本节。

## 十二、2026-12-09 工程文件管理智能化（11 项全落地）

### 背景
上一轮解决了 10 类 CAD/UG 工程“建得出、认得出、编得过”。复核发现日常动作仍会破坏工程：改名/删除只动磁盘不改工程文件、新建文件不进工程树、`CadTargets` 只存不用、没有体检/监听/工作区恢复。

### 新增
- `src/Project/ProjectFileEditor.cs`：`.prj` / `.csproj`（SDK + 老式）/ `.vcxproj` 的加、删、改名、相对路径规范化、失效引用清理；只处理文件项，避免把 `ProjectConfiguration Include="Debug|x64"` 当文件。
- `src/Project/ProjectPreflight.cs` + `src/UI/Wpf/PreflightWindow.cs`：引用/各版本 SDK/`AcadSdkRoot`/ARX inc+lib/NX 托管程序集/`UGOPEN\uf.h`/GRIP/MSBuild 体检 + 一键修复。
- `src/Project/CadBuildPlanner.cs`：按工程属性展开多版本构建参数。
- `src/Project/BuildDiagnostics.cs`：MSB4019、LNK1104/2019、C2664、C4819、CS0246 等错误给修复建议。
- `src/Project/ProjectWatcher.cs`：工程目录监听（700ms 节流，忽略 bin/obj 等）。
- `src/Editing/DevTemplateGuide.cs` + `src/UI/Wpf/TemplateGuideWindow.cs`：10 个模板的依赖/产物/加载/下一步。
- `src/Project/BuildRunServices.cs` 增加 `BuildService.RunAsync`。

### 修改
- `LispProject.Load`：`.prj` 相对路径改按工程文件目录解析（原按进程 CWD，是真 bug）。
- `MainWindow`：多版本构建、错误行诊断、新文件自动入工程、工作区恢复/保存、目录监听接线。
- `MainWindow.Features.cs`：改名/删除同步所有已打开工程的引用；新增 `工程体检`、`规范工程文件路径`、`构建全部已打开的 .NET / CAD 工程` 三个命令；AI 改动后刷树。
- `IdeSettings`：新增 `openProjects` / `activeProject`。
- `ProjectPropertiesWindow`：CAD 目标显示 SDK 可用性 + “检测本机 SDK”。
- `DevTemplatePickerWindow`：建完弹“下一步”。
- `IdeTools`：新增 4 个工程操作工具（加/删/改名/体检）。

### 自测
- `--selftest` 新增 6 条：引用编辑、工程体检与修复、多版本计划、构建诊断、模板说明 + AI 工具、工作区持久化；共 38 条，`SELFTEST: ALL PASSED`。
- `tools/project-mgmt-check` 新增“引用编辑闭环”（加文件→树可见→改名同步→体检无 REFS→还原）与“多版本计划”校验；10 模板真建 + 真编译，`PROJECT-MGMT: ALL PASSED`。

### 已知限制
- `.odcl` 仍是 OpenDCL Studio 私有格式；GRIP 本机无 `gripnc.exe`；BlockStyler 仅 NX 2306+；DCL/OpenDCL/FDCL 未做宿主 CAD 内 UI 自动化。

详见 `docs/PROJECT-MGMT-2.0-2026-12-09.md`。

## 十三、2026-12-09 FDCL 二进制/加密/内嵌与工程调试联动

### 新增
- `src/Fdcl/FdclBinary.cs`：FDB1 容器，Deflate + AES-256-CBC + HMAC-SHA256（PBKDF2-SHA256 10 万次），先验 MAC 再解密；密码支持参数/`FREEPRESS_FDCL_KEY`。CAD 运行时通过 Compile Include 共用同一份源码。
- `src/Fdcl/FdclJsonReader.cs`：net48 可用的最小 JSON 读取器，把 `.fdcl` 还原成 `FdclDocument`；坏 JSON 返回空文档。
- `src/Fdcl/FdclLispEmbedder.cs`：生成 `(fdcl:embed-load base64 key form [pwd])` 的自包含 LSP，base64 分段 `strcat`。
- `src/Project/ProjectDebugPlanner.cs`：按工程类型生成调试方案（宿主/构建/加载命令/FDCL/环境变量），并可启动宿主。
- `src/UI/Wpf/FdclPackWindow.cs`：FDCL 打包窗口（编译 .fdb / 导出内嵌 LSP / 验证读取）。
- `src/UI/Wpf/ProjectDebugWindow.cs`：工程调试方案窗口（构建 / 启动宿主 / 复制命令）。
- `docs/FDCL-BINARY-2026-12-09.md`。

### 修改
- `FdclSerializer.Load`：自动识别 `.fdb`，新增 `out error` 重载；密码错误不再静默返回空文档。
- `FreeFdclRuntime/FdclProjectLoader`：支持 FDB1（Load / LoadFromBytes）、`.fdcl` JSON、`.fdb` 扩展名候选。
- `FreeFdclRuntime/FdclLispApi`：新增 `fdcl:embed-load`（解码 → 临时 .fdb → 正常加载 → ShowForm）。
- `FreeFdclRuntime/FdclSelfTest` + `FDCLTEST`：新增第 14 节 FDB1/loader/base64；设置 `FREEPRESS_FDCL_SELFTEST_FILE` 时把报告写文件，便于无头回归。
- `ProjectProperties`：新增 `DebugHostKind/Path/Command/FdclPath/FdclKey/WorkingDir/Environment/Arguments` 并持久化。
- `ProjectPropertiesWindow`：新增“调试（CAD / UG 联动）”区。
- `CSharpPluginDebugger.Start`：支持工程属性指定的宿主、环境变量、工作目录；F5 插件调试接入。
- `MainWindow`：新增 `project.debugPlan`、`fdcl.pack` 命令与“工具”菜单；`.fdb` 拖入/双击打开打包窗口；调试启动时输出 FDCL 加载命令。
- `ProjectLoader` / `IdeProjectInfo`：工程树与识别纳入 `.fdb`。

### 自测
- IDE `--selftest` 42 条全通过（新增 FDB1 往返/错误密码/篡改、JSON 读取器、内嵌 LSP base64、调试方案 4 条）。
- `ProjectMgmtCheck` 10 模板 `PROJECT-MGMT: ALL PASSED`，新增 `cad.fdcl` 压缩/加密/内嵌回归。
- `--menutest` 全通过；`FreeFdclRuntime` net48/net8 与 `FreeFdclHost` 构建通过；部署目录复测 42 条全通过。

### 已知限制
- 无头 `accoreconsole` 无法 NETLOAD 带 WPF 的 FDCL 插件，真实 CAD 内弹窗仍需桌面 AutoCAD 手工验证一次。
- 加密是防改包/防明文拷走，不是强 DRM。
## 十四、FDCL 扩展项落实（2026-12-09 第二轮）

### 新增
- `src/Fdcl/FdclBinary.cs`：`FdclLicense` / `FdclReadOptions`、FDB2 许可证段（FDL1 + HMAC）、`CurrentMachineId()`、`BuildLicenseSection` / `ParseLicenseSection`。
- `src/Fdcl/FdclIncrementalCompiler.cs`：按对话框 SHA-256 + JSON 的增量编译缓存（`.fdb.cache`）。
- `src/Project/ProjectDebugPlanner.cs`：`BuildAutoCadScript` / `WriteAutoCadScript` / `BuildAutoCadCommandLine`。
- `FreeFdclRuntime/FdclLispApi.cs`：`ResolveEmbedFile` 进程内缓存（key + hash，重复加载不写盘）。

### 修改
- `FdclBinary.Compile/TryRead/TryReadFile`：版本 1/2 兼容；许可证强制校验到期与机器码；无密码禁止写许可证。
- `FdclPackWindow`：许可证行（到期天数/绑定本机/备注）；编译改走增量器并显示变化对话框。
- `ProjectDebugWindow`：新增“生成 .scr”（脚本+报告+`acad /b` 命令行）。
- `FdclSelfTest`：新增第 15 节 embed 缓存、第 16 节许可证。
- `SelfTest`：新增许可证、增量编译、`.scr` 校验。
- `docs/FDCL-BINARY-2026-12-09.md` 第七章改写为“已落实”；`FDCL-GUIDE.md`、`README.md` 同步。

### 自测
- IDE `--selftest` 44 条全通过。
- `ProjectMgmtCheck` `ALL PASSED`；`--menutest` `ALL PASSED`。
- `FreeFdclRuntime` net48/net8 构建通过。

### 边界
- 许可证/加密不是强 DRM；增量缓存不跟踪外部图片/脚本资源；`.scr` 的 NETLOAD 依赖 FILEDIA=0 的版本行为。

## 十五、调试异常捕获审计与修正（2026-12-10）

### 新增
- `docs/DEBUG-EXCEPTION-AUDIT-2026-12-10.md`：C#/LISP/CAD/.NET/ARX/NX/FDCL 异常能力矩阵与边界。

### 修改
- `src/Debug/CSharpDebugger.cs`：`EnrichException` + `ApplyExceptionInfo`，从 DAP `exceptionInfo` 取 `details.message/typeName/stackTrace/innerException`，补齐 `ExceptionStack/ExceptionInner`。
- `src/UI/Wpf/MainWindow.xaml.cs`：异常停止后先补详情，再把完整栈/内部异常写进“运行期错误”。
- `src/Core/LispInterpreter.cs`：`LispList` 保留行/列，函数体直接复用解析节点；错误列不再固定 1，嵌套表达式按最内层行号报告。
- `FreeDebugger/src/AutoCAD/CadErrorMonitor.cs`：.NET 未处理异常/主动上报补内部异常链、`Exception.StackTrace`、第一处 PDB 文件行。
- `src/SelfTest.cs`：LISP 函数体内行/列断言；C# `exceptionInfo` 消息/内部异常/完整栈断言。

### 实测
- 真实 netcoredbg 抛 `MyEx("outer-boom", inner "inner-boom")`：修前只显示 `Exception thrown: 'MyEx' in ThrowApp.dll`；修后 `MyEx: outer-boom` + `Program.cs:line 4` + inner。
- LISP `(defun ... (/ x 0))`：修前报 1:1，修后报 3:3。
- IDE `--selftest` 44 条全通过；`FreeDebugger` AutoCAD 构建通过。

## 十六、全语言 / 全宿主诊断中心（2026-12-10）

### 新增
- `src/Diagnostics/DiagnosticHub.cs`：统一诊断模型 + 总线，支持构建日志解析、异常上报、去重、Markdown 导出。
- `src/UI/Wpf/DiagnosticCenterWindow.cs`：按级别/语言/宿主/关键字过滤，双击跳源码，复制/导出。
- 菜单「调试 → 诊断中心（全语言 / 全宿主）」与命令 `diagnostics.center`。

### 接入
- `BuildService`（C#/CAD .NET）、`CppBuildService`（C++/ARX/GRX/NX Open）、`LispBuildService`（AutoLISP）逐行进总线。
- C# 调试异常、IDE 本地 LISP 错误、CAD 回传 LISP/.NET 错误、FDCL 打包异常统一上报。
- `Diagnostic` 增加语言/宿主/阶段/函数/栈/内部异常/建议/工程路径/重复次数字段。

### 自测
- IDE `--selftest` 增至 45 条，新增「统一诊断总线（多语言构建/异常/去重）」。
- `ProjectMgmtCheck`、`--menutest` 全通过。
