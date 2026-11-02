# FreePressIde AI 接入指南

IDE 的能力只有一份实现：`src/Ai/IdeTools.cs` 里 37 个 `ide_*` 工具（含 JSON Schema）。
下面四条通道都只是这同一批工具的"外壳"，所以换客户端不用重写代码，行为也不会不一致。

| 通道 | 启动方式 | 面向谁 | 协议 |
|---|---|---|---|
| MCP | `FreePressIde.exe --mcp` | Claude Desktop / Cursor / Cline 等 AI 客户端 | stdio，JSON-RPC 2.0 |
| LSP | `FreePressIde.exe --lsp` | VS Code / Neovim / Zed / Emacs | stdio，`Content-Length` 帧 |
| HTTP API | `FreePressIde.exe --api 8737 [--token 口令]` | CAD 插件（.NET/COM/VBA）、Python、网页 | HTTP + JSON |
| CLI | `FreePressIde.exe --cli <子命令>` | 脚本、CI、agent | 进程 + stdout |

通用参数：`--cwd <目录>` 指定工作区根，不传则用 exe 所在目录的上层或当前目录。

---

## 1) MCP

客户端配置（Claude Desktop 的 `claude_desktop_config.json`、Cursor 的 MCP 设置都长这样）：

```json
{
  "mcpServers": {
    "freepress": {
      "command": "D:\\FreePress\\IDE\\FreePressIde.exe",
      "args": ["--mcp", "--cwd", "D:\\FreePress"]
    }
  }
}
```

支持的方法：

- `initialize` → capabilities 含 `tools` / `resources` / `prompts`
- `tools/list`、`tools/call`（37 个工具，参数即 schema）
- `resources/list`、`resources/read`（工程源码文件）
- `prompts/list`、`prompts/get` —— **技能在这里暴露**，客户端里能直接点名（Claude Desktop 的 `/技能名`、Cursor 的 `@技能名`）

## 2) LSP

```json
{ "language": "autolisp", "command": "D:\\FreePress\\IDE\\FreePressIde.exe",
  "args": ["--lsp", "--cwd", "${workspaceFolder}"] }
```

已实现：`initialize`、`textDocument/didOpen|didChange|didSave|didClose`、`publishDiagnostics`、
`completion`、`hover`、`definition`、`references`、`prepareRename`、`rename`、`signatureHelp`、
`formatting`、`rangeFormatting`、`foldingRange`、`documentSymbol`、`workspace/symbol`、
`semanticTokens/full`、`codeAction`。

要点：

- `autolisp` 与 `dcl` 两种文档走同一套服务，DCL 侧用 `DclParser` 提供大纲、折叠、诊断、瓦片/属性补全。
- 未保存的新文件也参与索引（`didOpen`/`didChange` 直接写进符号索引，不等落盘）。
- semanticTokens legend 10 类 + 2 修饰：keyword / function / variable / parameter / string / number /
  comment / operator / property / type，修饰 declaration / readonly。
- codeAction 提供三类修复：补缺失的右括号、给 defun 加 `*error*` 保护骨架、为"调用了但没定义"的函数生成存根。
- 断点/调试不在 LSP 里（LSP 没有 DAP），调试走 IDE 自身的 F5/F10。

## 3) HTTP API

```bash
FreePressIde.exe --api 8737                 # 只监听 127.0.0.1，本机插件直接可用
FreePressIde.exe --api 8737 --token mykey   # 跨机访问必须加口令
```

| 方法 | 路由 | 说明 |
|---|---|---|
| GET | `/health`、`/ping` | `{"ok":true,"tools":37,"skills":5,...}` |
| GET | `/tools` | 工具清单 + 参数 schema |
| POST | `/tools/{name}` | body 即工具参数，如 `{"file":"D:\\x.lsp"}` |
| POST | `/chat` | 走模型（需先在 AI 面板配好端点/Key），body `{"messages":[{"role":"user","content":"..."}],"useTools":true,"system":"可选"}` |
| GET | `/skills` | 技能清单（含级别：工程/用户/内置） |
| POST | `/skills` | 新建技能 `{"name":"x","description":"...","body":"...","tools":"可选","scope":"工程","overwrite":false}` |
| GET | `/skills/{name}` | 技能详情 |
| POST | `/skills/{name}/apply` | 渲染成提示词 `{"args":"...","file":"..."}` |
| DELETE | `/skills/{name}` | 删除（内置不可删） |
| POST | `/lsp/diagnostics` | 直接取某文件的诊断 `{"file":"D:\\x.lsp"}` |
| POST | `/dcl/render` | DCL 文本渲染成 PNG，返回图片路径 |
| GET | `/openapi.json` | OpenAPI 3.0.3，可导入 Postman / 生成客户端 |

鉴权：设了 `--token` 时要求 `X-Api-Token: <口令>` 或 `Authorization: Bearer <口令>`；所有路由都带 CORS 头。

**AutoLISP 侧调用示例**（CAD 里 `NETLOAD` 的 DLL，或直接 `vl-file-delete` 之类都能发 HTTP）：

```csharp
// C# 插件里用 HttpClient 调 IDE
var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8737/") };
http.DefaultRequestHeaders.Add("X-Api-Token", "mykey");
var body = new StringContent(
    "{\"file\":\"D:\\\\FreePress\\\\APP\\\\Free_CMDX.lsp\"}",
    Encoding.UTF8, "application/json");
string json = await http.PostAsync("tools/ide_lisp_check", body)
                      .Result.Content.ReadAsStringAsync();
```

```python
import json, urllib.request
req = urllib.request.Request(
    "http://127.0.0.1:8737/tools/ide_lisp_check",
    data=json.dumps({"file": r"D:\FreePress\APP\Free_CMDX.lsp"}).encode(),
    headers={"Content-Type": "application/json", "X-Api-Token": "mykey"})
print(json.load(urllib.request.urlopen(req))["text"])
```

## 4) CLI

```bash
FreePressIde.exe --cli help                       # 四通道说明 + 全部子命令
FreePressIde.exe --cli check <工程|目录|文件> --json  # CI 用，输出 file(line,col): error LSPxxx: msg
FreePressIde.exe --cli format <文件> --write
FreePressIde.exe --cli outline <文件> --json
FreePressIde.exe --cli eval "(+ 1 2)"
FreePressIde.exe --cli dcl-parse / dcl-extract / dcl-format / dcl-png
FreePressIde.exe --cli skill-list / skill-show / skill-new / skill-apply
FreePressIde.exe --cli git-status / git-diff / git-log / git-stage / git-commit / git-branch
FreePressIde.exe --cli tools [--json]             # 工具清单（--json 带完整 schema）
FreePressIde.exe --cli call <工具> --json "{...}"
```

输出统一 UTF-8；直接开控制台时会把代码页切到 65001，所以 cmd / PowerShell 里中文不乱码。

---

## 工具清单（37）

| 分组 | 工具 |
|---|---|
| 基础 | `ide_ping` `ide_active_document` `ide_read_file` `ide_write_file` `ide_list_files` `ide_search` `ide_help` |
| AutoLISP | `ide_lisp_check` `ide_lisp_format` `ide_lisp_outline` `ide_lisp_eval` `ide_lisp_docs` `ide_lisp_complete` |
| DCL | `ide_dcl_parse` `ide_dcl_extract` `ide_dcl_format` `ide_dcl_render` `ide_dcl_new` |
| 工程 / 编辑器 | `ide_project_info` `ide_build` `ide_open_in_ide` `ide_insert_text` |
| Git | `ide_git_status` `ide_git_diff` `ide_git_log` `ide_git_stage` `ide_git_commit` `ide_git_branch` `ide_git_checkout` `ide_git_blame` `ide_git_history` `ide_git_sync` |
| 技能 | `ide_skill_list` `ide_skill_show` `ide_skill_apply` `ide_skill_new` `ide_skill_delete` |

---

## 技能（Skill）约定

```
<根>/<技能名>/SKILL.md
```

front-matter 三个字段：`name`、`description`、`tools`（逗号分隔，只作建议，不做强制）。正文支持占位符
`{file}` `{selection}` `{project}` `{args}` `{kind}`。

搜索顺序（同名覆盖，前面的优先）：

1. 工程级 `<工程根>/skills`
2. 用户级 `~/.freepress/skills`
3. 内置（`SkillLibrary.BuiltIns()`，5 个）

也支持 `<根>/*.md` 扁平写法：一个 md 就是一个技能，文件名即技能名。

内置技能：`autolisp-error-guard`、`autolisp-dcl-dialog`、`autolisp-review`、
`csharp-autocad-command`、`git-commit-message`。

创建：

```bash
FreePressIde.exe --cli skill-new my-skill --desc "一句话说明" --scope 工程
FreePressIde.exe --cli skill-new my-skill --from autolisp-review --scope 用户   # 复制已有技能再改
```

改名/正文也可由 AI 通过 `ide_skill_new` 直接落盘（`overwrite=true` 覆盖）。技能名规则：
`^[A-Za-z0-9][A-Za-z0-9_\-\.]{0,63}$`（不能以 `_` 开头）。

---

## Git 服务层要点

`src/Features/GitService.cs` 直接调 git CLI（不引 LibGit2Sharp），Windows 上必须踩过的坑都已在代码里处理：

- `-c core.quotepath=false` —— 否则中文路径显示成 `\344\270\255`；
- `-c i18n.commitEncoding=UTF-8 -c i18n.logOutputEncoding=UTF-8` —— 否则中文提交信息变乱码；
- `GIT_PAGER=cat`、`GIT_TERMINAL_PROMPT=0` —— 否则可能卡在分页器或凭据输入，进程假死；
- `--` 分隔 `<paths>` —— 防止文件名被当成 git 参数；
- `status --porcelain=v1 -z` —— `-z` 拿 NUL 分隔，重命名条目才不会解析错；
- `commit -F -` —— 多行提交信息从 stdin 喂，避免命令行转义问题。

---

## 回归自测

```bash
FreePressIde.exe --selftest       # 工程识别/建树/检查/多文件求值/断点
FreePressIde.exe --exttest        # VS Code 兼容层：插件扫描 / tmLanguage→XSHD / 主题
FreePressIde.exe --dcltest        # DCL 解析/往返/内嵌提取/离屏渲染
FreePressIde.exe --aitest         # 37 工具 schema / MCP 握手+prompts / 技能库 / LSP 全方法
FreePressIde.exe --gittest        # 临时仓库：init/status/stage/commit/diff/blame/分支
python tools/handshake_test.py "D:\FreePress\IDE\FreePressIde.exe"   # 四通道真实进程握手
```

`--aitest` 用内存流跑协议；`handshake_test.py` 真起子进程按 `Content-Length` 帧收发。
两者都过才算"客户端真的能接上"。断言按响应 `id` 取帧，不看整段输出里"有没有出现某个字符串"。

截图核对：`--autoshot`（主界面）、`--gitshot`（Git 面板）、`--dcldesigner`（DCL 设计器）、
`--aichat`（AI 面板），产物落在 `D:\FreePress\*_shot.png` 与同名 `.log`。
