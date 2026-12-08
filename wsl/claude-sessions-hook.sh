#!/bin/bash
# SessionStart, PermissionRequest, PreCompact and PostCompact hook of the ClaudeSessions tabs, writing where the app watches:
# $CLAUDE_SESSIONS_RECORDS, a Windows folder the app passes down through WSLENV. A tab started by an older
# app has no such variable: its session is still recorded in ~/.claude/session-tabs, its approvals are not.
# SessionStart: records which session runs in the tab, so the app follows /clear, /resume and forks, in
# <tab_id>.json; the app, not SessionEnd, removes the record.
# PermissionRequest, and PreToolUse of AskUserQuestion or ExitPlanMode (a question of Claude, a plan to
# approve, answered in the terminal like an approval): creates <tab_id>.approval, a one-shot signal the app
# reads and deletes. A PermissionRequest also offers the dialog to Conversations: the hook writes
# <tab_id>.request.json ({id, tool_name, tool_input, permission_suggestions, session_id}) and waits for
# <tab_id>.answer.json with the same id ({id, decision}), which ClaudeSessions writes when the user answers in
# Conversations; the decision goes back to Claude Code. Meanwhile the terminal shows the same dialog, and the
# first answer wins: the hook gives up once the transcript records a tool result, or after an hour. Without
# an answer it decides nothing, so Claude Code asks the user as usual.
# PreCompact: writes <tab_id>.compacting ({trigger, session_id, started_at}), since Claude Code writes nothing to
# the transcript until a compaction ends; PostCompact, and the SessionStart that follows a compaction, remove it.
# A compaction that is blocked, fails or is cancelled may leave it: Conversations stops counting it at the next
# transcript entry. Its stdout must stay empty: a PreCompact hook's output becomes instructions for the summary.
# Always exits 0.
# Input (stdin JSON): { session_id, transcript_path, cwd, hook_event_name, source, trigger }
# A session counts as a tab when CLAUDE_SESSIONS_TAB holds a UUID and the nearest ancestor named claude
# has the PID in CLAUDE_SESSIONS_TAB_PID (both set by claude-sessions-tab): a background copy or a
# nested claude inherits the variables but not the PID, and is ignored. Under no claude process at all, as in
# Claude Code's background daemon, it counts when the session recorded for the tab is it or continues in it.

tabs="${CLAUDE_SESSIONS_RECORDS:-$HOME/.claude/session-tabs}"
uuid='^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
input=$(cat)
field() { printf '%s' "$input" | jq -r --arg k "$1" '.[$k] // ""' 2>/dev/null; }

tab_session() {
  [[ "$CLAUDE_SESSIONS_TAB" =~ $uuid ]] && [[ "$CLAUDE_SESSIONS_TAB_PID" =~ ^[0-9]+$ ]] || return 1
  local pid=$PPID depth=0 comm
  while [ "$pid" -gt 1 ] && [ "$depth" -lt 64 ]; do
    comm=$(cat "/proc/$pid/comm" 2>/dev/null) || return 1
    if [ "$comm" = "claude" ]; then
      [ "$pid" = "$CLAUDE_SESSIONS_TAB_PID" ]
      return
    fi
    pid=$(awk '/^PPid:/ { print $2 }' "/proc/$pid/status" 2>/dev/null)
    [[ "$pid" =~ ^[0-9]+$ ]] || return 1
    depth=$((depth + 1))
  done
  continued_here
}

# A session carried on in a new one, as an automatic compaction does, may run in Claude Code's background daemon,
# under no claude process: it is the tab's when the session recorded for the tab is this one, or continues in it.
source "$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")/claude-sessions-continuation.sh"
continued_here() {
  follow_continuation "$tabs" "$CLAUDE_SESSIONS_TAB" "$(field session_id)" "$input"
}

# Offers the dialog to Conversations and waits for its answer, as described above; prints the decision.
offer() {
  local base="$tabs/$CLAUDE_SESSIONS_TAB" id tmp transcript start size deadline
  local request="$base.request.json" answer="$base.answer.json"
  id=$(cat /proc/sys/kernel/random/uuid 2>/dev/null) || return
  rm -f "$answer"
  tmp=$(mktemp "$tabs/.tmp.XXXXXX") || return
  if ! printf '%s' "$input" | jq -c --arg id "$id" \
      '{id: $id, tool_name, tool_input, permission_suggestions: (.permission_suggestions // null), session_id}' > "$tmp" 2>/dev/null; then
    rm -f "$tmp"
    return
  fi
  mv -f "$tmp" "$request"
  transcript=$(field transcript_path)
  start=$(stat -c %s "$transcript" 2>/dev/null || echo 0)
  deadline=$((SECONDS + 3600))
  while [ "$SECONDS" -lt "$deadline" ]; do
    if [ -f "$answer" ] && [ "$(jq -r '.id // ""' "$answer" 2>/dev/null)" = "$id" ]; then
      jq -c '{hookSpecificOutput: {hookEventName: "PermissionRequest", decision: .decision}}' "$answer" 2>/dev/null
      rm -f "$answer" "$request"
      return
    fi
    # Another request took the place of this one, or the app withdrew it.
    [ "$(jq -r '.id // ""' "$request" 2>/dev/null)" = "$id" ] || return
    size=$(stat -c %s "$transcript" 2>/dev/null || echo 0)
    if [ "$size" -gt "$start" ] && tail -c +"$((start + 1))" "$transcript" 2>/dev/null | grep -q '"tool_result"'; then
      break
    fi
    sleep 0.4
  done
  [ "$(jq -r '.id // ""' "$request" 2>/dev/null)" = "$id" ] && rm -f "$request"
}

hook_event=$(field hook_event_name)
event=$hook_event
if [ "$event" = "PreToolUse" ]; then
  case "$(field tool_name)" in AskUserQuestion|ExitPlanMode) event=PermissionRequest ;; *) exit 0 ;; esac
fi
case "$event" in
  SessionStart) ;;
  PermissionRequest|PreCompact|PostCompact) [ -n "$CLAUDE_SESSIONS_RECORDS" ] || exit 0 ;;
  *) exit 0 ;;
esac
[ "$CLAUDE_CODE_ENTRYPOINT" = "cli" ] || exit 0
[[ "$(field session_id)" =~ ^[A-Za-z0-9-]+$ ]] || exit 0
tab_session || exit 0

mkdir -p "$tabs"
if [ "$event" = "PermissionRequest" ]; then
  : > "$tabs/$CLAUDE_SESSIONS_TAB.approval"
  [ "$hook_event" = "PermissionRequest" ] && offer
  exit 0
fi
compacting="$tabs/$CLAUDE_SESSIONS_TAB.compacting"
if [ "$event" = "PreCompact" ]; then
  tmp=$(mktemp "$tabs/.tmp.XXXXXX") || exit 0
  if printf '%s' "$input" | jq -c --arg at "$(date -u +%Y-%m-%dT%H:%M:%S.%3NZ)" '{trigger, session_id, started_at: $at}' > "$tmp" 2>/dev/null; then
    mv -f "$tmp" "$compacting"
  else
    rm -f "$tmp"
  fi
  exit 0
fi
if [ "$event" = "PostCompact" ]; then
  rm -f "$compacting"
  exit 0
fi
[ "$(field source)" = "compact" ] && rm -f "$compacting"
tmp=$(mktemp "$tabs/.tmp.XXXXXX") || exit 0
if printf '%s' "$input" | jq --arg tab "$CLAUDE_SESSIONS_TAB" '{tab_id: $tab, session_id, cwd, transcript_path}' > "$tmp" 2>/dev/null; then
  mv -f "$tmp" "$tabs/$CLAUDE_SESSIONS_TAB.json"
else
  rm -f "$tmp"
fi
exit 0
