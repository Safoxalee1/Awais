# ai: a free AI assistant for your terminal

A small command-line AI tool that talks to [OpenRouter](https://openrouter.ai)'s free models.
It defaults to **NVIDIA Nemotron 3 Ultra (free)**. One file, no dependencies, and it works on
the Python that already ships with macOS.

```
$ ai "explain git rebase in two sentences"
$ cat crash.log | ai "what went wrong?"
$ ai -f server.py "find bugs in this"
$ ai                      # interactive chat
```

## Set up on your MacBook

1. **Get a free API key** at <https://openrouter.ai/settings/keys> (sign-in required; the free models do not need credits).
2. **Get the code and install:**
   ```bash
   git clone https://github.com/Safoxalee1/Awais.git
   cd Awais
   ./install.sh
   ```
   This links the `ai` command into `~/.local/bin` and offers to add that folder to your `PATH`.
   If macOS asks to install the Command Line Tools, accept (that's what provides `python3`), then run `./install.sh` again.
3. **Save your key** (stored in `~/.config/ai-tool/config.json`, readable only by you):
   ```bash
   ai --setup
   ```
   Or skip this and set `export OPENROUTER_API_KEY=sk-or-...` in `~/.zshrc`.
4. **Chat:** `ai`

Don't want to install anything? `python3 ai.py` works directly from the folder.

## Interactive mode

Run `ai` with no arguments. Answers stream in as they're generated. Press **Ctrl-C** to stop one early, and **Ctrl-D** or `/exit` to quit.

| Command | What it does |
|---|---|
| `/file PATH [question]` | Attach a text/code file (sent with your next message, or now if you add a question) |
| `/new` | Start a fresh conversation |
| `/retry` · `/undo` | Regenerate the last answer · remove the last exchange |
| `/copy` | Copy the last answer to the clipboard (`pbcopy`) |
| `/model [id]` | Show or switch the model |
| `/system [text]` | Show or set the system prompt |
| `/think` · `/stats` | Toggle showing the model's reasoning · token and timing stats |
| `/save [path]` · `/load PATH` | Save or restore a conversation (JSON) |

Multi-line input: start with `"""` and finish with `"""` on its own line (good for pasting code), or end a line with `\`.

## Options

```
ai [options] [prompt ...]
  -m, --model ID        use another model            (env: AI_MODEL)
  -s, --system TEXT     system prompt                (env: AI_SYSTEM)
  -f, --file PATH       attach a file (repeatable)
  -i, --interactive     keep chatting after the prompt is answered
  -t, --temperature N   --max-tokens N   --effort low|medium|high
  --think               show the model's reasoning
  --stats               show token counts and timing
  --list-free           list every free model on OpenRouter
```

Piped input is used as context: `git diff | ai "write a commit message"`.

## Using a different model

```bash
ai --list-free                       # see what's available
ai -m <model-id> "hello"             # try one
export AI_MODEL=<model-id>           # make it the default (put it in ~/.zshrc)
```

The default is `nvidia/nemotron-3-ultra-550b-a55b:free`. If that exact ID is ever renamed or
retired you'll get a "model not found" error with a pointer to `--list-free`; pick another ID from there.

## Good to know

- **Free models are rate limited** (per-minute and daily caps). The tool retries automatically on
  429/502/503/504 with backoff, and tells you when it gives up.
- **Free endpoints may log prompts.** Don't paste passwords, keys or private data.
- If you see a "data policy" 404, enable free models in your OpenRouter privacy settings:
  <https://openrouter.ai/settings/privacy>.
- If you installed Python from python.org and see a certificate error, run
  `Install Certificates.command` from `/Applications/Python 3.x/`.

## Development

```bash
python3 -m unittest discover -s tests -v
```

The tests run the real CLI (including the interactive chat, via a pseudo-terminal) against a
local mock of the OpenRouter API, so they need no network or API key.
