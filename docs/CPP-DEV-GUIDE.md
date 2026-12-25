# FreePress IDE — C++ 二次开发指南（AutoCAD ObjectARX / UG NX Open）

本文档对应 IDE 的「C++(_C)」菜单，覆盖从新建工程到编译、部署、调试的完整链路。
所有能力都在本机 SDK 上真实执行过，不是占位功能。

## 1. 环境要求

| 项 | 要求 | 本机现状 |
|---|---|---|
| Visual Studio | 2019/2022/2026 任一，含 C++ 工作负载与 MSBuild | VS2026 `D:\Program Files\Microsoft Visual Studio\18\Community`（工具集 v141/v142/v143/v145） |
| Windows SDK | 10.0.19041 及以上 | 10.0.26100 |
| ObjectARX SDK | 与目标 AutoCAD 主版本**一致** | `D:\ObjectARX\ObjectARX 2015`（仅对应 AutoCAD 2015/2016） |
| NX | 安装目录下含 `UGOPEN`（`uf_*.h`、`NXOpen\*.hxx`、`libufun.lib`、`libnxopencpp.lib`） | `D:\Program Files\Siemens\NX2406` |

IDE 用 `vswhere -latest -requires VC.Tools` 选 VS，用注册表 `HKLM\SOFTWARE\Autodesk\AutoCAD\R*\ACAD-*:804\AcadLocation` 找 AutoCAD，用 `UGII_BASE_DIR` + 常见安装路径找 NX。

## 2. API 索引：函数识别的数据源

C++ 补全/悬停/诊断不靠手写清单，直接扫描本机 SDK 头文件生成：

- **ObjectARX**：`Ac*` 前缀的函数、类、宏（宏支持 `\` 续行拼接，`acedRegCmds` 显示真实展开）。
- **UF（UGOPEN）**：`extern UFUNEXPORT ...` 声明，跨行参数自动拼接。
- **NXOpen**：`class NXOPENCPP*EXPORT X` 及类内方法（每个头文件上限 40 个）。

索引缓存在 `%LOCALAPPDATA%\FreePressIde\cppapi\cpp-api-v4.tsv`，含 SDK 路径与目录时间戳；
SDK 未变化时直接读缓存（约 60ms），变化时自动重扫（约 4~5 秒，2 万条量级）。

菜单：**C++ → API 索引状态** / **重建索引** / **当前文件 API 报告**。

## 3. 新建与打开工程

1. **新建 ObjectARX 工程**：选目录 + 工程名 → 生成 `.vcxproj`、`.def`（导出 `acrxEntryPoint`）、示例 `.cpp`。
   依赖库按本机 SDK 实际 lib 名探测（`acdb*.lib` / `accore.lib` / `rxapi.lib` / `acad.lib` / `acapp.lib`），不硬编码版本号。
2. **新建 NX Open 工程**：生成 `.vcxproj`、`.def`、示例 `.cpp`（`ufusr` 入口 + `UF_initialize`/`UF_terminate`）。
3. **打开 .vcxproj**：解析 `ItemDefinitionGroup` 的 Include/Lib/依赖/预处理宏/OutDir/`.def`/LanguageStandard，
   并展开 `$(ObjectArxRoot)`、`$(UGII_BASE_DIR)`、`$(UgiBaseDir)` 等变量。
   工程树里 `.cpp/.h/.hpp/.hxx/.cxx/.cc/.c` 归到「源文件 / 头文件」节点，`.def` 单列。

工程类型判定：扩展名 `.vcxproj` 或文件内含 ObjectARX / NXOpen 特征字符串 → `ProjectKind.Cpp`。

## 4. 编辑体验

- **自动补全**：输入 2 个字符以上触发，来源为 SDK 索引 + 当前文件内符号（函数/类/宏/结构体）。
- **悬停提示**：鼠标停在 API 上显示签名与来源头文件；本文件内定义的函数显示定义行。
- **大纲**：识别函数/类/结构体，支持「返回类型在上一行」的写法（ARX 模板常见）。
- **诊断（实时波浪线 + 问题面板）**：
  - 括号/花括号不配对；
  - 注释块未闭合；
  - 未知 API：以 `aced* / acut* / acdb* / acrx* / UF_*` 开头、索引里查不到、且不是本文件定义的符号；
  - 缺 `#include`（用到 ARX/UF/NXOpen 符号但没包含对应头文件）。
- **入口点识别**：`acrxEntryPoint` / `ufusr` / `ufsta` / `NXOpen::Session`。

## 5. 编译

菜单 **C++ → 编译**，或直接按 `F6`（构建命令对 C++ 工程自动分派）。

- 命令：`MSBuild.exe <vcxproj> /t:Build|ClCompile /m /p:Configuration=<Debug|Release> /p:Platform=<x64|Win32>`
- `VSLANG=1033` 让 MSVC 输出英文，便于解析。
- 输出面板解析三类错误并跳转到源码行列：
  - `file(line,col): error C1234: ...`
  - `LINK : fatal error LNK1234: ...`
  - `error MSB1234: ...`
- 产物在多个候选目录兜底查找（`$(OutDir)`、`x64\Release\` 等），不依赖单一配置。

只有语法验证需求时选 `ClCompile`（不链接），可绕开 SDK 库版本不匹配的问题。

### 5.1 多版本同时编译（全部 ARX SDK × C++ 工具集）

菜单 **C++ → 多版本同时编译（全部 ARX SDK × C++ 工具集）**（`Ctrl+Shift+F7`，命令面板 `cpp.buildAll`）。

和 FreeCustomEntity 的 `build_arx.ps1` 同一套机制：**一份 `.vcxproj` + 参数化 MSBuild 属性**，而不是给每个版本复制一套工程。

| 维度 | 自动探测来源 | 传给 MSBuild 的属性 |
|---|---|---|
| ObjectARX SDK（R20.0 ~ R25.0…） | `ObjectArxRoot` 环境变量 + `D:\ObjectARX`、`C:\ObjectARX` 下所有含 `lib-x64\acdbNN.lib` 的目录 | `/p:ArxSdkDir=… /p:ObjectArxRoot=… /p:ArxMajor=NN` |
| C++ 工具集（v141/v142/v143/v145…） | 当前 VS 的 `VC\Tools\MSVC` 实际目录 | `/p:PlatformToolset=…` |
| 产物隔离 | 自动生成 | `/p:TargetName=<名称>_R<NN>.0_<工具集> /p:OutDir=bin\multi\R<NN>.0\<工具集>\<配置>\ /p:IntDir=obj\multi\... /p:TargetExt=.arx` |
| Windows SDK | `WindowsSdkDir\Include` 或 `Windows Kits\10\Include` 下的具体版本（如 `10.0.26100.0`） | 工程写占位值 `10.0` 时自动改为具体版本，旧工具集 `v141` 才能解析 |

- 新模板把 SDK、版本号、依赖库全部写成 `$(ArxSdkDir)` / `$(ArxMajor)`（如 `acdb$(ArxMajor).lib`、`acge$(ArxMajor).lib`，R20 自动不链接 `acpal.lib`/`rxapi.lib`）；`.vcxproj` 中 `<TargetExt>.arx</TargetExt>` 必须位于 `Microsoft.Cpp.props` 之后，否则会被默认规则重置回 `.dll`。
- 每个变体实测输出如 `bin\multi\R20.0\v141\Release\<名称>_R20.0_v141.arx`；v141 / v142 / v143 / v145 均可从同一份源码编出 `.arx`。
- IDE 依次启动 MSBuild，每个变体独立 `build.log`，单个版本失败不会中断其他版本，结束后输出成功/失败汇总和第一个错误位置。
- 旧工程没有 `$(ArxMajor)` / `$(ArxSdkDir)` 参数化时，会提示「仅按当前 SDK 编译」，此时仍会遍历所有已装 C++ 工具集；重新创建 ARX 工程或按新模板升级即可获得完整多 SDK 能力。
- 非 ObjectARX 工程（NX Open / 通用 C++）自动只遍历全部 C++ 工具集。

## 6. 部署与加载

菜单 **C++ → 部署**：产物复制到工程 `deploy\` 目录。

- **ARX**：额外生成 `-load.lsp`，内容为 `(arxload "<绝对路径>.arx")`。AutoCAD 里 `APPLOAD` 或 `(load "...-load.lsp")` 即可加载。
- **NX Open**：复制到 `%UGII_USER_DIR%\startup\`；该变量不存在时回退到工程 `deploy\`。

## 7. 调试

1. **VS 调试**：生成 `.vcxproj.user`（`DebuggerFlavor=WindowsLocalDebugger`，`LocalDebuggerCommand` 指向 `acad.exe` 或 `ugraf.exe`，带工作目录与环境变量），
   然后 `devenv.exe <vcxproj> /Command "Debug.Start"` 启动。
2. **附加到进程**：先在 IDE 里启动 AutoCAD/NX，再执行 **C++ → 附加到 CAD 进程**。
   优先 `vsjitdebugger -p`；本机 VS2026 不含该 exe 时回退 `devenv /Command "Debug.AttachToProcess"`。
3. **环境自检**：输出 VS 路径/版本/工具集、devenv、Windows SDK、ObjectARX SDK、AutoCAD 版本、NX 根目录清单。排查「编译找不到 MSBuild」「附加不上」先看这里。

断点、单步、调用栈、监视窗口都在 VS 里用——IDE 只负责把工程和调试器参数配好并拉起。

## 8. SDK 版本匹配（最容易踩的坑）

ObjectARX 的 `.arx` 与 AutoCAD 主版本强绑定，且必须用同版本 SDK 的 lib 链接：

| AutoCAD | 主版本 | ObjectARX SDK |
|---|---|---|
| 2015/2016 | R20 | ObjectARX 2015 |
| 2021~2024 | R24 | ObjectARX 2021~2024 |
| 2025/2026 | R25 | ObjectARX 2025/2026 |

- IDE 在新建/打开 ARX 工程时会做兼容性检查并告警（SDK 版本 ≠ 已装 AutoCAD 版本）。
- 症状：`ClCompile` 通过但链接报 `LNK2019 __imp_acrxSysRegistry`、`AcRxClass::isDerivedFrom` 未解析 → SDK 与 CAD 版本不匹配，换 SDK，不是代码问题。
- NX 侧无此问题，NXOpen/UF 库随 NX 版本走，本机 NX2406 可直接编。

## 9. 排错

| 现象 | 处理 |
|---|---|
| 补全里没有某个 API | C++ → 重建索引；确认 SDK 路径正确、头文件里确有该声明 |
| 编译提示找不到 MSBuild | C++ → 环境自检，确认 VS 安装了 C++ 工作负载 |
| 部署后 CAD 加载报错 | 先看 SDK 版本匹配（第 8 节），再看 `.def` 是否导出正确入口 |
| 索引慢 | 首次约 4~5 秒正常；之后走缓存。缓存损坏可删除 `cpp-api-v4.tsv` |
| 附加不上进程 | 本机无 `vsjitdebugger.exe` 时走 devenv 命令，需保证 VS 未处于另一调试会话 |

## 10. 自检命令

```
cd tools\cpp-ide-check;    dotnet run -c Release    # C++ 专项：索引/语言服务/工程/编译/调试，57 项，1 项 SKIP(ARX 链接，SDK 版本)
cd tools\ide-selftest;     dotnet run -c Release    # 主程序功能：80 项，含 C++ 工程/编辑器断言
cd tools\odcl-ide-check;   dotnet run -c Release    # OpenDCL 兼容层
```
