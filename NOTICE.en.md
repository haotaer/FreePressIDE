# NOTICE — license, AI-generation statement and third-party components

This file supplements [README.en.md](README.en.md). It covers **licensing, provenance,
third-party components and takedown**. If anything here conflicts with [LICENSE](LICENSE)
(the full GPL-2.0 text), the LICENSE wins.

---

## 1. What this project is

FreePressIDE is a Windows desktop IDE for AutoCAD customization. It provides:

- AutoLISP / Visual LISP projects: editing, completion, diagnostics, ordered loading, breakpoint debugging;
- C#/.NET projects: solution-scope builds, netcoredbg (DAP) debugging;
- C++ secondary development (ObjectARX / NX Open): project recognition, function index, error navigation;
- DCL dialogs: `.dcl` parsing, preview, visual designer; the self-developed FDCL runtime (WPF) and ODCL compatibility layer;
- a Git panel, AI integration (MCP / LSP / HTTP API / CLI), and skill extensions.

It is **not** an Autodesk product and ships **no** Autodesk assemblies.

---

## 2. Pure AI-generation statement

1. **Most of the code, documentation, samples and commit messages in this repository were produced
   by AI coding assistants** (conversational programming: the author states requirements, reviews
   the output and tests it on real machines). The author is responsible for the final result, but
   **not every line has been manually reviewed**.
2. Therefore: expect logic gaps, missed edge cases, outdated APIs or behaviour that differs from a
   real CAD environment. Evaluate, test and back up before production use.
3. If an implementation here looks similar to another project, it is a common pattern or was derived
   from public material — **it does not imply copying**. If there is a genuine infringement, contact
   us per section 6 and it will be removed or rewritten after verification.
4. "It was AI-generated" is not an excuse: please open an issue and it will be fixed.

---

## 3. License

- The project as a whole is released under **GNU General Public License v2.0 (GPL-2.0)**; full text in [LICENSE](LICENSE).
- You may use, modify and redistribute it freely, but **derivative works must also be open-sourced
  under GPL-2.0** with complete source provided.
- For closed-source commercial use or other terms, contact the author for a separate license
  (the author retains copyright and can license it differently).

---

## 4. Open-source components and third-party data

| Component / data | Version | License | Used for | Distribution |
|---|---|---|---|---|
| [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) | 6.1.2.30 | MIT | code editor control | NuGet reference |
| [Roslyn (Microsoft.CodeAnalysis.CSharp)](https://github.com/dotnet/roslyn) | 3.11.0 | MIT | C# completion and diagnostics | NuGet reference |
| [System.Data.SQLite.Core](https://system.data.sqlite.org/) | 1.0.118 | Public Domain (SQLite core) | local data storage | NuGet reference |
| [HandyControl](https://github.com/HandyOrg/HandyControl) | 3.5.1 | MIT | WPF controls and themes | DLL under `packages/` |
| [netcoredbg](https://github.com/Samsung/netcoredbg) | 3.2.0 | MIT | .NET debug engine (DAP) | `netcoredbg/` in the release folder |
| vlforge | 0.3.0 | Apache-2.0 / MIT (dual) | Visual LISP related tooling | executable under `packages/` |
| [OpenDCL](https://www.opendcl.com/) (compatibility target, not bundled) | — | GPL-2.0-or-later | DCL/ODCL function, control, event and file-format interoperability | no source or binary copied/distributed; see [LICENSES/OpenDCL.txt](LICENSES/OpenDCL.txt) |
| @lisp extension key data (atlisp/atlispext) | — | MIT | DCL property keys, reactor event names | name lists only, converted to local TSV |
| AutoCAD / AutoLISP function names and signatures | — | factual interface information | completion, arity checks | self-built TSV, no documentation prose |

Notes:

- MIT / Apache-2.0 / Public Domain components are compatible with GPL-2.0 and may be redistributed
  with this project; their original license notices are kept in their own files.
- **Not distributed with this repository**: Autodesk managed assemblies (`AcMgd.dll`,
  `AcDbMgd.dll`, `AcCoreMgd.dll`), the ObjectARX SDK, and the ZWCAD / GstarCAD SDKs. They are only
  referenced at compile time from a local installation (see `HintPath`/`CadRoot` in each `.csproj`).
- **No third-party help text is included**: function names, signatures and argument counts are
  interface facts; description columns are generated from the function names by scripts in
  `tools/opendcl-doc/`.
- **OpenDCL copyright and license**: OpenDCL is maintained by the OpenDCL Consortium. Its official
  notice is `Copyright (C) 2009 OpenDCL Consortium`, under the GNU GPL v2 or later
  (GPL-2.0-or-later); official license page:
  <https://www.opendcl.com/HelpFiles/ENU/License.htm>. This repository contains **no** OpenDCL
  source code, binaries, installers, help-text bodies or sample projects; only function/control/
  event/format names are used as interoperability facts. Full notice:
  [LICENSES/OpenDCL.txt](LICENSES/OpenDCL.txt); the repository root [LICENSE](LICENSE) is the
  full GPL-2.0 text.

---

## 5. Trademarks and compatibility

- AutoCAD, AutoLISP, Visual LISP and ObjectARX are trademarks or registered trademarks of Autodesk, Inc.
- OpenDCL is a trademark of its respective owner; ZWCAD and GstarCAD belong to ZWSOFT and Gstarsoft.
- Such names appear here **only to describe compatibility targets and file formats** (nominative use).
  No affiliation, authorization, endorsement or sponsorship is implied.
- The product calls itself **FDCL** (FreePress Dialog Control Language); no third-party name is used
  as a product name.

---

## 6. Takedown policy

If you own the rights to code, text, images, data or binaries in this repository and believe your
rights are infringed:

1. Open an issue on [GitHub](https://github.com/haotaer/FreePressIDE/issues) or
   [Gitee](https://gitee.com/haotaer/FreePressIDE/issues), or contact the author directly;
2. Please include the file path / link, the basis of your claim, and the expected action
   (remove / rewrite / attribution);
3. The author commits to **removing or replacing the content within 48 hours** after verification,
   documenting it in the commit message. If a whole feature is affected, it will be taken offline
   first and a replacement discussed.

No lawyer letter needed — an issue is enough.

---

## 7. Disclaimer

This project is provided "as is", without warranty of any kind. Any direct or indirect damage
(including but not limited to corrupted drawings, missed deadlines or data loss) is the user's
own responsibility.
