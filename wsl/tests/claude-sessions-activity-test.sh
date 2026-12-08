#!/bin/bash
# Tests of the version lines of wsl/claude-sessions-activity. Each case runs the script with its own HOME;
# a copy of bash under HOME/.local/share/claude/versions/<version>, started through the HOME/.local/bin/claude
# link, stands for the tab's claude.
# Usage: wsl/tests/claude-sessions-activity-test.sh — prints one line per case and exits 1 when one fails.

set -u

script="$(cd "$(dirname "$0")/.." && pwd)/claude-sessions-activity"
work=$(mktemp -d)
fake=""
trap '[ -n "$fake" ] && kill "$fake" 2> /dev/null; rm -rf "$work"' EXIT
failures=0
tab="11111111-2222-3333-4444-555555555555"
session="66666666-7777-8888-9999-000000000000"

check() {
  if [ "$2" = "$3" ]; then
    printf 'ok   %s\n' "$1"
  else
    printf 'FAIL %s\n     attendu: %s\n     obtenu:  %s\n' "$1" "$3" "$2"
    failures=$((failures + 1))
  fi
}

line() {
  HOME="$1" "$script" "$tab" "$session" | sed -n "s/^$2=//p"
}

home="$work/home"
mkdir -p "$home/.local/share/claude/versions" "$home/.local/bin"
cp "$(command -v bash)" "$home/.local/share/claude/versions/9.9.9"
ln -s "$home/.local/share/claude/versions/9.9.9" "$home/.local/bin/claude"

check "installed= lit la version visée par ~/.local/bin/claude" "$(line "$home" installed)" "9.9.9"
check "running= est vide quand l'onglet n'a pas de claude" "$(line "$home" running)" ""

CLAUDE_SESSIONS_TAB="$tab" bash -c 'export CLAUDE_SESSIONS_TAB_PID=$$; exec "$0" -c "sleep 30; true"' "$home/.local/bin/claude" &
fake=$!
for _ in 1 2 3 4 5 6 7 8 9 10; do
  [ "$(cat "/proc/$fake/comm" 2> /dev/null)" = "claude" ] && pgrep -c -P "$fake" > /dev/null && break
  sleep 0.2
done
check "running= lit la version de l'exécutable du claude de l'onglet" "$(line "$home" running)" "9.9.9"
check "children= compte toujours les enfants du claude de l'onglet" "$(line "$home" children)" "1"
rm "$home/.local/share/claude/versions/9.9.9"
check "running= garde la version d'un exécutable supprimé depuis son lancement" "$(line "$home" running)" "9.9.9"
kill "$fake" 2> /dev/null
wait "$fake" 2> /dev/null
fake=""

elsewhere="$work/elsewhere"
mkdir -p "$elsewhere/.local/bin" "$elsewhere/opt"
cp "$(command -v bash)" "$elsewhere/opt/claude"
ln -s "$elsewhere/opt/claude" "$elsewhere/.local/bin/claude"
check "installed= est vide quand ~/.local/bin/claude vise hors du dossier des versions" "$(line "$elsewhere" installed)" ""

empty="$work/empty"
mkdir -p "$empty"
check "installed= est vide sans ~/.local/bin/claude" "$(line "$empty" installed)" ""

lookalike="$work/lookalike"
mkdir -p "$lookalike/.local/share/claude/versions-old" "$lookalike/.local/bin"
cp "$(command -v bash)" "$lookalike/.local/share/claude/versions-old/1.0.0"
ln -s "$lookalike/.local/share/claude/versions-old/1.0.0" "$lookalike/.local/bin/claude"
check "installed= est vide pour un dossier qui ne fait que commencer comme celui des versions" "$(line "$lookalike" installed)" ""

[ "$failures" -eq 0 ] || exit 1
