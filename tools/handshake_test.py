# -*- coding: utf-8 -*-
"""
真实进程握手测试：把 FreePressIde.exe 当成真正的语言服务器 / MCP 服务器 / CLI 去调用。
走的是 stdio + Content-Length 帧，和 VS Code、Claude Desktop、Cursor 完全一样的协议路径，
不用内存流，验证的是"进程起得来、帧读得对、退出码正常"。

用法：python tools/handshake_test.py [exe路径]
默认测 Debug 产物；部署后可用 python tools/handshake_test.py "D:\FreePress\IDE\FreePressIde.exe" 复验
"""
import json
import os
import subprocess
import sys

EXE = r"D:\FreePressIDE\bin\Debug\net9.0-windows\FreePressIde.exe"
ROOT = r"D:\FreePress"
results = []


def check(ok, name, detail=""):
    results.append((ok, name, detail))
    print(("[PASS] " if ok else "[FAIL] ") + name)
    if detail:
        print("       " + detail)


class LspClient:
    def __init__(self, exe, root):
        self.proc = subprocess.Popen(
            [exe, "--lsp", "--cwd", root],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        )
        self.next_id = 1

    def send_raw(self, obj):
        body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
        self.proc.stdin.write(b"Content-Length: %d\r\n\r\n" % len(body) + body)
        self.proc.stdin.flush()

    def request(self, method, params):
        rid = self.next_id
        self.next_id += 1
        self.send_raw({"jsonrpc": "2.0", "id": rid, "method": method, "params": params})
        # 一直读到 id 对上的那条响应（中间可能夹着 publishDiagnostics 通知）
        while True:
            msg = self.read_message()
            if msg is None:
                return None
            if msg.get("id") == rid and "method" not in msg:
                return msg

    def read_message(self):
        headers = {}
        while True:
            line = self.proc.stdout.readline()
            if not line:
                return None
            line = line.decode("utf-8", "replace").strip()
            if line == "":
                break
            if ":" in line:
                k, v = line.split(":", 1)
                headers[k.strip().lower()] = v.strip()
        length = int(headers.get("content-length", "0"))
        if length <= 0:
            return None
        body = self.proc.stdout.read(length)
        try:
            return json.loads(body.decode("utf-8", "replace"))
        except Exception:
            return None

    def close(self):
        try:
            self.send_raw({"jsonrpc": "2.0", "id": 999, "method": "shutdown", "params": None})
            self.send_raw({"jsonrpc": "2.0", "method": "exit", "params": None})
            self.proc.stdin.close()
        except Exception:
            pass
        try:
            self.proc.wait(timeout=10)
        except Exception:
            self.proc.kill()


def test_lsp():
    uri = "file:///D:/FreePress/APP/__hs_probe.lsp"
    text = '(defun c:hsprobe ( / s)\n  (setq s (strcat "a" "b"))\n  (princ s)\n  (princ)\n)\n'
    c = LspClient(EXE, os.path.join(ROOT, "APP"))
    try:
        init = c.request("initialize", {"processId": None, "rootUri": "file:///D:/FreePress/APP", "capabilities": {}})
        caps = (init or {}).get("result", {}).get("capabilities", {})
        name = (init or {}).get("result", {}).get("serverInfo", {}).get("name")
        check(bool(caps) and name == "freepress-autolisp", "LSP 进程握手 initialize",
              "serverInfo=" + str(name) + " · " + str(len(caps)) + " 项能力")

        c.send_raw({"jsonrpc": "2.0", "method": "initialized", "params": {}})
        c.send_raw({"jsonrpc": "2.0", "method": "textDocument/didOpen", "params": {
            "textDocument": {"uri": uri, "languageId": "autolisp", "version": 1, "text": text}}})

        syms = c.request("textDocument/documentSymbol", {"textDocument": {"uri": uri}})
        found = json.dumps(syms, ensure_ascii=False)
        check("c:hsprobe" in found, "LSP 进程 documentSymbol", found[:160])

        # 光标在字符串里的参数位置 —— 这正是上一版 signatureHelp 返回 null 的场景
        sig = c.request("textDocument/signatureHelp", {
            "textDocument": {"uri": uri}, "position": {"line": 1, "character": 24}})
        sig_text = json.dumps(sig, ensure_ascii=False)
        check("strcat" in sig_text, "LSP 进程 signatureHelp（光标在字符串内）", sig_text[:200])

        comp = c.request("textDocument/completion", {
            "textDocument": {"uri": uri}, "position": {"line": 2, "character": 9}})
        items = ((comp or {}).get("result") or {}).get("items") or []
        check(len(items) > 0, "LSP 进程 completion", "候选项 " + str(len(items)))

        # 光标放在 princ 这个词中间（character 10 会落在右括号上，那里的 symbol 是变量 s）
        hov = c.request("textDocument/hover", {
            "textDocument": {"uri": uri}, "position": {"line": 2, "character": 6}})
        hov_text = json.dumps(hov, ensure_ascii=False)
        check("princ" in hov_text, "LSP 进程 hover", hov_text[:160])
    finally:
        c.close()
        check(c.proc.returncode == 0, "LSP 进程正常退出", "exit=" + str(c.proc.returncode))


def send_mcp(proc, obj):
    body = json.dumps(obj, ensure_ascii=False).encode("utf-8")
    proc.stdin.write(b"Content-Length: %d\r\n\r\n" % len(body) + body)
    proc.stdin.flush()


def read_mcp(proc):
    headers = {}
    while True:
        line = proc.stdout.readline()
        if not line:
            return None
        line = line.decode("utf-8", "replace").strip()
        if line == "":
            break
        if ":" in line:
            k, v = line.split(":", 1)
            headers[k.strip().lower()] = v.strip()
    length = int(headers.get("content-length", "0"))
    if length <= 0:
        return None
    try:
        return json.loads(proc.stdout.read(length).decode("utf-8", "replace"))
    except Exception:
        return None


def test_mcp():
    proc = subprocess.Popen([EXE, "--mcp", "--cwd", ROOT],
                            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
    try:
        send_mcp(proc, {"jsonrpc": "2.0", "id": 1, "method": "initialize",
                        "params": {"protocolVersion": "2024-11-05", "capabilities": {},
                                   "clientInfo": {"name": "handshake", "version": "1"}}})
        init = read_mcp(proc)
        server = ((init or {}).get("result") or {}).get("serverInfo", {}).get("name")
        check(bool(server), "MCP 进程握手 initialize", "serverInfo=" + str(init and init.get("result"))[:120])

        send_mcp(proc, {"jsonrpc": "2.0", "method": "notifications/initialized", "params": {}})
        send_mcp(proc, {"jsonrpc": "2.0", "id": 2, "method": "tools/list", "params": {}})
        tools = read_mcp(proc)
        names = [t.get("name") for t in (((tools or {}).get("result") or {}).get("tools") or [])]
        check(len(names) > 0, "MCP 进程 tools/list", str(len(names)) + " 个：" + ", ".join(names[:6]) + " …")

        send_mcp(proc, {"jsonrpc": "2.0", "id": 3, "method": "tools/call",
                        "params": {"name": "ide_ping", "arguments": {}}})
        call = read_mcp(proc)
        text = json.dumps(call, ensure_ascii=False)
        check("工具层" in text or "tools" in text.lower(), "MCP 进程 tools/call ide_ping", text[:160])
    finally:
        try:
            proc.stdin.close()
        except Exception:
            pass
        try:
            proc.wait(timeout=10)
        except Exception:
            proc.kill()
        check(proc.returncode == 0, "MCP 进程正常退出", "exit=" + str(proc.returncode))


def test_api(port=8737):
    """HTTP API：给 CAD 插件 / Python / 网页这类"不会说 stdio JSON-RPC"的软件用。"""
    import time
    import urllib.error
    import urllib.request

    proc = subprocess.Popen([EXE, "--api", str(port), "--cwd", ROOT],
                            stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)

    def req(method, path, body=None, token=None):
        data = None if body is None else json.dumps(body).encode("utf-8")
        r = urllib.request.Request("http://127.0.0.1:%d%s" % (port, path), data=data, method=method)
        r.add_header("Content-Type", "application/json")
        if token:
            r.add_header("X-Api-Token", token)
        try:
            with urllib.request.urlopen(r, timeout=60) as resp:
                return resp.status, resp.read().decode("utf-8")
        except urllib.error.HTTPError as e:
            return e.code, e.read().decode("utf-8")

    try:
        ready = False
        for _ in range(60):
            try:
                if req("GET", "/health")[0] == 200:
                    ready = True
                    break
            except Exception:
                pass
            time.sleep(0.5)
        if not ready:
            check(False, "HTTP API 启动", "端口 %d 上没等到 /health" % port)
            return

        status, body = req("GET", "/health")
        health = json.loads(body)
        check(health.get("ok") is True and health.get("tools", 0) >= 20,
              "HTTP API /health", "工具 %s 个 · 技能 %s 个" % (health.get("tools"), health.get("skills")))

        status, body = req("GET", "/tools")
        tools = json.loads(body)
        check(status == 200 and len(tools) >= 20, "HTTP API /tools",
              "%d 个工具，首个=%s" % (len(tools), tools[0].get("name") if tools else "-"))

        status, body = req("POST", "/tools/ide_ping", {})
        check(status == 200 and json.loads(body).get("ok") is True, "HTTP API 调用工具（ide_ping）",
              body.replace("\n", " ")[:120])

        status, body = req("POST", "/tools/ide_lisp_check", {"text": "(defun foo (a) (princ a)"})
        payload = json.loads(body)
        check(status == 200 and "errors" in payload.get("text", ""), "HTTP API 调用工具（ide_lisp_check）",
              payload.get("text", "").replace("\n", " ")[:120])

        status, body = req("GET", "/openapi.json")
        spec = json.loads(body)
        check(status == 200 and spec.get("openapi", "").startswith("3."),
              "HTTP API /openapi.json", "%d 个路由" % len(spec.get("paths", {})))

        status, body = req("POST", "/skills", {"name": "api-probe-skill", "description": "探针",
                                              "body": "第一步", "scope": "用户"})
        status2, body2 = req("POST", "/skills/api-probe-skill/apply", {"args": "跑"})
        status3, body3 = req("DELETE", "/skills/api-probe-skill")
        check(status == 200 and "已创建" in body and status2 == 200 and "【技能】" in body2 and status3 == 200,
              "HTTP API 技能（建/套用/删）",
              (json.loads(body2).get("prompt", "")[:60].replace("\n", " ") if status2 == 200 else body2[:60]))
    finally:
        proc.terminate()
        try:
            proc.wait(timeout=10)
        except Exception:
            proc.kill()


def test_cli():
    def run(args):
        p = subprocess.run([EXE, "--cli"] + args, capture_output=True, timeout=180, cwd=ROOT)
        out = (p.stdout or b"").decode("utf-8", "replace") + (p.stderr or b"").decode("utf-8", "replace")
        return p.returncode, out

    code, out = run(["help"])
    check(code == 0 and "dcl-parse" in out, "CLI help",
          out.strip().replace("\n", " | ")[:220])

    code, out = run(["tools"])
    check(code == 0 and "ide_" in out, "CLI tools（工具清单）",
          str(len([l for l in out.splitlines() if "ide_" in l])) + " 行工具，首行: "
          + (out.strip().splitlines() or [""])[0][:80])

    probe = os.path.join(ROOT, "APP", "Free_CMDX.lsp")
    code, out = run(["check", probe])
    check(code == 0, "CLI check（真实工程文件）",
          out.strip().replace("\n", " | ")[:220])

    code, out = run(["outline", probe])
    check(code == 0 and len(out.strip()) > 0, "CLI outline",
          str(len(out.splitlines())) + " 行；首行: " + (out.strip().splitlines() or [""])[0][:80])

    code, out = run(["eval", "(+ 1 2)"])
    check(code == 0 and "3" in out, "CLI eval", out.strip().replace("\n", " | ")[:120])

    circles = os.path.join(ROOT, "APP", "Free_Circles.lsp")
    code, out = run(["dcl-extract", circles])
    check(code == 0, "CLI dcl-extract（lsp 内嵌 DCL）", out.strip().replace("\n", " | ")[:200])

    code, out = run(["call", "ide_ping", "--json", "{}"])
    check("FreePress" in out, "CLI call ide_ping", out.strip().replace("\n", " | ")[:200])


if __name__ == "__main__":
    if not os.path.exists(EXE):
        print("找不到 exe: " + EXE)
        sys.exit(2)
    test_lsp()
    test_mcp()
    test_api()
    test_cli()
    failed = [r for r in results if not r[0]]
    print("-" * 60)
    print("HANDSHAKE: " + ("ALL PASSED" if not failed else str(len(failed)) + " FAILED"))
    sys.exit(0 if not failed else 1)
