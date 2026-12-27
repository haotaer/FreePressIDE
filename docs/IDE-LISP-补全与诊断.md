# LISP 补全与诊断：数据来源与规则表

编辑器对 AutoLISP 的补全、调用提示、参数个数检查、拼写建议，以及 defun 级 lint 规则，
都在这一份文档里说清楚：数据从哪来、规则怎么判、哪些是"宁可不报也不误报"的宽松处理。

## 1. 参数个数：可变参数与可选参数怎么识别

签名里的写法直接决定校验范围：

| 写法 | 含义 | 例 |
|---|---|---|
| `(f a b)` | 固定 2 个 | `(substr s 2)` 之外多写就报 |
| `(f a [b])` | 1 个必选 + 1 个可选 | `(substr str start [length])` → 2~3 |
| `(f [a] [b])` | 全部可选 | `(princ [expr [file-desc]])` → 0~2 |
| `(f a ...)` / `(f a... b)` | 尾部不限 | `(list [expr ...])` → 0~∞ |
| `(f ... )` 里含子列表 | 不拆参、不校验 | `dcl-Grid-DrawArc` 这类 `List of Lists` |

实现约定：

1. `maxArgs = -1` 表示"不限个数"，`VerifyCall` 直接跳过上限检查；`minArgs = -1` 跳过下限检查。
2. 载入 TSV 时用签名重算一遍参数个数，**只允许放宽**：算出的最小值更小才采用，算出的最大值更大或无限才采用。
   签名解析有缺陷时宁可少报，不会凭空制造误报。
3. `defun` 参数表里 `/` 之后的名字是局部变量，不计入形参个数：
   `(defun g (a b / c d) ...)` 只认 a、b 两个参数，调用 `(g 1 2 3)` 报多传，`(g 1)` 报少传。
4. 少传参数在 AutoLISP 里合法（缺的按 nil 传入），所以只给**提示级 LSP103**，不升成警告。

回归断言在 `tools\odcl-ide-check`：可变参数（list/strcat/mapcar）、可选参数（princ/if/substr）、
固定参数（dcl-Control-SetText）、局部变量不计形参，全部覆盖，改完跑一次 `dotnet run -c Release` 看 `RESULT: PASS`。

## 2. 数据来源（都在 `src\Core\Data\`，编译时嵌入 FreePressIde.dll）

| 文件 | 内容 | 条目 | 来源 |
|---|---|---|---|
| `AutoLispFunctions.tsv` | AutoLISP / Visual LISP 内置函数，12 列（签名、返回、中英说明、参数、示例） | 3030 | Autodesk 公开的 AutoLISP 函数参考（名称与签名是事实性接口信息），中文说明本项目自写 |
| `OpenDclFunctions.tsv` | OpenDCL 的 `dcl-*` 函数，含 `dcl_` 别名 | 1754（877 个函数名） | opendcl.com 官方帮助 Reference/Method、Reference/Property |
| `FdclFunctions.tsv` | FDCL 运行时扩展函数 `fdcl:*`（含 `fdcl-Form-*` 别名） | 182 | `tools\gen-fdcl-functions.ps1` 从运行时 `[LispFunction]` 注释 + docs 函数表 + 内置补充表生成 |
| `SystemVariables.tsv` | AutoCAD 系统变量名 + 中文说明（常用 56 个有说明） | 1136 | 本机 AutoCAD 2025 的公开系统变量，用 accoreconsole 逐个 `getvar` 校验存在性；其中 75 条名称补自 atlispext（MIT） |
| `DclKeys.tsv` | DCL 属性 / 取值关键字（`.dcl` 补全用） | 114 | atlispext（Gitee: atlisp）`data/alldclkeys.txt`，MIT |
| `VlrEventIds.tsv` | 反应器事件标识 `:vlr-*`（写反应器回调时补全用） | 121 | atlispext `data/alllispkeys.txt`，MIT |

系统变量是**符号不是函数**，所以单独存一份、单独补全，不进函数字典：
`(clayer)` 仍然按未知函数报错，`(setvar "CLAYER" "0")` 里的 `CLAYER` 有补全和悬停说明。

## 3. 诊断码表

| 码 | 级别 | 说明 |
|---|---|---|
| LSP001–LSP007 | Error/Warning | 字符串未闭合、注释未闭合、括号不配对、多余右括号、竖线符号未闭合、`'` 后缺表达式、括号过深 |
| LSP010–LSP016 | Warning | defun 结构：缺名字/参数表/函数体、参数重复、命令函数带参数、同文件重复定义 |
| LSP020–LSP022 | Warning | setq 变量与值不成对、变量名不是符号 |
| LSP030–LSP040 | Warning | if / while / foreach / cond / lambda / quote / function 的参数形态、嵌套定义 |
| LSP050 | Warning | 加载即执行的危险调用：`exit`、`quit`、`startapp` |
| LSP100 | Warning | 未知函数（当前文件与已索引文件都没有定义） |
| LSP101 | Warning | 内置 / OpenDCL / FDCL 函数参数个数不符（下限或上限） |
| LSP102 / LSP103 | Warning / Info | 用户函数多传 / 少传参数 |
| LSP104 | Warning | 未知的 `dcl-*` 函数，附编辑距离 ≤3 的候选 |
| LSP105 | Info | `defun` 的局部变量声明后完全没出现 |
| LSP106 | Warning | 自定义函数与内置函数同名，会遮蔽库定义 |
| LSP107 | Warning | 未知的 `fdcl:*` 函数，附编辑距离 ≤3 的候选（`fdcl_ui-show` 按冒号拼写比对） |
| LSP110 | Info | `defun` 形参在函数体里完全没用到（调用方却必须传值） |
| LSP111 | Warning | `if` / `while` / `repeat` 的条件是字面常量，永远走同一条路径 |
| LSP112 | Warning | `if` 的两个分支文本完全相同，条件不起作用 |
| LSP113 | Warning | 自比较：`(= x x)`、`(equal x x)` 这类结果恒定的判断 |
| LSP114 | Info | 循环里 `(setq s (strcat s ...))` 累积同一字符串，开销随长度线性放大 |
| LSP999 | Info | 诊断条数超过上限后的截断提示 |

LSP105/110/114 的取舍：

- 只看"函数体里一次都没出现过"，赋值过但没读取的不报，嵌套同名变量也不深究；
- `(while t ... (exit))` 是常见写法，LSP111 对 `while` 的 `t` 条件**不报**；
- LSP114 只认 `strcat` 且第一个参数就是接收变量本身，普通 `(+ s ...)` 累加不报。

## 4. 与 @lisp 扩展（Gitee: atlisp/atlispext）的能力对照

对照它公开文档列出的能力，本项目按自己的架构补齐了这些、暂不做的这些：

已具备或本轮补齐：

1. AutoLISP 基本函数补全 + 悬停
2. `vla-*` / `vla-get-*` / `vla-put-*` 补全（现有 1284 条）
3. `vlr-*` 反应器函数补全（现有 44 条）
4. `vlax-*` 补全（76 条）
5. 系统变量补全与悬停（本轮新增 1061 个）
6. 参数个数校验、defun 结构校验、setq 校验、重复定义、覆盖内建函数、危险函数提示
7. 未使用局部变量提示（本轮新增）
8. 括号配对与语法错误实时提示、断点调试、大纲、格式化（既有功能）

暂未做：DXF 组码查询（`dxf0` / `dxf10`）、`@lisp` 包函数补全、简繁互转、按括号层级扩缩选区。

版权边界：

- 只对照其**公开文档描述的功能清单**，功能和交互是通用做法，不构成侵权；
- 不复制对方的源代码、诊断逻辑、DXF 数据、`@lisp` 包函数清单；
- 本项目所有数据来自 Autodesk / OpenDCL 官方公开文档，以及本机已授权 AutoCAD 的公开接口
  （`getvar` 只是读变量，未修改任何图形或系统设置）；
- 中文说明为本项目自写，不摘自任何开源项目文档。

本轮实际引入的第三方数据（均为 MIT，声明见 `docs\THIRD-PARTY-NOTICES.md`）：

| 数据 | 来源文件 | 落点 | 规模 |
|---|---|---|---|
| DCL 属性/取值关键字 | atlispext `data/alldclkeys.txt` | `src\Core\Data\DclKeys.tsv` → `DclKeyCatalog` | 114 条 |
| 系统变量名补充 | atlispext `data/cmdAndVarsList.txt` | 并入 `SystemVariables.tsv`（逐条 `getvar` 复核） | 新增 75 条，总 1136 |
| 反应器事件标识 | atlispext `data/alllispkeys.txt` | `src\Core\Data\VlrEventIds.tsv` → `VlrEventCatalog` | 121 条 + 5 个 `vlax-import-type-library` 关键字 |

`DclKeyCatalog` 已接入 LSP 补全的 `.dcl` 分支（Kind=10，插入 `key = ` 形式），
替换原先 14 条硬编码属性；控件类型表（`:dialog` / `:edit_box` …）保持本项目自写不变。

`VlrEventCatalog` 接入两处补全（LSP 与编辑器内联），只在输入 `:` 开头时才给候选，插入纯事件名；
同时补了 4 个此前缺的反应器/ActiveX 函数：`vlr-pers-dictname`、`vlr-pers-activate`、
`vlax-queueexpr`、`vlax-reg-app`（均实测本机 AutoCAD 2025 可调用）。

`vla-*` 那 781 条**没有导入**：AutoLISP 对 ActiveX 访问器名不区分连字符位置
（`vla-get-backgroundcolor` 与 `vla-getbackgroundcolor` 都能调用，实测均返回类型错而非"无函数定义"），
导入只会把补全列表挤满生僻属性，收益为负。

## 5. @lisp 组织（gitee.com/atlisp）逐仓库评估

许可证用 Gitee API 实测（`/orgs/atlisp/repos`），结论按"许可证 + 与本项目关系"给：

| 仓库 | 许可证 | 建议 | 说明 |
|---|---|---|---|
| atlispext | MIT | **已融入（仅数据）** | 取了 DCL 关键字、反应器事件名与部分系统变量名，未取源码 |
| atlisp-lint | MIT | **值得参考，暂不移植** | 80 条 lint 规则 + 格式化器；本项目已有约 30 条语义/语法规则，重叠度高 |
| packages | MIT | 仅参考 | `@lisp` 包管理，与本 IDE 的单机工作流不匹配 |
| atlisp-lib | MIT | 仅参考 | 是 LISP 函数库（运行期能力），不是编辑器能力 |
| pattern | MIT | 仅参考 | 图样/填充生成工具 |
| pdf2dwg | MIT | 仅参考 | PDF 转 DWG 工具，可另做独立功能，与补全诊断无关 |
| atlisp | AGPL-3.0 | **不可用** | AGPL 传染，任何代码/数据都不能进闭源项目 |
| dev-tools | AGPL-3.0 | **不可用** | 同上 |
| atlisp-docs | CC-BY-SA-4.0 | **不可用** | 文档内容带 ShareAlike，不能改写入自有文档 |
| parser | 无许可证 | **不可用** | 无许可证即保留所有权利 |
| atlisp-cli | 无许可证 | **不可用** | 同上 |
| service | Apache-2.0 | 不相关 | 服务端组件，另有 NOTICE 义务 |
| python | AFL-3.0 | 不相关 | Python 侧组件 |

atlisp-lint 里**本项目还没有、且确实有价值**的规则（本轮已自研补齐 5 条）：

1. `arg-count` / `builtin-arg-count` —— 已有（LSP101/102/103）
2. `unused-variable` / `unused-param` / `unused-local-fun` —— 局部变量有 LSP105，**形参本轮补 LSP110**；函数内部定义的子函数未调用还没做
3. `shadow-builtin` —— 已有 LSP106
4. `dangerous-calls` —— 已有 LSP050（`exit`/`quit`/`startapp`），可扩到 `vl-file-delete` 等
5. `duplicate-defun` / `dangling-defun` —— 已有 LSP016/LSP013
6. `setq-multiple` / `redundant-setq` / `undeclared-setq` —— **未声明就 setq 全局变量**还没做
7. `if-without-else` / `redundant-if` / `identical-branches` / `constant-condition` —— **本轮补 LSP111（常量条件）+ LSP112（分支相同）**，`redundant-if` 还没做
8. `strcat-usage` / `string-concat-loop` —— **本轮补 LSP114**
9. `entget-in-loop` / `redundant-entmake` —— 图元操作性能提示没有
10. `while-constant` —— 并入 LSP111
11. `eq-usage` / `self-compare` —— **本轮补 LSP113（自比较）**

以上全部按规则语义自研实现，没有复制 atlisp-lint 的 TypeScript 代码；判定口径按 AutoLISP 的实际语义收紧过（见上一节取舍说明）。

不建议照搬的：`comment-style` / `mixed-indent` / `format-indent` / `line-length` / `parens` / `trailing-ws`
（本项目已有格式化器与括号高亮，重复）；`namespace-header` / `module-reg` / `unused-package-dep`
（`@lisp` 包体系专有，AutoLISP 单文件工程不适用）；`missing-export` / `missing-doc`（属于工程规范，噪声大）。

## 6. 更新与回归

```powershell
# 重新生成 FDCL 扩展函数表（改了运行时 [LispFunction] 或 docs 函数表后）
pwsh -File tools\gen-fdcl-functions.ps1

# 重新生成 OpenDCL 资料（抓到官方最新帮助页后）
cd tools\opendcl-doc
pwsh .\build-opendcl-tsv.ps1 -Offline

# 重新生成系统变量表（需要在装有 AutoCAD 2025 的机器上）
#   1) accoreconsole 脚本已验证过 getvar，见 docs 记录的实际流程
#   2) 输出 src\Core\Data\SystemVariables.tsv

# 全量回归
cd tools\odcl-ide-check
dotnet run -c Release     # 末行 RESULT: PASS
```
