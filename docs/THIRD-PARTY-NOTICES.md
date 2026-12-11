# 第三方数据与许可证声明

本项目在构建补全/诊断数据时，使用了下列第三方项目的**数据文件**。按各自许可证要求，此处保留版权与许可声明。

## @lisp 扩展（gitee.com/atlisp/atlispext）

- 许可证：MIT
- 使用的文件：
  - `data/alldclkeys.txt` → 本项目 `src/Core/Data/DclKeys.tsv`（DCL 属性/取值关键字，114 条）
  - `data/alllispkeys.txt` → 本项目 `src/Core/Data/VlrEventIds.tsv`（反应器事件标识 `:vlr-*`，121 条）
  - `data/cmdAndVarsList.txt` → 仅用于补齐 AutoCAD 系统变量名（新增 75 条，均经本机 AutoCAD `getvar` 校验存在性）
- 使用方式：只取其中的**名称清单**，未复制其 TypeScript 源码、诊断逻辑或界面代码；中文说明为本项目自行编写。

MIT License

Copyright (c) 2022 vitalgg

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## 未使用的 @lisp 仓库

以下仓库的许可证与本项目不兼容或不允许再分发，**未使用任何代码或数据**：

| 仓库 | 许可证 | 结论 |
|---|---|---|
| atlisp/atlisp | AGPL-3.0 | 不引入 |
| atlisp/dev-tools | AGPL-3.0 | 不引入 |
| atlisp/atlisp-docs | CC-BY-SA-4.0 | 不引用其文档内容 |
| atlisp/parser | 未声明许可证 | 视为保留所有权利，不使用 |
| atlisp/atlisp-cli | 未声明许可证 | 视为保留所有权利，不使用 |
| atlisp/service | Apache-2.0 | 服务端组件，与本项目无关 |
| atlisp/python | AFL-3.0 | 与本项目无关 |

## 其它数据来源

| 数据 | 来源 | 性质 |
|---|---|---|
| AutoLISP 函数名称、签名、参数名 | Autodesk 公开的 AutoLISP 函数参考 | 事实性接口信息（名称/参数个数），不含正文段落与示例 |
| `dcl-*` 函数名称、签名、参数名 | 对端公开帮助页中的语法行 | 事实性接口信息（仅签名事实），说明文字由本项目脚本按函数名生成 |
| AutoCAD 系统变量 | 本机已授权 AutoCAD 的公开接口（`getvar` 只读） | 事实性名称清单 |

## DCL / ODCL 兼容层与 OpenDCL 的关系

### 版权与许可声明

- 项目：OpenDCL / OpenDCL Studio / OpenDCL Runtime
- 维护方：OpenDCL Consortium
- 版权声明：`Copyright (C) 2009 OpenDCL Consortium`
- 许可证：**GNU General Public License v2.0 or later（GPL-2.0-or-later）**
- 官方许可页：<https://www.opendcl.com/HelpFiles/ENU/License.htm>
- 官方项目页：<https://www.opendcl.com/>
- 本仓库的完整声明：[LICENSES/OpenDCL.txt](../LICENSES/OpenDCL.txt)；
  GPL-2.0 全文：[LICENSE](../LICENSE)。

本仓库是独立实现的 DCL/ODCL 兼容层，**不包含、不复制、不链接、不分发** OpenDCL 的
源码、二进制、安装包、帮助文档正文或示例工程。函数/控件/属性/事件/文件格式名称仅作为
互操作所必需的事实性接口信息使用。若未来分发 OpenDCL 衍生代码，将按 GPL-2.0-or-later
保留上游版权声明并公开对应源码。

1. 本项目**不包含** OpenDCL 的源码、帮助文档正文、示例代码或安装包，分发目录里也没有它们的副本。
2. `dcl-*` / `dcl_*` 函数名与签名属于互操作必需的接口标识，本项目据此自研了 WPF 实现
   （`src/Dcl/OpenDclBridge.cs`、`FreeFdclRuntime/src/AutoCAD/FdclDclApi.cs`），代码为独立编写。
3. 本项目与 OpenDCL 项目及其维护组织**无隶属、授权、认可或背书关系**。
   "OpenDCL" 为其权利人商标，本文档中出现该词仅用于说明兼容对象（描述性使用），
   不作为产品名、窗口标题、菜单名或域名。
4. 界面与文档中的产品自称统一为 **FDCL**（FreePress Dialog Control Language）；
   兼容层相关菜单项一律写作「ODCL 扩展控件」「DCL 设计器」这类中性表述。
5. 函数资料表（`src/Core/Data/OpenDclFunctions.tsv`）只保留 12 列中的接口事实，
   说明列由 `tools/opendcl-doc/sanitize-opendcl-tsv.ps1` 依函数名自动生成；
   `build-opendcl-tsv.ps1` 抓取后也会立刻执行该清洗，避免正文回流。

## 数据表的文本清理（2026-12-08）

| 表 | 处理 | 结果 |
|---|---|---|
| `src/Core/Data/OpenDclFunctions.tsv` | 清除 1426 行英文原文说明、1754 行 `OpenDCL ·` 分类前缀 | 说明列改为按函数名生成；分类前缀改为 `DCL ·` |
| `src/Core/Data/AutoLispFunctions.tsv` | 说明/参数列截到 80–100 字，清空 304 行照抄示例，替换 205 行第三方站点署名 | 无成段正文、无示例实录 |
| `FreeDebugger/src/Core/Data/AutoLispFunctions.tsv` | 同上（299 行示例） | 同上 |

原始文件只在仓库外临时目录留有备份用于比对，不随产品分发。
