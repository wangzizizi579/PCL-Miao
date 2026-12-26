#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
PCL Miao 发布后台（单文件、零第三方依赖，兼容 Python 3.8+）

对外接口
  GET  /config.json          启动器读取的配置（公告 + 更新），禁止缓存
  GET  /download/<文件名>     安装包下载，支持 Range
  GET  /admin                发布后台网页（HTTP Basic 认证）
  GET  /admin/api/state      当前状态 JSON
  POST /admin/api/notices    保存公告列表      body: [{Id,Title,Content,Priority}]
  POST /admin/api/updates    保存更新槽位      body: {"updates": {Release:{...},Snapshot:{...},Debug:{...}}}
  POST /admin/api/settings   保存公共地址      body: {"publicBase":"...","panelTitle":"..."}
  PUT  /admin/api/upload?name=文件名          上传安装包，自动算 SHA-256 与大小
  POST /admin/api/publish    生成并落地 config.json
  GET  /healthz              健康检查

数据目录
  <data-dir>/state.json   后台状态（唯一真源）
  <data-dir>/config.json  对外发布的配置（由 publish 生成）
  <data-dir>/files/       安装包

运行
  PCL_PANEL_PASSWORD=改成你的密码 python3 panel.py --data-dir /opt/pcl-panel/data --port 8765
"""

import argparse
import base64
import binascii
import hashlib
import hmac
import json
import os
import re
import socket
import sys
import threading
from email.utils import formatdate
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import unquote, urlparse

BUILD_TYPES = ("Release", "Snapshot", "Debug")
MAX_UPLOAD_BYTES = 512 * 1024 * 1024
NAME_RE = re.compile(r"^[^\x00-\x1f\x7f/\\]{1,180}$")
SETTING_KEYS = ("publicBase", "panelTitle")

DEFAULT_STATE = {
    "settings": {
        "publicBase": "http://127.0.0.1:8765/",
        "panelTitle": "PCL Miao 发布后台",
    },
    "notices": [],
    "updates": {t: {} for t in BUILD_TYPES},
}

LOCK = threading.Lock()


# ---------------------------------------------------------------- 数据层


def load_state(data_dir):
    path = os.path.join(data_dir, "state.json")
    if not os.path.exists(path):
        return json.loads(json.dumps(DEFAULT_STATE))
    with open(path, "r", encoding="utf-8") as fp:
        raw = json.load(fp)
    state = json.loads(json.dumps(DEFAULT_STATE))
    if isinstance(raw.get("settings"), dict):
        state["settings"].update(raw["settings"])
    if isinstance(raw.get("notices"), list):
        state["notices"] = raw["notices"]
    if isinstance(raw.get("updates"), dict):
        for t in BUILD_TYPES:
            if isinstance(raw["updates"].get(t), dict):
                state["updates"][t] = raw["updates"][t]
    return state


def save_state(data_dir, state):
    path = os.path.join(data_dir, "state.json")
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fp:
        json.dump(state, fp, ensure_ascii=False, indent=2)
    os.replace(tmp, path)


def build_public_config(state):
    """后台状态 -> 启动器读取的 config.json（与 ModServer.vb 的解析字段一致）。"""
    notices = []
    for item in state.get("notices", []):
        if not isinstance(item, dict):
            continue
        notice = {
            "Id": str(item.get("Id", "")).strip(),
            "Title": str(item.get("Title", "")).strip(),
            "Content": str(item.get("Content", "")),
            "Priority": str(item.get("Priority", "normal")).strip() or "normal",
        }
        if notice["Id"] and notice["Title"]:
            notices.append(notice)

    updates = {}
    for t in BUILD_TYPES:
        entry = state.get("updates", {}).get(t) or {}
        if not isinstance(entry, dict):
            continue
        try:
            version = int(entry.get("VersionCode") or 0)
        except (TypeError, ValueError):
            version = 0
        url = str(entry.get("Url", "")).strip()
        if version <= 0 or not url:
            continue
        clean = {
            "VersionCode": version,
            "VersionName": str(entry.get("VersionName", "")).strip() or str(version),
            "FileName": os.path.basename(str(entry.get("FileName", "")).strip()),
            "Url": url,
            "Changelog": str(entry.get("Changelog", "")),
            "Mandatory": bool(entry.get("Mandatory", False)),
        }
        sha = str(entry.get("Sha256", "")).strip().lower()
        if sha:
            clean["Sha256"] = sha
        try:
            size = int(entry.get("Size") or 0)
        except (TypeError, ValueError):
            size = 0
        if size > 0:
            clean["Size"] = size
        updates[t] = clean

    return {"Notice": notices, "Update": updates}


def write_config(data_dir, state):
    config = build_public_config(state)
    path = os.path.join(data_dir, "config.json")
    tmp = path + ".tmp"
    with open(tmp, "w", encoding="utf-8") as fp:
        json.dump(config, fp, ensure_ascii=False, indent=2)
    os.replace(tmp, path)
    return config


def file_meta(path):
    sha = hashlib.sha256()
    size = 0
    with open(path, "rb") as fp:
        while True:
            chunk = fp.read(1024 * 1024)
            if not chunk:
                break
            size += len(chunk)
            sha.update(chunk)
    return sha.hexdigest(), size


def normalize_base(url):
    url = url.strip()
    if not url:
        return ""
    if not url.endswith("/"):
        url += "/"
    return url


# ---------------------------------------------------------------- HTTP 层


class Handler(BaseHTTPRequestHandler):
    server_version = "PCLMiaoPanel/1.0"
    protocol_version = "HTTP/1.1"

    def setup(self):
        super().setup()
        try:
            self.connection.setsockopt(socket.IPPROTO_TCP, socket.TCP_NODELAY, 1)
        except OSError:
            pass

    def data_dir(self):
        return self.server.data_dir

    def public_base(self):
        with LOCK:
            state = load_state(self.data_dir())
        return normalize_base(str(state["settings"].get("publicBase", "")))

    def send_json(self, payload, code=200, headers=None):
        body = json.dumps(payload, ensure_ascii=False).encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        for key, value in (headers or {}).items():
            self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def send_text(self, text, code=200, content_type="text/plain; charset=utf-8", headers=None):
        body = text.encode("utf-8")
        self.send_response(code)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(body)))
        for key, value in (headers or {}).items():
            self.send_header(key, value)
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def read_json_body(self, limit=4 * 1024 * 1024):
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except (TypeError, ValueError):
            return None
        if length <= 0 or length > limit:
            return None
        raw = self.rfile.read(length)
        try:
            return json.loads(raw.decode("utf-8"))
        except (UnicodeDecodeError, json.JSONDecodeError):
            return None

    def check_auth(self):
        header = self.headers.get("Authorization") or ""
        if not header.startswith("Basic "):
            return False
        try:
            decoded = base64.b64decode(header[6:].strip()).decode("utf-8")
        except (binascii.Error, UnicodeDecodeError, ValueError):
            return False
        user, _, password = decoded.partition(":")
        return (hmac.compare_digest(user, self.server.username)
                and hmac.compare_digest(password, self.server.password))

    def deny(self):
        self.send_response(401)
        self.send_header("WWW-Authenticate", 'Basic realm="PCL Miao Panel"')
        self.send_header("Content-Type", "text/plain; charset=utf-8")
        self.send_header("Content-Length", "0")
        self.end_headers()

    # -- 路由

    def do_HEAD(self):
        self.do_GET()

    def do_GET(self):
        path = unquote(urlparse(self.path).path)
        if path == "/healthz":
            self.send_text("ok")
            return
        if path in ("/config.json", "/config"):
            self.handle_config()
            return
        if path.startswith("/download/"):
            self.handle_download(path[len("/download/"):])
            return
        if path in ("/", "/admin", "/admin/"):
            if not self.check_auth():
                self.deny()
                return
            try:
                with open(self.server.admin_html, "r", encoding="utf-8") as fp:
                    page = fp.read()
            except OSError as exc:
                self.send_text("管理页缺失：%s" % exc, code=500)
                return
            self.send_text(page, content_type="text/html; charset=utf-8",
                           headers={"Cache-Control": "no-store"})
            return
        if path == "/admin/api/state":
            if not self.check_auth():
                self.deny()
                return
            with LOCK:
                state = load_state(self.data_dir())
                state["settings"]["publicBase"] = normalize_base(
                    str(state["settings"].get("publicBase", "")))
                self.send_json(state)
            return
        self.send_text("404 Not Found", code=404)

    def do_POST(self):
        path = unquote(urlparse(self.path).path)
        if not self.check_auth():
            self.deny()
            return
        body = self.read_json_body()
        if body is None:
            self.send_json({"ok": False, "error": "请求体不是合法 JSON"}, code=400)
            return
        try:
            if path == "/admin/api/notices":
                items = body if isinstance(body, list) else body.get("notices")
                if not isinstance(items, list):
                    self.send_json({"ok": False, "error": "notices 必须是数组"}, code=400)
                    return
                with LOCK:
                    state = load_state(self.data_dir())
                    state["notices"] = items
                    save_state(self.data_dir(), state)
                self.send_json({"ok": True})
                return

            if path == "/admin/api/updates":
                updates = body.get("updates") if isinstance(body, dict) else None
                if not isinstance(updates, dict):
                    self.send_json({"ok": False, "error": "updates 必须是对象"}, code=400)
                    return
                with LOCK:
                    state = load_state(self.data_dir())
                    for t in BUILD_TYPES:
                        if isinstance(updates.get(t), dict):
                            state["updates"][t] = updates[t]
                    save_state(self.data_dir(), state)
                self.send_json({"ok": True})
                return

            if path == "/admin/api/settings":
                if not isinstance(body, dict):
                    self.send_json({"ok": False, "error": "settings 必须是对象"}, code=400)
                    return
                with LOCK:
                    state = load_state(self.data_dir())
                    for key in SETTING_KEYS:
                        if key in body:
                            state["settings"][key] = str(body[key])
                    if "publicBase" in body:
                        state["settings"]["publicBase"] = normalize_base(
                            str(body["publicBase"]))
                    save_state(self.data_dir(), state)
                self.send_json({"ok": True})
                return

            if path == "/admin/api/publish":
                with LOCK:
                    state = load_state(self.data_dir())
                    config = write_config(self.data_dir(), state)
                self.send_json({"ok": True, "config": config})
                return
        except Exception as exc:  # noqa: BLE001
            self.send_json({"ok": False, "error": "%s: %s" % (type(exc).__name__, exc)}, code=500)
            return
        self.send_text("404 Not Found", code=404)

    def do_PUT(self):
        parsed = urlparse(self.path)
        path = unquote(parsed.path)
        if not self.check_auth():
            self.deny()
            return
        if path != "/admin/api/upload":
            self.send_text("404 Not Found", code=404)
            return
        name = ""
        for part in parsed.query.split("&"):
            key, _, value = part.partition("=")
            if key == "name":
                name = unquote(value)
        name = os.path.basename(name)
        if not NAME_RE.match(name):
            self.send_json({"ok": False, "error": "文件名不合法"}, code=400)
            return
        try:
            length = int(self.headers.get("Content-Length") or 0)
        except (TypeError, ValueError):
            length = 0
        if length <= 0 or length > MAX_UPLOAD_BYTES:
            self.send_json({"ok": False, "error": "文件为空或超过 %d 字节上限" % MAX_UPLOAD_BYTES},
                           code=400)
            return
        files_dir = os.path.join(self.data_dir(), "files")
        os.makedirs(files_dir, exist_ok=True)
        target = os.path.join(files_dir, name)
        tmp = target + ".part"
        written = 0
        try:
            with open(tmp, "wb") as fp:
                while written < length:
                    chunk = self.rfile.read(min(1024 * 1024, length - written))
                    if not chunk:
                        break
                    fp.write(chunk)
                    written += len(chunk)
            if written != length:
                raise RuntimeError("上传中断（收到 %d / %d 字节）" % (written, length))
            os.replace(tmp, target)
            sha, size = file_meta(target)
        except Exception as exc:  # noqa: BLE001
            if os.path.exists(tmp):
                try:
                    os.remove(tmp)
                except OSError:
                    pass
            self.send_json({"ok": False, "error": "上传失败：%s" % exc}, code=500)
            return
        base = self.public_base()
        self.send_json({
            "ok": True,
            "FileName": name,
            "Url": (base + "download/" + name) if base else "",
            "Sha256": sha,
            "Size": size,
        })

    # -- 具体处理

    def handle_config(self):
        with LOCK:
            state = load_state(self.data_dir())
        config = build_public_config(state)
        body = json.dumps(config, ensure_ascii=False, indent=2).encode("utf-8")
        self.send_response(200)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store, no-cache, must-revalidate")
        self.send_header("Access-Control-Allow-Origin", "*")
        self.end_headers()
        if self.command != "HEAD":
            self.wfile.write(body)

    def handle_download(self, raw_name):
        name = os.path.basename(raw_name)
        if not NAME_RE.match(name):
            self.send_text("404 Not Found", code=404)
            return
        path = os.path.join(self.data_dir(), "files", name)
        if not os.path.isfile(path):
            self.send_text("404 Not Found", code=404)
            return
        size = os.path.getsize(path)
        # 这里有意忽略 Range，一律回 200 全量，也不发 Accept-Ranges。
        # 原因：PCL 默认开 64 个分片（ToolDownloadThread=63），在窄带宽服务器上
        # 每个分片只分到几 KB/s，会被 ModNet.vb:1017 的"速度过慢"判定逐个掐断。
        # 而当非首线程的 Range 请求拿回 ContentLength >= 文件大小 的 200 响应时，
        # PCL 判定该源不支持分段（ModNet.vb:950），降级为单线程下载；
        # 单线程不参与速度判定（ModNet.vb:1018），只按 15s 无数据超时，稳定得多。
        self.send_response(200)
        self.send_header("Content-Type", "application/octet-stream")
        self.send_header("Content-Length", str(size))
        self.send_header("Content-Disposition", 'attachment; filename="%s"' % name)
        self.send_header("Last-Modified", formatdate(os.path.getmtime(path), usegmt=True))
        self.send_header("Cache-Control", "public, max-age=31536000, immutable")
        self.end_headers()
        if self.command == "HEAD":
            return
        try:
            with open(path, "rb") as fp:
                remaining = size
                while remaining > 0:
                    chunk = fp.read(min(256 * 1024, remaining))
                    if not chunk:
                        break
                    self.wfile.write(chunk)
                    remaining -= len(chunk)
        except (BrokenPipeError, ConnectionResetError):
            pass

    def log_message(self, fmt, *args):
        sys.stderr.write("%s - %s\n" % (self.address_string(), fmt % args))


class PanelServer(ThreadingHTTPServer):
    """请求队列要放得下 PCL 的并发分片：ToolDownloadThread 默认 63，即 64 个连接同时打进来。"""

    daemon_threads = True
    allow_reuse_address = True
    request_queue_size = 512


def main(argv=None):
    parser = argparse.ArgumentParser(description="PCL Miao 发布后台")
    parser.add_argument("--data-dir", default=os.environ.get("PCL_PANEL_DATA", "./data"),
                        help="数据目录（state.json / config.json / files）")
    parser.add_argument("--port", type=int, default=int(os.environ.get("PCL_PANEL_PORT", "8765")))
    parser.add_argument("--bind", default=os.environ.get("PCL_PANEL_BIND", "0.0.0.0"))
    parser.add_argument("--username", default=os.environ.get("PCL_PANEL_USERNAME", "admin"))
    parser.add_argument("--password", default=os.environ.get("PCL_PANEL_PASSWORD", ""))
    parser.add_argument("--admin-html", default=os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                            "admin.html"))
    args = parser.parse_args(argv)

    if not args.password:
        sys.stderr.write("缺少后台密码：设置环境变量 PCL_PANEL_PASSWORD 或传 --password。\n")
        return 2

    os.makedirs(args.data_dir, exist_ok=True)
    os.makedirs(os.path.join(args.data_dir, "files"), exist_ok=True)
    if not os.path.isabs(args.data_dir):
        args.data_dir = os.path.abspath(args.data_dir)
    if not os.path.isfile(args.admin_html):
        sys.stderr.write("找不到管理页文件：%s\n" % args.admin_html)
        return 2

    httpd = PanelServer((args.bind, args.port), Handler)
    httpd.data_dir = args.data_dir
    httpd.username = args.username
    httpd.password = args.password
    httpd.admin_html = args.admin_html
    sys.stderr.write("PCL Miao 发布后台已启动：http://%s:%d/admin  （数据目录 %s）\n"
                     % (args.bind, args.port, args.data_dir))
    try:
        httpd.serve_forever()
    except KeyboardInterrupt:
        sys.stderr.write("已停止。\n")
    finally:
        httpd.server_close()
    return 0


if __name__ == "__main__":
    sys.exit(main())
