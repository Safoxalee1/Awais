# ai: a free ChatGPT-style assistant for your Mac

Chat with OpenRouter's free models (default: **NVIDIA Nemotron 3 Ultra, free**) in a ChatGPT-style
browser interface, or straight from the terminal. No dependencies to install: it runs on the
Python that already ships with macOS.

```
$ ai --web                # opens the chat interface in your browser
$ ai "explain git rebase" # or just ask from the terminal
```

## Set up on your MacBook

1. **Get a free API key** at <https://openrouter.ai/settings/keys> (sign-in required; the free models do not need credits).
2. **Get the code and install:**
   ```bash
   git clone https://github.com/Safoxalee1/Awais.git
   cd Awais
   ./install.sh
   ```
   This adds the `ai` command (in `~/.local/bin`) and offers to put that folder on your `PATH`.
   If macOS offers to install the Command Line Tools, accept (that's what provides `python3`) and run `./install.sh` again.
3. **Start chatting:**
   ```bash
   ai --web
   ```
   Your browser opens at <http://127.0.0.1:8765>. On first run the page asks for your API key.

Prefer clicking? Double-click **`AI Chat.command`** in Finder instead. It needs no install step. (If macOS
says it can't verify the file, right-click it, choose Open, and confirm once.)

## The web interface

A ChatGPT-style interface that runs locally on your Mac:

- Streaming answers with rendered Markdown: headings, lists, tables, links, and code blocks with syntax colors and a **Copy code** button
- Sidebar with your chat history, grouped by date, with search, rename and delete
- **Stop** a running answer, **regenerate** it, or **edit** an earlier message and continue from there
- Model picker with the full list of free OpenRouter models (or paste any model ID)
- The model's reasoning in a collapsible "Thought for 4s" section
- Attach text or code files (button or drag and drop), up to 200 KB each
- Light, dark or system theme; works on a phone-sized window too
- Settings for custom instructions, temperature and reasoning effort
- Shortcuts: `Enter` send, `Shift+Enter` new line, `Cmd+Shift+O` new chat, `Esc` stop, `/` focus the message box

**Privacy and safety.** The server listens on `127.0.0.1` only, so nothing else on your network can reach
it, and it rejects requests that don't come from its own page. Your API key stays on the server side and is
never sent to the browser. Chats are stored in `~/.config/ai-tool/web-state.json` (readable only by you).

Options: `ai --web --port 9000` to pick a port, `ai --web --no-open` to skip opening the browser.
Press `Ctrl-C` in the terminal to stop it.

## In the terminal

```
$ ai                      # interactive chat
$ ai "explain git rebase in two sentences"
$ cat crash.log | ai "what went wrong?"
$ git diff | ai "write a commit message"
$ ai -f server.py "find bugs in this"
```

In the interactive chat, answers stream in as they're written and **Ctrl-C** stops one. Type `/help` for the
commands (`/file`, `/new`, `/retry`, `/undo`, `/copy`, `/model`, `/system`, `/think`, `/stats`, `/save`,
`/load`, `/exit`). Start a message with `"""` for multi-line input.

```
ai [options] [prompt ...]
  -m, --model ID        use another model            (env: AI_MODEL)
  -s, --system TEXT     system prompt                (env: AI_SYSTEM)
  -f, --file PATH       attach a file (repeatable)
  -i, --interactive     keep chatting after the prompt is answered
  -t, --temperature N   --max-tokens N   --effort low|medium|high
  --think               show the model's reasoning
  --stats               show token counts and timing
  --web  --port N  --no-open
  --setup               save your API key from the terminal
  --list-free           list every free model on OpenRouter
```

## Using a different model

Pick one from the model menu in the web interface, or from the terminal:

```bash
ai --list-free                       # see what's available
ai -m <model-id> "hello"             # try one
export AI_MODEL=<model-id>           # make it the default (put it in ~/.zshrc)
```

The default is `nvidia/nemotron-3-ultra-550b-a55b:free`. If that exact ID is ever renamed or retired you'll
get a "model not found" message; choose another from the list.

## Good to know

- **Free models are rate limited** (per-minute and daily caps). The tool retries automatically on
  429/502/503/504 with backoff, and tells you when it gives up.
- **Free endpoints may log prompts.** Don't paste passwords, keys or private data.
- If you see a "data policy" 404, enable free models in your OpenRouter privacy settings:
  <https://openrouter.ai/settings/privacy>.
- If you installed Python from python.org and see a certificate error, run
  `Install Certificates.command` from `/Applications/Python 3.x/`.
- The API key is read from `OPENROUTER_API_KEY` first, then from the key saved by `ai --setup` or the web settings.

## Development

```bash
python3 -m unittest discover -s tests -v
```

The tests run the real CLI and the web server (including the interactive chat via a pseudo-terminal)
against a local mock of the OpenRouter API, so they need no network or API key.
