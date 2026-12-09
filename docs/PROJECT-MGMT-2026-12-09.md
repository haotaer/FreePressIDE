# CAD / UG 二次开发「项目管理」复核与补齐（2026-12-09）

范围：CAD（AutoLISP、ObjectARX C++、C# .NET、DCL、OpenDCL、FDCL）与 UG/NX（GRIP/GRX、NXOpen C#、NXOpen C++/UFUN、BlockStyler）从**新建工程 → 工程文件 → 工程识别 → 工程树 → 构建 → 部署**的完整链路。

结论：5 类工程模板原来"看着有、其实建不出来/编不过"，本次已全部修复并用本机 SDK 真编译验证；新增 DCL / OpenDCL / FDCL 三个对话框工程模板；GRIP、BlockStyler 的工程识别与构建入口补齐。当前 10 个模板的建工程、工程文件解析、目录识别、工程树、脚本语法全部通过，其中 5 个能真编译产出产物。

## 1. 类型矩阵

| 平台 | 类型 | 模板 id | 工程文件 | 目录识别 | 本次构建验证 |
|---|---|---|---|---|---|
| CAD | AutoLISP + DCL | `cad.lsp` | `.prj` | AutoLISP + DCL 工程 | LISP 语法检查（构建走 LISP 链路） |
| CAD | DCL 纯对话框 | `cad.dcl`（新增） | `.prj` | AutoLISP + DCL 工程 | 不需要编译；`.dcl` 解析通过 |
| CAD | OpenDCL | `cad.opendcl`（新增） | `.prj` | AutoLISP 工程 | 不需要编译；`.odcl` 需 Studio 生成（见限制） |
| CAD | FDCL | `cad.fdcl`（新增） | `.prj` | AutoLISP + FDCL 工程 | 不需要编译；`.fdcl` JSON 加载出对话框 |
| CAD | ObjectARX C++ | `cad.arx.cpp.multi` | `.vcxproj` | C++ 工程 | **通过**：ObjectARX 2015 编译 + 链接，产出 36 KB `.arx` |
| CAD | C# .NET | `cad.csharp.multi` | `.csproj` | C#/.NET 工程 | **通过**：net48 + ObjectARX 2015，产出 `bin\Release\2015\*.dll` |
| UG | GRIP / GRX | `ug.grip` | 无（`.grip` 源码） | GRIP / GRX 工程（Other） | 跳过：本机 NX 8 / NX 2406 都没有 `gripnc.exe` |
| UG | NXOpen C# | `ug.nxopen.csharp` | `.csproj` | C#/.NET 工程 | **通过**：NX 2406 `NXBIN\managed` |
| UG | NXOpen C++ / UFUN | `ug.nxopen.cpp` | `.vcxproj` | C++ 工程 | **通过**：NX 2406 `UGOPEN`，链接 `libnxopencpp.lib` |
| UG | BlockStyler | `ug.blockstyler` | `.csproj`（本次补） | C#/.NET 工程 | **通过**：NX 2406，`.dlx` UTF-16 合法 |

## 2. 修掉的问题（都是"建了但用不了"）

1. **vcxproj 导入属性写错**：ARX / UG C++ 模板用 `$(VCToolsPath)`，MSBuild 直接 `MSB4019` 工程加载失败。改为 `$(VCTargetsPath)`，并补 `DefaultPlatformToolset`。
2. **vcxproj 不能单独构建**：只认 build-multi 传入的 `AcadIncDir/AcadLibDir`。补 `AcadSdkRoot` 默认值派生 inc/lib，直接 `msbuild x.vcxproj /p:AcadSdkRoot=...` 也能编。
3. **ARX 字符集不匹配**：`_T("...")` 在未定义 UNICODE 时是 `char*`，而 ObjectARX 2015 的 `ACHAR` 是 `wchar_t`，编译报 C2664。统一改 `ACRX_T`，不依赖工程宏。
4. **ARX 链接缺库**：只链 `rxapi/acdb/acge/acgiapi`，缺 `ac1st<ver>.lib`（`AcRxClass`、`acrxSysRegistry`）和 `accore.lib`（`AcEdCommandStack`），链接 LNK2019。两处库表都补齐。
5. **ARX/UG C++ 中文注释乱码**：ClCompile 没加 `/utf-8`，MSVC 在 936 代码页下报 C4819，严重时字符串被截断。补 `/utf-8`。
6. **UG C++ 链接库名不存在**：`libnxopen.lib;libnxopenuilib.lib` 在 NX 2306+ 已没有，链接 LNK1104。改为 `libnxopencpp.lib;libugopenint.lib`（保留 `libufun.lib`）。
7. **UG C# 程序用了只有 NXOpenUI 才有的 API**：`UI` / `NXMessageBox`，而模板只引用 NXOpen/NXOpen.UF，NX 8 直接编译失败。改为只用 `Session` + `ListingWindow`，NX 8 ~ NX 2406 通编译。
8. **UG 托管程序集路径写死**：模板假定 `UGOPEN\NXOpen.dll`；NX 8 在 `UGII\managed`，NX 2406 在 `NXBIN\managed`。csproj 改为按存在性依次探测并支持 `-p:NxManagedDir` 覆盖；三个 build 脚本自动找 NX 根目录。
9. **BlockStyler 工程没有工程文件**：只生成 `.dlx + .cs`，`.cs` 无处编译，目录被识别成"空 AutoLISP 工程"。补 `.csproj`、真实 build/deploy 脚本（dll + dlx 一起进 `application`）。
10. **BlockStyler 回调是旧 API**：`BlockDialog.GetBlock` 已移除、`BlockControl` 不存在、`Group` 与 `NXOpen.Group` 二义。改为 `TopBlock.FindBlock` + `UIBlock` + 完整限定名，NX 2406 编译通过。
11. **生成的 `.dlx` 打不开**：`DlxStarter` 输出声明 `encoding="utf-16"`，但 `Write()` 用 UTF-8 无 BOM 落盘，XmlReader/设计器报 "no Unicode byte order mark"。`.dlx` 改为 UTF-16LE + BOM 写入。
12. **工程识别把对话框/GRIP 目录认成 LISP**：`IdeProjectInfo.DetectFolder` 只认 lsp/csproj/vcxproj。新增 `ProjectKind.Other` + `Flavor`，按 `.grip/.grx`、`.fdcl`、`.odcl`、`.dlx`、`.dcl` 给出「GRIP / GRX 工程」「FDCL 界面工程」等；LISP 带对话框时显示「AutoLISP + FDCL 工程」。
13. **混合工程判定**：同目录 C++ + C# 以前判成 C#，现在 `MixedCpp`；LISP + C# 判 `Mixed` 后 Build 走 LISP 分支（以前只编 C#）。
14. **工程树缺工程文件/脚本/资源**：C# 树看不到 `.csproj`，C++ 树看不到 `.def`、`build.ps1`，BlockStyler 树看不到 `.dlx`；LISP `.prj` 只列 `.lsp`，DCL/FDCL 对话框不在树上。统一补 `AddSupportFiles` + 对话框/GRIP 资源扫描。
15. **从模板新建后没打开新工程**：只 `RefreshProjectTree()`，树还停在旧工程，还把 `.csproj` 当文本打开。现在按 `sln > vcxproj > csproj > prj` 打开工程，再按类型打开首个源码/设计器；新建对话框预览也改用用户输入的名字（以前显示默认名）。
16. **GRIP 工程点"构建"报没有目标**：新增 `BuildOtherProject()`，执行工程目录的 `build*.ps1`；没有脚本时给出明确说明（DCL/FDCL/OpenDCL 由 CAD 运行时加载，不需要编译）。
17. **CAD 多版本列表缺 2015–2017**：模板默认只跑 2018–2026，本机仅 2015 时"静默不构建"。版本表和 `acdb/acge` 库映射补到 2015。
18. **自测假红**：`TestFolderProject` 硬依赖 `D:\FreePress\APP`。缺目录时改用临时 fixture，不再把"换机器"判成功能失败。

## 3. 自测

### 3.1 单元/集成自测

```powershell
# 源码
cd D:\FreePressProjects\C#.netFreePressIDE
dotnet build FreePressIDE.csproj -c Release
.\bin\Release\net9.0-windows\FreePressIde.exe --selftest

# 部署产物（用户实际运行的目录）
cd D:\FreePressIDE
.\FreePressIde.exe --selftest
```

新增用例「CAD/UG 全类型模板工程（建工程 + 识别 + 建树）」：10 个模板逐个真建到临时目录，校验每个声明文件存在且非空、`.csproj/.vcxproj/.dlx` 是合法 XML、`.vcxproj` 不再出现 `$(VCToolsPath)`、`.prj` 能解析出源码、`.fdcl`/`.dcl` 能解析出对话框、目录识别类型正确、工程树挂得上文件。结果：`SELFTEST: ALL PASSED`。

### 3.2 独立回归工具

```powershell
cd D:\FreePressProjects\C#.netFreePressIDE
dotnet build tools\project-mgmt-check\ProjectMgmtCheck.csproj -c Release
.\tools\project-mgmt-check\bin\Release\net9.0-windows\ProjectMgmtCheck.exe
```

对每个模板额外做**真构建**（有 SDK 就必须编过）：

- CAD C# → `dotnet build`，ObjectARX 2015，通过；
- ARX C++ → MSBuild x64，ObjectARX 2015，通过并产出 `.arx`；
- UG C# / BlockStyler → `dotnet build`，NX 2406，通过；
- UG C++ → MSBuild x64，NX 2406 `UGOPEN`，通过；
- GRIP → 无 `gripnc`，跳过并注明。

输出：`PROJECT-MGMT: ALL PASSED`，退出码 0。

## 4. 限制（没有假装做到的）

- **OpenDCL `.odcl` 不能凭空生成**：它是 OpenDCL Studio 的私有二进制（`akz` 头 + XOR/zlib）。模板生成调用骨架、`.prj`、README，明确要求用 Studio 建工程后放进目录；IDE 能读/预览/转 FDCL，但不能新建 `.odcl`。
- **GRIP 没做真实编译**：NX 2306 起 Siemens 移除了 `gripnc.exe`，本机 NX 8 也没装；只校验了模板结构、`build-grip.ps1` 语法和找不到编译器时的报错文案。
- **BlockStyler 模板按 NX 2306+ API 写**：NX 8 的托管 BlockStyler 程序集不完整（缺 `StringBlock/Toggle`），老版本需要按 NX 8 的 `GetBlock` 写法另做分支。
- **C++ 只验证了本机 SDK 组合**：ObjectARX 2015 + VS 18、NX 2406 + VS 18。其他版本靠 `build-multi.ps1` 的版本/库映射，未逐版本装机验证。
- **CAD/UG 运行时加载未自动化**：DCL/OpenDCL/FDCL 对话框在真实 AutoCAD/NX 里的显示与回调，需要人工打开宿主验证；本次只覆盖文件、解析、识别、构建。

## 5. 变更文件

- `src/Editing/DevProjectTemplates.cs`：模板修复 + DCL/OpenDCL/FDCL 模板 + BlockStyler csproj + 多版本/多路径 SDK 探测
- `src/Project/IdeProjectInfo.cs`：`Other`/`MixedCpp` 类型、`Flavor`、目录识别
- `src/Project/ProjectLoader.cs`：工程树补工程文件/脚本/对话框资源、解决方案类型判定
- `src/Editing/FileTemplates.cs`：新增 FDCL、OpenDCL 调用骨架文件模板
- `src/UI/Wpf/DevTemplatePickerWindow.cs`：预览使用实际工程名
- `src/UI/Wpf/MainWindow.Features.cs`：新建后打开工程与首个源码/设计器
- `src/UI/Wpf/MainWindow.xaml.cs`：Other 工程构建入口、Mixed 走 LISP、LISP 文件归属
- `src/SelfTest.cs`：新增全模板工程用例、目录工程 fixture、DCL/FDCL 解析校验
- `tools/project-mgmt-check/`：独立回归工具（结构 + 真编译）
