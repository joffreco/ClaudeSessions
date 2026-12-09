# Deployment Notes

> Manual steps required to deploy each version of this project. Newest version on top.
> Maintained by the `version-notes` skill.

---

## Unreleased (Conversations folder, window names) — 2026-12-08

No tag exists yet; this entry covers everything since `d20822c`: window names, the Stop button, the queued-message and background-turn fixes, Conversations updating alone from its own subfolder, and, after `5e4558e`, the compaction display and the mid-turn agent message fix.

### Breaking changes
- Conversations moves into its own subfolder, `%LOCALAPPDATA%\Programs\ClaudeSessions\Conversations\`, with its own assemblies; `publish.sh` now publishes it to `publish/Conversations/`. `install.ps1` requires `Conversations\Conversations.exe` in `publish/` (a root `Conversations.exe` no longer counts) and fails otherwise.
- The first install of this change must be a full one. The installed Conversations still hands its update to ClaudeSessions, and `install.ps1 -ConversationsOnly` is refused until the subfolder exists. Use **☰ → Vérifier les mises à jour** in ClaudeSessions, or `install.ps1` after quitting ClaudeSessions with Quitter.
- The full install empties the `Conversations` subfolder, deletes the old root `Conversations.*` files (exe, dll, pdb, xml, deps.json, runtimeconfig.json) and repoints the Conversations shortcuts (Start menu, desktop, taskbar pins) at the subfolder. Taskbar pins are repaired on a best-effort basis: if a pinned Conversations no longer opens, unpin and pin it again.
- Conversations' own ☰ « Vérifier les mises à jour » no longer hands the update to ClaudeSessions: it replaces only its subfolder, while ClaudeSessions and Consignes keep running (the phone still hands over to ClaudeSessions). A change that also touches ClaudeSessions only takes effect after ClaudeSessions' own update; Conversations says so in its confirmation.
- `workspace.json` windows gain an optional `name`, written only for a renamed window. An older build ignores it, so a rollback shows « Fenêtre N » again; nothing is lost in the file.
- New pipe/bridge command `rename` (window name). An older ClaudeSessions leaves it unanswered, and Conversations reports « ClaudeSessions ne répond pas » when a window is renamed: ClaudeSessions must be updated too.
- Conversations (Windows and Avalonia) shows a compaction under way (« Compaction de la conversation · N s » or « Compaction automatique · N s »), read from `<tab_id>.compacting` in the records folder. The WSL hook writes it at `PreCompact` and removes it at `PostCompact` or at the `SessionStart` that follows a compaction. Until `wsl/setup.sh` is rerun in WSL the `PreCompact` and `PostCompact` hooks are not registered: nothing shows and nothing breaks. The menu update does not run `setup.sh`.
- Limit: a compaction blocked by another `PreCompact` hook, failing or cancelled may leave the file; Conversations stops counting it at the first transcript entry after its start, or after 5 minutes. Whether Escape cancels a compaction is unverified, so **Stop** is hidden during one (and a rewind is refused).
- Fix: an agent's report handed to Claude mid-turn no longer shows as a user prompt. The phone's transcript snapshots move to format version 2 and are read again once: one full reread per tab on the phone, no action needed.
- An interrupted Conversations-only update leaves the marker `Conversations.updating` in the installation folder; every later `-ConversationsOnly` run is refused until a full update repairs it (the full install removes the marker).
- The Avalonia Conversations on a computer is restyled to match the Windows one (palette, Segoe UI Variable, 1100 x 820 window, foldable windows, status line with pie gauges); the phone keeps its look. No deploy action.
- `conversations.json` now holds `Zoom` and `ListWidth` (zoom 0.5 to 3, list 200 to 600 px), written by `ConversationLayoutFile` for both Conversations apps; the old `{"Zoom":..}` file is read as is and gets the default width. A rollback to a build that reads `Zoom` alone ignores `ListWidth`; nothing is lost. `Hosting/ZoomFile.cs` is gone.
- Pasted images are saved by `LocalImageDrop` (shared by the bridge and the Windows Conversations) in the session images folder, which fixes pasting in the Avalonia Conversations on a computer; no setting changes.
- Windows voice typing from the Avalonia Conversations (`Space` in the empty field presses `Win+H`) needs a computer with Windows voice typing available; nothing to install.
- The ✦ menu entries **Continuer**, **Regard neuf** and **Compacter** now send at once, without Enter, any draft in the field going after the command (`QuickAction.Sends`). No deploy action; Conversations only.
- Conversations (Windows and Android) shows the messages waiting in Claude Code's queue, read from the `queue-operation` lines of the transcript, as grey bubbles « En attente · part à la fin du tour » at the end of the conversation; notices queued in tags (`task-notification`, `agent-message`) are left out. Each app reads the queue from the transcript itself (`TranscriptLog.Queued`): no action needed, Conversations only.
- Fix: ClaudeSessions.exe crashed with an `UnauthorizedAccessException` from `JsonWorkspaceStore.Save` (twice on 2026-12-09) when Windows refused to move `workspace.json.tmp` over `workspace.json`; a refused save is now retried, then skipped until the next one. This is in ClaudeSessions.exe: a full update is needed, not a Conversations-only one.
- Subagents in Conversations (Windows and Android): rows under the activity line and a read-only view of each agent, read from `<projects>/<project>/<session>/subagents/agent-<id>.jsonl` and `.meta.json` (ids refused unless `^a[0-9a-f]{16}$`). The transcript record gains `AgentId` and `AgentInBackground`, so the phone's transcript snapshots move to format version 3 and are read again once (one full reread per tab on the phone, no action needed). On the phone, a background agent launched before the part of the transcript it reads, and not mentioned since, appears only once its end notice or a message to it arrives. Conversations only: no ClaudeSessions or WSL step.
- Status-line pies: a gauge with elapsed time (Session 5 h, Weekly) whose use is ahead of its time draws the time pie larger and the use pie smaller. Conversations only; no deploy action.
- Prompt suggestion: ClaudeSessions.exe reads the prompt Claude Code suggests in an idle tab's empty field from the terminal screen every 2 s (`ClaudePromptField.Suggestion`) and publishes it in `tab-states.json` as `suggestion` (cut to 500 characters, dropped once the tab works again); Conversations shows it as the field's placeholder with a **Prendre la suggestion** button, and `Tab` takes it without sending. This needs the full update from the ClaudeSessions ☰ menu, not a Conversations-only one; an older Conversations ignores the new field, and a rollback to an older ClaudeSessions simply publishes none.

### Manual deployment steps
Run these in order:

1. **Publish (WSL)** — only when installing by hand; the ☰ menu update publishes for you. Builds all three apps, Conversations into `publish/Conversations/` (the folder is wiped first so no file of an older build stays).
   ```bash
   cd ~/Sources/ClaudeSessions && ./publish.sh
   ```
2. **Full install, from ClaudeSessions' menu or by hand** — **☰ → Vérifier les mises à jour** in ClaudeSessions does steps 1 and 3 itself. By hand, quit ClaudeSessions with **Quitter** first, then run in Windows PowerShell:
   ```powershell
   powershell -ExecutionPolicy Bypass -File \\wsl.localhost\Debian\home\joff\Sources\ClaudeSessions\install.ps1 -Restart
   ```
   It closes Conversations and Consignes, copies the three apps (Conversations into its subfolder), checks that each executable starts and every assembly loads (it restores the previous version otherwise), deletes the old root `Conversations.*` files, repoints the shortcuts and starts the apps again. Every ClaudeSessions tab relaunches; sessions resume.
3. **Check the shortcuts** — open Conversations from the Start menu, the desktop and the taskbar pin. Re-pin the taskbar button if it does not open Conversations.
4. **Later Conversations-only updates** — nothing to do by hand: ☰ → « Vérifier les mises à jour » in Conversations. To run it by hand after `./publish.sh --conversations`:
   ```powershell
   powershell -ExecutionPolicy Bypass -File \\wsl.localhost\Debian\home\joff\Sources\ClaudeSessions\install.ps1 -WaitForProcess <pid> -Restart -ConversationsOnly
   ```

5. **Register the compaction hooks (WSL, once)** — the hook script is a symlink to the repo, so its change takes effect after `git pull`; the two new hook registrations need `setup.sh` rerun. Safe to rerun, and skipping it only leaves the compaction display off.
   ```bash
   cd ~/Sources/ClaudeSessions && git pull && ./wsl/setup.sh
   ```

### Notes
- The restyle, the splitter, the zoom, the voice typing and the image paste of the Avalonia Conversations need only a Conversations update (☰ → « Vérifier les mises à jour » in Conversations); no ClaudeSessions or WSL step.
- The compaction display and the mid-turn message fix need only a Conversations update (☰ → « Vérifier les mises à jour » in Conversations), provided the full install of `128ab9c` (step 2) was done first; the phone fix reaches the phone with the Android app's own update.
- Verify the compaction display: run `/compact` in a tab; the selected tab shows « Compaction de la conversation · N s » and it disappears at the end. `~/.claude/settings.json` lists `PreCompact` and `PostCompact` after `setup.sh`.
- Verify: `%LOCALAPPDATA%\Programs\ClaudeSessions\Conversations\Conversations.exe` exists, no `Conversations.*` file remains at the root of `%LOCALAPPDATA%\Programs\ClaudeSessions`, and a window renamed with the ✎ pencil in Conversations keeps its name after ClaudeSessions restarts (`name` in `workspace.json`).
- Rollback: a full install keeps the previous version in `ClaudeSessions.previous` and restores it on a failed copy or refused assembly; a Conversations-only update keeps `ClaudeSessions.conversations-previous` and restores it likewise. Shortcut repointing is not undone.
- The `rename` command and the shared changes reach ClaudeSessions only through its own update, so after a Conversations-only update run the ClaudeSessions menu update too when a release touches the shared code.
- The subagent rows and the status-line pies need only a Conversations update (☰ → « Vérifier les mises à jour » in Conversations); the suggested prompt needs the full update of step 2 (or the ClaudeSessions ☰ menu), since ClaudeSessions.exe publishes it. Verify: after a turn, an idle tab's field shows the suggestion and **Prendre la suggestion**; `tab-states.json` carries `suggestion` for it.
- WSL: only step 5 (`setup.sh`) applies, for the compaction display; the earlier changes of this entry need no WSL step.

---

## Unreleased — 2026-11-04

No tag exists yet; this entry covers everything since the commit `33eb125`, up to the working tree on top of `origin/main` (hook records on the Windows side, approval signal, taskbar badge, quick tab switcher, AltGr, then Consignes, auto-sleep of idle tabs, window bounds in device pixels, light/dark mode).

### Breaking changes
- Consignes is merged into this repository as a second executable, `Consignes.exe`, installed in the same folder as `ClaudeSessions.exe` (`%LOCALAPPDATA%\Programs\ClaudeSessions`). The standalone Consignes install (`%LOCALAPPDATA%\Programs\Consignes`, its shortcuts and `%LOCALAPPDATA%\Consignes`) conflicts with it and must be removed; its `state.json` becomes `%LOCALAPPDATA%\ClaudeSessions\consignes-state.json`.
- `publish.sh` and `install.ps1` now require both `ClaudeSessions.exe` and `Consignes.exe` (and `Markdig.dll`) in `publish/`; `install.ps1` fails when either exe is missing.
- `install.ps1` runs `ClaudeSessions.exe`, `Consignes.exe` and `Conversations.exe` with `--check-install` after the copy; when Windows refuses to start one of them or to load an assembly (Smart App Control), it restores the previous version and exits with an error. Publishing again does not help: the build is deterministic, so the same code gives the same file hashes, and the executables are the generic .NET apphost (a build from Linux embeds no resource), whose hash stays the same even when the code changes. Smart App Control can withdraw its trust from a file it ran before (2026-11-16, `ClaudeSessions.exe` installed on 2026-11-12). The remedies are to turn Smart App Control off or to sign the binaries with a certificate from a public authority; a self-signed certificate is not enough.
- The update from the menu now also installs uncommitted changes: a repository with uncommitted files is never reported up to date, and the confirmation names how many files the update installs.
- The update from the menu adds the `Consignes` shortcuts next to existing `Claude Sessions` ones (Start menu, and Startup when that one is there); it never overwrites or recreates a shortcut removed by hand.
- The hook records and the approval signals are written in `%LOCALAPPDATA%\ClaudeSessions\session-tabs`, a folder the app passes to the hook through `WSLENV` (`CLAUDE_SESSIONS_RECORDS`). A tab started by an older app has no such variable: its session is still recorded in `~/.claude/session-tabs`, but its approvals are not signalled. Tabs relaunched by the updated app are not affected.
- `workspace.json` now stores the window bounds in device pixels and marks them with a `unit` field. A file without `unit` is read as the old device-independent bounds, which WPF applies once; the next save writes pixels. An older build reading a file saved by this one ignores `unit` and misplaces windows on a monitor whose scaling is not 100 %, so a rollback should be followed by moving them back.
- New setting `activityProbePath` in `settings.json` (default `/home/joff/.local/bin/claude-sessions-activity`): the WSL probe the app runs before it puts a tab to sleep. Without the link `setup.sh` creates, the probe fails and no tab ever sleeps; nothing else breaks. Auto-sleep is off until a delay is chosen in ☰ → « Veille des onglets inactifs » (1, 2, 4, 8 or 24 hours).
- `preferences.json` gains `sleepOutdatedTabs`, written only when it is `false` (☰ « Veille des onglets d'une ancienne version » off); a missing key means on, so outdated tabs are put to sleep until the user turns it off. An older build reading the file ignores the key.
- `wsl/claude-sessions-activity` now prints `running=` and `installed=` lines besides `transcript=` and `children=`; the sleep of outdated tabs reads them. The app runs the script behind `activityProbePath`, so that path must lead to this repository's script: a link made by an older `setup.sh` already does, a copy does not.
- The consignes reading state (`consignes-state.json`) gains `folds` (fold choices by consigne and heading). An older state file without it loads with default folds; an older build reading a newer file ignores `folds`.

### Manual deployment steps
Run these in order:

1. **Link the commands, the hook and the skills (WSL)** — links `~/.local/bin/claude-sessions-activity` (new, the idle-sleep probe), `~/.local/bin/consigne`, and every skill of `skill/` into `~/.claude/skills` (`consignes` and the new `breakpoint-consignes`), creates `~/.claude/consignes`, and registers the hook for `SessionStart` and `PermissionRequest` in `~/.claude/settings.json` (previous file kept as `settings.json.bak`). Rerun it even where it ran before: without it the probe is not linked and tabs cannot sleep. Safe to run again. The update from the menu does not run it.
   ```bash
   ~/Sources/ClaudeSessions/wsl/setup.sh
   ```
2. **Remove the standalone Consignes install (Windows)** — delete `%LOCALAPPDATA%\Programs\Consignes`, its Start menu and Startup shortcuts, and `%LOCALAPPDATA%\Consignes`, after copying its `state.json` to `%LOCALAPPDATA%\ClaudeSessions\consignes-state.json` so read and ticked states are kept. Already done on the development machine; any other machine that ran the standalone app needs it.
3. **Update from the menu, or quit and install by hand** — **☰ → Vérifier les mises à jour** does the whole update and adds the `Consignes` shortcuts next to the `Claude Sessions` ones. To install by hand instead, quit ClaudeSessions first (a running Consignes is closed by the script itself).
4. **By hand only (Windows PowerShell)** — copies both apps, checks that every DLL loads, creates the `Consignes` Start menu and Startup shortcuts next to the `Claude Sessions` ones, and starts ClaudeSessions again (and Consignes if it was running). `publish/` must hold the current build: run `./publish.sh` in WSL first if it does not.
   ```powershell
   powershell -ExecutionPolicy Bypass -File \\wsl.localhost\Debian\home\joff\Sources\ClaudeSessions\install.ps1 -Restart
   ```
   Later updates can go through the ☰ menu, which also updates both executables (but not the WSL links of step 1: rerun `setup.sh` when a release adds a script or a skill).

### Notes
- Verify: `ls -l ~/.local/bin/claude-sessions-activity ~/.claude/skills/breakpoint-consignes` point into this repository, and `~/.local/bin/claude-sessions-activity <tab_uuid> <session_uuid>` prints `transcript=` and `children=` lines; the ☰ menu of ClaudeSessions shows « Veille des onglets inactifs » and « Consignes (N non lues) » (which starts `Consignes.exe`); in a Claude session, `consigne list` runs and `ls -l ~/.claude/skills/consignes` points into this repository.
- This install restarts ClaudeSessions like any update (the script closes the running apps and starts them again with `-Restart`, or the menu update does), so every tab relaunches; sessions resume.
- Hand check to do after the install, not yet proven: on a hidden tab, « Réveiller » (right-click on the tab header) must start the session's process before the tab is shown. Verify in WSL with `pgrep -f <session_uuid>` right after the click, before selecting the tab. It takes the same path as **☰ → Réveiller tous les onglets**: a hidden tab's terminal is `Hidden`, not `Collapsed`, so that its control loads and its process starts at the size it will show; this check confirms it for the single-tab entry.
- Verify the probe: `~/.local/bin/claude-sessions-activity <tab_uuid> <session_uuid>` now also prints `running=` and `installed=`; `ls -l ~/.local/bin/claude-sessions-activity` must point into this repository, otherwise rerun `wsl/setup.sh` (step 1).
- Rollback: `install.ps1` keeps the previous version in `ClaudeSessions.previous` and restores it on a failed copy or a refused assembly. The shortcuts and the removal of the standalone app are not undone by it.
- Light/dark mode needs no step: the terminals follow the Windows app mode live (Campbell in dark mode, One Half Light in light mode, the selected tab taking the terminal background), with no new setting, file, script or WSL link, and it ships through ☰ → Vérifier les mises à jour. Verify by switching the Windows app mode (Settings → Personalization → Colors): the tab strip and the open terminals repaint at once, and a sleeping tab takes the mode in force when it wakes. Terminals no longer stay dark in light mode; Claude Code's own theme is still chosen with `/theme` in a session.
- New optional setting `consignesPollSeconds` in `settings.json` (default 2); nothing to add.
