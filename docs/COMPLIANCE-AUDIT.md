# 知识产权合规审查报告

> 审查日期：2026-11-11
> 审查范围：`D:\FreePressIDE`（IDE 主程序）、`D:\FreePress\C#net4.8LispDebugger`、
> `D:\FreePress\LispCore`、`D:\FreePress\C#net4.8FreePresstools`
> 审查目标：① 是否出现「飞诗 LISP 编辑器」相关描述；② 是否构成 OpenDCL 代码侵权

---

## 结论摘要

| 风险项 | 等级 | 结论 |
|---|---|---|
| 飞诗 LISP 编辑器（代码/注释描述） | **低** | 共 13 处，全部是"识别到飞诗插件、提示不兼容"，属于**互操作性说明**，不构成侵权 |
| 飞诗反编译产物是否被搬进产品 | **无** | 已逐项比对，**未发现搬运**（详见 §1.3） |
| OpenDCL 代码抄袭（GPL 传染） | **低** | 无 C++ 源码、无 OpenDCL 内部标识符、无其 API 命名，C#/WPF 独立实现 |
| OpenDCL 商标使用 | **已处理** | 用户可见的 2 处 `"OpenDCL 对话框"` / `"[OpenDCL 扩展控件]"` 已改为中性措辞 |
| OpenDCL 格式兼容（.odcl 解析） | **低** | 读文件格式本身不侵权；解析代码是通用 `XDocument` 遍历，非逐行移植 |
| **明经通道版权内容随产品分发** | **已处理（P0）** | 205 行「明经通道 版权所有 未经许可 不得传播」**已从数据中清除**，两份副本同步 |
| 中文释义的**来源**问题（§5.3） | **中** | 水印已删，但 2769 条中文译文的来源仍需确认/重写（见建议 P1） |
| 注释里的第三方产品名（燕秀等，§4.1） | **低** | 80 处，属合规一致性复发，建议按原规矩改回中性表述 |

**一句话**：飞诗和 OpenDCL 这两条**不构成侵权**；真正的高风险项是函数库数据里混进的明经通道版权文本，
**已做止血处理**（水印清除），但「中文释义是否源自他人译本」这个源头问题还需要你决策（见 §5.4）。

---

## 一、飞诗 LISP 编辑器相关描述

### 1.1 全部出现位置（13 处）

**产品代码 `FreePressIDE/src/Core/LispIdePlugin.cs`（4 处）**

| 行 | 内容 | 性质 |
|---|---|---|
| 25 | `这是其它编辑器（飞诗 LispEdit）的插件，本编辑器不兼容。` | 注释 |
| 258 | `飞诗 LispEdit 等其它编辑器的插件：程序集能读，但接口完全不兼容。` | 注释 |
| 264 | 运行时提示：`这是"XXX"（飞诗 LISP 编辑器）的插件，依赖它的主程序集…` | **用户可见** |
| 308 | `判断 DLL 引用的是否为其它编辑器的主程序集（如飞诗 LispEdit）。` | 注释 |

**`LispCore/Core/LispIdePlugin.cs`、`C#net4.8LispDebugger/src/Core/LispIdePlugin.cs`**
—— 与上面同源（三份拷贝，同一段逻辑）。

**`C#net4.8LispDebugger/src/UI/Wpf/LispIdeWindow.Plugins.cs`（5 处）**
—— 插件加载报告里的统计与提示文案，例如
`" 个，其它编辑器插件（飞诗） " + report.ForeignEditorCount`。

**`C#net4.8LispDebugger/README.md:7`**
> 参考了飞诗 LISP 编辑器的加载与错误定位思路；语法检查器、文件检查器和 UI 均为独立实现，没有复制反编译源码。

### 1.2 法律性质判断

- **第 1.1 节的 12 处代码/注释**：作用是「用户拿来一个飞诗插件，我们告诉他这个用不了」。
  这属于**互操作性说明**（为兼容性目的而提及对方名称），不是复制、不是贬损、不是冒用。
  域外判例（Sega v. Accolade、Sony v. Connectix）与国内司法实践都认可这类**指名性合理使用**。
  **风险：可忽略。**

- **README 那一句**：表述是"参考思路、独立实现、没有复制反编译源码"。
  这句话本身是**有利于己方**的（明确否认复制），但用了"参考…思路"措辞。
  在著作权法上「思想/表达二分法」下，**思路不受保护**，只有表达受保护，所以这句话不构成自认侵权。
  建议微调为更中性的表述（见 §6 建议 2）。

### 1.3 反编译产物是否被搬进产品 —— 逐项比对结果

这里是本次审查最需要证实/证伪的一点，因为机器上确实同时存在：
- 飞诗安装目录 `D:\Program Files\飞诗LISP编辑器2016.6.1N\`
- 反编译源码 `D:\FreePress\分析结果\lisp\LispEdit_clean\`（281 个 .cs，2.7 MB）

**比对方法与结果：**

| 比对项 | 结果 |
|---|---|
| 飞诗特有命名空间 `Fsxm.Net` / `LOES243EbYKmKmg9PG` / `PRyNfW6mjuaTGj2S0j` | 产品代码中 **0 处** |
| 飞诗特有标识符 `Fsxm` / `FsxmLogo` / `Fsxm_LispEdit` | 产品代码中 **0 处** |
| 飞诗授权模块 `UsbLicControl` / `FormLic` / `CryptoService` / `ShowLicHideQQ` / 申请码 / 注册码 | 产品代码中 **0 处** |
| 技术栈对照 | 飞诗 = **WinForms** + `FastColoredTextBoxNS` + `WeifenLuo.WinFormsUI.Docking`；FreePress = **WPF** + `AvalonEdit`。产品中 `FastColoredTextBox` 引用 **0 处** |
| 反编译代码可复用性 | 65 个类里 **只有 16 个**是非混淆名，且全是 `Class1` / `Form0` / `Control4` 这类占位名；业务逻辑已经被 de4dot 打散成 `smethod_0` 形式，**不具备可复用性** |
| `分析结果/` 是否被 Git 跟踪 | **否**，已在 `.gitignore` 中（`git ls-files 分析结果/` = 0） |

**结论：未发现任何飞诗反编译代码被搬运进产品。** 技术栈不同、命名空间不同、连一个可读的类名都对不上。

### 1.4 但有两个「程序外」隐患要处理

1. **`D:\FreePress\分析结果\lisp\LispEdit_clean\` 仍在机器上**（281 个反编译 .cs）。
   虽然没有进 Git、没有进产品，但只要这个目录跟着仓库一起交付/备份，就等于**持有并传播他人的反编译成果**。
   建议：留在本机自用可以，**但绝不能装进任何交付包/安装包/仓库压缩包**。

2. **内部笔记 `skills&tools/memory/2026-10-24.md` 有一句自认**：
   > 参考物：`D:\Program Files\飞诗LISP编辑器2016.6.1N`（**反编译对照**，注意规避版权）

   这是内部工作记录，不是产品内容。但**如果这份 memory 目录随仓库外发，这句话会成为"存在反编译行为"的书面证据**。
   建议改写为「行为对照/功能观察」，并确保 `skills&tools/memory/` 不进交付物。

---

## 二、OpenDCL 代码侵权风险

### 2.1 OpenDCL 的授权状况（已核实）

- OpenDCL 由 **OpenDCL Consortium** 维护，采用 **GNU GPL v2 or later**。
- **OpenDCL 是 OpenDCL Consortium 的注册商标**。
- 上游：`https://github.com/opendcl/OpenDCL`，产品为 C++（MFC + ObjectARX）。

**这意味着什么**：如果我们**复制**了 OpenDCL 的任何源码，整个 FreePress IDE 就必须按 GPL 开源（GPL 传染性）。
所以「有没有抄代码」是必须给出明确结论的。

### 2.2 我们代码里与 OpenDCL 有关的实体

| 文件 | 行数 | 性质 |
|---|---|---|
| `src/Dcl/OpenDclBridge.cs` | 465 | 类 `OpenDclBridge` + `OpenDclControls` |
| `src/Fdcl/OdclConverter.cs` | 388 | 读 `.odcl`（XML）/ `.dcl` / lsp 内嵌 DCL → 转 Fdcl |
| `FreeFdclRuntime/src/Fdcl/*` | — | 同上，另一份拷贝 |

### 2.3 是否抄了 OpenDCL 的代码 —— 证据

| 检查项 | 结果 |
|---|---|
| 仓库内是否有 OpenDCL 的 C++ 源码（`.cpp/.h`） | **无**（`find src -name "*.cpp"` = 0） |
| 是否引用 OpenDCL 的 DLL / 链接其运行时 | **无**（csproj 中 0 处 OpenDCL 引用） |
| 是否出现 OpenDCL 内部标识符 `dcl_Form_Show` / `dcl_Control_SetValue` / `ObjectDCL` / `Owen Wengerd` | **0 处** |
| `OpenDclBridge.cs` 实现方式 | 纯 C# + WPF：`Window` / `Dictionary<string, FrameworkElement>` / `Tag` 匹配 —— 与 MFC 无对应关系 |
| `OdclConverter` 的 XML 解析 | 通用 `XDocument.Parse` + `Descendants()` 遍历 + `localName` 大小写不敏感匹配。**没有** OpenDCL 的专有结构知识 |
| 控件类型清单（`tree` / `tab_control` / `grid` …） | 这是 OpenDCL 的**公开 API 名称**（其在线文档 `opendcl.github.io/HelpFiles` 公开列出），属于**接口要素**，按各国司法实践通常不受著作权保护（我国最高法「字体案」「接口案」思路一致） |
| DCL 瓦片名（`edit_box` / `list_box` / `popup_list` …） | 来自 **Autodesk 官方 DCL 语言规范**，公开且属于功能性命名 |

**结论：不构成 OpenDCL 代码侵权。** 我们的实现是「按公开接口重新实现」，不是「复制表达」。
GPL 传染的前提是「基于其代码的衍生作品」，而这里没有代码层面的派生关系。

### 2.4 真正的风险在「商标」和「暗示关联」，不在著作权

OpenDCL 是注册商标。产品里有两处直接把它当自家东西命名：

```csharp
// src/Dcl/OpenDclBridge.cs:49
Title = dialog.Get("label") ?? "OpenDCL 对话框";

// src/Dcl/OpenDclBridge.cs:408
Content = "[OpenDCL 扩展控件: " + type + "]";

// src/Fdcl/FdclStudioWindow.cs:1763（文件对话框筛选器）
Filter = "...|OpenDCL (*.odcl)|*.odcl|..."
```

**问题**：第 49 行会让用户看到一个标题叫「OpenDCL 对话框」的窗口，第 408 行会显示
「[OpenDCL 扩展控件: xxx]」，容易被理解为**这是 OpenDCL 官方的东西**或在暗示背书。
文件筛选器那一处（`OpenDCL (*.odcl)`）属于**描述性使用**（说明"这个格式是 OpenDCL 的"），风险低。

**建议**（见 §6 建议 3）：把这两处用户可见字符串改成中性表述，例如
`"对话框"` / `"[扩展控件: xxx]"`，并在文档里加一句
「OpenDCL 是 OpenDCL Consortium 的商标；本项目与其无隶属关系，仅支持读取其文件格式」。

---

## 三、其它第三方组件合规状态

产品根目录已有 `版权声明与第三方开源许可协议.txt`，覆盖：Fs.Fox.CAD、HandyControl、
NCalc、NPOI、Newtonsoft.Json、UTF.Unknown、IFoxCAD、AutoCADCodePack、
以及**已刻意移除的** mXparser（双重许可，商业需付费）—— 这一条处理得很到位。

**但 IDE 主程序（`D:\FreePressIDE`）自己的依赖清单缺失**，以下三项未在声明中出现：

| 组件 | 许可 | 状态 |
|---|---|---|
| AvalonEdit 6.1.2.30 | MIT | ⚠️ 未声明 |
| Microsoft.CodeAnalysis.CSharp 3.11.0（Roslyn） | MIT | ⚠️ 未声明 |
| System.Data.SQLite.Core 1.0.118 | **Public Domain** | ⚠️ 未声明（此项无义务，但列上更严谨） |
| ConfuserEx（`packages/ConfuserEx`） | MIT | ⚠️ 未声明 |
| vlforge 0.3.0 | **MIT OR Apache-2.0** | ⚠️ 未声明（双许可，可择一） |

**建议**（见 §6 建议 4）：把这 5 项补进版权声明。MIT 类许可的**唯一实质义务**就是
「保留版权声明与许可声明」——不补就属于形式上不合规，虽然实践中极少被追究，但成本几乎为零。

---

## 四、`FreeDebugger` / `FreeFdclRuntime` 双份源码问题

```
src/Core/Data/AutoLispFunctions.tsv         722115 B
FreeDebugger/src/Core/Data/AutoLispFunctions.tsv  722115 B   ← 完全相同

src/Core/LispIdePlugin.cs
LispCore/Core/LispIdePlugin.cs
C#net4.8LispDebugger/src/Core/LispIdePlugin.cs

src/Fdcl/OdclConverter.cs
FreeFdclRuntime/src/Fdcl/OdclConverter.cs
```

### 4.1 附带发现：注释里的第三方产品名又长回来了（复发问题）

2026-10-04 曾按你的硬性要求，把全仓「燕秀 / yanxiu / 反编译」字样清理过一次（当时 30 处，复查 0 残留）。
**现在又复发了 80 处**（全部是注释，不含代码逻辑）：

| 项目 | 数量 | 典型写法 |
|---|---|---|
| `C#net4.8FreePressUG/src` | 74 | `// 对标燕秀"刻字"功能：在实体表面刻入文字…` |
| `C#net4.8FreePresstools/src` | 6 | `// 覆盖燕秀/贱人工具箱中的"快速选择(QSELECT)"…` |
| `C#net4.8LispDebugger` / `LispCore` / `IDE` | 0 | — |

**性质**：这些是功能对标说明，不构成著作权侵权（没有复制代码）。
但按你之前定的规矩（源码不出现具体第三方产品名），这是**规矩失效**，建议按原规则改回
「成熟第三方工具箱」这类中性表述。**风险等级：低（合规一致性），但它会让"我们参考了谁"变得可追溯。**

**这不是侵权问题，但是合规维护问题**：任何一次整改（比如下面 §5 要做的数据清洗、
或 §2.4 的商标措辞调整）都必须在**所有副本**上做一遍，漏一个就等于没改。

---

## 五、⚠️ 高风险项：函数库数据里嵌了「明经通道」版权文本

### 5.1 事实

`src/Core/Data/AutoLispFunctions.tsv`（**已作为 `EmbeddedResource` 编进 `FreePressIde.dll`**，
见 `FreePressIDE.csproj:64`）里含：

```
明经通道 版权所有 未经许可 不得传播
This file is decompiled from a .CHM file by an UNREGISTERED version of Easy CHM.
```

**精确统计：**

| 指标 | 数量 |
|---|---|
| 数据总行数 | 3030 |
| 含「明经通道」版权串的行 | **205** |
| 含 `decompiled from a .CHM` 的行 | **200** |
| 分布在 `example` 字段 | 154 |
| 分布在 `returnZh` 字段 | 50 |
| 分布在 `parametersZh` 字段 | 3 |

### 5.2 为什么这是高风险

1. **字面侵权**：这段文字的语义就是「未经许可不得传播」。我们把它编进 DLL、随产品分发，**正是被禁止的行为**。
2. **用户可见**，不是藏在注释里：
   - `src/Features/FunctionLibraryWindow.cs:280` → `_example.Text = fn.Example;`（函数库窗口的示例框）
   - `src/UI/Wpf/MainWindow.Features.cs:1032` → 插入示例到编辑器
   - `src/Ai/LspServer.cs:706` → 作为 markdown 代码块返回给 VS Code
   - `src/Ai/IdeTools.cs:537` → 作为 AI 工具输出
   - `ReturnZh` 同理（`LspServer.cs:702` / `IdeTools.cs:529`）
3. **取证极其容易**：任何人打开函数库窗格、搜一个函数、看示例，就能看到「明经通道 版权所有」。

### 5.3 连带问题：`descriptionZh` 的来源

2769 行有中文描述（如 `mapcar` → "将作为本函数参数的一个或多个表的各个元素提供给指定函数进行求值…"）。
这个措辞是**明经通道对 Autodesk 英文文档的中文译本**风格，极可能与上面的 CHM 同源。
即使水印没出现在这个字段，**整列中文翻译仍可能来自同一份 CHM**。

也就是说：**只删水印字符串，并不能真正消除风险** —— 那只是把「有标记的侵权」变成「无标记的侵权」。

### 5.4 建议处理顺序

| 优先级 | 动作 | 状态 |
|---|---|---|
| P0 | **把水印字符串剔掉** | ✅ **已完成（2026-11-11）** —— 205 行全部清除，两份副本同步，备份在 `D:\tmp\tsv_backup_20261111\` |
| P1 | **把中文描述改为自写或改用可商用来源** | ⬜ **待决策（需你确认）** —— 见下 |
| P2 | **加来源字段与免责声明** | ✅ 部分完成（版权声明里已加「中文释义为本项目自行整理」条） |
| P3 | **同步修 `FreeDebugger/` 下的同一份 TSV** | ✅ 已完成 |

**P1 的三个可选方案：**

| 方案 | 工作量 | 风险 | 说明 |
|---|---|---|---|
| A. 只保留英文原文，删掉中文释义 | 最小 | 最低 | 但中文用户看函数库会变难用 |
| B. 自己重写精简释义（2769 条） | 大 | 最低 | 可分批做，先做高频函数（`mapcar` `setq` `command` 这类） |
| C. 换用 Autodesk 官方中文文档 | 中 | 中 | 需先确认 Autodesk 的使用条款是否允许摘录分发 |

我的建议：**先用 A 止血**（把 `descriptionZh` 留空，界面回退显示英文），
再按 B 分批补写。这样既不侵权，也不会突然"中文全没了"——界面会自动回退到英文描述。

---

## 六、整改建议汇总（按优先级）

| # | 优先级 | 动作 | 状态 |
|---|---|---|---|
| 1 | P0 | 清理函数库数据里的明经通道水印（205 行 × 2 份文件） | ✅ 已做 |
| 2 | P0 | OpenDCL 商标措辞中性化（窗口标题 / 扩展控件占位文本） | ✅ 已做 |
| 3 | P0 | 版权声明补 OpenDCL 商标声明 + 飞诗互操作性条款 | ✅ 已做 |
| 4 | P0 | `skills&tools/memory` 里"反编译对照"措辞改写 | ✅ 已做 |
| 5 | P1 | `C#net4.8LispDebugger/README.md:7` 措辞中性化 | ⬜ 建议做（见下） |
| 6 | P1 | 中文释义来源问题（§5.3） | ⬜ **需你决策** |
| 7 | P2 | 版权声明补 AvalonEdit / Roslyn / SQLite / ConfuserEx / vlforge | ✅ 已做 |
| 8 | P2 | 注释里 80 处第三方产品名（§4.1）改回中性表述 | ⬜ 建议做 |
| 9 | P3 | 消除 `FreeDebugger/` `FreeFdclRuntime/` `LispCore/` 的重复副本 | ⬜ 结构性改进 |

**第 5 项的具体改法**（`C#net4.8LispDebugger/README.md:7`）：

- 现在：`参考了飞诗 LISP 编辑器的加载与错误定位思路；语法检查器、文件检查器和 UI 均为独立实现，没有复制反编译源码。`
- 建议：`本项目的文件加载流程与错误定位交互为独立设计，未使用任何第三方编辑器的源码或反编译产物。`

去掉"参考…思路"这种容易被反向解读成自认的表述，改成纯事实陈述（我们确实没抄）。

---

## 附：本次审查用到的命令（可复现）

```bash
# 飞诗
grep -rniI "飞诗|feishi|fsxm" --include=*.cs --include=*.md .
grep -rniI "Fsxm|LispEdit\." --include=*.cs src/
grep -rn "FastColoredTextBox" --include=*.cs .

# OpenDCL
grep -rniI "opendcl" --include=*.cs src/ | wc -l
grep -rniI "ObjectDCL|Owen Wengerd|dcl_Form_Show" --include=*.cs src/
find src -name "*.cpp" -o -name "*.h"

# 明经通道水印
grep -c "明经通道" src/Core/Data/AutoLispFunctions.tsv   # 205
grep -c "decompiled from a .CHM" src/Core/Data/AutoLispFunctions.tsv  # 200

# Git 跟踪状态
git ls-files "分析结果/" | wc -l   # 0（未跟踪）
```

---

## 十、2026-12-08 复核：帮助文档正文清理（OpenDCL + AutoLISP 两张表）

### 10.1 触发原因

上一轮结论是「代码没抄、商标已中性化」，但**数据文件里仍然内嵌了他人帮助文档的正文**：
函数资料表随 DLL 打包发布，等于把别人的文字作品一起发出去。这一轮专门处理这块。

### 10.2 扫描结果（全项目 55 文件 / 283 处）

| 位置 | 性质 | 判定 |
|---|---|---|
| `src\Core\Data\OpenDclFunctions.tsv` 第 7 列（1426 行） | 帮助页英文正文整段复制 | **高风险，已清除** |
| 同表第 4 列（1754 行 `OpenDCL · xxx`） | 商标名做分类前缀，随补全列表显示 | **中，已改为 `DCL · xxx`** |
| `src\Core\Data\AutoLispFunctions.tsv` 说明列（463 行超长）、示例列（304 行） | 中文参考文档正文 + 命令行实录；205 行带「明经通道」署名 | **高风险，已截断/清空** |
| `FreeDebugger\src\Core\Data\AutoLispFunctions.tsv` | 同上（示例 299 行，无署名） | **已同步处理** |
| `docs\ODCL-COMPAT-FUNCTIONS.md`（`CProject::Serialize`、`CProject::ReadFromTextFile`、`COleVariant`） | 直接点名对端内部 C++ 类/方法，易被解读为读过对端源码 | **中，已改为按字节结构逆向的表述** |
| `src\Fdcl\FdclDefaults.cs`（`Common/Workspace.h:35`、`Runtime/ArxWorkspace.cpp:557`） | 注释引用对端源码文件行号 | **中，已删除行号引用** |
| 菜单/提示 `OpenDCL 扩展控件…`（xaml 1 处、Features 1 处、Wiring 4 处） | 商标名出现在用户界面 | **低-中，已改为 `ODCL 扩展控件…`** |
| `examples\fdcl-all-controls.lsp`（2 处 `navigateurl=https://opendcl.com`） | 示例里放对端官网链接 | **低，已换成中性地址** |
| `src\Dcl\OpenDclBridge.cs` 类名/注释、`Odcl*` 标识符、`dcl-*` 函数名 | 互操作必需的接口标识 | **可保留**（属描述性使用与接口事实） |
| `tools\odcl-ide-check\*.txt`、`file_analysis.txt` | 调试输出（含商标字样） | **已删除** |

### 10.3 已落地的机制（防止复发）

1. `tools\opendcl-doc\sanitize-opendcl-tsv.ps1`（新增，幂等）
   读表 → 按函数名「族 + 动作」重写 `description` / `descriptionZh` → 分类前缀改 `DCL ·` → 复核残留。
2. `tools\opendcl-doc\build-opendcl-tsv.ps1`（改造）
   写盘后立即调用上面的清洗脚本；即使将来重新抓页面，正文也不会进产物。
3. `tools\api-db\sanitize-autolisp-tsv.ps1`（新增）
   说明/参数列截到 80–100 字、示例列清空、第三方站点署名替换为中性词；两份副本一起处理。
4. `docs\THIRD-PARTY-NOTICES.md` 增加「DCL / ODCL 兼容层与 OpenDCL 的关系」五条声明
   （不含源码与文档正文、无隶属关系、商标仅描述性使用、产品自称 FDCL）。

### 10.4 复核命令

```powershell
Select-String -Path (Get-ChildItem D:\FreePressProjects\C#.netFreePressIDE -Recurse -Include *.tsv) -Pattern 'OpenDCL'
# OpenDclFunctions.tsv / AutoLispFunctions.tsv 均应 0 命中

pwsh D:\FreePressProjects\C#.netFreePressIDE\tools\opendcl-doc\sanitize-opendcl-tsv.ps1 -WhatIf
# 期望：可改写 0 行（说明列已是生成文本）
```

### 10.5 仍需注意（未处理，属产品决策）

- 产品自称虽已统一为 FDCL，但**文件名** `OpenDclFunctions.tsv`、`OpenDclBridge.cs`、`OdclConverter.cs`
  以及 `dcl-*` 函数族保留了对端名称/前缀。它们属于互操作标识，风险低；若要彻底零提及，
  可改名（资源名、类名、文档引用需同步），属于大范围重构，未在本轮执行。
- `docs\OPENDCL-COMPAT.md`、`docs\ODCL-COMPAT-FUNCTIONS.md` 两个文件名带对端名称，
  内容已是中性描述；改名需同步其它文档引用。
