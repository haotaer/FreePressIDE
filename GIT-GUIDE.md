# GIT-GUIDE — 仓库使用与双远端推送

**简体中文** | [English](GIT-GUIDE.en.md)

写给要拉代码、提改动、往下推的人。命令都在仓库根目录执行。

---

## 一、仓库在哪

| 远端名 | 地址 | 用途 |
|---|---|---|
| `origin` | https://github.com/haotaer/FreePressIDE.git | GitHub，主仓库，Actions 跑在线编译 |
| `gitee` | https://gitee.com/haotaer/FreePressIDE.git | Gitee 镜像，国内访问快 |

首次克隆任选其一：

```
git clone https://github.com/haotaer/FreePressIDE.git
# 或
git clone https://gitee.com/haotaer/FreePressIDE.git
```

已有工作副本、但只有 GitHub 远端时，补一个 Gitee：

```
git remote add gitee https://gitee.com/haotaer/FreePressIDE.git
git remote -v
```

---

## 二、分支

- `main`：唯一长期分支，随时可编译（CI 绿）。
- 功能分支：`feat/xxx`、`fix/xxx`、`docs/xxx`，合并后删除。
- 提交到 `main` 前本地至少跑一遍：

```
dotnet build FreePressIDE.sln -c Release
dotnet run --project tools/ide-selftest -c Release -- .
```

（第二条会把仓库根当参数传进去，跑 81 项自检，末行 `RESULT: PASS` 才算过。）

---

## 三、提交信息

格式：`<类型>: <一句话摘要>`

| 类型 | 用在 |
|---|---|
| feat | 新功能 |
| fix | 修缺陷 |
| docs | 只改文档 |
| refactor | 不改行为的重构 |
| perf | 性能 |
| build / ci | 工程文件、流水线 |
| chore | 杂项（清理、依赖升级） |

示例：

```
fix: FDCL 宿主退出时残留孤儿进程，改在 Terminate 里 CloseAll
docs: 补充 DCL 函数资料表的清洗说明
```

多行说明用 `-F` 从文件/stdin 传，避免引号转义：

```
git commit -F - <<'EOF'
feat: 工程树支持 .fplisp 目录批量构建

- 目录节点加"构建整个目录"菜单
- 输出格式对齐 dotnet build
EOF
```

（PowerShell 里用 `git commit -F -` 然后粘贴，Ctrl+Z 回车结束。）

---

## 四、日常推送（两个远端都推）

```
git add -A
git commit -F -            # 写提交信息
git push origin main
git push gitee  main
```

一条命令推两边：

```
git push origin main && git push gitee main
```

**只推 GitHub、Gitee 稍后补**也可以，但要记得补，别让两边差出几十个提交。

拉取：

```
git pull --rebase origin main
```

---

## 五、常见问题

### 1. `Failed to connect to gitee.com port 443 ... after 21517 ms`

Gitee 的 HTTPS 在国内偶发抽风，按顺序试：

1. 换 SSH（推荐，配一次公钥终身受用）：
   ```
   ssh-keygen -t ed25519 -C "your@mail"
   # 把 ~/.ssh/id_ed25519.pub 贴到 Gitee → 设置 → SSH 公钥
   git remote set-url gitee git@gitee.com:haotaer/FreePressIDE.git
   ```
2. 走代理（本地有 HTTP 代理时）：
   ```
   git config --global http.https://gitee.com.proxy http://127.0.0.1:7890
   ```
3. 直接重试；Gitee 偶发超时，隔几分钟常自己好。

### 2. 中文文件名显示成 `\344\270\255`

```
git config --global core.quotepath false
```

### 3. 提交信息中文乱码

```
git config --global i18n.commitEncoding utf-8
git config --global i18n.logOutputEncoding utf-8
```

### 4. 大文件被拒（>100 MB）

- 仓库里只应有源码与必要的第三方 DLL；编译产物（`bin/`、`obj/`、`out/`、`*.log`、截图）都在 `.gitignore` 里。
- 真要放二进制，用 Git LFS：
  ```
  git lfs install
  git lfs track "*.zip"
  ```

### 5. 换行符

仓库是 Windows 项目，`.gitattributes` 已把 `*.ps1`、`*.bat`、`*.sln`、`*.csproj` 固定为 CRLF，
DLL/EXE/PNG 标为二进制（不做换行转换）。别手工改这些属性，否则会出现整文件 diff。

---

## 六、CI（GitHub Actions）

`.github/workflows/build.yml` 三个 job：

| job | 机器 | 内容 |
|---|---|---|
| `sln` | `windows-latest` | 编译 `FreePressIDE.sln`（IDE + 宿主 + 三个检查工具），跑 `ide-selftest`，上传产物 |
| `fdcl` | self-hosted（可选） | 需要 `CAD_SDK_ROOT`；编译 `FreeFdclRuntime`（net48 + net8） |
| `debugger` | self-hosted（可选） | 需要 `OBJECTARX_ROOT`；编译 `FreeDebugger` |

托管 runner 上没有 AutoCAD 的程序集，所以后两个 job 默认跳过——这是设计如此，不是失败。
自己的机器当 runner 时，在仓库 Settings → Variables 里配好路径即可一起编。

Gitee 侧不跑流水线，只做镜像；以 GitHub 的 CI 结果为准。

