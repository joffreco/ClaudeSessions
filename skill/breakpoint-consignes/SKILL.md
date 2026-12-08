---
name: breakpoint-consignes
description: >-
  Prepare and drive a hand-test suite for a change-set before it is committed, proven by temporary
  log traces that Claude reads, never by breakpoints: inventory every changed hunk, prove each gesture
  reaches the code, pick concrete test data, add a tagged trace to every changed block (and a tagged
  forcing line for each path out of the normal flow) in the working tree only, deposit one consigne per
  gesture in the Consignes app (gesture, expected effect, callback), read the logs, the SQL or the
  store traffic at each callback and give a green light per part, then close with a coverage audit and
  remove the traces. Use this on `/breakpoint-consignes`, or when the user asks to "walk the branch",
  "prépare les consignes de test", "suite de tests à la main", "je veux voir chaque bloc avant de
  commiter". Unit tests are out of the walk (they belong to `precommit`). Builds on the `consignes`
  skill.
---

# Walk consignes (traced)

The user runs each gesture; Claude proves, from logs it reads itself, that the thread crossed every
changed block. No consigne asks for a breakpoint, a Debug Console expression or a value typed at a stop
(Joffré, 2026-12-04: « les consignes ne doivent plus faire de breakpoint mais bien des logs que tu vas
vérifier ensuite »). Every claim in a consigne must be true on the first try: a wrong config name or an
unreachable gesture costs a round trip.

Read the `consignes` skill first; its rules (`put`, ids, statuses, `<!-- callback -->`, `wait`) apply.
Consignes are written in French, with English programming terms.

## 1. Prepare the suite

1. **The index holds the clean change-set.** Stage the whole change-set (production code, tests, docs)
   before adding any trace. Traces and forcing lines live in the working tree only, are never staged,
   and are removed at the close with `git checkout -- <files>`, which restores the staged version.
2. **Inventory.** List every changed hunk outside tests, with its function context:
   `git diff --cached -U0 --function-context -- . ':!**/*.test.*' ':!**/*.spec.*' ':!**/__tests__/**' ':!tests/**'`.
   Keep a table hunk → file:lines → function → gesture.
3. **Map hunks to gestures.** One consigne per gesture (a UI click, a CLI pass, a process start), not per
   method. Number `01`…`NN` in the title and the id (`bp-01-schedule`); a consigne inserted later takes a
   letter (`bp-03b-…`).
4. **Prove each gesture reaches the code**, from the source, never from assumptions. Traps met before:
   - a menu that never offers the action (the action absent from the menu arrays);
   - a button gated by a PBX `ckrest.ini` flag (`general.sharedlink`);
   - a branch that only runs for a status the lookup never returns;
   - a value that only exists in an SMS payload;
   - an input mask that refuses some values (phone mask: no 0 in the first digit of area code and
     exchange, e.g. `1 (899) 799-9999` is refused);
   - a rule that skips the write on local data (a liveness window, a stale frame, a closed schedule).
5. **Unreachable code** (no trigger, dead function, impossible branch, support-only / god-mode path) is
   listed apart, with its unit-test coverage. The user decides whether it is committed.
6. **Pick concrete test data in the local DB** and write it in the consigne, named the way the screen
   shows it (a chat conversation: the customer's name and phone number as the list shows them, the
   company, the status), the database id in parentheses for Claude's check only.
7. **Trace every changed block.** Add one line per added or modified block, in the working tree:
   - the project's own logger at `WARNING` (or `console.log` in a front end), so the line reaches the
     file or console Claude reads at the project's default level;
   - a fixed tag `[BP-NN]` (the consigne's number) and the values that prove the passage (the key, the
     id, the count), never a secret, a token or a customer's personal data;
   - placed after the block's effect when the effect is what must be proven (after the write, after
     the call), before a `return` otherwise.
   A deleted block gets no trace: its absence is proven by what no longer happens (a file not touched,
   a log line or a statement no longer emitted).
8. **Force the paths out of the normal flow with tagged lines, not breakpoints.** A refusal, a `catch`,
   an error from a store, a branch local data never reaches: add a temporary line, tagged
   `[BP-NN] forced`, that makes the thread enter it deterministically (a value replaced for one named
   record, a rule returning early), and a trace inside the block it opens. The consigne says what the
   forcing does and what it must produce (an exception logged, an HTTP status, no write).
9. **Verify before depositing**: every config name, every expected log line against the trace text,
   every key or statement Claude will look for. Each hunk of the inventory is crossed by a gesture's
   thread or excused with its reason (an import, a docstring, an abstract signature, a type with no
   runtime code, a deleted block). Walk the inventory hunk by hunk against the traces before
   depositing.
10. **Present the plan** (inventory table, gestures, traces and forcings, unreachable list, data) to the
    user before depositing.

## 2. Write a consigne

Structure, in this order:

1. One context sentence: the gesture, the route, event or command it triggers, the repo, the ticket.
2. When a long-running debug process is used: a task checking it started after the last code change
   (traces included). Claude checks it first with `scripts/debug-start.sh <container> <repo_dir>`
   (prints `OK` or `RESTART`); the task tells the user to restart otherwise.
3. The gesture, as tasks: the launch configuration or the click, the data to use (with a copy block),
   how long to let it run. Nothing to type in a debugger.
4. What Claude will check, in one short list: the blocks the thread crosses and, for each, the trace
   or the store effect that proves it; the forced path and its expected result. The user does not read
   logs; Claude does.
5. A callback task: `- [ ] Cocher cette étape : Claude lit les traces [BP-NN] … <!-- callback -->`.
6. A result field only when the proof lives where Claude cannot read it (a browser console, a remote
   host): `<!-- result: <name> -->` with what to paste.

No staging step: the index already holds the clean change-set (§1.1). With several gestures, split into
bold parts **A.**, **B.**…, each with its own callback. Model: `references/example-consigne.md`.

Rules:

- **Every list is a bullet list**, never a comma-separated line, and every value the user pastes or
  types (a launch configuration name, a search term, a phone number) carries a ```` ```text ```` copy
  block.
- **Out-of-scope values for a forced refusal**: an id that does not exist (`999999999`), a company
  `999999`, a user of another domain, written into the forcing line, never typed by the user.
- **Warn before any gesture with an outbound side effect** (section 4).

## 3. Deposit, run and check

**Deposit order.** The app sorts by `updated`, newest first, to the second. Deposit from the last
consigne to `01` with `sleep 1.1` between `put`s, so that `01` is on top. Redepositing one consigne moves
it to the top: redeposit every following one too, in the same reverse order, when the order matters.

**Amending a consigne under way.** Ticks are stored by task index in `<id>.events.jsonl`: insert new
steps only after the ones already ticked, never before. A new check gets its own callback. **Never `put`
an archived consigne**: `put` recreates it active. Read archives, never redeposit them.

**Where Claude reads.** Before the first consigne, note the end of each log file the gestures write
(`wc -l`, or the time), so a callback reads only the lines the gesture produced. Then, by stack:

- application logs: the project's log files (`var/logs/<app>/<app>.log`), or the container's output
  (`docker logs --since`);
- SQL Server: an Extended Events capture, started before the first consigne:

  ```bash
  scripts/xe-start.sh <session_name> <database> <repo_dir>   # e.g. com682_sql userportal ~/Sources/comunikator
  scripts/xe-read.sh <session_name> <repo_dir> [minutes] [pattern]
  scripts/xe-read.sh <session_name> <repo_dir> 10 '' fail   # only statements whose result is not OK
  ```

  `sqlcmd.sh` takes the `sa` password from the repo's `.env` (`DB_PASS*`) and the container from
  `SQL_CONTAINER` (default `comunik-sql-db`). The pattern is a `grep -E` alternation (`a|b`, never
  `a\|b`);
- PostgreSQL: the engine's statement logging (see `sql-capture`);
- Redis: `redis-cli MONITOR` on the local container, run by Claude in the background into a scratch
  file;
- a browser console: a background `browser` subagent (`browser-delegate`), or a result field.

**Waiting.** One background script waits on every open consigne:

```bash
scripts/wait-all.sh <consignes_tab_dir> 'bp-*'
```

Launch it with Bash `run_in_background: true`, and relaunch it after each wake. Never `& disown` it from
a foreground shell: no wake comes back. Check its glob matches every id. The tab folder is the directory
of the `fichier:` path `put` printed.

**Green light**, at each callback, per gesture: each `[BP-NN]` trace expected, quoted with its values;
each store effect (the statement with its `WHERE`, the Redis command with its key); the forced path's
result and the absence of any write after it; anything missing, with the hunk it leaves unproven. If the
logs contradict the consigne, say so and amend before going on.

**Pre-existing bug blocking a gesture** in another repo: say it is pre-existing (cite the commit, and
that it is also on `staging`), open a Jira ticket on the user's word, and only on the user's explicit OK
apply a minimal local patch that is never staged or committed; give the `git checkout -- <file>` line to
revert it at the end.

**Support-only / god-mode paths** the user cannot exercise are judged by reading the code and its unit
tests, said so plainly.

## 4. Outbound side effects (comunikator)

- `.env` points at a real SMS gateway. Only the exact string `SIMULATE_NOTIFICATIONS="true"` simulates.
  The flag is read at import: a change needs a debug restart. With `"false"`, mail goes to the local
  Mailpit (`http://localhost:8025`) and **SMS go out for real**: warn in the consigne before any gesture
  that sends one, and check the value before the walk.
- `jest.setup.ts` hard-sets `SIMULATE_NOTIFICATIONS='false'`, `SMS_API=''`, `SMS_AUTH_KEY=''` so a
  developer's `.env` never changes test outcomes nor reaches the gateway.
- Incoming SMS webhook (`POST /webhooks/incomingsms`): `msgid` numeric, `from` a new number each time,
  or no new conversation is created. Generate both from `date +%s` in the curl.

## 5. Close

1. **Coverage audit**: every staged non-test hunk mapped to the consigne whose traces proved it; the rest
   listed by reason (no trigger, impossible branch, dead code, support-only, migration, docstring only,
   deleted block).
2. **Remove the traces and forcings**: `git checkout -- <traced files>` (the index keeps the clean
   version), then `git diff` must be empty and `git grep -n '\[BP-'` must find nothing.
3. **Cleanup**: stop the captures (`scripts/xe-stop.sh <session_name> <repo_dir>`, the background
   `MONITOR`), stop the background waits (`TaskStop`), archive what remains with `consigne done`.
4. **Remind the user** of: local patches to revert (with the `git checkout --` line), the current
   `SIMULATE_NOTIFICATIONS` value, and offer to clean the local test data created by the walk.
