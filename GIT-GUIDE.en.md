# GIT-GUIDE — repository workflow and dual-remote push

For anyone who clones the code, makes a change and pushes it back. All commands run from the
repository root.

---

## 1. Remotes

| Remote | URL | Purpose |
|---|---|---|
| `origin` | https://github.com/haotaer/FreePressIDE.git | GitHub, primary; Actions runs the online build |
| `gitee` | https://gitee.com/haotaer/FreePressIDE.git | Gitee mirror, faster access from mainland China |

Clone either one:

```
git clone https://github.com/haotaer/FreePressIDE.git
# or
git clone https://gitee.com/haotaer/FreePressIDE.git
```

Add the Gitee mirror to an existing clone:

```
git remote add gitee https://gitee.com/haotaer/FreePressIDE.git
git remote -v
```

---

## 2. Branches

- `main`: the only long-lived branch, always buildable (CI green).
- Feature branches: `feat/xxx`, `fix/xxx`, `docs/xxx`; delete after merge.
- Before pushing to `main`, run locally:

```
dotnet build FreePressIDE.sln -c Release
dotnet run --project tools/ide-selftest -c Release -- .
```

(The second command passes the repo root as the test root; it runs 81 checks, and only
`RESULT: PASS` on the last line counts as success.)

---

## 3. Commit messages

Format: `<type>: <one-line summary>`

| Type | Use |
|---|---|
| feat | new feature |
| fix | bug fix |
| docs | documentation only |
| refactor | behaviour-preserving refactor |
| perf | performance |
| build / ci | project files, pipeline |
| chore | cleanup, dependency bumps |

Example:

```
fix: FDCL host left orphan processes on exit, now CloseAll in Terminate
docs: explain how the DCL function table is sanitised
```

For multi-line messages, pass them via `-F` to avoid quoting problems:

```
git commit -F -
# paste the message, Ctrl+Z Enter (Windows) / Ctrl+D (Linux) to finish
```

---

## 4. Daily push (both remotes)

```
git add -A
git commit -F -
git push origin main
git push gitee  main
```

Or in one line:

```
git push origin main && git push gitee main
```

Pushing only to GitHub and syncing Gitee later is fine, but do it — don't let the two drift
apart by dozens of commits.

Pull:

```
git pull --rebase origin main
```

---

## 5. Troubleshooting

### 1. `Failed to connect to gitee.com port 443 ... after 21517 ms`

Gitee HTTPS is occasionally flaky from mainland China. Try, in order:

1. Switch to SSH (recommended):
   ```
   ssh-keygen -t ed25519 -C "your@mail"
   # paste ~/.ssh/id_ed25519.pub into Gitee → Settings → SSH public keys
   git remote set-url gitee git@gitee.com:haotaer/FreePressIDE.git
   ```
2. Use a proxy (if you have a local HTTP proxy):
   ```
   git config --global http.https://gitee.com.proxy http://127.0.0.1:7890
   ```
3. Just retry — the timeout is often transient.

### 2. Chinese filenames shown as `\344\270\255`

```
git config --global core.quotepath false
```

### 3. Garbled Chinese commit messages

```
git config --global i18n.commitEncoding utf-8
git config --global i18n.logOutputEncoding utf-8
```

### 4. Push rejected for large files (>100 MB)

- Only source code and necessary third-party DLLs belong in the repo; build outputs
  (`bin/`, `obj/`, `out/`, `*.log`, screenshots) are in `.gitignore`.
- If you really need a binary, use Git LFS:
  ```
  git lfs install
  git lfs track "*.zip"
  ```

### 5. Line endings

This is a Windows project. `.gitattributes` pins `*.ps1`, `*.bat`, `*.sln`, `*.csproj` to CRLF
and marks DLL/EXE/PNG as binary. Don't override these attributes, or you will get whole-file diffs.

---

## 6. CI (GitHub Actions)

`.github/workflows/build.yml` has three jobs:

| job | Runner | Content |
|---|---|---|
| `sln` | `windows-latest` | builds `FreePressIDE.sln` (IDE + host + three checkers), runs `ide-selftest`, uploads artifacts |
| `fdcl` | self-hosted (optional) | needs `CAD_SDK_ROOT`; builds `FreeFdclRuntime` (net48 + net8) |
| `debugger` | self-hosted (optional) | needs `OBJECTARX_ROOT`; builds `FreeDebugger` |

Hosted runners have no AutoCAD assemblies, so the last two jobs are skipped by default —
that is by design, not a failure. Point them at your own machine via repository Variables.
Gitee does not run pipelines; it is a mirror only, GitHub CI is authoritative.
