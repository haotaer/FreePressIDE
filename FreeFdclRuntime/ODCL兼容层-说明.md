# FreePressIde.Fdcl —— ODCL / DCL 兼容层

替代 OpenDCL：让老 LISP 代码里的 `dcl-Project-Load` / `dcl-Form-Show` / `dcl-Control-SetValue` 这一整套调用，直接跑在 WPF 上，不需要安装 OpenDCL 运行时。

## 一、原来「NETLOAD 后没反应、LSP 找不到函数」的真正原因

原来的 `FreePressIde.Fdcl.dll` 只是一堆普通类库代码，程序集里**没有**：

- `[assembly: ExtensionApplication(...)]` —— 所以 AutoCAD 加载完不会回调任何初始化逻辑；
- 任何 `[LispFunction("...")]` / `acedDefun` —— 所以 AutoLISP 符号表里根本没有 `dcl-*`；
- 对 acmgd / acdbmgd / accoremgd 的引用 —— 所以也没有能力注册。

`NETLOAD` 只是把程序集读进 AppDomain，**注册 LISP 函数是 Autodesk.AutoCAD.Runtime 扫描 `[LispFunction]` 这一步做的**，没有标记就什么都不会发生。所以你看到的现象（加载成功、函数找不到）就是这么来的。

## 二、现在的结构

| 文件 | 作用 |
| --- | --- |
| `src/AutoCAD/FdclExtension.cs` | `IExtensionApplication` 入口；`FDCLINIT` / `FDCLINFO` / `FDCLTEST` 命令；释放并加载 LISP 垫片 |
| `src/AutoCAD/FdclDclApi.cs` | **OpenDCL 公开函数名**（`dcl-*` 与 `dcl_*` 双拼写）注册为 LispFunction，接收不定长参数 |
| `src/AutoCAD/FdclLispApi.cs` | 内部原语 `fdcl:*`（project / form / control / combo / list / grid），并负责 `Document.SetLispSymbol` 符号绑定 |
| `src/AutoCAD/FdclLisp.cs` | ResultBuffer 读写助手（含单元素列表自动拆包） |
| `src/AutoCAD/FdclProjectLoader.cs` | 项目解析：文本 `.dcl/.fdcl/.xml` 直读；**二进制 `.odcl` 解密解压 + 骨架生成** |
| `src/AutoCAD/FdclUiBuilder.cs` | DCL 文本 → Fdcl 文档 → WPF 控件树 |
| `src/AutoCAD/FdclFormHost.cs` | 表单宿主：取值/赋值/网格/事件 |
| `src/AutoCAD/FdclSession.cs` | 项目与会话注册表、事件派发（`SendStringToExecute` 回 LISP） |
| `src/AutoCAD/Fdcl.bootstrap.lsp` | LISP 垫片：标量返回修正、事件分发、少量别名（嵌入资源，运行时释放到 `%APPDATA%\FreePress\`） |

### 三个必须知道的实现细节

1. **`dcl-*` 必须由 .NET 注册，不能用 LISP 包装**
   AutoLISP 的 `defun` 参数个数固定，老代码 `(dcl-Project-Load p)` / `(dcl-Project-Load p T)` / `(dcl-Project-Load p T "Key")` 混用时必然报「参数太多/太少」。托管 `LispFunction` 收的是 `ResultBuffer`，天然变参。

2. **裸符号必须在 Project-Load 里同步绑定**
   `(dcl-Form-Show InitForm/Initodcl)` 里的 `InitForm/Initodcl` 是**未绑定符号**，AutoLISP 求值成 `nil`。
   现在 `dcl-Project-Load` 成功后立刻用 `Document.SetLispSymbol` 把 `Proj/Form`、`Proj/Form/Tile` 绑成它们自己的名字字符串（同步，不能靠 `SendStringToExecute` 排队，否则下一行还是 nil）。

3. **托管函数返回值在 LISP 侧一律是列表**
   `ResultBuffer` 返回 `"ABC"` → LISP 收到 `("ABC")`，`(strcat ...)`、`(= x 0)` 全会炸。
   - 失败返回空 `ResultBuffer` → LISP 拿到**真 nil**（所以 `(if (dcl-Form-Show ...))` 语义正确）；
   - 取值类函数（`GetText` / `GetCount` / `GetCurSel` / `Grid-GetCellText` …）由垫片包一层 `car` 还原成标量。

## 三、`.odcl` 格式已经破解

OpenDCL 的 `.odcl` 不是 XML，是私有容器：

```
0..2    "akz"
3       版本号（样本都是 3）
4..7    解压后字节数（LE32）
8..11   校验值（LE32）
12..    数据流：逐字节 XOR 0x7E 之后是标准 zlib（78 9C ...）
```

解出来的内部流是 OpenDCL 自定义属性流（字符串记录 = `FF FE FF` + 长度 + UTF-16），
其中「控件名 / 事件函数名 / 标题 / 字体」是相邻记录，所以：

- 事件函数串 → 得到 `项目/表单/控件#事件`，控件 key 与老 LSP 完全一致；
- 字体记录（`MS Shell Dlg` 等）往前回溯 → 补上**没有事件函数**的控件，并带回中文标题。

自动生成的骨架 DCL 落在 `%APPDATA%\FreePress\odcl\<项目名>.dcl`。
控件 key、标题都是真的，**布局与个别控件类型（按名字推断）需要手工调一次**；
调好后把该文件复制成 `<odcl同目录>\<项目名>.dcl`，兼容层会优先使用文本旁路。

## 四、用法

```lisp
;; 1) 加载（AutoCAD 2025 用 net8.0-windows 产物，2024 及更早用 net48 产物）
(command "_.NETLOAD" "D:/FreePress/FreePressIde.Fdcl.dll")

;; 2) 老代码原样跑
(setq dcl_idInitForm (dcl-Project-Load (Free_GetFreePressPath "\\odcl\\InitForm.odcl")))
(dcl-Form-Show InitForm/Initodcl)
(dcl-Control-SetValue InitForm/Initodcl/SetCADVarsFromIni 1)
```

诊断命令：

| 命令 | 说明 |
| --- | --- |
| `FDCLINFO` | 程序集路径、CAD/CLR 版本、已注册原语数、已加载项目/表单、垫片与日志路径 |
| `FDCLTEST` | 自检：原语清点、DCL 解析、WPF 构建、odcl 探测 |
| `FDCLINIT` | 重新释放并加载 LISP 垫片 |

日志：`%APPDATA%\FreePress\Fdcl.log`

## 五、构建与部署矩阵

```
dotnet build FreeFdclRuntime.csproj -c Release
```

| CAD 版本 | 托管运行时 | 用哪个产物 |
| --- | --- | --- |
| AutoCAD 2025 / 2026 | .NET 8 | `bin\Release\net8.0-windows\FreePressIde.Fdcl.dll` |
| AutoCAD 2016–2024 | .NET Framework 4.8 | `bin\Release\net48\FreePressIde.Fdcl.dll` |

`FreeDebugger.lsp` 里的 `FREEPRESSLOAD` 按 `FREEPRESS_DLL_DIR` 找 dll，
注意 2025 上要放 net8 的那一份（旧注释写「均为 net4.8」对 2025 不成立）。

## 五点五、中望 / 浩辰怎么编、怎么部署

三家的 .NET API 是同一套 ObjectARX 接口的命名空间改写：

| CAD | 命名空间 | 托管程序集 | 运行时 |
| --- | --- | --- | --- |
| AutoCAD | `Autodesk.AutoCAD.*` | acmgd / acdbmgd / accoremgd | net48 或 net8（按年份） |
| 中望 ZWCAD | `ZwSoft.ZwCAD.*` | `ZwManaged.dll` / `ZwDatabaseMgd.dll` | .NET Framework 4.8 |
| 浩辰 GstarCAD | `Gssoft.Gscad.*` | `GcMgd.dll` / `GcCoreMgd.dll` / `GcDbMgd.dll` | .NET Framework 4.8（2024 版 SDK） |

源码里**不出现**任何一家的命名空间：全部集中在
`src\AutoCAD\PlatformUsings.cs`，按编译宏 `CAD_AUTOCAD` / `CAD_ZWCAD` / `CAD_GSTARCAD`
给同一批类型起别名（`Document`、`ResultBuffer`、`LispFunctionAttribute` …）。
这样 `FdclDclApi` / `FdclLispApi` 这些业务代码一行都不用改，也不会把 CAD 的
`Font` / `FlowDirection` / `DataTable` / `RegistryKey` 拉进 WPF/WinForms 里撞名。

工程布局（`CAD_PLATFORM` 约定与 `FreePresstools` 项目一致）：

```
FreeFdclRuntime\
  FreeFdclRuntime.csproj                         AutoCAD（net48 + net8.0-windows）
  Platforms\ZWCAD\FreeFdclRuntime.ZwCad.csproj   中望    → bin\Release\ZWCAD\
  Platforms\GstarCAD\FreeFdclRuntime.GstarCad.csproj  浩辰 → bin\Release\GstarCAD\
  build-FreeFdclRuntime.ps1                      一次编三份
FreeDebugger\  （同样的 Platforms\ZWCAD、Platforms\GstarCAD 布局）
```

引用路径可用属性覆盖：`-p:ZwCadRoot=<ZWCAD安装目录>`、`-p:GstarCadRoot=<浩辰安装目录>`、
`-p:PackagesRoot=<NuGet包目录>`；没装对应 CAD 时自动回退 NuGet 包
`zwcad.netapi.20.20.0\lib\net46` 与 `gstarcad.net.20.24.0\lib\net48`。

CAD 里装法完全一样，文件名不变：

```lisp
(command "_.NETLOAD" "D:/FreePress/Fdcl/ZWCAD/FreePressIde.Fdcl.dll")   ; 中望
(command "_.NETLOAD" "D:/FreePress/Fdcl/GstarCAD/FreePressIde.Fdcl.dll") ; 浩辰
```

## 六、已知限制

1. 骨架 DCL 的控件类型按名字推断（`xxxButton`→按钮、`Label*`→文本、`editXXX`→编辑框…），
   复选框这类「无事件、名字也没特征」的控件可能被当成编辑框，需要人工改一次 `.dcl`。
2. 图片/图标控件（`PictureBox`）暂以文本占位。
3. 表单是 modeless（`Show()`），事件通过命令行排队回 LISP，避免阻塞 CAD 主线程。
4. 事件回调命名契约：`c:项目/表单#OnInitialize`、`c:项目/表单/控件#OnClicked|OnSelChanged|OnEditChanged|OnDblClicked|OnScroll`、`#OnClose`。

---

## 三、显示层统一（2026-12-21）

| 宿主 | 显示层来源 |
| --- | --- |
| CAD 运行时 `FreePressIde.Fdcl.dll`（`dcl-*` 兼容层 + `fdcl:*` 扩展） | `src/AutoCAD/FdclUiBuilder.cs` + `FdclFormHost.cs` |
| 独立 UI 宿主 `FreeFdclHost.exe` | 源码链接同一份 `FdclUiBuilder.cs` / `FdclFormHost.cs` |
| IDE 设计器预览（`FdclStudioWindow` / `FdclDesignerWindow`） | 链接同一份源码；`src/Fdcl/FdclRenderer.cs` 已是薄适配层（元素→FdclControl 映射） |
| IDE 预览运行（`FdclRuntime.Show`） | `FdclFormHost.BuildCore` 同一路径，事件经 `FdclSession.DispatchHook` 回调 |

IDE 的 `src/Fdcl` 不再保存模型/主题/渲染器的独立副本；`FreePressIDE.csproj` 用 `FDCL_HOST` 编译
`FreeFdclRuntime/src` 下的同一批文件。`src/Fdcl/FdclHostSession.cs` 提供无 CAD 进程的 `FdclSession` 替身。

## 四、流畅性优化（2026-12-21）

- **事件泵**：CAD Idle 时若 IPC 事件队列为空直接返回，不查 `CMDACTIVE`；有事件时 25ms 缓存命令状态、延后日志限频；
  监听文档 `CommandEnded/CommandCancelled/CommandFailed`，命令结束立即排水，回调不等待下一次 Idle。
- **宿主→CAD 通道**：`FreeFdclHost` 写线程用 `Monitor.Wait/PulseAll` 替代定时轮询，事件按代次 512 条合批一次写出，切换表单时清空残留。
- **主题**：样式表按 17 个配色/尺寸字段缓存复用；冻结画刷/字体族缓存；共享主题与命名主题带缓存；`ShowCore` 先给空窗套主题再填内容，只套一次。
- **查找**：`FdclControl` 属性字典索引；`ui-*` 的控件查找用 `UiForm.ControlIndex` 字典；图片按路径+时间戳缓存冻结位图。
- **输入**：空绑定不挂键盘隧道事件；文本输入焦点判断延后到命中绑定之后；连续事件 60ms 尾去抖并复用 `DispatcherTimer`。
- **验证**：`UiPreview selftest`、IDE `--fdclaudit/--fdcltest/--wiringaudit`、net8 冒烟全通过；微基准见 `docs/OPENDCL-COMPAT.md` 第 21 节。
