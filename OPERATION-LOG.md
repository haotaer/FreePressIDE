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
│   ├── Core\                    # 合并进来的 LispCore（net9 版，命名空间 FreePress.LispDebugger.Core/.Plugins）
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
- dll 名刻意保持不变（`FreeLispDebugger.dll` / `FreePressIde.Fdcl.dll`），避免改动 `CadConnection.cs` 的桥 DLL 名与 `%TEMP%\FreeLispDebugger` 桥目录。
