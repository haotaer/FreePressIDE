# 🚀 Changelog

All notable changes to the **VLForge** project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.0.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

---

## [0.3.0] - 2026-11-01

### 🌟 Highlights
- **🌐 Full Quadrilingual Documentation**: Complete documentation suites now available in **Simplified Chinese** (`README.md`), **Traditional Chinese** (`resources/README.zh-Hant.md`), **Japanese** (`resources/README.ja.md`), and **English** (`resources/README.en.md`).
- **🤖 Robust Forgejo / Gitea Actions CI/CD**: Introduced fully automated, containerized CI workflows supporting native Linux x86_64 and MinGW cross-compiled Windows x86_64 release builds with artifact publishing.
- **⚡ Enhanced Optimization & Pragma Mechanics**: Complete support for quoted pragma declarations (`(PRAGMA '((KEY sym ...)))`), fine-grained sibling localization facts discrimination, and exact level-2 diagnostic report parity with vendor compilers.

### 🚀 Features & Enhancements
- ⚙️ **Refined Localization & Scoping Analysis**:
  - Discriminated `setq` assignment targets (`:non-loc-assign`, message 16790) from general value references (`:non-loc-val-ref`, message 16750) across unit boundaries.
  - Implemented `LocalizeSiblingFacts` to track cross-module typed facts in multi-source projects.
  - Exact vendor partition of in-scope frame names between `局部为` (13460) and `范围全局内为` (13470).
- 📜 **Quoted Pragma Support**:
  - Accepted quoted pragma forms `(PRAGMA (quote ((KEY sym ...))))` as verified against factory test fixtures.
  - Correctly lowered top-level pragmas to evaluate to `nil` with balanced stack operations (`PUSH_NIL` and `POP`).
- 📊 **Diagnostic Report Parity**:
  - Reordered frame statistics output to strictly match vendor table ordering (`:local :global :not-local :link :not-link`).
  - Added localized variable refusal notices (17030/17040 with 16750/16790 reasons).

### 🛠️ Bug Fixes & Cross-Platform Reliability
- 🐧 **Cross-Platform POSIX Path Resolution**:
  - Resolved an issue in `resolve_prv_target` where Windows drive letters (e.g. `D:/`) were misidentified as filenames on Linux / POSIX systems.
  - Standardized root path fallback to `application.vlx`.
- 🧪 **Self-Contained Acceptance Testing**:
  - Aligned fixture tests (`the_demo_project_builds_the_factory_merged_fas`) with project corpus policies: gracefully skip when vendor fixtures are absent rather than failing on clean checkouts.
- 🔄 **CI Runner Compatibility**:
  - Resolved `nektos/act` runner permission issues by ensuring proper ownership of action cache directories.
  - Injected Node.js runtime preparation in container jobs to allow JavaScript-based GitHub actions on minimal base images.
  - Replaced incompatible `actions/upload-artifact@v4` with `v3` for self-hosted Forgejo / Gitea runner compatibility.
  - Upgraded runner container to `rust:latest` to fulfill `encoding_rs` MSRV requirements (`rustc >= 1.88`).

---

## [0.2.0] - 2026-10-31

### 🌟 Initial Clean-Room Release
- 🏗️ **Core Compiler Pipeline**:
  - 100% clean-room AutoLISP reader, AST representation, and code generator targeting FAS4 bytecode.
  - Relocatable object generation (`.ob`) and debug symbol database emission (`.pdb`).
  - Container encryption and packager supporting standalone `.fas` and multi-module VRTLIB-1 `.vlx` archives.
- 📦 **Project & Application System**:
  - Full support for `.prj` (Visual LISP Projects) with incremental builds and `:MERGED` module combining.
  - Full support for `.prv` (Visual LISP Application definitions) with `:protected`, `:separate-namespace`, and ActiveX switches.
  - Full support for `.gld` global optimization rule files (`DROP`, `NOT-DROP`, `LINK`, `NOT-LINK`, `LOCALIZE`, `AUTOEXPORT-to-ACAD-PREFIX`).
- 🎲 **Deterministic Builds**:
  - Added `--salt deterministic` and `--salt factory:<seed>` for bit-for-bit reproducible container output.
  - Added `--date <m/d/yy>` to pin FAS `$;A` headers and `.pdb` epoch stamps.
- 🔬 **Oracle & Reverse Engineering Suite**:
  - Embedded resource extractor for AutoCAD's 32 `vllib.dll` Type 1212 modules.
  - Included p-code disassembler, literal decryptor, DEFCODE inspection, call graph generator, and mini-VM verifier.
- 🗣️ **Internationalization**:
  - CLI diagnostics and reporting available in `zh-Hans`, `zh-Hant`, `ja`, and `en`.
