# FreePress IDE 流程核对表

> 目的：把「这个软件到底能不能用」变成可重复执行的检查，而不是靠记忆。
> 每条流程都对应一个**命令行入口**（无界面或自动截图），跑完看日志/截图即可。
>
> 最近一次全量核对：2026-10-29（版本 = `D:\FreePress\IDE` 当前部署产物）。

---

## 0. 一分钟全跑

```powershell
cd D:\FreePress\IDE

# 1) 六套无界面自测（每套 5~20 秒）
foreach ($t in 'selftest','menutest','exttest','dcltest','aitest','gittest','settingstest') {
    .\FreePressIde.exe --$t
    "--- $t exit=$LASTEXITCODE"
}

# 2) 界面截图（2~5 秒/张，结果在 %LOCALAPPDATA%\FreePressIde\shots）
.\FreePressIde.exe --autoshot                 # 主窗口（空工程 + 空态提示 + 左侧活动栏）
.\FreePressIde.exe --autoshot --actbar 3      # 点活动栏第 3 格（扩展入口）→ 日志 clicked/label/tabs/selected
.\FreePressIde.exe --autoshot <工程A> --open2 <工程B>   # 多工程并存（树里应有两个工程）
.\FreePressIde.exe --autoshot --debugdemo     # 调试页塞示例数据
.\FreePressIde.exe --designer                 # XAML 设计器
.\FreePressIde.exe --designer --designerfile <xaml> --dsselect TextBox   # 点中 TextBox 应出属性
.\FreePressIde.exe --dcldesigner --dclselect 4            # DCL 设计器点中第 4 个控件 → 属性表两行
.\FreePressIde.exe --gitshot                  # Git 面板
.\FreePressIde.exe --windowshot extensions    # 扩展管理
.\FreePressIde.exe --windowshot extensions --exttab 1   # 扩展"设置"页（自动生成的控件）
.\FreePressIde.exe --windowshot extensions --exttab 2   # 扩展"功能项"页
.\FreePressIde.exe --windowshot functionlib   # 函数库
.\FreePressIde.exe --windowshot obfuscation   # 加密混淆
.\FreePressIde.exe --windowshot aidiscovery   # AI 探测

# 3) 运行判断（类库/解决方案/框架程序都应给出说明而不是 SDK 原始报错）
.\FreePressIde.exe "D:\FreePress\C#net4.8FreePresstools\FreePresstools.csproj" --runcheck
.\FreePressIde.exe "D:\FreePress\C#net4.8FreeInstall\FreePressInstaller.sln" --runcheck   # 会真的启动安装器 exe
.\FreePressIde.exe <任意 net9.0 console 工程> --runcheck                                  # 应正常 dotnet run
# 结论写 %LOCALAPPDATA%\FreePressIde\logs\ide_runcheck.log
```

日志目录：`%LOCALAPPDATA%\FreePressIde\logs`（`ide_selftest.log` / `ide_menutest.log` / `windowshot.log` / `autoshot.log` …）

---

## 1. 流程清单与结果

| # | 流程 | 入口 | 判定标准 | 2026-10-29 结果 |
|---|---|---|---|---|
| 1 | 启动不白屏 | `--autoshot` | 标题栏以下立刻是主题底色 + 加载提示，无整片白色 | ✅ |
| 2 | 打开单个文件 | `--autoshot --openfile <lsp>` | 编辑器有内容、状态栏「目标: 单文件 …」为强调色、大纲有 defun | ✅ |
| 3 | 打开工程 | `--check BuildVLX/FreePress.prj` | 45 文件 / 698 函数，0 错误 | ✅ |
| 4 | 文件选项卡管理 | `--tabshot 2 --openlist a` | ✕ 按钮、中键关闭、右键 6 项、`Ctrl+W/F4/PageUp/PageDown/Shift+Tab` | ✅ |
| 5 | 编辑（高亮/括号/补全） | `--selftest`、`--exttest` | XSHD 导出、scope 颜色、括号配对 | ✅ |
| 6 | 构建（LISP 检查） | `--check`、`--selftest` | 诊断写进「构建输出」，双击可跳行 | ✅ |
| 7 | 构建（C# 编译） | 主窗口「构建」 | `dotnet build` 输出进面板 | ✅（见 3.2 限制） |
| 8 | 运行 LISP → 真进 CAD | `--cadtest` | 桥心跳存在、脚本名形如 `script_<id>__<源文件名>.lsp` | ✅（需 CAD 开着） |
| 8a | CAD 侧插件版本对得上 | 状态栏 / `--cadtest` | 心跳协议号 = 2；对不上时状态栏显示「桥插件旧版」+ 首次运行弹一次说明 | ✅ |
| 8b | 运行**类库**工程 | `--runcheck`（目标 `FreePresstools.csproj`） | 不执行 dotnet run；面板写「类库，没有程序入口点」+ 构建/NETLOAD 指引；状态栏带「类库，不能运行」 | ✅ |
| 8c | 运行**解决方案** | `--runcheck`（目标 `FreePressInstaller.sln`） | 自动取 `_project.CsprojPath`，不把 sln 交给 dotnet run | ✅ |
| 8d | 运行 **.NET Framework exe** | `--runcheck`（同上，exe 已构建） | 直接启动 `bin\<配置>\` 下最新的 exe，面板记录路径 | ✅ |
| 8e | 运行**可运行**工程 | `--runcheck`（目标一个 net9.0 console） | 正常 `dotnet run`，不误拦 | ✅ |
| 9 | 调试 LISP | `--uitest` | `lispPaused=True`、`bottomTab=3 title=调试` | ✅ |
| 10 | 调试 C# | `--uitest` + netcoredbg | 断点命中、局部变量/调用栈有值 | ✅（需 netcoredbg 目录） |
| 11 | 调试页空态 | `--autoshot --debugtab` | 顶部一行操作步骤 + 三栏各自一句提示 | ✅ |
| 12 | 调试页有数据 | `--autoshot --debugdemo` | 局部变量/调用栈/监视三栏都有内容，监视提示自动隐藏 | ✅ |
| 13 | AI（LSP/语义/代码动作） | `--aitest` | hover/def/refs/rename/signature/format/颜色/补括号全 PASS | ✅ |
| 14 | 扩展扫描与管理 | `--windowshot extensions` | 扫出 30+ 个扩展，详情显示贡献语言/命令/片段 | ✅ |
| 14a | 扩展**设置页**（contributes.configuration → 控件） | `--windowshot extensions --exttab 1` | 布尔=勾选框、enum=下拉、数字/字符串=输入框；改完写进 `~/.freepress/extensions.json` 的 `values` | ✅ |
| 14b | 扩展**功能项**（命令/视图/语言/语法/片段/主题） | `--windowshot extensions --exttab 2` | 命令带 nls 解析后的中文标题；视图写明"本 IDE 不渲染扩展视图" | ✅ |
| 14c | 多工程并存 | `--autoshot <工程A> --open2 <工程B>` | 树根是「🧱 解决方案（2 个工程）」，两个工程都在；当前工程 `●` + 加粗 | ✅ |
| 14d | **活动栏**（内置两项 + 扩展图标） | `--autoshot` | 最左 48px 竖条：工程/大纲带文字标签与选中竖条，扩展项为纯图标（svg 解析成矢量、png 贴图、无图退首字） | ✅ |
| 14e | **点扩展图标开面板** | `--autoshot --actbar 3` | 日志 `clicked=3 label=CodeGeeX tabs=3 selected=CodeGeeX`；左栏新页签分「来自扩展 / 声明的视图 / 为什么是空的 / 命令列表」四段 | ✅ |
| 14f | 重载扩展后活动栏刷新 | 扩展管理 →「重新加载扩展」 | 扩展图标数量随之增减，图标不重复（同 id 去重），内置两项不受影响 | ✅ |
| 15 | Git 面板 | `--gittest`、`--gitshot` | 暂存/取消暂存/历史/blame/分支切换可用 | ✅ |
| 16 | DCL 解析与预览 | `--dcltest` | 10 个 DCL 全部解析成功，预览渲染 7 个控件 | ✅ |
| 16a | DCL 设计器**点控件出属性** | `--dcldesigner --dclselect 4` | 日志 `selected=:edit_box attrs=2 rows=2`，属性表两行、表头深色；画布上该控件有蓝框 | ✅ |
| 16b | DCL 属性表编辑 | 双击值单元格 / 「添加」「删除」 | 改完自动回写 DCL 源码；未选中时属性表显示空态说明 | ✅ |
| 16c | DCL 容器操作 | 工具栏「包一层行」「包一层分组列」「移出容器」 | 结构树层级随之变化，源码 `column/row/boxed_column` 同步 | ✅ |
| 17 | XAML 设计器 | `--designer` | 拖拽、结构树、属性面板、XAML 双同步 | ✅ |
| 17a | XAML 设计器点任意控件都出属性（含 TextBox） | `--designer --designerfile <xaml> --dsselect TextBox` | 日志 `handled=True selected=True panel=visible`；TextBox/Button/CheckBox/ComboBox/TextBlock 五种全通过 | ✅ |
| 17b | 几何编辑带（X/Y/宽/高） | 选中后改数字 → Enter | 写回画布并同步 XAML；方向键/拖动时四个数实时跟随 | ✅ |
| 17c | 排布能力 | 工具带（6 对齐 + 2 等距 + 等宽/等高 + 4 层级 + 删除） | 单选对齐画布、多选对齐组边界；等距按实际宽高算；多选 `Ctrl`/`Shift` | ✅ |
| 17d | 打开带 `x:Class` 的工程 xaml | `--designer --designerfile <工程里的 MainWindow.xaml>` | 不报「类名称与实际类型不匹配」「无法从文本创建 Click」；根 `Window` 取 `Content` 当画布，事件处理器按行列号剥掉，状态栏写「已忽略 N 处」 | ✅ |
| 18 | 加密混淆 .NET | `--obftest <dll> 1 <out>` | ConfuserEx 跑完、产物落地 | ✅ |
| 19 | 加密保护 LISP | 混淆窗口「AutoLISP 加密」 | 去注释/压缩/符号三级，等价校验通过才写文件 | ✅ |
| 20 | 设置持久化 | `--settingstest` | 62 项全 PASS（主题/字号/面板/最近文件/混淆规则） | ✅ |
| 21 | 菜单与快捷键完整性 | `--menutest` | 51 个快捷键都有实现，菜单项无空 Header、无重复 | ✅ |
| 22 | 使用说明入口 | `F1` / `帮助 → 使用说明` | 打开 `docs/USER-GUIDE.html` | ✅ |

---

## 2. 空态（面板里什么都没有）是正常的

每次「看起来界面是空的」的投诉，本质都是**没有空态提示**。现在这些位置都有字：

| 位置 | 空态提示 |
|---|---|
| 左侧「工程」 | 还没有打开工程。「工程 → 打开工程」可选 .sln / .csproj / .fplisp… |
| 左侧「大纲」 | 当前文件没有可列出的大纲项。.lsp 里的 defun / 命令… |
| 编辑区 | `Ctrl+N` 新建 / `Ctrl+O` 打开 / `Ctrl+Shift+P` 命令面板… |
| 调试 → 局部变量 | 还没有变量。按 F5 开始调试，程序停在断点（或执行结束）时这里会列… |
| 调试 → 调用栈 | 还没有调用栈。调试暂停时会显示「谁调用了谁」… |
| 调试 → 监视 | 监视是空的。两条路：① 选中表达式 `Ctrl+Enter`；② 右键「添加监视…」 |
| 扩展管理（0 个扩展） | 还没有安装任何 VS Code 扩展。点「打开扩展目录」放进去再「重新加载扩展」 |
| 活动栏扩展页签 | 见 3.0：页签里写明来自哪个扩展、声明了什么视图、为什么空、还能用什么 |
| XAML 设计器 → 属性 | 在画布上点一个控件（或点左边「结构树」里的节点），这里会列出它的属性 |
| XAML 设计器 → 画布 | 从左侧工具箱双击控件开始，或直接在右下角编辑 XAML |
| DCL 设计器 → 属性表 | 在画布上点一个控件，这里会列出它的 属性 / 值 / 类型；双击值单元格可直接改 |

改这块的规矩：**加一个列表就要顺手加它的空态**，否则下一次一定被当成 bug 报上来。

---

## 3. 已知限制（不是 bug，但要知道）

### 3.0 扩展活动栏：图标会出来，**视图内容不会**
VS Code 的活动栏图标由 `contributes.viewsContainers` 声明，点击后视图内容由扩展的 JavaScript 渲染。
现在 IDE 会**如实生成图标**（svg 解析 `<path>` 画矢量图 / png 贴图 / 无图退首字），
但内容渲染不了（没有 Node 运行时）。所以点开的页签不是"空白一片"，而是写明：
来自哪个扩展 → 声明了哪些视图 → **为什么是空的** → 这个扩展还能用什么（命令前 8 条）。
需要真正集成某个视图时，由 IDE 侧对着它的 id 做映射，而不是让扩展 JS 跑起来。

### 3.0b 扩展设置项：能存，暂未全部驱动行为
`contributes.configuration` 已经渲染成控件并持久化到 `~/.freepress/extensions.json` 的 `values`，
但 IDE 目前的格式化器用自己的缩进实现（`LispFormatter.IndentWidth = 2`，恰好等于扩展默认值），
`autolispext.format.MaxLineChars` 这类"按宽度换行"的语义还没有接进去。

### 3.1 扩展的 JavaScript 本体不执行
本 IDE 没有 Node 运行时。扩展贡献的**语法、片段、主题、语言注册**都能用；
扩展声明的命令只做登记（点了会说明原因）。所以「装了扩展但功能没变多」是预期行为。

### 3.2 C# 构建依赖本机 SDK
「构建」调用 `dotnet build`。机器上没有 .NET SDK 时只能调试、不能编译。

### 3.2b 类库工程不能"运行"，这是设计
`FreePresstools.csproj`、`LispCore.csproj`、`FreePressUG.csproj` 这些是 `OutputType=Library`，
没有程序入口点。以前点「运行」会执行 `dotnet run`，然后弹 SDK 原文：
「无法继续进行项目……可运行的项目应面向可运行的 TFM (例如 net10.0) 且其 OutputType 为 'Exe'。」
现在 `ProjectTargetInfo` 会先读 csproj（OutputType / TargetFramework / 是否 SDK 风格 / 是否 CAD 插件），
不可运行时把原因和下一步写进「运行输出」并问是否改为构建；状态栏也会标「类库，不能运行」。

这类工程要验证的其实是**产物**：构建 → CAD NETLOAD → 在 CAD 里执行命令。
同样地，「调试」对类库也起不来（没有入口点），提示文案一致。

### 3.3 CAD 相关必须真连上
LISP 的「运行」走 CAD 桥（`%TEMP%\FreeLispDebugger\bridge`）。CAD 没开、或插件没
NETLOAD 时，运行会明确报「CAD 未连接」，不会假装成功。进程内解释器只用于调试。

### 3.4 仓库里的 `.workbuddy` 备份会被 Git 数进去
`D:\FreePress` 当前有 **17339 个变更**，绝大部分是 `.workbuddy/memory/bak_*/` 下的备份文件。
Git 面板本身没问题，但列表会很长。要清爽的话把 `.workbuddy/` 加进 `.gitignore`
（需要用户确认，因为这会改变仓库跟踪范围）。

---

## 4. 改完代码怎么复核（最小集）

1. `dotnet build`（Debug 够用）
2. `BuildAndCopy.ps1 -Mode 2`（Release + 部署 + smoke）
3. `--selftest` `--menutest` `--settingstest`（三套跑得快、覆盖面最大）
4. 动过界面的，再补一张 `--autoshot` / `--windowshot <名字>` 截图肉眼看
5. 动过主题的，加 `--blur` 复看失焦色（见 `docs/THEMING.md` 的第五个坑）

动过这三块，再各补一条，别只看截图"感觉对"：

| 动过的部分 | 补跑 | 看什么 |
|---|---|---|
| 活动栏 / 扩展加载 | `--exttest`、`--autoshot --actbar 3` | 日志 `clicked/label/tabs/selected` 与图标数量 |
| XAML 设计器交互 | `--designer --designerfile <xaml> --dsselect TextBox` | `handled=True selected=True panel=visible` |
| DCL 设计器交互 | `--dcldesigner --dclselect 4` | `selected=… attrs=N rows=N` |
| FDCL 拖放 | `--fdcltest` | 三条 `drop*` 各自落在指定 xy、`=> PASS` |
| FDCL 全部按钮 | `--fdclaudit` | 16 条全 `[PASS]`，末行 `ALL PASSED` |
| DCL 写回 lsp | `--dclsave` | `ok=True content=True lispIntact=True` |
| 拖文件开 IDE | `--autoshot --dropprobe <文件> <目录>` | `result=已打开 N 个文件、M 个工程` |
| 动过主题色 | `--autoshot` 后采样像素 | 输入框不该是 `#F1F1F1`（那说明 `Blend` 参数顺序又反了） |

### 4.1 主题输入框颜色（2026-11-11 修的坑）

`ThemeManager.ApplyWindow` 里算输入框底色原来是
`Blend(panel, Colors.White, 0.06)`。`Blend(前景, 背景, keep)` 的 `keep` 是**第一个**参数的
权重，所以这行实际是「94% 白 + 6% 面板色」≈ `#F1F1F1` —— 深色主题下全 IDE 的输入框
（源码框、属性框、工具箱搜索框）都成了白底浅灰字，对比度 1.0，基本看不清。
正确写法是 `Blend(Colors.White, panel, 0.06)`，得到 `#323233`，对比度 8.6。

这个坑不会有任何报错，只能靠眼睛或像素采样发现 —— 所以 `--fdclaudit` 里加了两条
「输入区对比度 / 属性框对比度」，直接算 WCAG 对比度，低于 3.0 就 FAIL。


---

## 5. 合规自查（2026-11-11）

完整报告见 `docs/COMPLIANCE-AUDIT.md`，这里只留结论和复跑命令。

| 事项 | 结论 |
|---|---|
| 飞诗 LISP 编辑器 | 13 处引用，全是"识别到飞诗插件 → 提示不兼容"，属互操作性说明，**不侵权** |
| 飞诗反编译产物 | 逐项比对：命名空间 / 标识符 / 技术栈 / 授权模块 **全部 0 命中**，**未搬运** |
| OpenDCL 代码 | 无 C++ 源码、无内部标识符、C#/WPF 独立实现，**不构成 GPL 传染** |
| OpenDCL 商标 | 用户可见的 2 处已改中性措辞，版权声明已加商标归属说明 |
| 明经通道版权串 | 205 行「版权所有 未经许可 不得传播」**已清除**（两份副本同步） |
| 第三方组件声明 | 已补 AvalonEdit / Roslyn / SQLite / ConfuserEx / vlforge |

**复跑命令：**

```bash
# 飞诗
grep -rniI "飞诗|feishi|fsxm" --include=*.cs --include=*.md src/

# OpenDCL
grep -rniI "opendcl" --include=*.cs src/ | wc -l
find src -name "*.cpp" -o -name "*.h"          # 应为空

# 明经通道水印（应全为 0）
grep -c "明经通道" src/Core/Data/AutoLispFunctions.tsv
grep -c "Easy CHM" src/Core/Data/AutoLispFunctions.tsv
```

> 数据清理前的备份在 `D:/tmp/tsv_backup_20261111/`，确认无误后可删。
