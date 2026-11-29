"""Local ChatGPT-style web interface for `ai` (run it with `ai --web`).

Standard library only. The server listens on 127.0.0.1, so it is reachable from this
computer only, and it keeps your OpenRouter API key on the server side: the browser
never sees it. Conversations are stored in ~/.config/ai-tool/web-state.json.
"""
from __future__ import annotations

import json
import os
import threading
import time
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlparse

import ai

INDEX = Path(__file__).resolve().parent / "web" / "index.html"
DEFAULT_WEB_SYSTEM = (
    "You are a helpful assistant. Be clear and concise. Format answers with Markdown "
    "(lists, code blocks, tables) when it helps."
)
MAX_BODY = 25 * 1024 * 1024  # saved chats can get large
MAX_MESSAGES = 1000
MODELS_TTL = 600  # seconds to cache the free-model list

# Same idea as ai.HINTS, but worded for the browser UI.
WEB_HINTS = {
    401: "Your API key is missing or invalid. Open Settings and paste a valid OpenRouter key.",
    402: "Not enough credits for this model. Pick a free model from the model menu.",
    403: "Request blocked: the key may be disabled or over its spend limit.",
    404: ("Model not found, or no provider can serve it. Pick another from the model menu. "
          f"If the message mentions a 'data policy', allow free models at {ai.PRIVACY_URL}."),
    429: "Rate limited. Free models have per-minute and daily caps; wait a bit and try again.",
}


class App:
    """Settings and state shared by every request."""

    def __init__(self, base_url: str, model: str, system: str):
        self.base_url = base_url.rstrip("/")
        self.model = model
        self.system = system
        self._models = None  # (timestamp, list)
        self._lock = threading.Lock()

    def key(self) -> str | None:
        return os.environ.get("OPENROUTER_API_KEY") or ai.load_config().get("api_key") or None

    def key_source(self) -> str | None:
        if os.environ.get("OPENROUTER_API_KEY"):
            return "env"
        return "saved" if ai.load_config().get("api_key") else None

    @property
    def state_path(self) -> Path:
        return ai.config_dir() / "web-state.json"

    def read_state(self) -> dict:
        try:
            data = json.loads(self.state_path.read_text(encoding="utf-8"))
            return data if isinstance(data, dict) else {}
        except (OSError, ValueError):
            return {}

    def write_state(self, state: dict) -> None:
        path = self.state_path
        path.parent.mkdir(parents=True, exist_ok=True)
        tmp = path.with_suffix(".tmp")
        fd = os.open(str(tmp), os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
        with os.fdopen(fd, "w", encoding="utf-8") as fh:
            json.dump(state, fh, ensure_ascii=False)
        os.replace(str(tmp), str(path))  # atomic: a crash can't leave half a file

    def free_models(self) -> list:
        with self._lock:
            if self._models and time.time() - self._models[0] < MODELS_TTL:
                return self._models[1]
        models = [{"id": m["id"], "name": m.get("name") or m["id"],
                   "context_length": m.get("context_length")}
                  for m in ai.list_free_models(self.base_url, self.key())]
        with self._lock:
            self._models = (time.time(), models)
        return models


class Handler(BaseHTTPRequestHandler):
    server_version = "ai-web"

    def log_message(self, fmt, *args):  # keep the terminal quiet
        pass

    # ---- plumbing -----------------------------------------------------------

    @property
    def app(self) -> App:
        return self.server.app

    def _json(self, status: int, payload) -> None:
        data = json.dumps(payload).encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "application/json; charset=utf-8")
        self.send_header("Content-Length", str(len(data)))
        self.send_header("Cache-Control", "no-store")
        self.end_headers()
        self.wfile.write(data)

    def _guard(self) -> bool:
        """Refuse requests that didn't come from our own page (DNS-rebinding / CSRF defence)."""
        port = self.server.server_address[1]
        hosts = {f"127.0.0.1:{port}", f"localhost:{port}"}
        origin = self.headers.get("Origin")
        if self.headers.get("Host", "") not in hosts or (
                origin and origin not in {f"http://{h}" for h in hosts}):
            self._json(403, {"error": "forbidden"})
            return False
        return True

    def _read_json(self, limit: int = MAX_BODY):
        if not (self.headers.get("Content-Type") or "").startswith("application/json"):
            self._json(415, {"error": "expected application/json"})
            return None
        try:
            length = int(self.headers.get("Content-Length", ""))
        except ValueError:
            self._json(411, {"error": "length required"})
            return None
        if length > limit:
            self._json(413, {"error": "too large"})
            return None
        try:
            data = json.loads(self.rfile.read(length).decode("utf-8"))
        except (ValueError, UnicodeDecodeError):
            self._json(400, {"error": "invalid JSON"})
            return None
        if not isinstance(data, dict):
            self._json(400, {"error": "expected a JSON object"})
            return None
        return data

    # ---- routes -------------------------------------------------------------

    def do_GET(self):
        if not self._guard():
            return
        path = urlparse(self.path).path
        if path in ("/", "/index.html"):
            try:
                page = INDEX.read_bytes()
            except OSError:
                return self._json(500, {"error": f"missing {INDEX}"})
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(page)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(page)
        elif path == "/api/config":
            self._json(200, {"version": ai.__version__, "model": self.app.model,
                             "system": self.app.system, "has_key": bool(self.app.key()),
                             "key_source": self.app.key_source(), "default_model": ai.DEFAULT_MODEL})
        elif path == "/api/models":
            try:
                self._json(200, {"models": self.app.free_models()})
            except ai.APIError as exc:
                self._json(200, {"models": [], "error": str(exc)})
        elif path == "/api/state":
            self._json(200, self.app.read_state())
        else:
            self._json(404, {"error": "not found"})

    def do_PUT(self):
        self.do_POST()

    def do_POST(self):
        if not self._guard():
            return
        path = urlparse(self.path).path
        if path == "/api/chat":
            payload = self._read_json(limit=MAX_BODY)
            if payload is not None:
                self._chat(payload)
        elif path == "/api/state":
            state = self._read_json()
            if state is not None:
                try:
                    self.app.write_state(state)
                except OSError as exc:
                    return self._json(500, {"error": str(exc)})
                self._json(200, {"ok": True})
        elif path == "/api/key":
            payload = self._read_json(limit=10_000)
            if payload is not None:
                self._set_key(payload.get("key"))
        else:
            self._json(404, {"error": "not found"})

    def _set_key(self, key) -> None:
        if not isinstance(key, str):
            return self._json(400, {"error": "key must be a string"})
        key = key.strip()
        if key and (len(key) < 10 or len(key) > 300 or any(c.isspace() for c in key)):
            return self._json(400, {"error": "That doesn't look like an API key."})
        cfg = ai.load_config()
        if key:
            cfg["api_key"] = key
        else:
            cfg.pop("api_key", None)  # an empty key removes the saved one
        ai.save_config(cfg)
        self._json(200, {"ok": True, "has_key": bool(self.app.key()),
                         "key_source": self.app.key_source()})

    def _chat(self, payload: dict) -> None:
        messages = payload.get("messages")
        valid = (isinstance(messages, list) and 0 < len(messages) <= MAX_MESSAGES
                 and all(isinstance(m, dict) and m.get("role") in ("user", "assistant")
                         and isinstance(m.get("content"), str) for m in messages))
        if not valid:
            return self._json(400, {"error": "messages must be a non-empty list of "
                                             "{role: user|assistant, content: string}"})
        model = payload.get("model") if isinstance(payload.get("model"), str) else None
        system = payload.get("system") if isinstance(payload.get("system"), str) else None
        temperature = payload.get("temperature")
        if not isinstance(temperature, (int, float)) or isinstance(temperature, bool):
            temperature = None
        effort = payload.get("effort") if payload.get("effort") in ("low", "medium", "high") else None
        body = ai.build_body(model or self.app.model, messages,
                             system if system is not None else self.app.system,
                             temperature, None, effort)

        self.send_response(200)
        self.send_header("Content-Type", "application/x-ndjson; charset=utf-8")
        self.send_header("Cache-Control", "no-store")
        self.end_headers()

        def emit(event: dict) -> None:
            self.wfile.write((json.dumps(event) + "\n").encode("utf-8"))
            self.wfile.flush()

        def on_retry(err, delay, attempt, total):
            what = "Rate limited" if err.status == 429 else "Temporary error"
            emit({"type": "status", "text": f"{what}, retrying in {delay:.0f}s ({attempt}/{total})..."})

        try:
            key = self.app.key()
            if not key:
                raise ai.APIError("No API key set.", 401)
            produced = False
            with ai.open_stream(f"{self.app.base_url}/chat/completions", ai.request_headers(key),
                                body, on_retry=on_retry) as resp:
                for kind, value in ai.iter_events(resp):
                    if kind == "usage":
                        emit({"type": "usage", "usage": value})
                    else:
                        produced = produced or kind == "content"
                        emit({"type": kind, "text": value})
            if not produced:
                raise ai.APIError("The model returned no answer (it may have spent its whole "
                                  "token budget thinking). Try again.")
            emit({"type": "done"})
        except ai.APIError as exc:
            try:
                emit({"type": "error", "message": str(exc), "status": exc.status,
                      "hint": WEB_HINTS.get(exc.status)})
            except OSError:
                pass
        except OSError:  # browser closed the tab or pressed Stop: just stop streaming
            pass


class WebServer(ThreadingHTTPServer):
    daemon_threads = True
    allow_reuse_address = True

    def __init__(self, address, app: App):
        super().__init__(address, Handler)
        self.app = app


def make_server(app: App, port: int = 8765, tries: int = 20) -> WebServer:
    """Bind 127.0.0.1:port, or the next free port above it."""
    last = None
    for candidate in range(port, port + tries) if port else [0]:
        try:
            return WebServer(("127.0.0.1", candidate), app)
        except OSError as exc:
            last = exc
    raise last  # type: ignore[misc]


def run(base_url: str, model: str, system: str | None, port: int = 8765, open_browser: bool = True) -> int:
    app = App(base_url, model, system or DEFAULT_WEB_SYSTEM)
    try:
        server = make_server(app, port)
    except OSError as exc:
        print(f"error: could not start the web server: {exc}", flush=True)
        return 1
    url = f"http://127.0.0.1:{server.server_address[1]}/"
    print(f"AI Chat is running at {url}", flush=True)
    print("Press Ctrl-C to stop.", flush=True)
    if not app.key():
        print("(No API key yet. The page will ask you for one.)", flush=True)
    if open_browser:
        threading.Timer(0.5, webbrowser.open, args=(url,)).start()
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        print("\nStopped.", flush=True)
    finally:
        server.server_close()
    return 0
