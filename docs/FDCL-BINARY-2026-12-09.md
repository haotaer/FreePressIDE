# FDCL 二进制、加密、内嵌 LSP 与工程调试联动 — 2026-12-09

本轮目标：把 FDCL 从“设计器里的明文 JSON”变成可分发的二进制资产，并让工程调试真正带宿主、带 FDCL、带 CAD/UG 联动。

## 一、FDB1 二进制格式

| 字段 | 长度 | 说明 |
|---|---|---|
| magic | 4 | `FDB1` |
| version | 1 | 当前 1 |
| flags | 1 | bit0 加密，bit1 Deflate 压缩 |
| kdf | 1 | 1 = PBKDF2-SHA256（10 万次） |
| reserved | 1 | 0 |
| iterations | 4 | 加密时 100000 |
| saltLen + salt | 4 + 16 | 加密时随机 |
| ivLen + iv | 4 + 16 | 加密时随机 |
| payloadLen | 4 | 密文/压缩后长度 |
| macLen | 4 | 加密时 32 |
| payload | N | JSON 的 UTF-8 → Deflate → AES-256-CBC(PKCS7) |
| mac | 32 | HMAC-SHA256，覆盖 magic 到 payload 末尾 |

- 先验 HMAC 再解密：密码错误、文件被改都会明确报“密码错误或文件已损坏”，不会把乱码交给 JSON 解析。
- 未加密也可以压缩；未加密容器不写 salt/iv/mac。
- 密码来源：调用方传入 > 环境变量 `FREEPRESS_FDCL_KEY`。
- 读取保护：单文件上限、解压后 64MB 上限（防压缩炸弹），长度字段全部做范围校验。

实现：`src/Fdcl/FdclBinary.cs`，CAD 运行时通过 `<Compile Include="..\src\Fdcl\FdclBinary.cs">` **共用同一份源码**，两边格式不会走偏。

## 二、读 FDCL 的三条路径

1. **文本 `.fdcl`（JSON）**：IDE 设计器保存的格式。CAD 运行时以前只认 XML/DCL，读 `.fdcl` 会得到 0 个对话框；本轮在 `FdclProjectLoader.FillFromText` 增加 JSON 分支，用 `FdclJsonReader` 还原。
2. **二进制 `.fdb`**：`FdclProjectLoader.Load` / `LoadFromBytes` 检测 FDB1 头，解码 → `FdclJsonReader.Parse` → 正常建控件树、绑符号。
3. **内嵌 LSP**：见下一节。

`FdclJsonReader`（`src/Fdcl/FdclJsonReader.cs`）是不依赖 System.Text.Json 的最小解析器，net48 的 CAD 运行时也能用；坏 JSON 返回空文档而不是抛异常。

## 三、内嵌 LSP

IDE：`FDCL 打包` 窗口 → “导出内嵌 LSP”，或用代码：

```csharp
FdclEmbedResult r = FdclLispEmbedder.EmbedFile(@"Panel.fdcl", "pw", true, "MyPanel", "MainForm");
File.WriteAllText(@"Panel.embedded.lsp", r.Code);
```

生成结果只依赖运行时新增的一个原语：

```lisp
(fdcl:embed-load "base64…" "Panel" "MainForm" "pw")
```

- 运行时解码 base64 → 校验/解密 → 落到 `%TEMP%\FreePress\fdcl-embed\<key>-<hash>.fdb` → 走正常 `FdclSession.LoadProject` → `ShowForm`。
- 所以控件取值、事件、断点和普通 `.fdb` 完全一致，不是另一套渲染。
- base64 按 200 字符分段 `strcat`，避免单行过长。
- 密码可以写进 LSP（仅内部调试），正式分发建议不写，改在 CAD 进程里设 `FREEPRESS_FDCL_KEY`。

## 四、工程调试（CAD / UG 联动）

`src/Project/ProjectDebugPlanner.cs` 把“工程 + 工程属性”翻译成方案：

- 类型识别：AutoLISP / CAD .NET / CAD C++ / NX .NET / NX C++ / GRIP / 普通 .NET。
- 宿主：工程属性 `DebugHostPath` 优先，否则 AutoCAD 走 `CadHosts`（跳过已停用版本），NX 走 `CppApiCatalog.DetectNxRoot` 的 `ugraf.exe`。
- 加载命令：`NETLOAD`/`arxload`/`(load "*.lsp")`/`NX Open`；`DebugCommand` 作为启动命令。
- FDCL：`DebugFdclPath` + `DebugFdclKey` 自动生成 `(fdcl:project-load …)` 与 `(fdcl:form-show "key/form")`，表单名从文档里读。
- 环境变量：`DebugEnvironment`（`NAME=VALUE;…`）会写进 `csproj.user` 与宿主进程；NX 默认补 `UGII_USER_DIR=工程目录`。
- 入口：`工具 > 工程调试方案（CAD / UG 联动 + FDCL）` 或命令面板 `project.debugPlan`；窗口可“构建 / 启动宿主 / 复制加载命令”。

F5 插件调试也接入了工程属性：`CSharpPluginDebugger.Start(..., hostExe, environment, workingDir)`，不再只存不用。

## 五、界面入口

| 入口 | 作用 |
|---|---|
| `工具 > FDCL 打包（二进制 / 加密 / 内嵌 LSP）` | 选 `.fdcl`/`.fdb`，编译、导出、验证读取 |
| 工程树双击 `.fdb` / 拖入 `.fdb` | 打开打包窗口并验证 |
| `工具 > 工程调试方案` | 查看宿主、步骤、加载命令，一键启动 |
| 工程属性 → “调试（CAD / UG 联动）” | 宿主、命令、FDCL、环境变量、参数 |
| 命令面板 `fdcl.pack` / `project.debugPlan` | 同上 |

## 六、自测与结果

IDE `--selftest` 基础 42 条，本轮再新增许可证/增量编译 2 条，合计 44 条全通过：

1. FDB1 明文/压缩/加密往返；错误密码与篡改被拒；环境变量密码可读；文本 `.fdcl` 回归。
2. `FdclJsonReader` 还原对话框/子控件/字符串/数字属性；坏 JSON 安全降级。
3. 内嵌 LSP 的 base64 与 `.fdb` 完全一致、括号平衡。
4. CAD .NET / AutoLISP / NX 三类工程的调试方案；属性保存/读回。

`tools/project-mgmt-check` 新增 `cad.fdcl` 打包回归：压缩/加密往返 1 个对话框、内嵌 LSP base64 一致；10 模板仍 `PROJECT-MGMT: ALL PASSED`。

运行时构建：`FreeFdclRuntime` net48 + net8 双目标通过；`FreeFdclHost` 通过；部署到 `D:\FreePressIDE` 后 44 条自测仍全通过。

### 已知限制

- 无头 `accoreconsole` 不能加载带 WPF 的 FDCL 插件（NETLOAD 失败/崩溃），因此“真实 CAD 内弹窗”仍需在桌面 AutoCAD 里人工点一次；二进制解码/JSON/内嵌链路由 IDE 自测与共享源码保证。
- 加密保护的是“随手改包/明文拷走”，不是强 DRM：密码最终要交给运行时，能调试进程的人仍可截获。
- `.fdb` 目前不参与 LSP 工程的编译依赖图；改名/删除时由工程引用编辑层按普通文件处理。

## 七、扩展项落实（2026-12-09 第二轮）

下面四项已在同一分支实现并自测，不再列为“下一步”。

### 7.1 许可证段（FDB2）

- 头部版本升为 `2`，主 MAC 之后追加 `FDL1` 许可证段：
  `FDL1 | flags(1) | reserved(3) | expiresTicks(8, UTC) | machineLen(4)+机器码 | noteLen(4)+备注 | HMAC-SHA256(32)`。
- 许可证段的 HMAC 用主密钥派生的 `macKey` 覆盖“FDL1 到备注”整段；改一个字节即失败。
- 必须同时设置密码：未加密包不能带许可证（`Compile` 抛 `ArgumentException`），因为签名密钥来自 PBKDF2。
- 读取时 `FdclReadOptions` 默认 `EnforceLicense=true`：过期、机器码不符都拒绝；调试/排障可置 `false` 只读内容。
- 机器码：`MachineName + OSVersion + 系统盘卷序列号` 的 SHA-256 前 16 位（`GetVolumeInformationW`，失败回退机器名）。
- 打包窗口新增“许可证：到期天数 / 绑定本机 / 备注”，0 天表示永久；`FdclLicense.Describe()` 会写进日志。

### 7.2 FDCL 增量编译

- `FdclIncrementalCompiler` 以“对话框”为单位缓存：`panel.fdb.cache` 保存每个 dialog 的 SHA-256 与 JSON。
- 源文件、密码、压缩开关、许可证都没变、产物存在 → 直接跳过，不写盘。
- 只改一个窗体时，未变化对话框复用缓存 JSON，不重新序列化；返回 `ChangedDialogs`，打包日志显示“已重编 N 个变化项：…”。
- 最终 `.fdb` 仍是完整 FDB1/2 容器，运行时不需要改；缓存只影响编译过程。
- 换密码/压缩/许可证会自动视为整体变化，避免拿到旧产物。

### 7.3 AutoCAD `.scr` 启动脚本

- `ProjectDebugPlanner.BuildAutoCadScript(plan, reportPath)` 生成：
  `FILEDIA 0`、`CMDDIA 0`、`EXPERT 5`、`CMDECHO 0`，随后把方案里的命令逐条转成脚本行。
- `NETLOAD "x.dll"` 转成 `(command "_.NETLOAD" "x.dll")`；`arxload`/`(load …)`/`fdcl:project-load` 原样保留；`NX:` 行跳过。
- 末尾写 `FREEPRESS-SCRIPT-OK` 到报告文件，并 `princ` 完成标记，便于无人值守判断脚本是否跑到。
- 调试窗口新增“生成 .scr”，输出 `FreePressDebug.scr` 与 `FreePressDebug.report.txt`，并显示 `acad.exe /b "script"` 命令行。
- 限制不变：真实桌面 AutoCAD 的脚本执行仍需人工/COM 触发；无头 `accoreconsole` 不可用。

### 7.4 `fdcl:embed-load` 进程内缓存

- `FdclLispApi.ResolveEmbedFile(bytes, key, out reused)`：按“key + 数据 SHA-256 前 16 位”缓存临时文件路径。
- 同一 CAD 进程重复 `(fdcl:embed-load …)` 时命中缓存，不再重写 `%TEMP%\FreePress\fdcl-embed\*.fdb`，日志打印“复用缓存 …”。
- 缓存只活在进程内，退出即失效；不同数据/不同 key 不会串包。

### 7.5 本轮自测

- IDE `--selftest` 新增 2 条（许可证、增量编译），合计 44 条全通过。
- 运行时 `FdclSelfTest` 新增第 15 节（embed 缓存复用，文件时间不变）与第 16 节（许可证往返/跨机器/过期）。
- `.scr` 在“工程调试方案”自测里校验：FILEDIA/CMDDIA、FDCL 加载、完成报告、`/b` 命令行、NETLOAD 转换。
- `ProjectMgmtCheck` 仍 `ALL PASSED`；`--menutest` 仍 `ALL PASSED`；runtime net48/net8 与宿主构建通过。

## 八、仍存在的边界

- 许可证不是强 DRM：能调试进程的人仍可截获密码与明文 JSON；它的作用是阻止改包、复制到别的机器、过期继续用。
- 增量缓存不监控“引用的图片/脚本资源”变化；这类外部资源变更请删 `.fdb.cache` 或改一次窗体强制重编。
- `.scr` 的 `NETLOAD` 依赖 `FILEDIA=0` 的 CAD 版本行为；个别版本仍弹选择框时，改用 `arxload` 或手工 NETLOAD。

