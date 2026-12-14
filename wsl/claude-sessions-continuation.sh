# Sourced by claude-sessions-hook.sh and claude-sessions-statusline: follows a tab's session into the one it continues
# in. When Claude Code carries a session on in a new one, as an automatic compaction does, the new session may run
# in Claude Code's background daemon, where no SessionStart of the tab records it: the tab's record still names the
# old session, whose transcript ends with {"type":"continued-in","continuedInSessionId":...}.
#
# follow_continuation <records folder> <tab> <session> <JSON with session_id, cwd, transcript_path>
# Succeeds when the tab's record names <session>, rewriting it first when the session it named continues in
# <session>; fails otherwise, a foreign session included.
follow_continuation() {
  local tabs=$1 tab=$2 session=$3 input=$4 record path last tmp
  record="$tabs/$tab.json"
  [ -n "$session" ] && [ -f "$record" ] || return 1
  [ "$(jq -r '.session_id // ""' "$record" 2>/dev/null)" = "$session" ] && return 0
  path=$(jq -r '.transcript_path // ""' "$record" 2>/dev/null)
  [ -f "$path" ] || return 1
  last=$(tail -c 4096 "$path" 2>/dev/null | tail -n 1)
  [ "$(printf '%s' "$last" | jq -r 'select(.type == "continued-in") | .continuedInSessionId // ""' 2>/dev/null)" = "$session" ] || return 1
  # ClaudeSessions watches the records: the tab follows, its terminal resumes this session next time, and
  # Conversations reads its transcript and status line. Not before the new session's transcript exists, as when
  # the view of the agents opens a session that has written nothing yet: Conversations would find no conversation.
  # The status line, which refreshes all the time, rewrites the record once it does.
  [ -f "$(printf '%s' "$input" | jq -r '.transcript_path // ""' 2>/dev/null)" ] || return 0
  tmp=$(mktemp "$tabs/.tmp.XXXXXX") || return 0
  # The status line's cwd follows the shell's cd: its project folder, when it gives one, is where the session began.
  if printf '%s' "$input" | jq --arg tab "$tab" '{tab_id: $tab, session_id, cwd: (.workspace.project_dir // .cwd), transcript_path}' > "$tmp" 2>/dev/null; then
    mv -f "$tmp" "$record"
  else
    rm -f "$tmp"
  fi
  return 0
}
