#!/usr/bin/env bash
# Installs the `ai` command by linking ai.py into ~/.local/bin (no sudo needed).
set -euo pipefail

here="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
bin_dir="${AI_BIN_DIR:-$HOME/.local/bin}"

if ! command -v python3 >/dev/null 2>&1 || \
   ! python3 -c 'import sys; sys.exit(sys.version_info < (3, 8))' >/dev/null 2>&1; then
  echo "Python 3.8+ is required."
  echo "On a Mac, run:  xcode-select --install   (then re-run this script)"
  exit 1
fi

chmod +x "$here/ai.py"
mkdir -p "$bin_dir"
ln -sf "$here/ai.py" "$bin_dir/ai"
echo "Linked $bin_dir/ai -> $here/ai.py"

case ":$PATH:" in
  *":$bin_dir:"*) ;;
  *)
    line="export PATH=\"$bin_dir:\$PATH\""
    rc="$HOME/.zshrc"   # zsh is the default shell on macOS
    echo
    echo "$bin_dir is not on your PATH yet."
    if [ -t 0 ]; then
      read -r -p "Add it to $rc? [Y/n] " reply
      if [[ ! "$reply" =~ ^[Nn] ]]; then
        grep -qsF "$line" "$rc" || printf '\n# added by the ai tool installer\n%s\n' "$line" >> "$rc"
        echo "Added. Open a new terminal tab (or run: source $rc)."
      fi
    else
      echo "Add this line to $rc:  $line"
    fi
    ;;
esac

echo
echo "Next: run  ai --setup  to save your OpenRouter API key, then  ai  to chat."
