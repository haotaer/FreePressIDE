# NOTICE — 开源说明、AI 编程声明与第三方组件

**简体中文** | [English](NOTICE.en.md)

本文件是 [README.md](README.md) 的补充说明，涉及**授权、来源、第三方组件、侵权处理**四件事。
如与 [LICENSE](LICENSE)（GPL-2.0 全文）有冲突，以 LICENSE 为准。

---

## 一、这个项目是什么

FreePressIDE 是一个运行在 Windows 上的**桌面 IDE**，面向 AutoCAD 二次开发场景，主要能力：

- AutoLISP / Visual LISP 工程：编辑、补全、诊断、按工程顺序加载与断点调试；
- C#/.NET 工程：`sln`/`csproj` 级构建、netcoredbg（DAP）断点调试；
- C++ 二次开发（ObjectARX / NX Open）：工程识别、函数索引、编译错误定位；
- DCL 对话框：`.dcl` 解析、预览、可视化设计；自研 FDCL 运行时（WPF 实现）与 ODCL 兼容层；
- Git 面板、AI 接入（MCP / LSP / HTTP API / CLI）、技能（Skill）扩展。

它不是 Autodesk 产品，也不包含 Autodesk 的任何程序集。

---

## 二、纯 AI 编程声明

1. 本仓库的**绝大部分代码、文档、示例与提交信息由 AI 编程助手生成**（对话式编程，作者提出需求、审阅结果、在本机实测），
   作者承担最终把关责任，但**不保证每一行都经过人工逐行复核**。
2. 因此：代码可能存在逻辑缺陷、边界遗漏、过时 API、与真实 CAD 环境不一致等问题；
   用于生产环境前请自行评估、测试、备份。
3. 项目中若出现与其它项目"看起来相似"的实现，属于常见写法或公开资料推导，
   **不代表复制**；如确有雷同且构成侵权，请按第六节联系，核实后立即删除或改写。
4. 本项目不接受"AI 生成"作为免责理由——发现问题请提 Issue，作者会修。

---

## 三、许可证

- 本项目整体以 **GNU General Public License v2.0（GPL-2.0）** 发布，全文见 [LICENSE](LICENSE)。
- 你可以自由使用、修改、再分发，但**衍生作品必须同样以 GPL-2.0 开源**，并提供完整源码。
- 若需闭源商用或其它授权方式，请与作者联系单独协商（作者保留版权，可另行授权）。

---

## 四、使用的开源项目与第三方数据

| 组件 / 数据 | 版本 | 许可证 | 用途 | 分发形式 |
|---|---|---|---|---|
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | 6.1.2.30 | MIT | 代码编辑器控件 | NuGet 引用 |
| [Roslyn (Microsoft.CodeAnalysis.CSharp)](https://github.com/dotnet/roslyn) | 3.11.0 | MIT | C# 补全与语法诊断 | NuGet 引用 |
| [System.Data.SQLite.Core](https://system.data.sqlite.org/) | 1.0.118 | Public Domain（SQLite 内核） | 本地数据存储 | NuGet 引用 |
| [HandyControl](https://github.com/HandyOrg/HandyControl) | 3.5.1 | MIT | WPF 控件库与主题 | `packages/` 内 DLL |
| [netcoredbg](https://github.com/Samsung/netcoredbg) | 3.2.0 | MIT | .NET 调试引擎（DAP） | 发布目录 `netcoredbg/` |
| vlforge | 0.3.0 | Apache-2.0 / MIT 双许可 | Visual LISP 相关工具 | `packages/` 内可执行文件 |
| [OpenDCL](https://www.opendcl.com/)（兼容目标，非捆绑） | — | GPL-2.0-or-later | DCL/ODCL 函数、控件、事件与文件格式互操作 | 不复制、不分发；声明见 [LICENSES/OpenDCL.txt](LICENSES/OpenDCL.txt) |
| @lisp 扩展关键字数据（atlisp/atlispext） | — | MIT | DCL 属性关键字、反应器事件名清单 | 仅名称清单，已转为本项目 TSV |
| AutoCAD / AutoLISP 函数名与签名 | — | 事实性接口信息 | 补全、参数个数校验 | 自建 TSV（无原文正文） |

补充说明：

- 上表中 MIT / Apache-2.0 / Public Domain 组件与 GPL-2.0 兼容，可随本项目一起分发；
  各组件原始许可证声明保留在其自身文件或许可证文本中。
- **不随仓库分发**：Autodesk AutoCAD 的托管程序集（`AcMgd.dll`、`AcDbMgd.dll`、`AcCoreMgd.dll`）、
  ObjectARX SDK、中望/浩辰 SDK。它们只在编译期由本机安装路径引用（见各 `.csproj` 的 `HintDir` 属性）。
- **不含他人帮助文档正文**：函数资料表中的函数名、签名、参数个数属接口事实；
  说明列由本项目脚本按函数名自动生成（见 `tools/opendcl-doc/sanitize-opendcl-tsv.ps1`）。
- **OpenDCL 版权与许可**：OpenDCL 由 OpenDCL Consortium 维护，官方版权声明为
  `Copyright (C) 2009 OpenDCL Consortium`，许可为 GNU GPL v2 或更高版本
  （GPL-2.0-or-later），官方许可页为
  <https://www.opendcl.com/HelpFiles/ENU/License.htm>。本仓库**不包含** OpenDCL
  的源码、二进制、安装包、帮助文档正文或示例工程；仅将函数/控件/事件/格式名称
  作为互操作事实使用。完整声明见 [LICENSES/OpenDCL.txt](LICENSES/OpenDCL.txt)，
  仓库根 [LICENSE](LICENSE) 为 GPL-2.0 全文。

---

## 五、商标与兼容性

- AutoCAD、AutoLISP、Visual LISP、ObjectARX 是 Autodesk, Inc. 的商标或注册商标；
- OpenDCL 是其权利人的商标；ZWCAD、GstarCAD 分别为中望、浩辰的商标；
- 本项目中出现的上述名称**仅用于说明兼容对象与文件格式**（描述性使用），
  不表示任何隶属、授权、认可或背书关系；
- 产品自称统一为 **FDCL**（FreePress Dialog Control Language），不使用第三方名称作为产品名。

---

## 六、侵权处理（联系与删除）

如果你是本仓库中某段代码、文档、图片、数据或二进制文件的权利人，认为本项目侵犯了你的权益：

1. 在 [GitHub Issues](https://github.com/haotaer/FreePressIDE/issues) 或
   [Gitee Issues](https://gitee.com/haotaer/FreePressIDE/issues) 提交说明，或直接联系仓库作者；
2. 请尽量写明：涉及的文件路径 / 链接、你的权利依据、期望的处理方式（删除 / 改写 / 署名）；
3. 作者承诺：**核实后 48 小时内**删除或替换相关内容，并在提交记录中说明；
   如涉及整块功能，会先下线该功能再讨论替代方案。

无需先发律师函，提个 Issue 就行。

---

## 七、免责

本项目按"现状"提供，不附带任何明示或暗示担保。使用本项目造成的任何直接或间接损失
（包括但不限于图纸损坏、工期延误、数据丢失），由使用者自行承担。


