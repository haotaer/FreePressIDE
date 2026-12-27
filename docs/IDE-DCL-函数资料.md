# IDE 的 DCL 函数资料（补全 / 调用提示 / 参数检查）

编辑器里所有 `dcl-*` 函数的补全、调用提示和参数个数检查，来自一份随 DLL 内嵌的资料表
`src\Core\Data\OpenDclFunctions.tsv`。

标准 DCL 的可运行示例（全瓦片、参数表单）在 [`examples/README.md`](../examples/README.md)，
对应文件为 `examples/dcl-all-tiles.*`、`examples/dcl-params.*`。

## 这份资料里有什么、没有什么

**有什么**：函数名、完整签名、返回类型、参数名、最少/最多参数个数。
这些都是接口事实——要让一段现成的 LISP 代码在兼容层上跑起来，就必须知道函数叫什么、收几个参数。

**没有什么**：任何第三方帮助文档的正文、译文、示例段落。
说明列（`description` / `descriptionZh`）由 `tools\opendcl-doc\sanitize-opendcl-tsv.ps1`
按函数名的「族 + 动作」自动拼出，例如 `dcl-Animation-Close` → `动画 · 关闭（参数 ≥1）`。
这类自动生成的短句只是把我们自己的词表套到标识符上，不含他人文字。

> 早期版本曾经把在线帮助的英文原文整段抓进 `description` 列随 DLL 分发，属于复制他人文字作品，
> 已在 2026-12-08 全量清除；生成脚本也已改造，重新抓取时会自动丢弃正文、只留接口事实。

## 收录范围

| 项目 | 数量 |
|---|---|
| 函数名（连字符写法，如 `dcl-Form-Show`） | 877 |
| 资料条目（连字符 + 下划线两种写法各一条） | 1754 |
| 其中有真实签名（非「对象 + 任意参数」兜底）的 | 741 |

下划线写法（`dcl_Form_Show`）是兼容层接受的别名，补全和检查对它一样生效。
函数名清单另有 `tools\opendcl-functions.tsv`（884 行，含 320 个 `Control-Get/Set<Prop>` 属性访问器与 34 个顶层全局函数，覆盖公开帮助页 877 个 `dcl-*`），用于补齐资料页未单列的函数。
IDE 内嵌的资料表 `src\Core\Data\OpenDclFunctions.tsv` 同步包含这 34 个全局函数（`dcl-MessageBox`、`dcl-GetVersion`、`dcl-Invoke` 等，`dcl-X` / `dcl_X` 成对，分类「DCL · 全局函数」，带英文原描述与中文说明）。

每个函数记录 12 列：函数名、签名、返回类型、分类（`DCL · 表格` 这种）、最少/最多参数个数、
英文说明、参数列表、中文说明、中文参数说明、示例、中文返回说明。
属性函数的签名取自 `getprop` / `setprop` 两个入口，签名里已含对象参数。

## 编辑器里的表现

1. 输入 `dcl-` 或 `dcl_` 立刻列出候选，描述行前面带完整签名，例如
   `(dcl-Form-Show <control> [PositionX] [PositionY])   表单 · 显示（参数 1~3）`
2. 光标停在函数名上或输入左括号后，显示调用提示：签名、返回类型、各参数含义
3. 参数给多了或给少了，报 **LSP101**：`dcl-Control-SetText 最多接受 2 个参数，当前有 4 个`
4. 函数名拼错，报 **LSP104** 并给候选：`未知的 DCL 函数：dcl-Form-Shw —— 是否想写：dcl-Form-Show？`
   （按编辑距离 ≤3 匹配，只对 `dcl-*` 前缀生效，不会干扰普通 AutoLISP 函数）
5. 参数本身是列表的函数（如 `dcl-Grid-DrawArc` 这类 `List of Lists` 签名），不校验个数，
   避免误报

检查逻辑在 `src\Core\LispAnalyzer.cs`，资料加载与候选建议在 `src\Core\LispFunctionDatabase.cs`。
`LispSyntaxChecker`（纯语法层）不含 DCL 逻辑，避免与语义层重复报错。

## 重新生成资料

```powershell
cd D:\FreePressProjects\C#.netFreePressIDE\tools\opendcl-doc
pwsh .\sanitize-opendcl-tsv.ps1           # 只清洗现有表（离线、幂等）
pwsh .\build-opendcl-tsv.ps1 -Offline     # 用本地页面缓存重建签名，再自动清洗
```

- 页面缓存默认在 `%TEMP%\odcl_help\pages`，用 `-CacheDir` 可改；已下载的页面会跳过
- `build-opendcl-tsv.ps1` 写完盘会立刻调用清洗脚本，即使抓到正文也不会留在产物里
- 输出默认覆盖 `src\Core\Data\OpenDclFunctions.tsv`，用 `-Out` 可改
- 生成后必须重新编译：`dotnet build FreePressIDE.csproj -c Release`
- 部署：`.\BuildAndCopy.ps1 -Mode 2 -NoPause`（会重建 `D:\FreePressIDE`）

## 回归验证

```powershell
cd D:\FreePressProjects\C#.netFreePressIDE\tools\odcl-ide-check
dotnet run -c Release
```

输出函数库总数、DCL 条目数、几个代表函数的签名、补全命中数、LSP104/LSP101 触发情况，
末行 `RESULT: PASS` 即全部正常。改了 TSV 或检查逻辑后跑一遍再发布。

## FDCL 扩展函数资料（`fdcl:*` / `fdcl-*`）

除了 OpenDCL 的 `dcl-*` 兼容面，IDE 还内嵌了 FDCL 运行时自带的扩展函数表
`src\Core\Data\FdclFunctions.tsv`（182 条，列格式与 OpenDclFunctions.tsv 相同），
由 `tools\gen-fdcl-functions.ps1` 生成，数据来自三处：

1. `docs\FDCL-CAD-API.md` 与 `docs\FDCL-UI-API.md` 的函数表（签名 + 中文说明）；
2. `FreeFdclRuntime\src` 里 `[LispFunction("fdcl...")]` 方法上方的 XML 注释
   （以 `(fdcl:xxx ...)` 签名开头的那些）；
3. 生成脚本内置的补充表（`control-*` / `combo-*` / `list-*` / `grid-*` / `form-*` / 错误处理等无注释函数）。

编辑器里的表现：

- 输入 `fdcl:`、`fdcl-`、`fdcl_` 都会弹出候选（LISP 标识符字符集已包含 `:` `-` `_`），补全项描述前置完整签名；
- 悬停 / 调用提示直接显示签名、中文说明；
- 参数个数检查（LSP101）按签名推导（脚本先把 `"a b"`、`'((a b) (c d))` 这类示例字面量折叠成单个参数再计算，`...` 视为可变参数）；
- 拼错的 `fdcl:*` 会报 **LSP107** 并给出编辑距离 ≤ 3 的候选；`fdcl_ui-show` 这类下划线写法按官方冒号拼写比对。

更新流程：改完运行时源码或 docs 的 API 表后执行

```powershell
pwsh -File tools\gen-fdcl-functions.ps1
dotnet build FreePressIDE.csproj -c Release
cd tools\odcl-ide-check; dotnet run -c Release   # 含 FDCL 段落，末行 RESULT: PASS
```

`tools\odcl-ide-check` 会断言 FDCL 条目数 182、代表函数存在、补全命中、调用提示、拼写建议、
`fdcl:ui-show` / `fdcl:ui-add` / `fdcl:ui-grid` / `fdcl:ui-spec` 等参数个数，以及 LSP107 / LSP101 诊断。
