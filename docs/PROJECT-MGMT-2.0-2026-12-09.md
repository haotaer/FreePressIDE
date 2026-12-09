# 工程文件管理 2.0（CAD / UG）— 2026-12-09

上一轮（`PROJECT-MGMT-2026-12-09.md`）解决的是“10 类二次开发工程能不能建出来、认得出、编得过”。
这一轮解决的是“建出来以后，开发者天天要做的动作能不能少动手，而且不出错”。

结论：11 项全部落地，编译 0 错误，内置自测 38 条全通过，10 模板端到端回归 `PROJECT-MGMT: ALL PASSED`。

## 一、原来的不足（自查结论）

| # | 问题 | 后果 |
|---|---|---|
| 1 | 改名/删除只动磁盘，不改 `.prj` 的 `file=`、csproj 的 `<Compile Include>`、vcxproj 的 `<ClCompile Include>` | 下次构建少文件或直接失败，且很难看出原因 |
| 2 | 新建文件只写盘，不写工程文件 | `.prj` 工程树看不到新文件，LISP 加载顺序里也没有 |
| 3 | 加入/移除文件只支持 LISP；对 csproj/vcxproj 误报“目录型工程自动包含” | CAD/UG 的 .NET、C++ 工程只能手工改工程文件 |
| 4 | 工程属性的 `CadTargets`、`BatchBuildForMultipleCadVersions` 只存不用 | 勾了 2015+2024 也只编 csproj 写死的一个版本 |
| 5 | `.prj` 可能写绝对路径 | 工程换机器/换目录就失效 |
| 6 | SDK 配置分散在 csproj、`build-multi.ps1`、IDE 属性三处 | 三处不一致时“脚本能编、IDE 不能编” |
| 7 | 没有工程体检、没有目录监听、多工程不持久化、没有解决方案级批量构建 | 出错靠猜，重启后工程全丢 |
| 8 | 模板建完只说“创建成功”，不告诉你本机能不能编、下一步干什么 | 第一次用的人卡在 SDK/加载方式上 |
| 9 | AI 只能读工程，不能改工程结构 | “帮我加个命令文件”只能人工点 |

## 二、这轮做了什么

### P0-1 工程引用编辑层（`src/Project/ProjectFileEditor.cs`）

统一入口：`AddFiles` / `RemoveFiles` / `ReplacePath` / `NormalizePaths` / `FindMissingReferences` / `RemoveMissingReferences`。

- `.prj` / `.fplisp`：按 `file=` 读写，始终写相对路径（含空格的路径加引号），工程可整目录迁移。
- `.csproj`：老式写 `<Compile Include>`；SDK 风格识别 `Sdk` 属性与 `EnableDefaultCompileItems`，加入时返回“自动包含”，移除时写 `<Compile Remove>`。
- `.vcxproj`：`.cpp/.c/.cc/.cxx` → `ClCompile`，`.h/.hpp/.hxx` → `ClInclude`，其余 → `None`。
- XML 用 `XDocument` + `PreserveWhitespace` + `DisableFormatting`，不改开发者原有缩进。
- 只处理真正的文件项（`Compile/ClCompile/ClInclude/None/...`），不会把 vcxproj 的 `<ProjectConfiguration Include="Debug|x64">` 当文件。

顺带修了 `LispProject.Load` 的真实 bug：`.prj` 里的相对路径原来相对进程当前目录解析，现在相对**工程文件所在目录**解析。

### P0-2 多版本构建接线（`src/Project/CadBuildPlanner.cs`）

`Plan(csproj, props)` 读工程属性里启用的 `CadTargets`，去重后为每个版本生成：

```
dotnet build X.csproj -c Release -p:AcadVersion=2015 -p:AcadSdkRoot="D:\ObjectARX\ObjectARX 2015"
```

没勾任何版本时回退 csproj 的 `AcadVersion`。`Build()` 检测到 CAD csproj 且有多个版本时走 `BuildCadVersions`，逐版本输出分段日志并统计成功/失败，全部成功且开启 `AutoCopyOutput` 才复制产物。

### P0-3 工程体检 + 一键修复（`src/Project/ProjectPreflight.cs`、`src/UI/Wpf/PreflightWindow.cs`）

检查项：失效工程引用（REFS）、LISP 空工程、CAD 每个目标版本的 `inc\AcMgd.dll`（CAD-SDK）、csproj `AcadSdkRoot` 是否存在（CAD-DECL）、ARX `inc`/`lib-x64`、NX 托管程序集（`NXBIN\managed` → `UGII\managed` → `UGOPEN`）、NX C++ `UGOPEN\uf.h`、GRIP 编译器、MSBuild。

一键修复：`refs:prune`（清失效引用）、`cad:switch`（切到本机已装版本并同步改 csproj 的 `AcadVersion`/`AcadSdkRoot`）、`cad:sdk`、`cad:patch-sdk`、`nx:auto`。

入口：`工程 > 工程体检`；窗口列出红/黄/黑三级问题、详情、重新检测、一键修复、打开目录。

### P1-4 配置单一真相

IDE 工程属性成为唯一入口：勾选的目标版本既驱动构建，也驱动体检；`AcadVersion`/`AcadSdkRoot` 由 IDE 写入 csproj，脚本仍可单独跑但不再需要手工同步版本表。

### P1-5 工作区持久化（`IdeSettings` + `MainWindow`）

`openProjects` / `activeProject` 写入设置 JSON；启动时（非命令行带工程参数）在 `ApplicationIdle` 恢复上次打开的工程与活动工程；打开/切换/关闭工程时即时保存。

### P1-6 目录监听（`src/Project/ProjectWatcher.cs`）

`FileSystemWatcher` 只听 `FileName` / `DirectoryName`，700ms 节流，忽略 `bin/obj/.git/.vs/.freepress/node_modules`；外部新增/改名/删除触发刷树，IDE 自己保存不会疯狂刷。

### P1-7 解决方案级批量构建

`工程 > 构建全部已打开的 .NET / CAD 工程`：遍历所有已打开工程，CAD 工程按版本计划展开，普通工程单次构建，最后给“成功 N / 失败 M”的分组统计。

### P2-8 构建失败诊断（`src/Project/BuildDiagnostics.cs`）

| 错误 | 建议 |
|---|---|
| MSB4019 | vcxproj 里 `$(VCToolsPath)` 应为 `$(VCTargetsPath)` |
| MSB1006 | 参数里的 `;` 要加引号 |
| LNK1104 / LNK2019 | 补 `ac1st<ver>.lib` / `accore.lib`（CAD）或 `libnxopencpp.lib;libugopenint.lib`（UG） |
| C2664 | ARX 字符串用 `ACRX_T` |
| C4819 | 加 `/utf-8` |
| CS0246 / CS0234 | 检查 SDK 引用与 `HintPath` |
| NETSDK1005 / NU1101 | 检查 `TargetFramework` 与包源 |

建议直接追加在构建日志对应错误行下面，不另开窗口。

### P2-9 AI 工程操作（`src/Ai/IdeTools.cs`）

新增 4 个工具：`ide_project_add_files`、`ide_project_remove_files`、`ide_project_rename_file`、`ide_project_preflight`。
自然语言“把 Foo.lsp 改名成 Bar.lsp”会真的改磁盘 + 改工程文件 + 刷树，和人点右键同一条路径。

### P2-10 模板能力清单 / 下一步（`src/Editing/DevTemplateGuide.cs`、`TemplateGuideWindow`）

10 个模板各有：需要什么（SDK/宿主）、产出什么、怎么加载、至少 3 步操作。建完模板自动弹出，可一键“构建”或“打开目录”；模板选择窗口也会显示同一份说明。

### P2-11 版本矩阵可视化（`ProjectPropertiesWindow`）

CAD 目标列表每行显示：`☑ 2015 [TF] · SDK ✔/✘`，并新增“检测本机 SDK”按钮，保存逻辑不变。

## 三、验证

```
cd D:\FreePressProjects\C#.netFreePressIDE
dotnet build FreePressIDE.csproj -c Release          # 0 error（仅历史 NU1900 警告）
bin\Release\net9.0-windows\FreePressIde.exe --selftest
# => SELFTEST: ALL PASSED（38 条，新增 6 条）
```

新增 6 条自测：

1. 工程引用编辑（.prj / csproj / vcxproj 加/删/改名 + 失效引用清理）
2. 工程体检（SDK / 声明 / 失效引用）与一键修复
3. CAD 多版本构建计划（启用 2 个版本 → 2 条命令，禁用版本被忽略）
4. 构建失败诊断（MSB4019 / LNK1104）
5. 模板能力清单与 AI 工程工具注册
6. 工作区持久化（openProjects / activeProject 往返）

端到端回归：

```
cd tools\project-mgmt-check
dotnet build ProjectMgmtCheck.csproj -c Release
bin\Release\net9.0-windows\ProjectMgmtCheck.exe
# => PROJECT-MGMT: ALL PASSED
```

这轮给回归工具加了两类新校验：

- **引用编辑闭环**：每个模板工程加一个文件 → 工程树必须出现；重命名真实源文件 → 工程文件引用必须跟着改、识别不能失败；体检不能报 REFS；最后还原，不影响后续真编译。
- **多版本计划**：`cad.csharp.multi` 勾 2015+2016、禁用 2026，必须展开 2 条且参数带版本号，并打印各版本 SDK 是否有。

真编译仍然覆盖：ARX 2015（`.arx` 产物 36 KB）、CAD C#（ObjectARX 2015）、NXOpen C# / C++ / BlockStyler（NX 2406）；GRIP 因本机无 `gripnc.exe` 只验模板与脚本。

## 四、已知边界（不假装解决）

- `.odcl` 是 OpenDCL Studio 私有二进制，IDE 只读/预览/转 FDCL，不伪造。
- GRIP 自 NX 2306 起移除 `gripnc.exe`，本机 NX 8 也没有，无法真编译。
- BlockStyler 模板只适配 NX 2306+（NX 8 托管 API 缺类）。
- DCL/OpenDCL/FDCL 未做宿主 CAD 内 UI 级自动化，预览仍是静态解析。
- 文件监听基于 `FileSystemWatcher`，网络盘/大量文件同时变更时可能丢事件，提供手动刷新兜底。

## 五、下一步可扩展

1. **工程级依赖图**：把 `ProjectReference`、LISP `load` 关系画出来，改名时提示“这 3 个工程依赖它”。
2. **模板参数化**：建工程时问“要不要带面板/命令前缀”，而不是建完再删。
3. **构建缓存与增量**：按版本记录上次成功时间，只编改动过的版本。
4. **CI 对齐**：把 `ProjectMgmtCheck` 接进 GitHub Actions，模板一改就回归。
5. **AI 结构化编辑**：现在能加/删/改名，下一步支持“把这段代码拆成新文件并自动加进工程”。
