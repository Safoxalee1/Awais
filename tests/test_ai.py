"""Tests for ai.py. They run the real CLI against a local mock of OpenRouter's API."""
import io
import json
import os
import pty
import select
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import time
import unittest
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
import ai  # noqa: E402


def sse(*deltas, usage=None):
    """Build an SSE body from a list of delta dicts."""
    lines = [": OPENROUTER PROCESSING\n\n"]
    for delta in deltas:
        lines.append("data: " + json.dumps({"choices": [{"delta": delta}]}) + "\n\n")
    if usage:
        lines.append("data: " + json.dumps({"choices": [], "usage": usage}) + "\n\n")
    lines.append("data: [DONE]\n\n")
    return "".join(lines)


class Mock(ThreadingHTTPServer):
    daemon_threads = True

    def __init__(self):
        super().__init__(("127.0.0.1", 0), Handler)
        self.requests = []
        self.script = []  # queue of (status, body, headers); empty -> default reply
        threading.Thread(target=self.serve_forever, daemon=True).start()

    @property
    def url(self):
        return f"http://127.0.0.1:{self.server_port}/api/v1"


class Handler(BaseHTTPRequestHandler):
    def log_message(self, *args):
        pass

    def do_GET(self):
        body = json.dumps({"data": [
            {"id": "b/model:free", "context_length": 32000},
            {"id": "paid/model", "context_length": 8000},
            {"id": "a/model:free", "context_length": 131072},
        ]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        length = int(self.headers.get("Content-Length", 0))
        body = json.loads(self.rfile.read(length))
        self.server.requests.append({"path": self.path, "headers": dict(self.headers), "body": body})
        if self.server.script:
            status, payload, headers = self.server.script.pop(0)
        else:
            status, payload, headers = 200, sse({"content": "Hello"}, {"content": " world"}), {}
        slow = headers.pop("X-Slow", None)
        self.send_response(status)
        ctype = "text/event-stream" if status == 200 else "application/json"
        self.send_header("Content-Type", ctype)
        for key, value in headers.items():
            self.send_header(key, value)
        self.end_headers()
        if slow:  # send the first event, then stall like a long generation
            first, _, _ = payload.partition("data: [DONE]")  # everything before the end marker
            self.wfile.write(first.encode())
            self.wfile.flush()
            try:  # keep the stream open until the client hangs up (write then fails)
                for _ in range(100):
                    time.sleep(0.1)
                    self.wfile.write(b": keep-alive\n\n")
                    self.wfile.flush()
            except OSError:
                pass
            return
        self.wfile.write(payload.encode())


class CLITestCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.server = Mock()
        cls.home = tempfile.TemporaryDirectory()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.home.cleanup()

    def setUp(self):
        self.server.requests.clear()
        self.server.script.clear()

    def env(self, **extra):
        env = {k: v for k, v in os.environ.items()
               if not k.startswith(("OPENROUTER", "AI_")) and k.lower() not in ("http_proxy", "https_proxy")}
        env.update(OPENROUTER_BASE_URL=self.server.url, OPENROUTER_API_KEY="sk-or-test",
                   XDG_CONFIG_HOME=self.home.name, AI_RETRY_DELAY="0", NO_COLOR="1",
                   NO_PROXY="127.0.0.1", no_proxy="127.0.0.1", TERM="dumb")
        env.update(extra)
        return env

    def run_ai(self, *args, stdin="", env=None):
        return subprocess.run([sys.executable, str(ROOT / "ai.py"), *args], input=stdin,
                              capture_output=True, text=True, timeout=30, env=env or self.env())


class OneShotTests(CLITestCase):
    def test_streams_answer_and_sends_expected_request(self):
        result = self.run_ai("say", "hi")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, "Hello world\n")
        req = self.server.requests[0]
        self.assertEqual(req["path"], "/api/v1/chat/completions")
        self.assertEqual(req["headers"]["Authorization"], "Bearer sk-or-test")
        self.assertIn("ai-tool", req["headers"]["User-Agent"])
        body = req["body"]
        self.assertEqual(body["model"], ai.DEFAULT_MODEL)
        self.assertTrue(body["stream"])
        self.assertEqual([m["role"] for m in body["messages"]], ["system", "user"])
        self.assertEqual(body["messages"][1]["content"], "say hi")

    def test_model_flag_and_env(self):
        self.run_ai("-m", "foo/bar:free", "x")
        self.assertEqual(self.server.requests[-1]["body"]["model"], "foo/bar:free")
        self.run_ai("x", env=self.env(AI_MODEL="env/model"))
        self.assertEqual(self.server.requests[-1]["body"]["model"], "env/model")

    def test_optional_parameters(self):
        self.run_ai("--temperature", "0.2", "--max-tokens", "50", "--effort", "low", "x")
        body = self.server.requests[-1]["body"]
        self.assertEqual(body["temperature"], 0.2)
        self.assertEqual(body["max_tokens"], 50)
        self.assertEqual(body["reasoning"], {"effort": "low"})

    def test_reasoning_hidden_by_default_and_shown_with_think(self):
        self.server.script.append((200, sse({"reasoning": "pondering"}, {"content": "42"}), {}))
        hidden = self.run_ai("q")
        self.assertEqual(hidden.stdout, "42\n")
        self.server.script.append((200, sse({"reasoning": "pondering"}, {"content": "42"}), {}))
        shown = self.run_ai("--think", "q")
        self.assertIn("pondering", shown.stdout)
        self.assertTrue(shown.stdout.rstrip().endswith("42"))

    def test_stdin_and_file_are_included(self):
        note = Path(self.home.name) / "note.txt"
        note.write_text("file body")
        result = self.run_ai("-f", str(note), "summarize", stdin="piped body")
        self.assertEqual(result.returncode, 0, result.stderr)
        content = self.server.requests[-1]["body"]["messages"][-1]["content"]
        self.assertIn("file body", content)
        self.assertIn("piped body", content)
        self.assertTrue(content.rstrip().endswith("summarize"))

    def test_stdin_only(self):
        self.run_ai(stdin="just this")
        self.assertEqual(self.server.requests[-1]["body"]["messages"][-1]["content"], "just this")

    def test_empty_input_is_an_error(self):
        result = self.run_ai(stdin="")
        self.assertEqual(result.returncode, 2)
        self.assertIn("nothing to send", result.stderr)

    def test_missing_file(self):
        result = self.run_ai("-f", "/no/such/file", "x")
        self.assertEqual(result.returncode, 2)
        self.assertIn("not a file", result.stderr)

    def test_stats_go_to_stderr(self):
        self.server.script.append((200, sse({"content": "ok"}, usage={"prompt_tokens": 7, "completion_tokens": 3}), {}))
        result = self.run_ai("--stats", "q")
        self.assertEqual(result.stdout, "ok\n")
        self.assertIn("7 in / 3 out", result.stderr)


class InterruptTests(CLITestCase):
    def test_ctrl_c_stops_answer_and_keeps_partial_output(self):
        self.server.script.append((200, sse({"content": "partial"}), {"X-Slow": "1"}))
        proc = subprocess.Popen([sys.executable, str(ROOT / "ai.py"), "q"], stdout=subprocess.PIPE,
                                stderr=subprocess.PIPE, stdin=subprocess.DEVNULL, env=self.env())
        got = b""
        deadline = time.time() + 10
        while b"partial" not in got and time.time() < deadline:
            got += os.read(proc.stdout.fileno(), 100)
        proc.send_signal(signal.SIGINT)
        out, err = proc.communicate(timeout=10)
        self.assertEqual(proc.returncode, 130)
        self.assertIn(b"partial", got + out)
        self.assertIn(b"[stopped]", err)


class ErrorTests(CLITestCase):
    def error(self, status, message, headers=None):
        return (status, json.dumps({"error": {"code": status, "message": message}}), headers or {})

    def test_retries_rate_limit_then_succeeds(self):
        self.server.script.append(self.error(429, "slow down", {"Retry-After": "0"}))
        self.server.script.append(self.error(502, "upstream"))
        result = self.run_ai("q")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(result.stdout, "Hello world\n")
        self.assertEqual(len(self.server.requests), 3)

    def test_gives_up_after_max_retries(self):
        self.server.script.extend([self.error(429, "limit")] * 10)
        result = self.run_ai("q")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(len(self.server.requests), ai.MAX_RETRIES + 1)
        self.assertIn("limit", result.stderr)
        self.assertIn("Rate limited", result.stderr)

    def test_bad_key_is_not_retried_and_explains_setup(self):
        self.server.script.append(self.error(401, "No auth credentials found"))
        result = self.run_ai("q")
        self.assertEqual(result.returncode, 1)
        self.assertEqual(len(self.server.requests), 1)
        self.assertIn("ai --setup", result.stderr)

    def test_unknown_model_hint(self):
        self.server.script.append(self.error(404, "No endpoints found matching your data policy"))
        result = self.run_ai("q")
        self.assertIn("data policy", result.stderr)
        self.assertIn("--list-free", result.stderr)

    def test_mid_stream_error(self):
        body = sse({"content": "partial"}).replace(
            "data: [DONE]", 'data: {"error": {"code": 502, "message": "provider died"}}\n\ndata: [DONE]')
        self.server.script.append((200, body, {}))
        result = self.run_ai("q")
        self.assertEqual(result.returncode, 1)
        self.assertIn("partial", result.stdout)
        self.assertIn("provider died", result.stderr)

    def test_empty_answer_is_reported(self):
        self.server.script.append((200, sse({"reasoning": "hmm"}), {}))
        result = self.run_ai("q")
        self.assertEqual(result.returncode, 1)
        self.assertIn("no answer", result.stderr)

    def test_no_key_non_interactive(self):
        env = self.env()
        del env["OPENROUTER_API_KEY"]
        result = self.run_ai("q", env=env)
        self.assertEqual(result.returncode, 2)
        self.assertIn("ai --setup", result.stderr)
        self.assertEqual(self.server.requests, [])


class ModelListTests(CLITestCase):
    def test_list_free_filters_and_marks(self):
        result = self.run_ai("--list-free")
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("a/model:free", result.stdout)
        self.assertIn("131k ctx", result.stdout)
        self.assertNotIn("paid/model", result.stdout)
        self.assertLess(result.stdout.index("a/model:free"), result.stdout.index("b/model:free"))


class ReplTests(CLITestCase):
    def converse(self, lines, timeout=20):
        """Drive the interactive REPL through a pseudo-terminal; return everything printed."""
        master, slave = pty.openpty()
        proc = subprocess.Popen([sys.executable, str(ROOT / "ai.py")], stdin=slave, stdout=slave,
                                stderr=slave, env=self.env(), close_fds=True)
        os.close(slave)
        out = b""
        deadline = time.time() + timeout

        def drain(quiet, until=None):
            """Read until the terminal has been silent for `quiet` seconds."""
            nonlocal out
            last = time.time()
            while time.time() < deadline and time.time() - last < quiet:
                ready, _, _ = select.select([master], [], [], 0.05)
                if not ready:
                    continue
                try:
                    chunk = os.read(master, 4096)
                except OSError:  # child closed the terminal
                    return
                if not chunk:
                    return
                out += chunk
                last = time.time()
                if until and until in out:
                    return

        drain(5, until=b"/exit to quit")
        for line in lines:
            os.write(master, line.encode() + b"\n")
            drain(0.4)
        drain(0.4)
        proc.wait(timeout=5)
        os.close(master)
        return out.decode(errors="replace")

    def test_multi_turn_keeps_history_and_commands_work(self):
        saved = Path(self.home.name) / "saved.json"
        out = self.converse(["hello", "again", "/save " + str(saved), "/new", "after reset",
                             "/load " + str(saved), "/help", "/exit"])
        self.assertIn("Hello world", out)
        self.assertIn("Saved to", out)
        self.assertIn("Loaded 4 messages", out)
        self.assertIn("Commands:", out)
        roles = [[m["role"] for m in r["body"]["messages"]] for r in self.server.requests]
        self.assertEqual(roles[0], ["system", "user"])
        self.assertEqual(roles[1], ["system", "user", "assistant", "user"])
        self.assertEqual(roles[2], ["system", "user"])  # after /new
        data = json.loads(saved.read_text())
        self.assertEqual([m["content"] for m in data["messages"]][::2], ["hello", "again"])

    def test_retry_replaces_previous_exchange(self):
        self.converse(["first question", "/retry", "/exit"])
        self.assertEqual(len(self.server.requests), 2)
        for req in self.server.requests:
            self.assertEqual([m["role"] for m in req["body"]["messages"]], ["system", "user"])

    def test_retry_after_failure_resends_the_failed_question(self):
        self.server.script.append((401, json.dumps({"error": {"message": "bad key"}}), {}))
        out = self.converse(["my question", "/retry", "/exit"])
        self.assertIn("bad key", out)
        self.assertEqual(len(self.server.requests), 2)
        self.assertEqual(self.server.requests[1]["body"]["messages"][-1]["content"], "my question")

    def test_file_command_attaches_to_next_message(self):
        note = Path(self.home.name) / "attach.txt"
        note.write_text("secret sauce")
        self.converse([f"/file {note}", "what is this?", "/exit"])
        content = self.server.requests[0]["body"]["messages"][-1]["content"]
        self.assertIn("secret sauce", content)
        self.assertTrue(content.endswith("what is this?"))

    def test_multiline_block(self):
        self.converse(['"""', "line one", "line two", '"""', "/exit"])
        self.assertEqual(self.server.requests[0]["body"]["messages"][-1]["content"], "line one\nline two")


class UnitTests(unittest.TestCase):
    def test_iter_events_skips_comments_and_garbage(self):
        lines = [b": keep-alive\n", b"\n", b"event: x\n", b"data: not json\n",
                 b'data: {"choices":[{"delta":{"content":"a"}}]}\n',
                 b'data: {"choices":[{"delta":{"reasoning_content":"r"}}]}\n',
                 b'data: {"choices":[],"usage":{"prompt_tokens":1}}\n',
                 b"data: [DONE]\n", b'data: {"choices":[{"delta":{"content":"never"}}]}\n']
        self.assertEqual(list(ai.iter_events(lines)),
                         [("content", "a"), ("reasoning", "r"), ("usage", {"prompt_tokens": 1})])

    def test_iter_events_raises_on_error_chunk(self):
        with self.assertRaises(ai.APIError) as ctx:
            list(ai.iter_events([b'data: {"error":{"code":429,"message":"busy"}}\n']))
        self.assertEqual(ctx.exception.status, 429)

    def test_attachment_fence_survives_backticks(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "x.md"
            path.write_text("```python\nprint(1)\n```")
            block = ai.read_attachment(str(path))
        self.assertTrue(block.startswith("File: x.md\n````\n"))
        self.assertTrue(block.endswith("\n````"))

    def test_attachment_rejects_binary_and_huge(self):
        with tempfile.TemporaryDirectory() as tmp:
            binary = Path(tmp) / "b.bin"
            binary.write_bytes(b"\x00\x01\x02")
            with self.assertRaises(ValueError):
                ai.read_attachment(str(binary))
            huge = Path(tmp) / "h.txt"
            huge.write_text("x" * (ai.MAX_FILE_BYTES + 1))
            with self.assertRaises(ValueError):
                ai.read_attachment(str(huge))

    def test_saved_config_is_private(self):
        with tempfile.TemporaryDirectory() as tmp:
            old = os.environ.get("XDG_CONFIG_HOME")
            os.environ["XDG_CONFIG_HOME"] = tmp
            try:
                path = ai.config_dir() / "config.json"
                path.parent.mkdir(parents=True)
                path.write_text("{}")
                os.chmod(path, 0o644)  # pre-existing, too-open file
                ai.save_config({"api_key": "sk-or-x"})
                self.assertEqual(stat.S_IMODE(path.stat().st_mode), 0o600)
                self.assertEqual(ai.load_config()["api_key"], "sk-or-x")
            finally:
                if old is None:
                    del os.environ["XDG_CONFIG_HOME"]
                else:
                    os.environ["XDG_CONFIG_HOME"] = old


if __name__ == "__main__":
    unittest.main()
