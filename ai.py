#!/usr/bin/env python3
"""ai - a small terminal AI assistant that uses OpenRouter's free models.

Pure Python 3.8+ standard library: nothing to pip install, runs on a stock Mac.

    ai --web                ChatGPT-style interface in your browser
    ai                      interactive chat in the terminal
    ai "why is the sky blue"   one-shot answer
    cat bug.log | ai "what went wrong?"
    ai -f main.py "review this"
    ai --setup              save your API key
    ai --list-free          list the free models on OpenRouter
"""
from __future__ import annotations

import argparse
import getpass
import json
import os
import shlex
import shutil
import socket
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import datetime
from pathlib import Path

try:  # line editing + history for the interactive prompt
    import readline
except ImportError:  # pragma: no cover
    readline = None

__version__ = "1.0.0"

DEFAULT_MODEL = "nvidia/nemotron-3-ultra-550b-a55b:free"
DEFAULT_BASE_URL = "https://openrouter.ai/api/v1"
DEFAULT_SYSTEM = (
    "You are a helpful assistant running in a terminal. Be clear and concise. "
    "Use plain text with light markdown; avoid wide tables."
)
KEYS_URL = "https://openrouter.ai/settings/keys"
PRIVACY_URL = "https://openrouter.ai/settings/privacy"

MAX_FILE_BYTES = 200_000
MAX_RETRIES = 3
RETRY_STATUSES = {429, 502, 503, 504}
RETRY_BASE_DELAY = float(os.environ.get("AI_RETRY_DELAY", "1.0"))
USER_AGENT = f"ai-tool/{__version__}"

HINTS = {
    401: f"Your API key is missing or invalid. Run `ai --setup` (keys: {KEYS_URL}).",
    402: "Not enough credits for this model. Use a free one: `ai --list-free`.",
    403: "Request blocked: the key may be disabled or over its spend limit.",
    404: (
        "Model not found, or no provider can serve it. See `ai --list-free` and pass "
        f"one with --model. If the message mentions a 'data policy', allow free models "
        f"at {PRIVACY_URL}."
    ),
    429: "Rate limited. Free models have per-minute and daily caps; wait a bit and retry.",
}

# ---------------------------------------------------------------- terminal ---

COLOR_OUT = COLOR_ERR = False


def init_color(disabled: bool) -> None:
    global COLOR_OUT, COLOR_ERR
    off = disabled or "NO_COLOR" in os.environ or os.environ.get("TERM") == "dumb"
    COLOR_OUT = not off and sys.stdout.isatty()
    COLOR_ERR = not off and sys.stderr.isatty()


def paint(code: str, text: str, err: bool = False) -> str:
    on = COLOR_ERR if err else COLOR_OUT
    return f"\033[{code}m{text}\033[0m" if on else text


def eprint(*parts: str) -> None:
    print(*parts, file=sys.stderr, flush=True)


class Status:
    """A transient one-line status ("thinking...") on stderr, only on a real terminal."""

    def __init__(self) -> None:
        self.enabled = sys.stderr.isatty() and os.environ.get("TERM") != "dumb"
        self.active = False

    def show(self, text: str) -> None:
        if self.enabled:
            sys.stderr.write("\r\033[K" + paint("2", text, err=True))
            sys.stderr.flush()
            self.active = True

    def clear(self) -> None:
        if self.active:
            sys.stderr.write("\r\033[K")
            sys.stderr.flush()
            self.active = False


# ------------------------------------------------------------------ config ---


def config_dir() -> Path:
    base = os.environ.get("XDG_CONFIG_HOME") or str(Path.home() / ".config")
    return Path(base) / "ai-tool"


def load_config() -> dict:
    try:
        data = json.loads((config_dir() / "config.json").read_text(encoding="utf-8"))
        return data if isinstance(data, dict) else {}
    except (OSError, ValueError):
        return {}


def save_config(cfg: dict) -> Path:
    directory = config_dir()
    directory.mkdir(parents=True, exist_ok=True)
    path = directory / "config.json"
    fd = os.open(str(path), os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    with os.fdopen(fd, "w", encoding="utf-8") as fh:
        json.dump(cfg, fh, indent=2)
    os.chmod(str(path), 0o600)  # tighten perms if the file already existed
    return path


# --------------------------------------------------------------------- API ---


class APIError(Exception):
    def __init__(self, message: str, status: int | None = None, retry_after: float | None = None):
        super().__init__(message)
        self.status = status
        self.retry_after = retry_after


def ssl_context() -> ssl.SSLContext:
    """Default trust store; fall back to certifi if the user has it (python.org builds)."""
    if not os.environ.get("SSL_CERT_FILE"):
        try:
            import certifi  # type: ignore

            return ssl.create_default_context(cafile=certifi.where())
        except Exception:
            pass
    return ssl.create_default_context()


def _http_error(exc: urllib.error.HTTPError) -> APIError:
    message = ""
    try:
        payload = json.loads(exc.read().decode("utf-8", "replace"))
        err = payload.get("error", payload) if isinstance(payload, dict) else payload
        message = err.get("message", "") if isinstance(err, dict) else str(err)
    except Exception:
        pass
    retry_after = None
    try:
        retry_after = float(exc.headers.get("Retry-After", ""))
    except (TypeError, ValueError):
        pass
    return APIError(message or str(exc.reason) or f"HTTP {exc.code}", exc.code, retry_after)


def _network_error(exc: BaseException) -> APIError:
    reason = getattr(exc, "reason", exc)
    if isinstance(reason, ssl.SSLCertVerificationError):
        return APIError(
            "TLS certificate verification failed. If you installed Python from python.org, "
            "run 'Install Certificates.command' in /Applications/Python 3.x/ "
            "(or: pip3 install certifi).",
            status=-1,  # not retryable
        )
    return APIError(f"Network error: {reason}")


def open_stream(url, headers, body, timeout=120.0, retries=MAX_RETRIES, on_retry=None):
    """POST `body` and return the open response, retrying transient failures."""
    data = json.dumps(body).encode("utf-8")
    for attempt in range(retries + 1):
        request = urllib.request.Request(url, data=data, headers=headers, method="POST")
        try:
            return urllib.request.urlopen(request, timeout=timeout, context=ssl_context())
        except urllib.error.HTTPError as exc:
            err = _http_error(exc)
        except urllib.error.URLError as exc:
            err = _network_error(exc)
        except (socket.timeout, TimeoutError, ConnectionError) as exc:
            err = _network_error(exc)
        retryable = err.status is None or err.status in RETRY_STATUSES
        if not retryable or attempt == retries:
            raise err
        delay = err.retry_after if err.retry_after is not None else RETRY_BASE_DELAY * 2**attempt
        delay = min(delay, 30.0)
        if on_retry:
            on_retry(err, delay, attempt + 1, retries)
        time.sleep(delay)
    raise AssertionError("unreachable")  # pragma: no cover


def iter_events(lines):
    """Parse an SSE stream. Yields ('content'|'reasoning', text) and ('usage', dict)."""
    for raw in lines:
        line = raw.decode("utf-8", "replace").strip() if isinstance(raw, bytes) else raw.strip()
        if not line or line.startswith(":"):  # blank or SSE comment (keep-alives)
            continue
        if not line.startswith("data:"):
            continue
        payload = line[5:].strip()
        if payload == "[DONE]":
            return
        try:
            chunk = json.loads(payload)
        except ValueError:
            continue
        if not isinstance(chunk, dict):
            continue
        err = chunk.get("error")
        if err:
            if isinstance(err, dict):
                raise APIError(err.get("message") or "stream error", err.get("code"))
            raise APIError(str(err))
        for choice in chunk.get("choices") or []:
            delta = choice.get("delta") or {}
            reasoning = delta.get("reasoning") or delta.get("reasoning_content")
            if reasoning:
                yield "reasoning", reasoning
            if delta.get("content"):
                yield "content", delta["content"]
        if chunk.get("usage"):
            yield "usage", chunk["usage"]


def list_free_models(base_url: str, api_key: str | None) -> list:
    headers = {"User-Agent": USER_AGENT}
    if api_key:
        headers["Authorization"] = f"Bearer {api_key}"
    request = urllib.request.Request(base_url + "/models", headers=headers)
    try:
        with urllib.request.urlopen(request, timeout=30, context=ssl_context()) as resp:
            data = json.loads(resp.read().decode("utf-8"))
    except urllib.error.HTTPError as exc:
        raise _http_error(exc)
    except urllib.error.URLError as exc:
        raise _network_error(exc)
    except ValueError:
        raise APIError("The model list came back in an unexpected format.")
    models = [m for m in data.get("data", []) if str(m.get("id", "")).endswith(":free")]
    return sorted(models, key=lambda m: m["id"])


# -------------------------------------------------------------------- chat ---


def request_headers(api_key: str) -> dict:
    return {
        "Authorization": f"Bearer {api_key}",
        "Content-Type": "application/json",
        "Accept": "text/event-stream",
        "User-Agent": USER_AGENT,
        "X-Title": "ai-tool",
    }


def build_body(model, messages, system=None, temperature=None, max_tokens=None, effort=None) -> dict:
    """The JSON body for a streaming chat completion (shared by the CLI and the web UI)."""
    full = ([{"role": "system", "content": system}] if system else []) + list(messages)
    body = {"model": model, "messages": full, "stream": True, "usage": {"include": True}}
    if temperature is not None:
        body["temperature"] = temperature
    if max_tokens:
        body["max_tokens"] = max_tokens
    if effort:
        body["reasoning"] = {"effort": effort}
    return body


class Chat:
    def __init__(self, api_key, model=DEFAULT_MODEL, system=DEFAULT_SYSTEM,
                 base_url=DEFAULT_BASE_URL, temperature=None, max_tokens=None,
                 effort=None, show_thinking=False, show_stats=False):
        self.api_key = api_key
        self.model = model
        self.system = system
        self.base_url = base_url.rstrip("/")
        self.temperature = temperature
        self.max_tokens = max_tokens
        self.effort = effort
        self.show_thinking = show_thinking
        self.show_stats = show_stats
        self.messages: list = []  # conversation, without the system prompt
        self.interrupted = False

    def _body(self) -> dict:
        return build_body(self.model, self.messages, self.system, self.temperature,
                          self.max_tokens, self.effort)

    def last_answer(self) -> str | None:
        for message in reversed(self.messages):
            if message["role"] == "assistant":
                return message["content"]
        return None

    def ask(self, text: str) -> str:
        """Send `text`, stream the reply to stdout, remember it, and return it."""
        self.messages.append({"role": "user", "content": text})
        self.interrupted = False
        status = Status()
        parts: list = []
        usage = None
        in_reasoning = False
        started = time.time()
        headers = request_headers(self.api_key)

        def on_retry(err, delay, attempt, total):
            what = "rate limited" if err.status == 429 else "temporary error"
            status.show(f"{what}, retrying in {delay:.0f}s ({attempt}/{total})...")

        status.show("thinking...")
        try:
            with open_stream(f"{self.base_url}/chat/completions", headers, self._body(),
                             on_retry=on_retry) as resp:
                for kind, value in iter_events(resp):
                    if kind == "usage":
                        usage = value
                        continue
                    if kind == "reasoning":
                        if not self.show_thinking:
                            if not status.active:
                                status.show("thinking...")
                            continue
                        status.clear()
                        if not in_reasoning:
                            sys.stdout.write(paint("2", "[thinking] "))
                            in_reasoning = True
                        sys.stdout.write(paint("2", value))
                    else:
                        status.clear()
                        if in_reasoning:
                            sys.stdout.write("\n\n")
                            in_reasoning = False
                        sys.stdout.write(value)
                        parts.append(value)
                    sys.stdout.flush()
        except KeyboardInterrupt:
            self.interrupted = True
        except BaseException:
            self.messages.pop()  # don't leave an unanswered message in the history
            if parts or in_reasoning:
                status.clear()
                sys.stdout.write("\n")
                sys.stdout.flush()
            raise
        finally:
            status.clear()

        answer = "".join(parts)
        if answer or in_reasoning:
            if not answer.endswith("\n"):
                sys.stdout.write("\n")
            sys.stdout.flush()
        if self.interrupted:
            eprint(paint("2", "[stopped]", err=True))
        if self.show_stats and usage:
            took = time.time() - started
            tokens = f"{usage.get('prompt_tokens', '?')} in / {usage.get('completion_tokens', '?')} out"
            eprint(paint("2", f"[{self.model} | {tokens} tokens | {took:.1f}s]", err=True))
        if answer:
            self.messages.append({"role": "assistant", "content": answer})
        else:
            self.messages.pop()
            if not self.interrupted:
                raise APIError(
                    "The model returned no answer (it may have spent its whole token budget "
                    "thinking). Try again, or raise --max-tokens."
                )
        return answer


# ------------------------------------------------------------- attachments ---


def read_attachment(path: str) -> str:
    """Return a file's text wrapped in a fenced block, ready to put in a prompt."""
    file = Path(path).expanduser()
    if not file.is_file():
        raise ValueError(f"not a file: {path}")
    if file.stat().st_size > MAX_FILE_BYTES:
        raise ValueError(f"{path} is larger than {MAX_FILE_BYTES // 1000} KB")
    data = file.read_bytes()
    if b"\0" in data[:8192]:
        raise ValueError(f"{path} looks like a binary file")
    text = data.decode("utf-8", "replace")
    fence = "```"
    while fence in text:
        fence += "`"
    return f"File: {file.name}\n{fence}\n{text.rstrip()}\n{fence}"


def join_blocks(*blocks: str) -> str:
    return "\n\n".join(b for b in blocks if b)


# -------------------------------------------------------------------- REPL ---

HELP = """\
Commands:
  /help               show this help
  /new                start a fresh conversation (also /clear)
  /file PATH [text]   attach a file (sent now if you add text, else with your next message)
  /system [text]      show or set the system prompt
  /model [id]         show or switch the model
  /think              toggle showing the model's reasoning
  /stats              toggle token/time stats after each answer
  /retry              regenerate the last answer
  /undo               remove the last question and answer
  /copy               copy the last answer to the clipboard
  /save [path]        save this conversation as JSON
  /load PATH          load a saved conversation
  /exit               quit (also /quit, or Ctrl-D)

Multi-line input: start a message with \"\"\" and end it with \"\"\" on its own line,
or end a line with a backslash. Ctrl-C stops a running answer."""

COMMANDS = ["/help", "/new", "/clear", "/file", "/system", "/model", "/think", "/stats",
            "/retry", "/undo", "/copy", "/save", "/load", "/exit", "/quit"]


def copy_to_clipboard(text: str) -> bool:
    for cmd in (["pbcopy"], ["wl-copy"], ["xclip", "-selection", "clipboard"]):
        if shutil.which(cmd[0]):
            subprocess.run(cmd, input=text.encode("utf-8"), check=True)
            return True
    return False


def setup_readline() -> None:
    if readline is None:
        return
    history = config_dir() / "history"
    try:
        history.parent.mkdir(parents=True, exist_ok=True)
        readline.read_history_file(str(history))
    except OSError:
        pass
    import atexit

    atexit.register(lambda: _write_history(history))

    def complete(text, state):
        matches = [c for c in COMMANDS if c.startswith(text)] if text.startswith("/") else []
        return matches[state] if state < len(matches) else None

    readline.set_completer(complete)
    readline.set_completer_delims(" \t\n")
    try:
        # macOS ships libedit, which uses different bind syntax than GNU readline
        if "libedit" in (readline.__doc__ or ""):
            readline.parse_and_bind("bind ^I rl_complete")
        else:
            readline.parse_and_bind("tab: complete")
    except Exception:
        pass


def _write_history(path: Path) -> None:
    try:
        readline.write_history_file(str(path))
    except OSError:
        pass


def read_message() -> str:
    # \001/\002 mark zero-width bytes so readline measures the prompt correctly
    prompt = "\001\033[36;1m\002you>\001\033[0m\002 " if COLOR_OUT and readline else "you> "
    line = input(prompt)
    if line.strip() == '"""':
        lines = []
        while True:
            more = input("... ")
            if more.strip() == '"""':
                break
            lines.append(more)
        return "\n".join(lines)
    while line.endswith("\\"):
        line = line[:-1] + "\n" + input("... ")
    return line


class Repl:
    def __init__(self, chat: Chat):
        self.chat = chat
        self.attachments: list = []
        self.last_prompt: str | None = None  # exact text of the last question sent
        self.failed = False  # did that question get no answer?

    def run(self) -> int:
        setup_readline()
        print(paint("1", f"ai {__version__}") + paint("2", f"  model: {self.chat.model}"))
        print(paint("2", '/help for commands, /exit to quit, """ for multi-line input'))
        while True:
            try:
                line = read_message().strip()
            except EOFError:
                print()
                return 0
            except KeyboardInterrupt:
                print(paint("2", "\n(use /exit or Ctrl-D to quit)"))
                continue
            if not line:
                continue
            if line.startswith("/") and self.is_command(line):
                if self.command(line):
                    return 0
                continue
            self.send(line)

    @staticmethod
    def is_command(line: str) -> bool:
        word = line.split()[0]
        # "/usr/bin/foo is broken" is a message that happens to start with a slash
        return word in COMMANDS or word.count("/") == 1 and not word.startswith("/.")

    def send(self, text: str, with_attachments: bool = True) -> None:
        if with_attachments and self.attachments:
            text = join_blocks(*self.attachments, text)
            self.attachments = []
        self.last_prompt = text
        self.failed = True
        try:
            self.failed = not self.chat.ask(text)
        except APIError as exc:
            report(exc, self.chat.model)
        print()

    def command(self, line: str) -> bool:
        """Run a slash command. Returns True when the REPL should exit."""
        name, _, rest = line.partition(" ")
        rest = rest.strip()
        chat = self.chat
        if name in ("/exit", "/quit"):
            return True
        elif name == "/help":
            print(HELP)
        elif name in ("/new", "/clear"):
            chat.messages.clear()
            self.attachments.clear()
            self.last_prompt = None
            print(paint("2", "Started a new conversation."))
        elif name == "/file":
            self.file_command(rest)
        elif name == "/system":
            if rest:
                chat.system = rest
                print(paint("2", "System prompt updated."))
            else:
                print(chat.system or "(none)")
        elif name == "/model":
            if rest:
                chat.model = rest
                print(paint("2", f"Model set to {rest}"))
            else:
                print(chat.model)
        elif name == "/think":
            chat.show_thinking = not chat.show_thinking
            print(paint("2", f"Showing reasoning: {'on' if chat.show_thinking else 'off'}"))
        elif name == "/stats":
            chat.show_stats = not chat.show_stats
            print(paint("2", f"Stats: {'on' if chat.show_stats else 'off'}"))
        elif name == "/retry":
            self.retry()
        elif name == "/undo":
            self.undo()
        elif name == "/copy":
            self.copy()
        elif name == "/save":
            self.save(rest)
        elif name == "/load":
            self.load(rest)
        else:
            print(f"Unknown command {name}. Try /help.")
        return False

    def file_command(self, rest: str) -> None:
        try:
            tokens = shlex.split(rest)
        except ValueError as exc:
            print(f"Could not parse that: {exc}")
            return
        if not tokens:
            print("Usage: /file PATH [question]")
            return
        try:
            block = read_attachment(tokens[0])
        except (OSError, ValueError) as exc:
            print(f"Cannot attach: {exc}")
            return
        question = " ".join(tokens[1:])
        if question:
            self.send(join_blocks(block, question))
        else:
            self.attachments.append(block)
            print(paint("2", f"Attached {tokens[0]}. It will be sent with your next message."))

    def retry(self) -> None:
        if not self.last_prompt:
            print("Nothing to retry.")
            return
        if not self.failed:  # replace the previous exchange instead of duplicating it
            messages = self.chat.messages
            if messages and messages[-1]["role"] == "assistant":
                messages.pop()
            if messages and messages[-1]["role"] == "user":
                messages.pop()
        self.send(self.last_prompt, with_attachments=False)

    def undo(self) -> None:
        messages = self.chat.messages
        if messages and messages[-1]["role"] == "assistant":
            messages.pop()
        if messages and messages[-1]["role"] == "user":
            messages.pop()
            self.last_prompt = None
            print(paint("2", "Removed the last exchange."))
        else:
            print("Nothing to undo.")

    def copy(self) -> None:
        answer = self.chat.last_answer()
        if not answer:
            print("Nothing to copy yet.")
        elif copy_to_clipboard(answer):
            print(paint("2", "Copied the last answer."))
        else:
            print("No clipboard tool found (looked for pbcopy, wl-copy, xclip).")

    def save(self, rest: str) -> None:
        if rest:
            path = Path(rest).expanduser()
        else:
            path = config_dir() / "chats" / f"chat-{datetime.now():%Y%m%d-%H%M%S}.json"
        data = {"model": self.chat.model, "system": self.chat.system,
                "saved": datetime.now().isoformat(timespec="seconds"),
                "messages": self.chat.messages}
        try:
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_text(json.dumps(data, indent=2, ensure_ascii=False), encoding="utf-8")
        except OSError as exc:
            print(f"Could not save: {exc}")
            return
        print(paint("2", f"Saved to {path}"))

    def load(self, rest: str) -> None:
        if not rest:
            print("Usage: /load PATH")
            return
        try:
            data = json.loads(Path(rest).expanduser().read_text(encoding="utf-8"))
            messages = data["messages"]
            assert isinstance(messages, list)
        except (OSError, ValueError, KeyError, AssertionError):
            print(f"Could not load {rest}: not a saved conversation.")
            return
        self.chat.messages = messages
        self.last_prompt = None
        if data.get("system"):
            self.chat.system = data["system"]
        print(paint("2", f"Loaded {len(messages)} messages."))


# --------------------------------------------------------------------- CLI ---


def report(exc: APIError, model: str) -> None:
    eprint(paint("31;1", "error:", err=True), str(exc))
    hint = HINTS.get(exc.status)
    if hint:
        eprint(paint("2", hint, err=True))
    if exc.status == 404 and not model.endswith(":free"):
        eprint(paint("2", f"(model in use: {model})", err=True))


def run_setup() -> int:
    print(f"Create a free API key at {KEYS_URL}")
    try:
        key = getpass.getpass("Paste your OpenRouter API key (input is hidden): ").strip()
    except (EOFError, KeyboardInterrupt):
        print()
        return 1
    if not key:
        print("No key entered; nothing saved.")
        return 1
    if not key.startswith("sk-or-"):
        print("Note: OpenRouter keys normally start with 'sk-or-'. Saving anyway.")
    cfg = load_config()
    cfg["api_key"] = key
    path = save_config(cfg)
    print(f"Saved to {path} (readable only by you). Try: ai \"hello\"")
    return 0


def run_list_free(base_url: str, api_key: str | None, current: str) -> int:
    try:
        models = list_free_models(base_url, api_key)
    except APIError as exc:
        report(exc, current)
        return 1
    print(f"{len(models)} free models (use with: ai --model <id>)\n")
    for model in models:
        mark = "  <- default" if model["id"] == DEFAULT_MODEL else ""
        context = model.get("context_length")
        size = f"{context // 1000}k ctx" if isinstance(context, int) else ""
        print(f"  {model['id']:<60} {size}{mark}")
    return 0


def build_parser() -> argparse.ArgumentParser:
    parser = argparse.ArgumentParser(
        prog="ai",
        description="Terminal AI assistant using OpenRouter's free models.",
        formatter_class=argparse.RawDescriptionHelpFormatter,
        epilog=(
            "examples:\n"
            "  ai                              interactive chat\n"
            '  ai "explain git rebase"         one-shot answer\n'
            '  cat error.log | ai "what broke?"\n'
            '  ai -f app.py "find bugs"        attach a file\n'
            "  ai --web                        ChatGPT-style interface in your browser\n"
            "  ai --list-free                  see free models\n\n"
            "environment: OPENROUTER_API_KEY, AI_MODEL, AI_SYSTEM"
        ),
    )
    parser.add_argument("prompt", nargs="*", help="question to ask (omit for interactive chat)")
    parser.add_argument("-m", "--model", help=f"model id (default: {DEFAULT_MODEL})")
    parser.add_argument("-s", "--system", help="system prompt")
    parser.add_argument("-f", "--file", action="append", default=[], metavar="PATH",
                        help="attach a text file (repeatable)")
    parser.add_argument("-i", "--interactive", action="store_true",
                        help="keep chatting after answering PROMPT")
    parser.add_argument("-t", "--temperature", type=float, help="sampling temperature")
    parser.add_argument("--max-tokens", type=int, help="cap on the answer length")
    parser.add_argument("--effort", choices=["low", "medium", "high"],
                        help="reasoning effort, for models that support it")
    parser.add_argument("--think", action="store_true", help="show the model's reasoning")
    parser.add_argument("--stats", action="store_true", help="show token counts and timing")
    parser.add_argument("--no-color", action="store_true", help="disable colored output")
    parser.add_argument("--setup", action="store_true", help="save your OpenRouter API key")
    parser.add_argument("--list-free", action="store_true", help="list free models and exit")
    parser.add_argument("--web", action="store_true",
                        help="open the ChatGPT-style web interface in your browser")
    parser.add_argument("--port", type=int, default=8765, help="port for --web (default: 8765)")
    parser.add_argument("--no-open", action="store_true", help="with --web: don't open a browser tab")
    parser.add_argument("--version", action="version", version=f"ai {__version__}")
    return parser


def main(argv=None) -> int:
    args = build_parser().parse_args(argv)
    for stream in (sys.stdout, sys.stderr):
        try:
            stream.reconfigure(errors="replace")
        except (AttributeError, ValueError):
            pass
    init_color(args.no_color)

    if args.setup:
        return run_setup()

    cfg = load_config()
    base_url = os.environ.get("OPENROUTER_BASE_URL", DEFAULT_BASE_URL).rstrip("/")
    model = args.model or os.environ.get("AI_MODEL") or cfg.get("model") or DEFAULT_MODEL
    api_key = os.environ.get("OPENROUTER_API_KEY") or cfg.get("api_key")

    explicit_system = args.system or os.environ.get("AI_SYSTEM") or cfg.get("system")
    system = explicit_system or DEFAULT_SYSTEM

    if args.list_free:
        return run_list_free(base_url, api_key, model)

    if args.web:  # the web UI can collect the API key itself, so no key check here
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        sys.modules.setdefault("ai", sys.modules[__name__])  # share this module when run as a script
        import ai_web

        return ai_web.run(base_url, model, explicit_system, port=args.port, open_browser=not args.no_open)

    if not api_key:
        if sys.stdin.isatty() and sys.stdout.isatty():
            print("No API key found yet; let's save one.")
            if run_setup() != 0:
                return 2
            api_key = load_config().get("api_key")
        else:
            eprint(f"error: no API key. Run `ai --setup` or set OPENROUTER_API_KEY ({KEYS_URL}).")
            return 2

    chat = Chat(api_key, model=model, system=system, base_url=base_url,
                temperature=args.temperature, max_tokens=args.max_tokens, effort=args.effort,
                show_thinking=args.think, show_stats=args.stats)

    try:
        blocks = [read_attachment(path) for path in args.file]
    except (OSError, ValueError) as exc:
        eprint(f"error: {exc}")
        return 2

    prompt = " ".join(args.prompt).strip()
    piped = not sys.stdin.isatty()
    stdin_text = sys.stdin.read().strip() if piped else ""
    if stdin_text:
        if prompt or blocks:  # it's context for a question, so fence it off
            fence = "```"
            while fence in stdin_text:
                fence += "`"
            stdin_text = f"{fence}\n{stdin_text}\n{fence}"
        blocks.append(stdin_text)
    message = join_blocks(*blocks, prompt)

    try:
        if message:
            try:
                chat.ask(message)
            except APIError as exc:
                report(exc, model)
                return 1
            if chat.interrupted:
                return 130
            if not args.interactive or piped:
                return 0
            print()
        elif piped:
            eprint("error: nothing to send. Pass a prompt or pipe some text in.")
            return 2
        return Repl(chat).run()
    except BrokenPipeError:
        try:
            sys.stdout = open(os.devnull, "w")
        except OSError:
            pass
        return 0


if __name__ == "__main__":
    sys.exit(main())
