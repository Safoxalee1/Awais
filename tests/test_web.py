"""Tests for the web interface server (ai_web.py), run against a local mock of OpenRouter."""
import http.client
import json
import os
import signal
import stat
import subprocess
import sys
import tempfile
import threading
import unittest
import urllib.request
from pathlib import Path
from unittest import mock

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
sys.path.insert(0, str(ROOT / "tests"))
import ai  # noqa: E402
import ai_web  # noqa: E402
from test_ai import Mock, sse  # noqa: E402

JSON = {"Content-Type": "application/json"}


class WebTestCase(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        urllib.request.install_opener(urllib.request.build_opener(urllib.request.ProxyHandler({})))
        cls.mock = Mock()
        cls.home = tempfile.TemporaryDirectory()
        cls.app = ai_web.App(cls.mock.url, "test/model:free", "DEFAULT SYSTEM")
        cls.server = ai_web.make_server(cls.app, 0)
        cls.port = cls.server.server_address[1]
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()

    @classmethod
    def tearDownClass(cls):
        cls.server.shutdown()
        cls.server.server_close()
        cls.mock.shutdown()
        cls.home.cleanup()

    def setUp(self):
        self.mock.requests.clear()
        self.mock.script.clear()
        self.app._models = None
        env = {"XDG_CONFIG_HOME": self.home.name}
        patcher = mock.patch.dict(os.environ, env)
        patcher.start()
        self.addCleanup(patcher.stop)
        os.environ.pop("OPENROUTER_API_KEY", None)
        delay = mock.patch.object(ai, "RETRY_BASE_DELAY", 0)
        delay.start()
        self.addCleanup(delay.stop)
        cfg = ai.config_dir() / "config.json"
        if cfg.exists():
            cfg.unlink()

    def call(self, method, path, body=None, headers=None, raw=False):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=15)
        hdrs = dict(JSON if body is not None else {})
        hdrs.update(headers or {})
        conn.request(method, path, body=None if body is None else json.dumps(body), headers=hdrs)
        resp = conn.getresponse()
        data = resp.read()
        conn.close()
        if raw:
            return resp, data
        return resp.status, (json.loads(data) if data else None)

    def chat(self, **overrides):
        payload = {"messages": [{"role": "user", "content": "hi"}]}
        payload.update(overrides)
        resp, data = self.call("POST", "/api/chat", payload, raw=True)
        self.assertEqual(resp.status, 200)
        return [json.loads(line) for line in data.decode().splitlines() if line.strip()]


class PageAndConfigTests(WebTestCase):
    def test_serves_the_interface(self):
        resp, data = self.call("GET", "/", raw=True)
        self.assertEqual(resp.status, 200)
        self.assertIn("text/html", resp.getheader("Content-Type"))
        self.assertIn(b"<title>AI Chat</title>", data)
        self.assertEqual(resp.getheader("Cache-Control"), "no-store")

    def test_page_has_no_external_resources(self):
        html = (ROOT / "web" / "index.html").read_text()
        for needle in ('src="http', "src='http", 'href="http://', "cdn.", "googleapis", "unpkg"):
            self.assertNotIn(needle, html)

    def test_config_reports_key_state_but_never_the_key(self):
        status, cfg = self.call("GET", "/api/config")
        self.assertEqual((status, cfg["has_key"], cfg["key_source"]), (200, False, None))
        os.environ["OPENROUTER_API_KEY"] = "sk-or-secret-value"
        status, cfg = self.call("GET", "/api/config")
        self.assertTrue(cfg["has_key"])
        self.assertEqual(cfg["key_source"], "env")
        self.assertNotIn("secret-value", json.dumps(cfg))
        self.assertEqual(cfg["system"], "DEFAULT SYSTEM")

    def test_unknown_routes_are_404(self):
        for path in ("/nope", "/../etc/passwd", "/api"):
            self.assertEqual(self.call("GET", path)[0], 404, path)


class SecurityTests(WebTestCase):
    def test_wrong_host_header_is_refused(self):  # DNS-rebinding defence
        self.assertEqual(self.call("GET", "/api/state", headers={"Host": "evil.example"})[0], 403)

    def test_foreign_origin_is_refused(self):  # CSRF defence
        status, _ = self.call("POST", "/api/state", {"chats": []}, headers={"Origin": "https://evil.example"})
        self.assertEqual(status, 403)
        status, _ = self.call("GET", "/api/config", headers={"Origin": "http://evil.example"})
        self.assertEqual(status, 403)

    def test_own_origin_is_accepted(self):
        origin = f"http://127.0.0.1:{self.port}"
        self.assertEqual(self.call("GET", "/api/config", headers={"Origin": origin})[0], 200)

    def test_posts_must_be_json(self):
        conn = http.client.HTTPConnection("127.0.0.1", self.port, timeout=10)
        conn.request("POST", "/api/chat", body="x=1", headers={"Content-Type": "text/plain"})
        self.assertEqual(conn.getresponse().status, 415)

    def test_listens_on_loopback_only(self):
        self.assertEqual(self.server.server_address[0], "127.0.0.1")


class ChatTests(WebTestCase):
    def test_streams_events_and_forwards_request(self):
        self.server_key("sk-or-test")
        self.mock.script.append((200, sse({"reasoning": "hmm"}, {"content": "Hel"}, {"content": "lo"},
                                          usage={"prompt_tokens": 3, "completion_tokens": 2}), {}))
        events = self.chat(model="x/y:free", system="BE BRIEF", temperature=0.3, effort="high",
                           messages=[{"role": "user", "content": "q1"}, {"role": "assistant", "content": "a1"},
                                     {"role": "user", "content": "q2"}])
        self.assertEqual([e["type"] for e in events], ["reasoning", "content", "content", "usage", "done"])
        self.assertEqual("".join(e.get("text", "") for e in events if e["type"] == "content"), "Hello")
        req = self.mock.requests[0]
        self.assertEqual(req["headers"]["Authorization"], "Bearer sk-or-test")
        body = req["body"]
        self.assertEqual((body["model"], body["temperature"], body["reasoning"]), ("x/y:free", 0.3, {"effort": "high"}))
        self.assertEqual([m["role"] for m in body["messages"]], ["system", "user", "assistant", "user"])
        self.assertEqual(body["messages"][0]["content"], "BE BRIEF")

    def test_defaults_come_from_the_app(self):
        self.server_key("sk-or-test")
        self.chat()
        body = self.mock.requests[0]["body"]
        self.assertEqual(body["model"], "test/model:free")
        self.assertEqual(body["messages"][0]["content"], "DEFAULT SYSTEM")
        self.assertNotIn("temperature", body)

    def test_rejects_malformed_payloads(self):
        bad = [{}, {"messages": []}, {"messages": "hi"},
               {"messages": [{"role": "system", "content": "x"}]},   # clients can't inject a system role
               {"messages": [{"role": "user", "content": 5}]},
               {"messages": [{"role": "user"}]}]
        for payload in bad:
            self.assertEqual(self.call("POST", "/api/chat", payload)[0], 400, payload)
        self.assertEqual(self.mock.requests, [])

    def test_no_key_is_reported_without_calling_upstream(self):
        events = self.chat()
        self.assertEqual(events[-1]["type"], "error")
        self.assertEqual(events[-1]["status"], 401)
        self.assertIn("Settings", events[-1]["hint"])
        self.assertEqual(self.mock.requests, [])

    def test_upstream_errors_carry_a_ui_hint(self):
        self.server_key("sk-or-bad")
        self.mock.script.append((401, json.dumps({"error": {"message": "No auth credentials found"}}), {}))
        err = self.chat()[-1]
        self.assertEqual((err["type"], err["status"]), ("error", 401))
        self.assertIn("No auth credentials", err["message"])
        self.assertIn("Settings", err["hint"])

    def test_rate_limits_are_retried_and_reported_as_status(self):
        self.server_key("sk-or-test")
        limited = (429, json.dumps({"error": {"message": "slow down"}}), {"Retry-After": "0"})
        self.mock.script.extend([limited, (200, sse({"content": "ok"}), {})])
        events = self.chat()
        self.assertEqual([e["type"] for e in events], ["status", "content", "done"])
        self.assertIn("Rate limited", events[0]["text"])

    def test_reasoning_only_answer_is_an_error(self):
        self.server_key("sk-or-test")
        self.mock.script.append((200, sse({"reasoning": "thinking forever"}), {}))
        self.assertIn("no answer", self.chat()[-1]["message"])

    def server_key(self, key):
        os.environ["OPENROUTER_API_KEY"] = key


class StateKeyAndModelTests(WebTestCase):
    def test_state_round_trip_is_private_and_atomic(self):
        state = {"chats": [{"id": "a", "title": "héllo ✓", "messages": []}], "settings": {"theme": "dark"}}
        self.assertEqual(self.call("PUT", "/api/state", state)[0], 200)
        self.assertEqual(self.call("GET", "/api/state")[1], state)
        path = self.app.state_path
        self.assertEqual(stat.S_IMODE(path.stat().st_mode), 0o600)
        self.assertFalse(path.with_suffix(".tmp").exists())
        self.assertEqual(self.call("POST", "/api/state", [1, 2])[0], 400)

    def test_empty_state_before_first_save(self):
        if self.app.state_path.exists():
            self.app.state_path.unlink()
        self.assertEqual(self.call("GET", "/api/state")[1], {})

    def test_saving_and_removing_a_key(self):
        status, out = self.call("POST", "/api/key", {"key": "  sk-or-v1-abcdef123456  "})
        self.assertEqual((status, out["has_key"], out["key_source"]), (200, True, "saved"))
        cfg_path = ai.config_dir() / "config.json"
        self.assertEqual(json.loads(cfg_path.read_text())["api_key"], "sk-or-v1-abcdef123456")
        self.assertEqual(stat.S_IMODE(cfg_path.stat().st_mode), 0o600)
        status, out = self.call("POST", "/api/key", {"key": ""})
        self.assertEqual((out["has_key"], out["key_source"]), (False, None))

    def test_bad_keys_are_rejected(self):
        for key in ("short", "has space in the middle of it", "x" * 301, 123, None):
            self.assertEqual(self.call("POST", "/api/key", {"key": key})[0], 400, key)

    def test_saved_key_is_used_for_chats(self):
        self.call("POST", "/api/key", {"key": "sk-or-v1-fromsettings"})
        self.chat()
        self.assertEqual(self.mock.requests[0]["headers"]["Authorization"], "Bearer sk-or-v1-fromsettings")

    def test_models_lists_only_free_ones_with_names(self):
        status, out = self.call("GET", "/api/models")
        ids = [m["id"] for m in out["models"]]
        self.assertEqual(ids, ["a/model:free", "b/model:free"])  # free only, sorted by id
        self.assertEqual(out["models"][0]["name"], "a/model:free")  # falls back to the id when unnamed

    def test_model_list_failure_is_reported_not_raised(self):
        app = ai_web.App("http://127.0.0.1:1", "m", "s")
        with self.assertRaises(ai.APIError):
            app.free_models()


class LaunchTests(unittest.TestCase):
    def launch(self, executable):
        home = tempfile.mkdtemp()
        env = {k: v for k, v in os.environ.items() if not k.startswith("OPENROUTER")}
        env.update(XDG_CONFIG_HOME=home, PYTHONUNBUFFERED="1", NO_PROXY="127.0.0.1", no_proxy="127.0.0.1")
        proc = subprocess.Popen([sys.executable, str(executable), "--web", "--no-open", "--port", "0"],
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, env=env)
        self.addCleanup(lambda: (proc.send_signal(signal.SIGINT), proc.wait(timeout=10), proc.stdout.close()))
        line = proc.stdout.readline()
        self.assertIn("AI Chat is running at http://127.0.0.1:", line)
        url = line.split(" at ")[1].strip()
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        return json.loads(opener.open(url + "api/config", timeout=10).read()), opener.open(url, timeout=10).read()

    def test_ai_web_starts_and_serves_the_page(self):
        cfg, page = self.launch(ROOT / "ai.py")
        self.assertFalse(cfg["has_key"])
        self.assertIn(b"AI Chat", page)
        self.assertIn("Markdown", cfg["system"])  # the web default, not the terminal one

    def test_works_through_the_symlink_install_sh_creates(self):
        link = Path(tempfile.mkdtemp()) / "ai"
        link.symlink_to(ROOT / "ai.py")
        cfg, page = self.launch(link)
        self.assertIn(b"AI Chat", page)


if __name__ == "__main__":
    unittest.main()
