#!/bin/bash
# Set up the WSL side of ClaudeSessions: link the tab launcher, the activity probe and the consigne
# command into ~/.local/bin (ollama-connector, the local model's chat, comes from ~/Projets/ollama-local),
# link the hook into ~/.claude/hooks and every skill of skill/ into ~/.claude/skills, create
# ~/.claude/consignes, and register the hook for SessionStart, PermissionRequest and the PreToolUse of
# AskUserQuestion and ExitPlanMode in ~/.claude/settings.json
# (a copy of the previous file is kept as settings.json.bak). A status line command already set is wrapped by
# claude-sessions-statusline, which shows the same and keeps a copy for Conversations; the original command
# is kept in ~/.claude/session-status/command. Running it again changes nothing.
set -euo pipefail

here=$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)
repo=$(dirname "$here")
settings="$HOME/.claude/settings.json"
command='bash "$HOME/.claude/hooks/claude-sessions-hook.sh"'

command -v jq > /dev/null || { echo "jq is missing: sudo apt install jq" >&2; exit 1; }
command -v claude > /dev/null || echo "warning: claude is not on this shell's PATH; the launcher runs it from a login shell" >&2

mkdir -p "$HOME/.local/bin" "$HOME/.claude/hooks" "$HOME/.claude/skills" "$HOME/.claude/consignes"
ln -sfn "$here/claude-sessions-tab" "$HOME/.local/bin/claude-sessions-tab"
ln -sfn "$here/claude-sessions-activity" "$HOME/.local/bin/claude-sessions-activity"
ln -sfn "$here/claude-sessions-hook.sh" "$HOME/.claude/hooks/claude-sessions-hook.sh"
ln -sfn "$here/consigne" "$HOME/.local/bin/consigne"
ln -sfn "$here/claude-sessions-statusline" "$HOME/.local/bin/claude-sessions-statusline"
for skill in "$repo"/skill/*/; do ln -sfn "${skill%/}" "$HOME/.claude/skills/$(basename "$skill")"; done

[ -f "$settings" ] || echo '{}' > "$settings"
# Each entry is an event, with after a colon the matcher of its tools: PreToolUse only for the tools that wait
# for the user's answer in the terminal, a question of Claude or a plan to approve. PreCompact and PostCompact
# tell Conversations that a compaction is under way.
for entry in SessionStart PermissionRequest 'PreToolUse:AskUserQuestion|ExitPlanMode' PreCompact PostCompact; do
  event=${entry%%:*}
  matcher=""
  [[ "$entry" == *:* ]] && matcher=${entry#*:}
  if jq -e --arg e "$event" --arg m "$matcher" --arg c "$command" '[.hooks[$e][]? | select((.matcher // "") == $m) | .hooks[]?.command] | index($c)' "$settings" > /dev/null; then
    echo "hook already registered for $entry in $settings"
  else
    cp "$settings" "$settings.bak"
    tmp=$(mktemp "$settings.XXXXXX")
    timeout=10
    [ "$event" = "PermissionRequest" ] && timeout=3600
    jq --arg e "$event" --arg m "$matcher" --arg c "$command" --argjson t "$timeout" \
      '.hooks[$e] += [(if $m == "" then {} else {matcher: $m} end) + {hooks: [{type: "command", command: $c, timeout: $t}]}]' "$settings" > "$tmp"
    mv -f "$tmp" "$settings"
    echo "hook registered for $entry in $settings (previous file: $settings.bak)"
  fi
done
# The PermissionRequest hook waits for an answer from Conversations: an older registration's 10 seconds would cut it.
if jq -e --arg c "$command" '[.hooks.PermissionRequest[]?.hooks[]? | select(.command == $c and (.timeout // 0) < 3600)] | length > 0' "$settings" > /dev/null; then
  cp "$settings" "$settings.bak"
  tmp=$(mktemp "$settings.XXXXXX")
  jq --arg c "$command" '(.hooks.PermissionRequest[]?.hooks[]? | select(.command == $c) | .timeout) = 3600' "$settings" > "$tmp"
  mv -f "$tmp" "$settings"
  echo "PermissionRequest hook given an hour in $settings (previous file: $settings.bak)"
fi
wrapper='bash "$HOME/.local/bin/claude-sessions-statusline"'
current=$(jq -r '.statusLine.command // empty' "$settings")
if [ "$current" = "$wrapper" ]; then
  echo "status line already wrapped in $settings"
elif [ -z "$current" ]; then
  echo "no status line command in $settings: nothing to wrap, Conversations shows no status line"
else
  mkdir -p "$HOME/.claude/session-status"
  printf '%s\n' "$current" > "$HOME/.claude/session-status/command"
  cp "$settings" "$settings.bak"
  tmp=$(mktemp "$settings.XXXXXX")
  jq --arg w "$wrapper" '.statusLine.type = "command" | .statusLine.command = $w' "$settings" > "$tmp"
  mv -f "$tmp" "$settings"
  echo "status line wrapped in $settings; original command kept in $HOME/.claude/session-status/command (previous file: $settings.bak)"
fi
echo "launcher: $HOME/.local/bin/claude-sessions-tab -> $here/claude-sessions-tab"
echo "activity: $HOME/.local/bin/claude-sessions-activity -> $here/claude-sessions-activity"
echo "hook:     $HOME/.claude/hooks/claude-sessions-hook.sh -> $here/claude-sessions-hook.sh"
echo "consigne: $HOME/.local/bin/consigne -> $here/consigne"
for skill in "$repo"/skill/*/; do echo "skill:    $HOME/.claude/skills/$(basename "$skill") -> ${skill%/}"; done
echo "folder:   $HOME/.claude/consignes"
