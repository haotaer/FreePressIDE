# VLForge

[![Rust](https://img.shields.io/badge/rust-2021%20edition-orange.svg)](https://www.rust-lang.org/)
[![License](https://img.shields.io/badge/license-MIT%20OR%20Apache--2.0-blue.svg)](#许可证与声明)

**简体中文** | [繁體中文](resources/README.zh-Hant.md) | [日本語](resources/README.ja.md) | [English](resources/README.en.md)

**VLForge** 是一个 100% 独立、无头（Headless）、干净室（Clean-Room）实现的 **AutoLISP 到 FAS4 字节码编译器与 VLX 应用程序打包器**。

VLForge 使用 Rust 编写，无需安装 AutoCAD、无需依赖任何 Windows COM / DDE 组件，即可在 **Windows、Linux、macOS** 上直接编译 AutoLISP 源代码（`.lsp`）、链接可重定位目标模块（`.ob`）、生成调试符号数据库（`.pdb`），并完整打包为自包含的 VRTLIB-1（`.vlx`）可执行容器。

---

## 目录

- [核心特性](#核心特性)
- [编译流水线架构](#编译流水线架构)
- [快速开始](#快速开始)
  - [从源码构建](#从源码构建)
  - [基本编译操作](#基本编译操作)
- [命令行参考](#命令行参考)
  - [输入与输出](#输入与输出)
  - [构建控制与优化](#构建控制与优化)
  - [多语言与诊断日志](#多语言与诊断日志)
  - [可复现与确定性构建](#可复现与确定性构建)
  - [逆向分析与 Oracle 校验套件](#逆向分析与-oracle-校验套件)
- [支持的文件格式](#支持的文件格式)
  - [.prj 工程配置文件](#prj-工程配置文件)
  - [.prv 应用程序规范](#prv-应用程序规范)
  - [.gld 全局声明规范](#gld-全局声明规范)
- [Oracle 模块自检](#oracle-模块自检)
- [跨平台 CI 与发版](#跨平台-ci-与发版)
- [许可证与声明](#许可证与声明)

---

## 核心特性

- **完全干净室逆向实现（Clean-Room Architecture）**：深入复现 Visual LISP 内部编译系统架构（S-Expr 读取器、AST、符号分配器、字节码生成、重定位链接器与加密容器封包）。
- **零外部运行时依赖**：除了纯 Rust 编码库 `encoding_rs` 之外无其他依赖，产物为单一自包含二进制文件。
- **全流程项目工程支持**：
  - 原生解析 `.prj`（Visual LISP 工程文件），支持基于 `.ob` 修改时间的增量编译与模块合并（`:MERGED`）。
  - 原生解析 `.prv`（Visual LISP 应用程序文件），支持保护模式（`:protected`）、独立名称空间（`:separate-namespace`）与 ActiveX 支持开关。
  - 支持细粒度 `.gld` 优化声明（`DROP`、`NOT-DROP`、`LOCALIZE`、`LINK`、`AUTOEXPORT-to-ACAD-PREFIX` 等）。
  - 支持目录扫描与通配符批量构建。
- **三档优化编译流水线**：
  - **标准编译（Standard / st）**：保留全部符号结构，快速编译。
  - **局部化优化（LSM / lsm）**：推断与内联局部变量作用域，缩减全局符号表开销。
  - **全量链接优化（LSA / lsa）**：深度死代码消除、跨文件链接与无引用私有符号剔除。
- **确定性与可复现构建（Deterministic Builds）**：
  - `--salt deterministic` 或 `--salt factory:<seed>` 支持生成完全一致的字节码容器。
  - `--date <m/d/yy>` 支持钉住 FAS 的 `$;A` 时间戳与 `.pdb` 纪元时间戳，消除因编译时间差异带来的二进制杂讯。
- **内置多语言诊断体系（i18n）**：
  - 支持四种终端与日志语言：`zh-Hans`（简体中文）、`zh-Hant`（繁体中文）、`ja`（日语）、`en`（英语）。
  - 完整转录厂方 `vlmsg.dll` 诊断规范与统计报表格式。
- **原厂 Oracle 比对与逆向分析工具箱**：
  - 自动识别并内嵌 AutoCAD `vllib.dll` 中的 32 个 Type 1212 原厂内核模块（总计约 40.9 万字节 p-code）。
- 提供原厂 p-code 反汇编（`--vllib-disasm`）、字面量导出（`--vllib-data`）、函数槽位分析（`--vllib-slots`）、调用图生成（`--vllib-callgraph`）与微型 VM 验证执行器（`--vllib-litevm`）。
- 实验性 FAS 字节码结构解析与 AST 诊断工具（`--lsp-lift`）。

---

## 编译流水线架构

VLForge 复现了原厂 Visual LISP 两阶段编译与链接模型：

```text
               ┌───────────────┐
               │ AutoLISP .lsp │
               └───────┬───────┘
                       │ S-Expr Reader & AST
                       ▼
            ┌─────────────────────┐
            │ Symbol Localization │ ◄── .gld 全局/局部规则
            └──────────┬──────────┘
                       │ Codegen
                       ▼
            ┌─────────────────────┐
            │ Relocatable .ob     │ ◄── 缓存/增量构建核心
            └──────────┬──────────┘
                       │ Linker & Dead Code Elimination
                       ▼
            ┌─────────────────────┐
            │ Linked FAS4 Module  │ ──► .pdb 调试数据库
            └──────────┬──────────┘
                       │ CMS Block & Rolling XOR / Stream Cipher
                       ▼
               ┌───────────────┐
               │ .fas / .vlx   │
               └───────────────┘
```

---

## 快速开始

### 从源码构建

需要 Rust 1.85+（2021 edition）工具链：

```bash
# 克隆仓库
git clone <repo-url>
cd VLForge

# 编译 Debug 版
cargo build

# 编译 Release 高性能优化版（启用 LTO）
cargo build --release
```

编译产物位于 `target/release/vlforge`（Windows 下为 `vlforge.exe`）。

### 基本编译操作

#### 1. 编译单个 AutoLISP 文件
```bash
# 编译生成 test.fas、test.ob 与 test.pdb
vlforge test.lsp

# 仅生成 .fas，不保留中间目标和调试数据库
vlforge test.lsp --no-ob --no-pdb
```

#### 2. 编译 Visual LISP 工程（.prj）
```bash
# 增量编译（仅编译源码修改时间晚于对应 .ob 的文件）
vlforge myproject.prj

# 强制全量重新编译并输出到指定目录
vlforge myproject.prj -f -o dist/
```

#### 3. 打包 Visual LISP 应用程序（.vlx）
```bash
# 按照 .prv 规范编译全部依赖并打包成 .vlx
vlforge myapp.prv

# 自定义打包选项（关闭默认保护，启用独立名称空间）
vlforge myapp.prv --no-protect --separate-namespace
```

#### 4. 目录与通配符一键打包
```bash
# 将 src 目录下所有 .lsp 与 .dcl 直接编译并打包为 bundle.vlx
vlforge "src/*.lsp" -o dist/bundle.vlx
```

---

## 命令行参考

```text
用法:
    vlforge <输入> [输入…] [选项]
```

### 输入与输出

| 选项 | 说明 |
|---|---|
| `<输入>` | 单个 `.lsp` 文件、`.prj` 工程、`.prv` 打包文件、目录或 `"src/*.lsp"` 通配符 |
| `-o, --out <路径>` | 输出目录；如果路径以 `.vlx` 结尾，则直接编译并打包成该 VLX 容器 |
| `--no-ob` | 不生成 `.ob` 可重定位目标模块文件 |
| `--no-pdb` | 不生成 `.pdb` 符号调试数据库文件 |
| `--no-pack` | 处理 `.prj` 后不自动触发打包 VLX |
| `--no-build` | 打包 `.prv` 前不自动重新编译同级工程 |

### 构建控制与优化

| 选项 | 说明 |
|---|---|
| `-f, --rebuild` | 强制全量重新编译（忽略已存在的 `.ob` 缓存） |
| `--gld <文件.gld>` | 显式指定全局声明文件（默认自动查找同级同名 `.gld`） |
| `--prj <文件.prj>` | 显式指定要一并编译的工程文件 |
| `--prv <文件.prv>` | 显式指定要一并打包的应用程序文件 |
| `--no-protect` | 不写入 `(:protected . T)`（关闭保护） |
| `--no-active-x` | 不写入 `(:active-x . T)`（关闭 ActiveX 支持） |
| `--separate-namespace` | 写入 `(:separate-namespace . T)`（声明独立名称空间） |
| `--ob-merge <输出>` | 将多个 `.ob` 直接合并链接为一个模块（可输出 `.ob` 或 `.fas`） |

### 多语言与诊断日志

| 选项 | 说明 |
|---|---|
| `-m, --msglevel <0-2>` | 消息输出级别：`0` 仅致命错误 / `1` 错误与警告（默认） / `2` 全部详细报告 |
| `--lang <tag>` | 控制台与报告输出语言：`zh-Hans`（简体中文）/ `zh-Hant`（繁体中文）/ `ja`（日语）/ `en`（英语） |
| `--log <文件>` | 将控制台的全部输出同步镜像写入日志文件 |
| `--no-pause` | 在 Windows 双击运行拥有独立控制台时不等待按回车退出 |

### 可复现与确定性构建

| 选项 | 说明 |
|---|---|
| `--salt <模式>` | 控制容器盐模式：`factory`（默认随机盐） / `deterministic`（确定性固定盐） / `factory:<seed>` |
| `--date <m/d/yy>` | 锁定构建日期戳（影响 FAS 内部的 `$;A` 标记与 `.pdb` epoch 时间戳） |
| `--dump-drop <文件>` | 将每个编译单元的符号保留/剔除决策表导出为 TSV 文件（诊断分析用） |
| `--lsp-lift <文件.fas>` | 实验性工具：从 FAS4 seg0 提取字节码并生成 AST 结构用于编译器自检 |

### 逆向分析与 Oracle 校验套件

若构建时已嵌入 `resources/vllib.dll` 或通过环境变量 `VLFORGE_VLLIB` 指定原厂 DLL，可使用以下深入分析命令：

| 选项 | 说明 |
|---|---|
| `--vllib-inventory [DLL]` | 列出原厂 DLL 内嵌全部 32 个 Type 1212 模块及其头部信息 |
| `--vllib-verify [DLL]` | 使用本引擎 opcode 表反解原厂全部 p-code 字节码进行自检 |
| `--vllib-disasm <模块名> [输出] [DLL]` | 反汇编原厂模块 p-code（如 `ALCGEN`、`PRV` 等） |
| `--vllib-data <模块名> <输出> [DLL]` | 导出原厂模块的字面量段数据用于语义对齐 |
| `--vllib-defcode <模块名> [DLL]` | 列出模块中全部 DEFCODE 注册表项（函数名与代码偏移映射） |
| `--vllib-callgraph [--full] <模块名>` | 导出模块静态调用图（`--full` 追加槽位间接调用） |
| `--vllib-slots <模块名> [DLL]` | 分析模块内部 GVARINIT 槽位表与合成字面量向量 |
| `--vllib-litevm <模块名> [DLL]` | 执行针对原厂字面量段的轻量级微型执行器校验 |
| `--vllib-extract <模块名> <输出> [DLL]` | 从 DLL 中单独解包提取原厂原始 `.fsl` 模块 |

---

## 支持的文件格式

### .prj 工程配置文件

`.prj` 描述 Visual LISP 工程的构建选项与依赖源码集合：

```lisp
;;; VLisp 工程配置文件
(:PROJECT-KEYS
  :BUILD (:standard)                  ; 编译模式：:standard (标准) 或 :OPTIMIZE (优化)
  ; :BUILD (:OPTIMIZE :LINK :LOCALIZE) ; 优化子项可选 :LINK (链接并剔除未用符号) 与 :LOCALIZE (局部变量定位)
  :SAFE-MODE T                        ; 是否启用安全优化模式（默认 T）
  :MERGED nil                         ; 模块划分：T 为所有源文件合并链接，nil 为每个源文件独立生成 .fas
  :MSGLEVEL 1                         ; 编译消息级别：0, 1, 2
  :OWN-LIST ("file1.lsp" "file2.lsp") ; 工程所属源文件列表
  :FAS-DIRECTORY "./build"            ; .fas 编译产物输出目录
  :TMP-DIRECTORY "./tmp"              ; 临时文件目录
)
```

### .prv 应用程序规范

`.prv` 描述最终 `.vlx` 应用程序包的装配信息：

```lisp
;;; VLisp 应用程序打包描述文件
(PRV-DEF
  (:target . "bin/myapp.vlx")         ; 输出目标 VLX 文件路径
  (:active-x . T)                     ; 是否启用 ActiveX / COM 支持
  (:separate-namespace . T)           ; 是否在独立命名空间中运行
  (:protected . T)                    ; 是否启用保护包装
  (:load-file-list                    ; 加载源码/编译目标清单（按声明顺序加载）
    (:lsp "src/core.lsp")
    (:fas "lib/util.fas")
    (:prj "src/submodule.prj")
  )
  (:require-file-list                 ; 随包携带的资源与辅助文件清单
    (:dcl "res/dialog.dcl")
    (:txt "res/strings.txt")
  )
  (:globals-filename . "myrules.gld") ; 全局符号规则声明文件
  (:optimization . lsa)               ; 优化等级：st (标准), lsm (局部化), lsa (全部优化)
)
```

### .gld 全局声明规范

`.gld` 用于向编译器指明特定符号在全程序优化（LSA）阶段的链接与定位策略：

```text
DROP          temp-helper-fn          ; 剔除该符号
NOT-DROP      c:my-command            ; 强制保留符号（如 CAD 命令）
LINK          internal-calc-fn        ; 强制参与内部链接
NOT-LINK      public-api-fn           ; 禁止内部链接
LOCALIZE      *my-local-flag*         ; 强制作为局部作用域变量
NOT-LOCALIZE  *global-config*         ; 禁止优化为局部变量
AUTOEXPORT-to-ACAD-PREFIX  "c:"       ; 自动将具有该前缀的符号保留并导出至 AutoCAD 根空间
```

---

## Oracle 模块自检

将 `vllib.dll` 放置于 `resources/` 目录可在构建时自动嵌入用于自检，亦可通过环境变量 `$VLFORGE_VLLIB` 运行时指定。缺省时不影响正常编译与运行。

---

## 跨平台 CI 与发版

仓库配置了自动化流水线：推送 `v*` 标签将自动执行检查，并构建、挂载 Windows (`.zip`)、Linux (`.tar.gz`) 与 macOS (`.tar.gz`) 发布包。

## 许可证与声明

- 本项目采用 MIT 与 Apache-2.0 双重许可证（详见 [LICENSE-MIT](LICENSE-MIT) 与 [LICENSE-APACHE](LICENSE-APACHE)）。
- 本项目采用干净室（Clean-Room）逆向工程方法学构建，仅用于软件互操作性（Interoperability）研究与现代化开源工具链实现，受各司法管辖区关于软件互操作性逆向工程豁免的保护。
- 本项目与 Autodesk 公司不存在任何商业关联。文中所提及的 AutoCAD、Visual LISP、FAS、VLX 均为其各自所有者的注册商标。
- 严禁将本项目用于未经授权破坏、规避第三方商业代码版权保护的行为。
