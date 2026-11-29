#!/usr/bin/env bash
# Double-click this file in Finder to open AI Chat in your browser.
# Keep the Terminal window open while you chat; close it (or press Ctrl-C) to stop.
cd "$(dirname "$0")" || exit 1

if ! command -v python3 >/dev/null 2>&1; then
  echo "Python 3 is required. Run this in Terminal, then double-click again:"
  echo "  xcode-select --install"
  read -r -p "Press Enter to close. "
  exit 1
fi

python3 ai.py --web
status=$?
if [ "$status" -ne 0 ]; then
  read -r -p "Something went wrong (see above). Press Enter to close. "
fi
exit "$status"
