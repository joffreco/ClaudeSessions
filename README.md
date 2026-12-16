# ClaudeSessions

## Overview

`claude-sessions` is a Windows desktop app that holds the Claude Code sessions of WSL. It opens several windows, each with several tabs, and each tab runs one Claude Code session in a WSL directory. A closed window can be reopened with its tabs, which resume their sessions. After a reboot, the windows, their tabs and their sessions come back on their own.

As in Windows Terminal, the tab strip is the title bar: its empty part moves the window, a double-click maximizes it, and Windows 11 shows its snap layouts over the maximize button. The **☰** menu sits after the `+` button. The tabs share the width of the strip equally; once they no longer fit, they keep a narrow width and scroll with the **◀** **▶** arrows or the wheel, without a scroll bar, and the selected tab is brought into view.

The terminal is the Windows Terminal WPF control (same renderer as Windows Terminal), connected to the session through ConPTY. The app is C# / .NET 10 WPF; it is built from WSL and runs on Windows.

A second executable, `Consignes.exe`, ships in the same folder: it shows the step-by-step instructions (consignes) that Claude Code sessions deposit for you, grouped by tab (see [Consignes](#consignes)). It has no installer or update of its own; both go through ClaudeSessions.

A third app, Conversations (`Conversations\ConversationsAvalonia.exe`, the Avalonia app the Android phone also runs), shows the conversation of each tab as a chat, read from the session transcripts, with a field to write to the session; ClaudeSessions types what is written there into the tab (see [Conversations](#conversations)).

## Current Behavior Summary

| Action | Behavior |
|--------|----------|
| First start | Opens one window with one tab in the default directory. |
| Start | Reopens the windows that were open, at their place (saved in device pixels, so a window comes back exactly where it was on each monitor, whatever its scaling); a tab starts its session the first time it is shown. |
| Close a window, others open | Ends its sessions and lists it under **Fenêtres fermées** in the menu, from where it reopens with its tabs or is forgotten. |
| Close the last window | Quits; that window comes back at the next start. |
| **Quitter** (menu) | Saves and quits; every open window comes back at the next start. |
| **Vérifier les mises à jour** (menu) | Pulls the repository the apps were installed from and compares commits; when they differ and you confirm, publishes, quits and comes back as the new version with every open window. A running Consignes is closed and started again. |
| **Consignes (N non lues)** (menu) | Starts `Consignes.exe`, or brings the running one to the front; the entry shows the number of unread consignes when there are some. |
| Remote desktop or console reconnection | Every session repaints its screen (Ctrl+L), the shown tab at once and the others when shown, since the reconnection leaves the terminals black. |
| Windows logoff or shutdown | Saves at once, without reading WSL; every open window comes back at the next logon. |
| `/exit` in a tab | Closes the tab and keeps it among the 10 last closed tabs. |
| Session fails (exit code other than 0) | Keeps the tab with a banner: **Reprendre**, **Nouvelle session ici**, **Fermer**. |
| `/clear`, `/resume`, fork in a tab | Followed: the tab resumes the new session next time. |
| Tab idle for the chosen delay (**☰ → Veille des onglets inactifs**) | The tab sleeps: its session is stopped to free its memory, and the tab shows « Session en veille » with a **Réveiller** button. Showing the tab, or **Réveiller**, resumes the session; **☰ → Réveiller tous les onglets** resumes, in every open window, the sessions of the tabs asleep or not shown since the start, one per second, without changing the selected tab. See [Idle tabs sleep](#idle-tabs-sleep). |
| Tab on an older Claude Code than the installed one (**☰ → Veille des onglets d'une ancienne version**, on by default) | The tab sleeps once per installed version, so that it resumes on the new one. See [Tabs on an older Claude Code](#tabs-on-an-older-claude-code). |
| A session finishes working while you do not watch it | Its tab turns green until you show it; when its window is not active, the window's taskbar button also gets a green dot until you click any window of the app. |
| A session asks for an approval while you do not watch it | Its tab turns orange until you show it; when its window is not active, the taskbar button gets an orange dot at once, until you click any window of the app. |

A tab resumes its session when a transcript of it exists (`~/.claude/projects/*/<session>.jsonl`), else it starts a new session under the same id. The tab title is the title the session sets, else the folder name. As in Windows Terminal, the tab shows the state mark Claude Code puts in front of its title: a green ✳ while the session waits for you, a spinner while it works. The mark is not saved, so a tab whose session has not started yet shows the title alone. The selected tab's title is in bold.

A session finishes working when its spinner gives way to the ✳. If that happens in a hidden tab, or in the shown tab of a window that is not active, the tab gets a green background until you show it in an active window; the window's taskbar button also gets a green dot when the window is not active and the session stayed idle for 1.5 seconds. A click anywhere in the app, even in a window already active, or the activation of one of its windows removes the dot of every window at once; so does the end of the wait of all its tabs. The green tabs stay green until you show them. Windows does not draw the dot when the taskbar uses small icons. A session that starts idle, as a resumed one does, has finished nothing and is not signalled. Orange takes precedence over green, on the tab and on the dot, and only showing the tab ends it, since only you can answer.

These states are the same everywhere: ClaudeSessions publishes each tab's spinner and color in `tab-states.json`, and every Conversations, on this computer or on a phone through the bridge, paints its tabs from it. Showing a tab in a Conversations that is in front counts as showing it here: its green or orange goes in every app. The orange is only a signal: what blocks the messages is a dialog still waiting for its answer (see below), wherever it was answered.

The app learns about `/clear`, `/resume` and forks from the `SessionStart` hook `wsl/claude-sessions-hook.sh`, which records the session of each tab in `%LOCALAPPDATA%\ClaudeSessions\session-tabs\<tab_id>.json`. The app gives the hook this folder through the `CLAUDE_SESSIONS_RECORDS` variable and `WSLENV`, watches it, and follows a change as soon as it happens, then saves; a `/clear` done just before a shutdown is therefore kept. It also reads the records every 30 seconds and when a window closes or the app quits, in case a notification was missed; when a read fails, the tab keeps its last known session. The same hook, on `PermissionRequest`, creates `<tab_id>.approval` in that folder, which the app reads and deletes; it decides nothing, so Claude Code asks you as usual. On `PreCompact` it writes `<tab_id>.compacting` (`trigger`, `session_id`, `started_at`), since Claude Code writes nothing to the transcript until a compaction ends; `PostCompact`, and the `SessionStart` with source `compact`, remove it.

### Idle tabs sleep

**☰ → Veille des onglets inactifs** chooses a delay: 1, 2, 4, 8 or 24 hours, or **Jamais** (the default). The choice applies to every window and is kept as `suspendAfterHours` in `preferences.json`. Every 30 seconds, the app puts a tab to sleep when all of these hold:

- its session waits for you (✳ in the title);
- the tab is not shown in an active window, and you have neither looked at it nor typed in it for the delay;
- the session wrote no transcript in the delay, subagents and workflows included, and its own `claude` has no child process (background command, monitor, running tool), as read in WSL by `wsl/claude-sessions-activity`.

A tab whose probe fails is left awake. A sleeping tab keeps its place and its session id; waking it resumes the session.

**☰ → Mettre l'onglet en veille** puts the shown tab to sleep at once, with the note « mise en veille à la demande ». The entry is greyed out while the session works (spinner in the title) or has not started; the delay, the probe and the draft check do not apply, so a prompt you typed and did not send is lost.

**Clic droit** on a tab header offers **Mettre en veille**, or **Réveiller** when it sleeps (the session starts without the tab being shown), and **Mettre en veille les autres onglets** for the others of the window. `Ctrl+Shift+S` does the same for the shown tab, toggling it. As with the ☰ entry, a tab goes to sleep only while its session waits for you.

### Tabs on an older Claude Code

Claude Code updates do not reach a session already running. A tab is put to sleep once per installed version when all of these hold: its session runs a Claude Code older than the installed one (`running=` and `installed=` in the output of `wsl/claude-sessions-activity`), the tab is hidden and was not looked at or typed in lately, its session waits for you (✳) with no child process, its transcript was quiet for 2 minutes, no prompt is typed and unsent, and no question is pending. Showing the tab then resumes the session on the new version. **☰ → Veille des onglets d'une ancienne version** turns this off; the choice is kept as `sleepOutdatedTabs` in `preferences.json` (on when missing).

## Keyboard Shortcuts

| Keys | Action |
|------|--------|
| `Ctrl+Shift+T` | New tab in the directory of the current tab |
| `Ctrl+Shift+O` | New tab in a chosen directory |
| `Ctrl+Shift+W` or middle click | Close the tab (tabs have no close button, so a stray click never ends a running session) |
| `Ctrl+Shift+R` | Reopen the last closed tab |
| `Ctrl+Shift+N` | New window |
| `Ctrl+Shift+P` | Jump to a tab of any window: type to filter on the title or the folder, `↑` `↓` to move, `Enter` to go, `Esc` to cancel; tabs asking for an approval come first, then finished sessions |
| Drag a tab | Move it within its window; the new order is saved at once |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | Next / previous tab; its session starts, if it sleeps or never started, once the tab stayed selected for 400 ms |
| `Ctrl+Shift+S` | Put the shown tab to sleep, or wake it when it sleeps |
| `Ctrl+Shift+C` / `Ctrl+Shift+V` | Copy the selection / paste |
| `Ctrl+=` / `Ctrl+-` or `Ctrl`+wheel | Zoom in / out, one point at a time, in every window; the size is kept at the next start |
| `Ctrl+0` | Back to the `fontSize` of `settings.json` |
| `Enter` | Resume a failed session, while its banner is shown |

Every other key goes to the session.

The app follows the Windows app mode (light or dark) live: the tab strip and window chrome repaint at once, and the **☰** menu and the dialogs take the matching Fluent theme when they open. The terminals follow it live too, with the Windows Terminal color schemes: Campbell in dark mode, One Half Light in light mode. The selected tab takes the terminal background, and a sleeping tab takes the mode in force when it wakes. Claude Code's own theme is chosen with `/theme` inside a session.

## Consignes

`Consignes.exe` lists the procedures that Claude Code sessions deposit for you. A session writes a procedure as a Markdown file with the `consigne` command in WSL; the app lists it under the ClaudeSessions tab of that session, renders it with a **Copier** button on each code block and boxes to tick, and counts the unread ones in its title. A consigne you are done with is archived. The app reads `~/.claude/consignes` through `\\wsl.localhost\<distro>` and the ClaudeSessions `workspace.json` to name and place each session's consignes. Nothing is written back to the consignes except by the archive and by tick events (see Callback on a ticked step).

| Action | Behavior |
|--------|----------|
| Start | Reads the consignes and refreshes every `consignesPollSeconds` (2 by default); one instance runs per Windows session, a second launch brings the running window to the front. |
| Left tree | One node per ClaudeSessions tab, named after the tab title, else the title recorded by the session, else the folder of its `cwd`. The most recently updated group comes first. |
| Consigne outside a tab | Grouped by the folder of its `cwd`, labelled `<folder> (hors onglet)`. |
| Tab closed in ClaudeSessions | Its group moves under **Onglets fermés**. |
| Unread | A consigne is unread until opened, and again when its file is updated; it shows a ● and a bold title. The window title reads `Consignes (N)` for N unread consignes. |
| Status `en-revision` | Shown with an **en révision** badge and « ne pas exécuter » in the header, until the session deposits it again as `prete`. |
| Code block | Rendered with a **Copier** button that puts the block on the clipboard. |
| Task (`- [ ] …`) | Rendered as a box; ticks are kept per consigne in `consignes-state.json`. A box already `[x]` in the file shows ticked. |
| Task marked `<!-- callback -->` | Shows a 🔔; ticking it tells the session (see below). |
| Heading (`#`, `##`, …) | Starts with a chevron that folds or unfolds its section, down to the next heading of the same level or higher. A section whose steps are all ticked shows a ✓ and folds by itself; a heading ending with `<!-- folded -->` is folded from the start. A chevron click is kept in `consignes-state.json`, per heading text, and wins over both. While a section's body is on screen and its heading has scrolled past the top, the heading stays pinned at the top of the pane, one line per level, with its chevron (folding from there brings the heading back into view); a click on the pinned text scrolls back to the heading. |
| `<!-- result: <name> -->` on its own line | A box to paste a result in, such as the rows of a SQL query, and a « Envoyer à la session » button (see below). The text sent stays in the box. |
| **Archiver** | Moves the consigne to the `archive/` folder of its session, with its event files. |
| **☰ → Ouvrir le dossier des consignes** | Opens `~/.claude/consignes` in Explorer. |
| **☰ → Quitter** | Quits. |

A consigne that was deposited again under the same id replaces the previous version in place and comes back as unread. Markdown is rendered for what a session writes: headings, paragraphs, lists, task lists, quotes, rules, pipe tables, fenced code and inline styles.

`<key>` in `~/.claude/consignes/<key>/<id>.md` is the `tab_id` of the ClaudeSessions tab, which stays the same through `/clear` and `/resume`. Outside a tab it is `_sans-onglet/<folder of the cwd>`. A consigne has a front matter (`title`, `status`, `tab_id`, `tab_title`, `session_id`, `cwd`, `created`, `updated`) followed by the body. Archived ones are in `~/.claude/consignes/<key>/archive/`.

### Depositing a consigne

```bash
consigne put --title "<title>" [--id <id>] [--status en-revision|prete] <<'CONSIGNE'
<Markdown>
CONSIGNE
consigne list
consigne done <id>
consigne wait <id|file.md> [--timeout <seconds>]
```

- `put` reads the Markdown on stdin and writes `<id>.md` atomically. Without `--id`, the id is a slug of the title followed by the time. An id matches `[a-z0-9][a-z0-9-]{0,63}`. The status defaults to `prete`. Depositing again with the same id keeps `created` and updates `updated`. It prints `id:`, `fichier:` and `callbacks:` (the number of marked tasks and result fields). A missing title, a bad id or status, or an empty body fails with code 2.
- `list` prints the id, status and title of the consignes of the current session.
- `done` archives a consigne with its event files.
- `wait` blocks until a marked step is ticked (see below).
- The tab of a session is known from `CLAUDE_SESSIONS_TAB` and `CLAUDE_SESSIONS_TAB_PID`, set by ClaudeSessions; a nested or background `claude` does not own the tab and files its consignes by folder.

The skill `skill/consignes/SKILL.md`, linked by `wsl/setup.sh`, tells sessions to deposit every procedure they hand you, in addition to showing it in the answer, and to put a `<!-- result: <name> -->` field where they need output pasted back. The skill `skill/breakpoint-consignes/` builds on it: it prepares and drives a hand-test suite at a breakpoint, one consigne per gesture, with helper scripts for the debugger, SQL Server and Extended Events.

### Callback on a ticked step

A task ending with `<!-- callback -->` wakes the session when you tick it:

```markdown
- [ ] Lancer la migration <!-- callback -->
```

The app appends a line `{"index":…,"text":…,"at":…}` to `<id>.events.jsonl`. The session runs `consigne wait <file>` in the background; it prints `Étape N cochée : <text>` for each line it has not seen and exits. Unticking sends nothing. If the line cannot be written, the app shows an error and leaves the box unticked.

| Exit code | Meaning |
|-----------|---------|
| 0 | One or more marked steps were ticked, or results sent. |
| 1 | No consigne at that path or id when `wait` starts. |
| 2 | Bad usage, id or file. |
| 3 | The consigne was archived. |
| 4 | No tick within the timeout (3600 s by default). |

Ticks made while no `wait` runs are not lost: the next `wait` gives them at once, tracked in `<id>.events.seen`.

### Pasted results

A line `<!-- result: <name> -->` (name `a-z0-9-`; without a name the field is `resultat-<n>`) becomes a field where you paste what the session asked for, then click **Envoyer à la session**. The app appends `{"kind":"result","name":…,"text":…,"at":…}` to the same `<id>.events.jsonl`, and `wait` prints `Résultat « <name> » collé :` followed by the text. Sending again sends the new text. A field counts in `callbacks:`, so the session's `wait` is already running.

## Conversations

`Conversations.exe` (trial) is laid out as Consignes: a ☰ menu and the tabs of the open ClaudeSessions windows on the left, grouped by window, each under its name or « Fenêtre N » (the ✎ beside it, or « Renommer la fenêtre » in its menu, names it: `Enter` or a click elsewhere keeps the name, `Escape` cancels, an empty name gives « Fenêtre N » back; ClaudeSessions keeps it in `workspace.json`, so the phone shows it too); on the right the selected tab's conversation, read in a column centered in the window with the field under it, as in the Claude app, your messages in rounded bubbles against its right edge (the last one stays pinned at the top, three lines at most, once it scrolled out; a click goes back to it), the replies rendered in Markdown as in Consignes (a **Copier** button on each code block), the reasoning and the tool calls folded (« 3 outils : Bash, Read »), commands, command output, and the compaction mark. It is started from its Start menu shortcut; a second launch brings the running one to the front.

The field at the bottom writes to the tab's session. When Claude Code suggests a prompt, drawn faint in its empty field, the field shows it as its placeholder instead of « Écrire à la session », with a **Prendre la suggestion** button: `Tab` or the button puts it in the field without sending it, and `Enter` on the empty field does nothing. ClaudeSessions reads the suggestion from the terminal screen every 2 seconds for idle tabs (`ClaudePromptField.Suggestion`; the hints `Try "…"` and « Press up to edit queued messages » are not suggestions), publishes it in `tab-states.json` as `suggestion`, cut to 500 characters, and drops it once the tab works again. `Enter` sends, `Shift+Enter` starts a new line, and each tab keeps its own draft. Conversations hands the message to ClaudeSessions through a local named pipe of the current user (`ClaudeSessions.Commands`), and ClaudeSessions types it into the tab's terminal as a bracketed paste, then presses Enter. Nothing is sent while Claude Code shows a dialog, an approval, a question (`AskUserQuestion`) or a plan approval (`ExitPlanMode`), since the message would land in it: Conversations reads the question from the transcript and keeps the draft, and ClaudeSessions refuses the message as long as the hook's request `<tab_id>.request.json` exists, that is until the dialog is answered, from Conversations or in the terminal (a request older than 65 minutes, left by a hook that was killed, is ignored); nor to a tab whose session does not run (asleep, or not shown since ClaudeSessions started). ClaudeSessions reads the field of Claude Code on the terminal's screen, rebuilt from the session's output (`TerminalScreen`, `ClaudePromptField`): it types nothing into a field that already holds text, which the message would join, and after Enter the field must be empty, else Enter is pressed once more, then the message is reported as not submitted. Either way, **Vider le champ du terminal** under the field empties it, by Escape twice, refused while Claude works. The line under the field tells what happened. Approvals and the other menus of Claude Code stay in ClaudeSessions; `/rewind` does not (see below).

**Nouvelle fenêtre**, next to ☰, asks ClaudeSessions for a new window with one tab in the default folder; a right click on a window of the list offers **Nouvel onglet dans cette fenêtre**, in the folder of its selected tab. The new tab is selected in Conversations as soon as ClaudeSessions saves it, within 3 seconds. These go through the same pipe, `ClaudeSessions.Commands`.

A message appears at once in grey, marked as being sent, until Claude Code writes it to the transcript (at the start of the turn, or at the end of the current one when the session is busy, or when a command such as `/compact` ends, Claude Code holding it meanwhile in its queue, which the transcript's `queue-operation` lines show). Those lines also give the messages waiting in that queue, typed here or in the terminal: they show in grey at the end of the conversation, marked « En attente · part à la fin du tour », until Claude Code takes them; the notices it queues for background agents (`task-notification`, `agent-message`) are left out. A message still missing once the session is idle and its queue empty is marked as not taken and given back to the field; if Claude Code takes it in after all, it leaves the field, unless you changed it. The view reads the transcript every 250 ms for a few seconds after a send. The final response of each turn, the text after the last tool call, is set apart behind a thin muted rule, with the time the transcript gives it, with the day when it is not today; the text written between tool calls, the progress updates, is smaller, in the same color as the answers, without a time. `Space` in the empty field turns on the voice typing of Windows (Conversations presses `Win+H` for you), as Space does in Claude Code; it stays on after a send with `Enter`, and `Space` turns it off. Windows does not tell whether voice typing listens: when it stops by itself, after a long silence, the next `Space` turns it back on; `Escape` resets the state. `Ctrl+V` or `Shift+Insert` with an image in the clipboard, image files pasted or dropped on the field, saves each image as a PNG in `~/.claude/session-images/` and shows a thumbnail above the field, with ✕ to remove it; sending adds the images' paths to the message, one per line, as Claude Code reads an image from its path, and the conversation shows the image under the message. Typing `/` opens a list of the built-in commands and of the session's skills, as Claude Code listed them to the model (`skill_listing` in the transcript), with the typed part in bold: the arrows move, `Tab` or `Enter` completes, `Escape` closes. A slash or `!` command on one line is typed key by key, since Claude Code only recognises them typed. A command that opens a menu of Claude Code (`/resume`, `/config`, `/usage`, `/model` without a model, and the like) is sent, then the **Terminal** window opens: the screen of the tab's terminal, read every half second from a screen ClaudeSessions rebuilds from the session's output (`screen` command, `TerminalScreen`), scaled down to fit, with buttons for the arrows, Enter, Escape, Tab, Shift+Tab and Backspace; the keys and characters typed in the window go to the terminal too (`key` and `type` commands), and **Afficher dans ClaudeSessions** shows the tab itself. The **Terminal** button in the header (`Ctrl+Shift+G`) opens it at any time. The Android app has the same panel, drawn over the conversation, with a field for the characters to type. A finger selects as on Android (`SpanSelection.Touch.cs`): a swipe only scrolls, a long press selects the word under it (held 300 ms past Android's own long press, about 0.7 s, the finger still), two handles move either end of the selection across blocks and messages, the view scrolling when one goes past its edge, and a bar above offers **Copier** and **Tout sélectionner** (the whole messages it touches); a tap elsewhere ends it, and there is only ever one. A long press on one of your own messages keeps its menu (**Revenir à avant ce message…**, **Copier le message**). The unfolded card of a tool call cuts its command and its output at 4 000 characters, to keep the scrolling light; **Afficher tout** under a cut text shows it whole.

**Answering Claude Code** happens in Conversations too. When a session waits on a dialog, a card above the field shows it: a question of Claude (`AskUserQuestion`) with its choices, as radio buttons, or boxes to tick when several are allowed, and « Autre » with a field for free text; a plan (`ExitPlanMode`) in Markdown, with **Approuver, en mode auto**, **Approuver, en validant chaque modification**, or a field to say what to change; or the permission to run a tool, with what it would run, **Oui**, **Oui, et ne plus demander** when Claude Code offers it, and **Non** with an optional reason told to Claude. The terminal shows the same dialog meanwhile, and the first answer wins. It works through the `PermissionRequest` hook: for each dialog, `wsl/claude-sessions-hook.sh` writes `<tab_id>.request.json` next to the hook records (`{id, tool_name, tool_input, permission_suggestions, session_id}`) and waits up to an hour for `<tab_id>.answer.json` with the same id, which ClaudeSessions writes when Conversations sends the answer (`answer` command, `PermissionPromptFiles`); the hook hands its decision to Claude Code, and gives up as soon as the transcript records a tool result, the dialog having been answered in the terminal. A plan is the exception: Claude Code ignores a hook that approves a plan, so ClaudeSessions presses the key of « Yes » in the dialog after reading it in the terminal's last output (`approveplan` command); asking for changes goes through the hook. Answers to a question go back as Claude Code expects them, several choices joined by « , ». While a card shows, the field does not send, since the message would land in the dialog. The hook needs `wsl/setup.sh` to have been run again, which also gives it an hour instead of 10 seconds.

`Escape` goes to the session as if pressed in its terminal, through the same pipe (`key` command), without showing the tab: it interrupts Claude while it works, and cancels a question, an approval or a menu. It closes the list of commands, or voice typing, first, and then goes no further. A second press within 800 ms, with an empty field and Claude idle, is the double Escape that opens the rewind menu in the terminal: Conversations opens its own dialog instead, and does not send it. While Claude works in the selected tab, a **■ Arrêter** button beside **Envoyer** sends one Escape, never the double one. The Android app has a round Stop button beside its send button, its only way to interrupt Claude.

**Going back** (`/rewind`) happens in Conversations, on Windows as in the Android app: typing `/rewind` (or `/checkpoint`) in the field, or a right click (a long press on the phone) on one of your messages, **Revenir à avant ce message…**, opens a dialog with your messages, the last one first, and what to restore: the conversation, the code, or both. ClaudeSessions then drives the `/rewind` menu of the session by keys, without showing the tab, and reads the terminal at each step: the menu must open, point at the chosen message once moved up, and offer the restore asked for, else it is closed and nothing is restored (`RewindMenuText` reads the screen). Claude Code puts the message back in its field; ClaudeSessions empties it, and Conversations puts the message in its own field instead. Claude Code writes nothing to the transcript until the next message, which hangs off the point chosen, so Conversations cuts the view at that point itself until the transcript moves on. Nothing is done while Claude works, compacts or asks for an approval. Known limits: a session relaunched before the next message (asleep, then woken) comes back with the conversation before the rewind; a change in the menu of a later Claude Code version makes the rewind fail without restoring anything, and the line under the field says so. The hidden options `--resume-session-at` and `--rewind-files` of Claude Code 2.1 were tried and set aside: the first is ignored by an interactive session, the second restores the files only.

The status line Claude Code shows under its input appears under the field, in the colors its command chose, each percentage drawn as a small pie (the exact value in its tooltip) and the main one of a segment, such as the dumbometer's `Smart 7%`, larger; on a gauge with elapsed time (Session 5 h, Weekly), the pie of the time elapsed is the larger one and the use the smaller once the use is ahead of the time (`StatusLineText.SwapWhenAhead`); the segment that is the session name is left out. `wsl/setup.sh` wraps the `statusLine` command already set in `~/.claude/settings.json` with `wsl/claude-sessions-statusline`, which prints exactly what that command prints and keeps a copy per session in `~/.claude/session-status/<session>.txt`, with the JSON input it received in `<session>.json`; the original command is kept in `~/.claude/session-status/command`. Without a status line command, nothing is wrapped. The file changes of Edit and Write show as in the terminal: line numbers, removed lines in red and faint, added lines in green.

While Claude works, a line above the field says so, as the spinner of the terminal does: « Claude travaille · 33 s · ↓ 2,5 k jetons · Bash en cours », the time counted from the prompt, the tokens summed from the replies the transcript records (they grow block by block, not token by token), and the tool whose result is awaited. Each turn ends with its duration, « Terminé en 1 min 12 s », or « Interrompu ». In the list of tabs, the marks and colors are ClaudeSessions' own: nothing in front of a tab whose session does not run, the green ✳ while it waits for you, a spinner while it works, and the green or orange background, read every second from the `tab-states.json` it publishes, so that Conversations and ClaudeSessions always agree; a tab also turns orange while its transcript shows a question waiting. Showing a colored tab in the active window tells ClaudeSessions it was seen, which clears its color in every app; the taskbar button gets a green dot when a tab gets a color while the window is not active. A folded window, whose tabs are hidden, shows on its header the color of the most urgent of them, orange before green, and a spinner while one of them works; unfolded, the colors go back to the tabs. While a session compacts, the line says « Compaction de la conversation · 33 s » (« Compaction automatique · 33 s » for an automatic one), from the `.compacting` file the hook writes for the selected tab; Stop is hidden meanwhile and a rewind refused. The signal stops counting at the first transcript entry written after it started, or after 5 minutes, in case a compaction that failed or was cancelled left the file. A turn with no write for ten minutes and no tool awaited is taken as over, for a session whose process died.

**Subagents** show under the activity line, one row per subagent of the session: its type, what it does, its elapsed time and its output tokens, a ring while it runs, a dot when it is done, muted when it was stopped. When none runs, the agents of the last turn fold under « ▸ N agents ». A click on a row, or **Voir l'agent** under an `Agent` tool call, opens that agent's conversation, read-only; « ← » (Back on Android) returns. They are read from `<projects>/<project>/<session>/subagents/agent-<id>.jsonl` and its `.meta.json`, an id being refused unless it matches `^a[0-9a-f]{16}$`. On the phone, a background agent launched before the part of the transcript it reads, and not mentioned since, appears only once its end notice or a message to it arrives. Stopping or messaging an agent, workflow agents and nested agents are not offered. The reasoning Claude Code kept is shown in full under a « Réflexion » label; most reasoning blocks are stored empty and are not shown.

| ☰ entry | Effect |
|---------|--------|
| **Nouvel onglet** (`Ctrl+Shift+T`) | New tab in the window of the selected tab |
| **Nouvelle fenêtre** (`Ctrl+Shift+N`) | New window in ClaudeSessions |
| **Afficher le terminal** (`Ctrl+Shift+G`) | Opens the **Terminal** window of the tab, as the **Terminal** button |
| **Écrire à la session** (`Ctrl+L`) | Puts the cursor in the field |
| **Aller à un onglet…** (`Ctrl+Shift+P`) | Puts the focus on the tab list, to move with the arrows |
| **Ouvrir le dossier de l'onglet** | Opens the tab's folder in Explorer |
| **Ouvrir ClaudeSessions**, **Consignes** | Starts the app, or brings the running one to the front |
| **Réveiller les sessions de ClaudeSessions** | Asks ClaudeSessions for its **Réveiller tous les onglets** |
| **Vérifier les mises à jour** | Updates Conversations alone; ClaudeSessions, its sessions and Consignes keep running (see *Updating from the menu*) |
| **Mettre à jour ClaudeSessions** | Has ClaudeSessions update every app of the PC, itself included, as from its own menu: the question, with the missing commits and the sessions a restart would interrupt, is asked here, on a computer or on the phone (`updatecheck`, `updateapply`) |
| **Quitter** | Closes Conversations |

The ✦ button at the left of the field opens the owner's own functions (`StarCommands`), each where the tab's program can carry it out (`TabKindTraits`): **Continuer**, **Regard neuf**, **Compacter**, **Modèle**, **Effacer la conversation**, **Revenir en arrière** and **Joindre des images** in a Claude tab; **Continuer**, **Compacter**, **Modèle**, **Effacer la conversation** and **Joindre des images** in an Ollama tab, where ollama-connector sends the images to the models that see them (`vision` in Ollama's capabilities) and refuses the message with any other model, naming those that would see them. **Modèle** opens a submenu on a computer and a second sheet on the phone, the current model ticked: in a Claude tab Opus, Sonnet and Haiku by their aliases, sent as `/model <alias>`, the current one read from the `model.id` of the session's status line; in an Ollama tab the models of the Ollama server that can call tools, with their size, sent as `/modele <name>`, which ollama-connector refuses while another tab answers. The Ollama list comes from ClaudeSessions (`models` command, `OllamaModelCatalog`), which asks `http://127.0.0.1:11434/api/tags` (`ollamaServer` in `settings.json`) and reads the choice in `~/.config/local-model/model`; an older ClaudeSessions gives no list, which the menu says.

`Ctrl+=` / `Ctrl+-` or `Ctrl`+wheel zoom the whole window, the tab list, the header and the field included, by steps of 10 % from 50 % to 300 %; `Ctrl+0` comes back to 100 %. The zoom is kept in `%LOCALAPPDATA%\ClaudeSessions\conversations.json`. On a computer, a splitter between the tab list and the conversation resizes the list (200 to 600 px); its width is kept in the same file, which an older `{"Zoom":..}` version still reads. `Space` in the empty field presses `Win+H` to start the voice typing of Windows; `Space` again or `Escape` stops it, and closing the window turns it off. `Ctrl+V` in the field saves a pasted image to the session images folder. The wheel scrolls the conversation wherever the mouse is, code blocks and tool output included, and `Page Up` / `Page Down` scroll it a page at a time wherever the focus is. A new message redraws only what changed at the end of the conversation, so the position and the unfolded blocks stay; the view follows the end only when it was already there.

It reads the tabs from `workspace.json` (read only, never set aside), takes each tab's current session from the hook records so that `/clear` and `/resume` show at once, and the compaction signal of the selected tab from the same folder (`CompactionSignalFiles`), and reads the transcript `~/.claude/projects/<project>/<session>.jsonl` through `\\wsl.localhost\<distro>` every second, only what was added since the last read. The view follows the active branch: after `/rewind` and a new prompt, the abandoned replies leave the view; the history before a compaction stays, marked. The transcript format is Claude Code's own and undocumented: everything that depends on it is in `src/ClaudeSessions.Adapters/ClaudeCode/`, split into line syntax (`TranscriptLineParser`), branch chaining (`ActiveBranch`) and message meaning (`ConversationMapper`).

Known limits of the trial: only the last 300 entries are drawn; a reply appears once written to the transcript, not word by word; a message sent while Claude Code shows one of its menus (such as `/rewind`'s) would select in that menu.

### Local model tabs (Ollama, formerly Ministral)

A local model tab shows in two places, so say which one when reporting a display problem (scroll, défilement, « je perds le haut »):

- **In ClaudeSessions** it is a terminal, like a Claude Code tab, running ollama-connector from the ollama-local repo.
- **In Conversations** it is a conversation view, read from `~/ministral/.conversations/<session>.jsonl` by `src/ClaudeSessions.Adapters/OllamaConnector/OllamaTranscriptSource.cs`. The **Fil** button in its header (`_threadButton` in `src/ClaudeSessions.Conversations.Ui/MainView.cs`) opens the thread (fil de pensée, réflexion, thinking): what the model did in the background for each message, its tool calls with the exact requests and raw responses, kept in `<session>.detail.jsonl` and drawn in the subagent panel (`AgentPanel`).

### Banc d'avis (ollama-local's bench of second opinions)

**Banc d'avis** in the ☰ menu, on Windows as on the phone, shows only once « Modèle local (Ollama) » is ticked in that menu, and opens a panel over the view (`src/ClaudeSessions.Conversations.Ui/BenchPanel.cs`), read again every 30 seconds while open: the question a local model is answering and since when, then one row per model with its note for each question (Q1, Q2… named under the table; · an answer not yet noted, × a failure, … the question under way) and its total; touching a cell shows that answer's figures (duration, load, reading and writing speeds, tokens), its note (errors found, false alarms, neutral remarks, order of gravity, comment) and its text. It reads the three files of `~/.local/share/ollama-ask` through `src/ClaudeSessions.Adapters/Bench/BenchSource.cs`: `en-cours.json`, which `ollama-ask --record` writes while a model answers, `reponses.jsonl`, one answer per line, and `notes.jsonl`, the notes a Claude session gives against the keys of `ollama-local/banc-avis/`. The bridge names this folder in its roots (`BridgeRoots.Bench`, `AppSettings.BenchDirectory`) and lets the phone read nothing beside it; with a ClaudeSessions older than the panel, the entry does not show. `--snapshot … --bench` renders the panel.

### Bridge to another device

The bridge lets another device, such as a phone, follow and drive the sessions as Conversations does, without any outside service. It runs inside ClaudeSessions when `bridgePort` in `settings.json` is above 0, and listens on that TCP port on every address of the computer. Each connection is TLS with a certificate required on both sides; both are signed by an authority made on this computer at the first start, so no other device can connect. Over it, the device reads, never writes, the files Conversations reads (the transcripts, the status lines, the hook records, compaction signals included, `workspace.json` and `tab-states.json`) and sends the commands of the `ClaudeSessions.Commands` pipe; any other path is refused. Its one write is an image sent with a message (`RemoteImageDrop`): a PNG, JPEG, GIF, WebP or BMP of at most 20 MB, saved in `~/.claude/session-images` under a name the bridge chooses, never over an existing file; the bridge answers its WSL path, which the device adds to the message as Conversations on Windows does for a pasted image. An address that fails the handshake 5 times is turned away for 15 minutes, and at most 8 connections are served at once.

Pick a `bridgePort` outside the ephemeral range of WSL (`cat /proc/sys/net/ipv4/ip_local_port_range`, such as 44620 to 48715): with `networkingMode=mirrored`, Windows keeps that range for Linux and refuses the port without naming any owner. The Android app reads `bridge.json` in its folder: the addresses of the computer to try in order, the port, and optionally `homeAddress` (`project`, `collection`, `apiKey`, `webClientId`), where ipTracker keeps the house's public address in Firestore. When no address answers, the app signs in with Google through Credential Manager the first time, keeps the Firebase account's refresh token in its private folder, reads the most recent `Ip` of that collection and tries it (`HomeAddress`, `FirebaseAccount`); the project's rules must let that account read the collection.

The device runs the same adapters as Conversations on Windows, given `RemoteFileAccess` and `RemoteSessionCommands` instead of the local files and the pipe, so reading the transcripts stays in one place.

Each request costs the phone about 12 ms of processor, and reading everything every second kept a sixth of a core busy while the app was open. So the device remembers the size and write time of each file it read in the last minute, and sends them in a `watch` request: the bridge looks at those files every half second on this computer and answers as soon as one differs, or after 20 seconds; a newer watch of the same connection ends the one before, and a file read for the first time, such as another tab's transcript, starts the watch again with it. Conversations reads again only then, at most once a second. An older ClaudeSessions refuses `watch`: Conversations then reads every second while the files change and every 3 seconds (the tabs every 9) once they have been still for 10 seconds, and tries `watch` again every 5 minutes. ClaudeSessions no longer rewrites `workspace.json` when its periodic save finds nothing changed, which a watch would take for a change. Measured on a Pixel 8 with 15 tabs, the open app at rest went from 17.5 % to 2.7 % of a core. The working spinner turns in eight steps a second, all spinners on one timer, instead of a smooth animation that redrew the window 120 times a second: 97 % of a core while Claude worked, 31 % now. Out of sight, the screen off included, the spinners stand still with the reads (`Spinner.Paused`): a locked phone with a working tab shown went from 12 % to 0.2 % of a core.

The certificates are kept in `%LOCALAPPDATA%\ClaudeSessions\bridge\`:

| File | Content | Where it goes |
|------|---------|---------------|
| `authority.pfx` | The authority with its private key | Stays on this computer |
| `authority.cer` | The authority without its key | Copied to the device, so that it recognizes the bridge |
| `bridge.pfx` | The bridge's certificate and key | Stays on this computer |
| `device.pfx` | The device's certificate and key | Copied to the device |

Deleting `authority.pfx` makes a new authority and new certificates at the next start; the old device certificate stops working. The first start with the bridge on makes Windows Defender Firewall ask whether ClaudeSessions may accept connections; allow it on private networks for the home Wi-Fi. To reach the bridge from outside the home network, the router has to forward the TCP port to the computer.

## Prerequisites

- Windows 10 1809 or later, x64, with WSL and the distribution that runs Claude Code.
- Windows Desktop Runtime 10: `winget install Microsoft.DotNet.DesktopRuntime.10`.
- In WSL: the .NET 10 SDK, `curl`, `openssl`, `unzip`, `jq` (for the hook and `consigne`), `flock` and `iconv` (for `consigne`), and `claude` on the login shell's `PATH`.

## File Location

```text
src/, tests/                                     source (Core, Adapters, Terminal, Ui, Windows, Consignes, Conversations) and tests
src/ClaudeSessions.Consignes/                    the Consignes app (WPF window and hosting)
src/ClaudeSessions.Core/Consignes/               consignes domain and application logic, no I/O
src/ClaudeSessions.Adapters/Consignes/           consigne files, Markdown, reading state
src/ClaudeSessions.Conversations.Ui/             the Conversations app (Avalonia views), hosted by .Desktop and .Mobile
src/ClaudeSessions.Ui/                           Markdown rendering of the Consignes app
src/ClaudeSessions.Terminal/                     the terminal of a tab: ConPTY process, Windows Terminal control, themes
src/ClaudeSessions.Core/Transcripts/             conversation model and tab list, no I/O
src/ClaudeSessions.Adapters/Transcripts/         transcript driver, read-only workspace reader, prompt pipe
src/ClaudeSessions.Adapters/Files/               file access of the read adapters, local or through the bridge
src/ClaudeSessions.Adapters/Bridge/              the bridge to another device: TLS server, client, certificates
wsl/claude-sessions-tab                          launcher run in WSL for each tab
wsl/consigne                                     the command a session runs to deposit a consigne
wsl/claude-sessions-activity                     probe run through wsl.exe before a tab is put to sleep; prints the session's activity and the running and installed Claude Code versions
wsl/tests/consigne-test.sh                       tests of wsl/consigne
skill/consignes/SKILL.md                         Claude skill that tells sessions to deposit
skill/breakpoint-consignes/                      Claude skill that drives a hand-test suite at a breakpoint
icon/make_consignes_icon.py                      draws the Consignes icon
icon/make_conversations_icon.py                  draws the Conversations icon
%LOCALAPPDATA%\Programs\ClaudeSessions\          installed apps (ClaudeSessions.exe, Consignes.exe, and Conversations\ConversationsAvalonia.exe with its own copy of its assemblies)
%LOCALAPPDATA%\ClaudeSessions\workspace.json     windows (with the `name` given in Conversations, if any), tabs and closed tabs; window bounds carry a `unit` (`DevicePixels`; absent means the older device-independent pixels)
%LOCALAPPDATA%\ClaudeSessions\tab-states.json   spinner, color and suggested prompt of each tab, published by ClaudeSessions for Conversations
%LOCALAPPDATA%\ClaudeSessions\submit-trace.log   each message from Conversations, step by step, started over past 1 MB
%LOCALAPPDATA%\ClaudeSessions\settings.json      settings
%LOCALAPPDATA%\ClaudeSessions\preferences.json   zoom, lines per wheel notch, sleep delay and sleep of outdated tabs, absent when none is set
%LOCALAPPDATA%\ClaudeSessions\session-tabs\      session of each tab, approval and compaction signals, written by the hook
%LOCALAPPDATA%\ClaudeSessions\consignes-state.json   what was read and ticked in Consignes
%LOCALAPPDATA%\ClaudeSessions\bridge\            certificates of the bridge to another device
~/.claude/consignes/<key>/<id>.md                a consigne
```

An unreadable `workspace.json` is set aside as `workspace.json.bad` and the app starts with a new window.

## Build

From WSL:

```bash
./publish.sh
```

`publish.sh` runs `restore-terminal-control.sh`, which downloads the `CI.Microsoft.Terminal.Wpf` package (pinned version, SHA-512 checked) into `vendor/terminal/`, then publishes ClaudeSessions and Consignes for `win-x64` into `publish/`, and Conversations into `publish/Conversations/`. `./publish.sh --conversations` publishes Conversations alone, without restoring the terminal control. The package is an unofficial repackaging of the Windows Terminal control on NuGet; its archive uses `\` separators that NuGet on Linux cannot read, hence the extraction by script. `unzip` warns about the separators while extracting; the warning is expected.

The icon, `src/ClaudeSessions.Windows/Assets/ClaudeSessions.ico`, is drawn by `icon/make_icon.py` from the pixel grids it holds; after changing them, regenerate it:

```bash
python3 icon/make_icon.py src/ClaudeSessions.Windows/Assets/ClaudeSessions.ico
```

The Consignes icon, `src/ClaudeSessions.Consignes/Assets/Consignes.ico`, is a bell drawn by `icon/make_consignes_icon.py`; regenerate it the same way:

```bash
python3 icon/make_consignes_icon.py src/ClaudeSessions.Consignes/Assets/Consignes.ico
```

The Conversations icon, `src/ClaudeSessions.Conversations.Desktop/Assets/Conversations.ico`, two speech bubbles, is drawn by `icon/make_conversations_icon.py`; given a `.png` path and a size, it writes one image to look at instead:

```bash
python3 icon/make_conversations_icon.py src/ClaudeSessions.Conversations.Desktop/Assets/Conversations.ico
python3 icon/make_conversations_icon.py /tmp/preview.png 128
```

Tests and checks:

```bash
dotnet test tests/ClaudeSessions.Tests
wsl/tests/consigne-test.sh
dotnet format ClaudeSessions.slnx --verify-no-changes
```

## Installation

1. Set up the WSL side:

   ```bash
   ./wsl/setup.sh
   ```

   It links the launcher, the activity probe and the `consigne` command into `~/.local/bin`, the hook into `~/.claude/hooks` and every skill of `skill/` into `~/.claude/skills`, creates `~/.claude/consignes`, and registers the hook for `SessionStart`, `PermissionRequest`, `PreCompact`, `PostCompact` and the `PreToolUse` of `AskUserQuestion` and `ExitPlanMode` in `~/.claude/settings.json`, keeping the previous file as `settings.json.bak`. Running it again changes nothing.

2. From Windows PowerShell, run the installer:

   ```powershell
   powershell -ExecutionPolicy Bypass -File \\wsl.localhost\Debian\home\joff\Sources\ClaudeSessions\install.ps1
   ```

   It copies `publish/` to `%LOCALAPPDATA%\Programs\ClaudeSessions`, Conversations in its own `Conversations` subfolder (emptied first, so no file of an older build stays), checks that Windows lets every executable start and every assembly load (`--check-install` on each of the three, Consignes loading the assemblies of the installation folder and Conversations those of its subfolder; Smart App Control blocks some unsigned builds, and a rebuild of the same code does not change the file hashes), and creates a `Claude Sessions` and a `Consignes` shortcut in the Start menu and in `shell:startup`, and a `Conversations` shortcut in the Start menu only. Shortcuts in the Start menu, on the desktop and pinned to the taskbar that still open `Conversations.exe` from the installation folder itself, where older versions put it, are pointed at the subfolder, and the old files are deleted; the repair of a pinned taskbar button is best effort: if it no longer opens Conversations, pin it again. `-NoStartup` skips the startup shortcuts; `-Source <folder>` installs from another folder; `-Restart` starts the app at the end, and Consignes and Conversations too when they were running. A running Consignes or Conversations is closed first; quit ClaudeSessions before reinstalling. The previous version is kept in `ClaudeSessions.previous` and put back if the copy fails or Windows refuses an executable or an assembly.

### Updating from the menu

Run from a WSL repository, the installer records the distribution and the repository path in `install-source.json` next to the app. **☰ → Vérifier les mises à jour** then does the rest while the sessions keep running:

1. In the repository, `git pull --ff-only` without any credentials prompt. A conflict, a diverged branch or uncommitted changes in the way stop here with the last lines of output, and the app keeps running.
2. The commit of the repository is compared with the one the running app was built from, which the .NET SDK stamps into its informational version (`1.0.0+<commit>`). When they match and the repository has no uncommitted file (`git status --porcelain`), the app says it is up to date; a repository with uncommitted files is never reported up to date.
3. Otherwise the app lists the subjects of the missing commits, names the sessions that are working (spinner in their tab) since their turn would be interrupted, and asks for confirmation. When the repository has uncommitted files, the question says how many and that the update installs them too.
4. Once confirmed, `./publish.sh` builds the new version; a failed build stops here and the app keeps running.
5. The app starts `install.ps1 -WaitForProcess <pid> -Restart` hidden, then quits as **Quitter** does. The installer waits for it to exit, closes Consignes if it runs, copies the new version, adds a missing `Consignes` shortcut only where a `Claude Sessions` shortcut exists (existing shortcuts are left as they are), and starts the app, which reopens every window, then Consignes if it was running. If the copy fails, it puts the previous version back, starts it and shows the error.

Conversations has the same entry in its ☰ menu, which updates **Conversations alone**, whether ClaudeSessions runs or not: Conversations lives in its own subfolder with its own copy of its assemblies, none of which ClaudeSessions or Consignes loads, so it is replaced while they keep running, and their sessions go on. The steps are the same, with `./publish.sh --conversations`, which publishes Conversations alone into `publish/Conversations/`, and `install.ps1 -WaitForProcess <pid> -Restart -ConversationsOnly`. The installer waits for Conversations to exit (60 s, then 30 s for anything else running from its subfolder), copies the subfolder to `ClaudeSessions.conversations-previous`, replaces its contents, checks that Windows lets the new version start and load its assemblies, and starts Conversations again, the new version or, after a failure, the previous one. A ClaudeSessions or a Consignes opened from Conversations' menu starts in the installation folder, so that it never holds Conversations' subfolder.

What Conversations shares with ClaudeSessions takes effect only after ClaudeSessions' own update, from its ☰ menu: a new command, which Conversations reports as « ClaudeSessions ne répond pas », and a change to what ClaudeSessions writes for Conversations (`workspace.json`, `tab-states.json`), which a newer Conversations may misread without any message; the suggested prompt, published by ClaudeSessions.exe, needs this full update, an older Conversations ignoring the field. The session records come from the WSL hook, which follows the `git pull` of either update. The phone's « Vérifier les mises à jour » still asks ClaudeSessions for the full update.

The first update of an installation made before Conversations had its own subfolder has to be a full one, from ClaudeSessions' menu: the Conversations it runs hands its update to ClaudeSessions. An update of Conversations alone that was interrupted (`Conversations.updating` left in the installation folder) is refused until a full update repairs the installation. Start one update at a time: a full update and an update of Conversations alone started together both write `publish/` and the installation folder.

The Android app, and the Avalonia Conversations on a laptop, ask the question themselves, so that the apps of the PC can be updated from afar: **Vérifier les mises à jour** has ClaudeSessions pull and compare without showing anything (`updatecheck`), follows the check (`updatestatus`), shows the missing commits, the uncommitted files and the sessions at work in a dialog, and on yes has ClaudeSessions compile, start the installer and quit (`updateapply`, with the commit agreed to). The line under the field follows the build; a failed build gives the end of its output, and the apps keep their version. An older ClaudeSessions, which does not know these commands, asks on the PC as before.

An installation made before this feature, or from a Windows folder, has no `install-source.json`; run the installer once from the repository to enable the menu entry.

If another tool also reopens Claude sessions at logon (such as `claude-restore` in Windows Terminal), keep only one of them at logon.

## Configuration

`settings.json` is written with its defaults at the first start:

| Key | Default | Meaning |
|-----|---------|---------|
| `wslExecutable` | `wsl.exe` | Executable started for each tab |
| `distro` | empty | WSL distribution; empty for the default distribution of WSL, read from the registry at each start |
| `launcherPath` | `/home/joff/.local/bin/claude-sessions-tab` | WSL path of the launcher |
| `defaultCwd` | `/home/joff/Sources` | Directory of the first tab of a new window |
| `fontFamily` | `Cascadia Mono` | Terminal font |
| `fontSize` | `11` | Terminal font size, in points; the zoom starts from it and `Ctrl+0` comes back to it |
| `activityProbePath` | `/home/joff/.local/bin/claude-sessions-activity` | WSL path of the activity probe read before a tab is put to sleep |
| `consignesPollSeconds` | `2` | Seconds between two reads of the consignes by Consignes (at least 1) |
| `bridgePort` | `0` | TCP port of the bridge to another device (see *Bridge to another device*); 0 leaves it off |

Restart the app, and Consignes, after editing it.

Environment variables of `consigne`:

| Variable | Default | Meaning |
|----------|---------|---------|
| `CONSIGNES_ROOT` | `~/.claude/consignes` | Where consignes are written |
| `CLAUDE_SESSION_TABS` | `~/.claude/session-tabs` | Records of each tab, for the `session_id` |
| `CONSIGNES_WORKSPACE` | `workspace.json`, found through `%LOCALAPPDATA%` | Source of the tab title |

The **☰** menu sets **Lignes par cran de molette**: 1, 3, 5 or 10 lines per wheel notch in every window, or the Windows setting. The choice is kept, with the zoom, in `preferences.json`; it sets how far the wheel scrolls the terminal history. **Veille des onglets inactifs** is kept there too, as `suspendAfterHours`, and **Veille des onglets d'une ancienne version** as `sleepOutdatedTabs`. As in Windows Terminal, the wheel scrolls the window under the mouse, even an inactive one, without a click first.

## Confirm It Works

Open two windows with two tabs each, run `/clear` in one tab, close one window, reopen it from **Fenêtres fermées**, quit with **Quitter**, start the app again, then reboot. Each time, the windows and tabs come back, and the tab where `/clear` ran resumes the new session.

```bash
ls "$(wslpath "$(cmd.exe /c echo %LOCALAPPDATA% 2>/dev/null | tr -d '\r')")/ClaudeSessions/session-tabs/"
```

shows one record per tab that has started.

To check Consignes, deposit a test consigne from a session tab, then archive it:

```bash
echo '- [ ] Test <!-- callback -->' | consigne put --title "Essai" --id essai
consigne wait essai &
```

It appears in Consignes under the tab of the session, unread; ticking the box makes `wait` print `Étape 1 cochée : Test` and exit.

```bash
consigne done essai
```

## Troubleshooting

- **A tab shows « Session terminée »**: the launcher or `claude` failed. A deleted directory makes `wsl --cd` fail; choose **Nouvelle session ici** or close the tab.
- **Tabs never follow `/clear`**: the hook is missing or is an older version. Run `./wsl/setup.sh` again, restart the sessions, and check that `%LOCALAPPDATA%\ClaudeSessions\session-tabs\` fills up.
- **A tab never turns orange**: the hook is not registered for `PermissionRequest`, or for the `PreToolUse` of `AskUserQuestion` and `ExitPlanMode`. Run `./wsl/setup.sh` again; the tab must also have been started by this version of the app.
- **Nothing happens on a second launch**: the running instance comes to the front instead; one instance runs per Windows session.
- **« Aucune consigne »**: nothing was deposited, or `distro` and `wslHome` do not point at the WSL home that holds `.claude/consignes`.
- **A Consignes group is named after a folder, with « (hors onglet) »**: the session ran `consigne` outside a ClaudeSessions tab, or from a nested `claude`.
- **A tick does not reach the session**: Consignes shows an error and leaves the box unticked when `<id>.events.jsonl` cannot be written; check that `consigne wait` is running for that file.
- **A message from Conversations never reached the session**: `%LOCALAPPDATA%\ClaudeSessions\submit-trace.log` has one line per step: received with its length and start, refused or typed, pasted, Enter sent and after how long, then what the terminal showed 1.5 s later. A missing step tells where the message stopped.
- **The installer says Windows refused an assembly**: publish again to get new file hashes, then reinstall.
