# 多 CAD 平台：AutoCAD / 中望 ZWCAD / 浩辰 GstarCAD

CAD 侧的两个程序集——调试器 `FreeDebugger.dll` 和 FDCL 运行时 `FreePressIde.Fdcl.dll`——都是
**同一份源码、按平台分别编译**。平台差异只在极少数几处，全部集中在一个描述类里，
业务代码一律走别名，不写死 `Autodesk.AutoCAD.*`。

---

## 一、平台矩阵

| | AutoCAD | 中望 ZWCAD | 浩辰 GstarCAD |
|---|---|---|---|
| 条件编译符号 | （不定义，默认） | `CAD_ZWCAD` | `CAD_GSTARCAD` |
| 托管 API 命名空间 | `Autodesk.AutoCAD.*` | `ZwSoft.ZwCAD.*` | `Gssoft.Gscad.*` |
| 主进程 / exe | `acad` / `acad.exe` | `ZWCAD` / `ZWCAD.exe` | `gcad`、`gstarcad` / `gcad.exe` |
| 注册表厂商根 | `SOFTWARE\Autodesk\AutoCAD` | `SOFTWARE\ZWSOFT`（下有 `ZWCAD`、`ZWCADM`…） | `SOFTWARE\Gstarsoft` |
| 产品根键示例 | `…\AutoCAD\R24.3\ACAD-8101:804` | `…\ZWSOFT\ZWCADM\2026\zh-CN` | `…\Gstarsoft\GstarCAD\2024` |
| 安装目录值名 | `AcadLocation` | `Location` | `InstallPath` |
| LISP 求值入口 | `acedInvoke`（accore.dll） | 无平坦导出，走命令通道 | 无平坦导出，走命令通道 |
| COM ProgID | `AutoCAD.Application` | `ZWCAD.Application` | `GstarCAD.Application` |

> 中望机械版的产品根键是 `ZWCADM` 而不是 `ZWCAD`，所以探测时不写死产品名：
> 从厂商根开始逐层往下找「那个目录下真的有本平台 exe」的那一项。

---

## 二、编译

```powershell
# 全部平台
.\FreeDebugger\build-FreeDebugger.ps1
.\FreeFdclRuntime\build-FreeFdclRuntime.ps1

# 只编某一个
.\FreeDebugger\build-FreeDebugger.ps1 -Platforms ZWCAD
.\FreeFdclRuntime\build-FreeFdclRuntime.ps1 -Platforms GstarCAD -NoPause
```

单工程也可以直接 `dotnet build Platforms\ZWCAD\FreeDebugger.ZwCad.csproj -c Release`。

产物位置（IDE 的 `CadBootstrap.PluginDirectory` 就按这个找，别改）：

```
D:\FreePressIDE\
  FreeDebugger.dll                FreePressIde.Fdcl.dll          ← AutoCAD（与 IDE 根同级）
  net8\FreePressIde.Fdcl.dll                                     ← AutoCAD 2025+
  cad\zwcad\    FreeDebugger.dll  FreePressIde.Fdcl.dll  System.Data.SQLite.dll  x64\SQLite.Interop.dll
  cad\gstarcad\ FreeDebugger.dll  FreePressIde.Fdcl.dll  System.Data.SQLite.dll  x64\SQLite.Interop.dll
```

### SDK 从哪来

按顺序取第一个可用的：

1. 本机安装目录（`ZwCadRoot` / `GstarCadRoot`，版本与本机 CAD 完全一致，最稳）；
2. `D:\FreePressProjects\packages\` 里已解包的 `zwcad.netapi.20.20.0`、`gstarcad.net.20.24.0`；
3. 浩辰还有第三档：都没有时用 `PackageReference` 从 nuget.org 还原官方 SDK
   （干净机器 / CI 首次编译要联网）。

第 3 档带 `ExcludeAssets="runtime"`：**只取编译引用，绝不把 CAD 自带的程序集复制进产物目录**，
否则 NETLOAD 时会和 CAD 进程里的同名程序集打架，表现是"加载成功但命令不存在"。
中望没配第 3 档：`zwcad.netapi` 的公开版本是 20.20（ZWCAD 2022 那代），
API 比本机的 2026 旧，编不过的概率大，宁可让它在第 1、2 档就停下并明确报缺 SDK。

---

## 三、装进 CAD

- **IDE 的「加载到 CAD」**：直接对 `cad\<flavor>\FreeDebugger.dll` 发
  `(command "_.NETLOAD" ...)`，之后靠心跳认领进程。中望、浩辰走 COM `SendCommand`，
  与 AutoCAD 完全同一条路径。
- **手工**：在 CAD 命令行

  ```
  (command "_.NETLOAD" "D:/FreePressIDE/cad/zwcad/FreeDebugger.dll")
  (command "_.NETLOAD" "D:/FreePressIDE/cad/zwcad/FreePressIde.Fdcl.dll")
  ```

  两个 DLL 必须同目录：`FREEPRESSLOAD` 和 FDCL 的独立界面宿主 `FreeFdclHost.exe`
  （在 IDE 根目录，插件目录会往上找三层）都按这个关系找文件。

一定不要跨平台混用：中望的 `FreeDebugger.dll` 在 AutoCAD 里 NETLOAD 会因为找不到
`ZwSoft.ZwCAD` 程序集而失败，反之亦然。

---

## 四、三处必须知道的差异（已处理）

**1. 产品根键不统一。** 中望有 `ZWCAD`（标准）、`ZWCADM`（机械）、`ZWCADP`（专业）等，
浩辰有 `GstarCAD` 与 OEM 分支。`CadPlatform.RegistryRoots` 只给到厂商这一级，
`CadLauncher` 逐层往下找安装目录，命中条件是"该目录下真有 exe"。

**2. 没有可用的 `acedInvoke`。** 实测中望 2026 只导出 `zcedInvoke` 的 C++ 修饰名，
平坦导出拿不到函数指针；浩辰同族命名习惯接近。这条通道断掉后，调试器的求值改走
**命令通道**：

```
写临时 .lsp  →  Editor.Command("(load ...)")  →  LISP 里调 (FreePress_Capture 结果)
            →  静态字段  →  AcedInvoker.EvalCatch 取出
```

返回协议与原生通道完全一致（`OK|文本` / `ERR|消息`），所以上层代码不用分支。
代价是：必须有活动文档、必须在命令上下文里，且结果是 prin1 后的文本形态。

**3. 注册表里没有 `TRUSTEDPATHS` / `SECURELOAD`。** 装插件时先用
`vl-catch-all-apply` 包住 `setvar`，取不到就跳过——不要把 AutoCAD 的 sysvar 当成通用能力。

---

## 五、已知限制

- 浩辰本机没装：SDK 取自 `gstarcad.net 20.24.0`（GstarCAD 2024 那代），
  编译通过、探测逻辑与 AutoCAD/中望共用同一套，但**未做真机联调**。
  建议第一次在浩辰里手工 NETLOAD 一次，确认 `FREEPRESSLOAD`、`FDCL` 命令都在。
- 中望的 LISP 方言与 AutoCAD 有出入（个别 `vl-*`、`acet-*` 扩展不在）。
  调试引擎的「编译检查」（`vlisp-compile`）在中望上不可用，会直接返回 ERR，属预期。
- 32 位 CAD 未覆盖：三个平台的工程都按 64 位编译，`x86\SQLite.Interop.dll` 只是随包冗余。

## 六、相关文档

- [异常处理与防崩溃设计](EXCEPTION-HANDLING.md)：三层兜底、FDCL 回调错误账本与「失败不关表单」、accoreconsole 无界面宿主的跳过逻辑。
