#!/usr/bin/env python3
"""Open-game listing for MegaBonk MP. Bind only to localhost; nginx publishes it."""
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import time
from pathlib import Path
from threading import Lock

ROOT = Path("/megabonk")
STORE = ROOT / "data" / "servers.json"
TTL = 25
MAX_SERVERS = 100
servers = {}
hits = {}
directory_lock = Lock()


def is_lobby(value):
    return 0 < value < 1 << 64 and (value >> 56) != 0 and ((value >> 52) & 15) == 8 and (value & (1 << 50)) != 0 and (value & 0xFFFFFFFF) != 0


def clean_host(value):
    try:
        host = int(value)
    except (TypeError, ValueError, OverflowError):
        return ""
    if host >> 32 != 0x01100001 or (host & 0xFFFFFFFF) == 0:
        return ""
    return str(host)


def public(row):
    return {
        "lobby": row["lobby"], "name": row["name"], "players": row["players"], "max": row["max"],
        "version": row["version"], "build": row["build"], "phase": row["phase"],
        "host": row.get("host") or "", "ping": int(row.get("ping") or 0),
    }


def clean_name(value):
    text = "".join(ch for ch in str(value) if ch.isprintable() and ch not in "\r\n\t")
    return text[:32].strip()


def load():
    if not STORE.exists():
        return
    try:
        saved = json.loads(STORE.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError):
        return
    now = time.time()
    for row in saved if isinstance(saved, list) else []:
        if isinstance(row, dict) and now - float(row.get("seen", 0)) < TTL:
            servers[str(row.get("lobby"))] = row


def save():
    STORE.parent.mkdir(parents=True, exist_ok=True)
    temporary = STORE.with_suffix(".tmp")
    temporary.write_text(json.dumps(list(servers.values()), separators=(",", ":")), encoding="utf-8")
    temporary.replace(STORE)


def prune(now):
    stale = [key for key, row in servers.items() if now - float(row.get("seen", 0)) >= TTL]
    for key in stale:
        servers.pop(key, None)
    old = [ip for ip, (when, _) in hits.items() if now - when > 10]
    for ip in old:
        hits.pop(ip, None)
    return bool(stale)


def allowed(ip, now):
    when, count = hits.get(ip, (now, 0))
    if now - when > 10:
        when, count = now, 0
    if count >= 30:
        hits[ip] = (when, count)
        return False
    hits[ip] = (when, count + 1)
    return True


class Handler(BaseHTTPRequestHandler):
    server_version = "MegaBonkList/1.0"
    protocol_version = "HTTP/1.1"

    def do_GET(self):
        path = self.path.split("?", 1)[0]
        if path in ("/megabonk", "/megabonk/"):
            page = ROOT / "browser.html"
            if not page.is_file():
                self.reply(404, {"error": "not found"})
                return
            raw = page.read_bytes()
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(raw)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(raw)
            return
        if path == "/megabonk/ping":
            self.reply(200, {"ok": True})
            return
        if path == "/megabonk/version":
            self.send_file(ROOT / "version.json", "application/json; charset=utf-8")
            return
        if path == "/megabonk/MegaBonkMP.dll":
            self.send_file(ROOT / "MegaBonkMP.dll", "application/octet-stream")
            return
        if path != "/megabonk/list":
            self.reply(404, {"error": "not found"})
            return
        with directory_lock:
            if prune(time.time()):
                save()
            rows = [public(row) for row in servers.values()]
        rows.sort(key=lambda row: (row["phase"] != "lobby", row["ping"] or 99999, row["name"]))
        self.reply(200, {"servers": rows})

    def do_POST(self):
        path = self.path.split("?", 1)[0]
        try:
            length = int(self.headers.get("Content-Length", "0") or 0)
        except ValueError:
            length = 0
        if length <= 0 or length > 2048:
            self.close_connection = True
            self.reply(400, {"error": "bad body"})
            return
        try:
            body = json.loads(self.rfile.read(length))
            if not isinstance(body, dict):
                raise ValueError()
        except (ValueError, RecursionError):
            self.reply(400, {"error": "bad json"})
            return
        ip = (self.headers.get("X-Real-IP") or self.client_address[0]).split(",")[0].strip()
        now = time.time()
        with directory_lock:
            prune(now)
            accepted = allowed(ip, now)
        if not accepted:
            self.reply(429, {"error": "slow down"})
            return
        try:
            lobby = int(body.get("lobby", "0"))
        except (TypeError, ValueError, OverflowError):
            self.reply(400, {"error": "bad lobby"})
            return
        if not is_lobby(lobby):
            self.reply(400, {"error": "bad lobby"})
            return
        key = str(lobby)
        if path == "/megabonk/leave":
            with directory_lock:
                if servers.pop(key, None) is not None:
                    save()
            self.reply(200, {"ok": True})
            return
        if path != "/megabonk/announce":
            self.reply(404, {"error": "not found"})
            return
        name = clean_name(body.get("name", ""))
        version = str(body.get("version", ""))
        phase = body.get("phase")
        try:
            players = int(body.get("players", 0))
            build = int(body.get("build", 0))
        except (TypeError, ValueError, OverflowError):
            self.reply(400, {"error": "bad numbers"})
            return
        if not name or players not in range(1, 5) or build <= 0 or phase not in ("lobby", "run"):
            self.reply(400, {"error": "bad game"})
            return
        if len(version) > 16 or not version.replace(".", "").isdigit():
            self.reply(400, {"error": "bad version"})
            return
        try:
            ping = int(body.get("ping", 0) or 0)
        except (TypeError, ValueError, OverflowError):
            ping = 0
        row = {
            "lobby": key, "name": name, "players": players, "max": 4,
            "version": version, "build": build, "phase": phase,
            "host": clean_host(body.get("host", "")), "ping": max(0, min(ping, 9999)),
            "seen": now,
        }
        # The HTTP server handles requests on separate threads. Serialize
        # capacity checks, mutations and the shared temporary file, not I/O to clients.
        with directory_lock:
            full = key not in servers and len(servers) >= MAX_SERVERS
            if not full:
                servers[key] = row
                save()
        if full:
            self.reply(503, {"error": "list full"})
            return
        self.reply(200, {"ok": True})

    def reply(self, status, payload):
        raw = json.dumps(payload, separators=(",", ":")).encode("utf-8")
        self.send_raw(status, "application/json; charset=utf-8", raw)

    def send_file(self, path, content_type):
        if not path.is_file():
            self.reply(404, {"error": "not found"})
            return
        self.send_raw(200, content_type, path.read_bytes())

    def send_raw(self, status, content_type, raw):
        self.send_response(status)
        self.send_header("Content-Type", content_type)
        self.send_header("Content-Length", str(len(raw)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(raw)

    def log_message(self, fmt, *args):
        return


if __name__ == "__main__":
    load()
    ThreadingHTTPServer(("127.0.0.1", 8024), Handler).serve_forever()
