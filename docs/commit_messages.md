# Commit messages

Taken from eq2engine's `docs/commit_messages.md`. Follow them for every commit.

## Format

Every line of the message is one change, written as a list item:

```
- <scope>: <change>
```

A commit with several changes has one line per change, without a separate subject line or blank
lines:

```
- agent: report the headset going on and off (HEADSET frame)
- pc: release keyboard and mouse when the headset comes off
- docs: HEADSET in the protocol
```

## Rules

- Start every line with `- ` (dash and space).
- `<scope>` — the area changed, lowercase, matching the directory: `agent`, `pc`, `protocol`,
  `tools`, `docs`, `third_party`, `build` (repository-wide build or CI files). A sub-area may
  follow the scope: `pc: menu - ...`, `agent: vr_keyboard - ...`.
- `<change>` — short description starting with a lowercase verb: `fix ...`, `add ...`,
  `rename A -> B`, `remove ...`, `optimize ...`, `implement ...`, `refactor ...`. Code
  identifiers keep their original case (`fix VrKeyboard::poll after SteamVR quits`).
- One line per logical change; keep lines short (about 100 characters at most).
- No trailing period.
- Omit the scope only for changes that do not belong to one area (`- fix build`,
  `- update readme`).
- `Co-Authored-By` trailers are allowed (e.g. for agent-assisted commits). Put them after the
  change lines, separated by one blank line:

  ```
  - agent: add XkbLayout

  Co-Authored-By: Name <email>
  ```

  Other trailers (`Signed-off-by`, ...) are not used.
- Merge commits keep the default git message (`Merge branch 'develop' into ...`).

## Review before committing

Agents never run `git commit` right away:

1. Check the index first: `git diff --cached --name-only`. Never unstage, reset, stash or modify
   files staged by others — they may be a deliberate partial selection.
   - **Index is empty** — stage the files of the task with `git add <files>` (never
     `git add -A` / `git add .`). Review list: `git diff --cached --stat`. Commit: `git commit`.
   - **Index has files of others that do not overlap with the task** — do not stage the task
     files. Review list: `git diff HEAD --stat -- <files>`, plus the pre-staged files listed as
     "not included". Commit: `git commit --only -- <files>`, which commits the listed paths as
     they are in the working tree and leaves the rest of the index untouched.
   - **Index overlaps with the task files** — stop and ask the user.
2. Present for review:
   - the file list from step 1, so the user can also inspect the diff;
   - the complete commit message, exactly as it will be committed, including trailers.
3. Commit only after the user approves. If the user requests changes, update the message or the
   file list (only the task's own staging) and present it again.

### Reporting to the user

Follow the procedure above without narrating it; the user expects every step to be done.

- Review request: the line "Ready for review" (in the user's language),
  then the file list and the full commit message. Nothing else.
- After committing: a single line `Committed <hash> -> <branch>`.
- Mention a check only when it found something: the rules or docs changed, the index has files of
  others, files changed after approval.
- Do not mention unchanged rules, that nothing is committed yet, line lengths, the git command
  that will be used, or untracked files left out — the file list already shows what is included.

## Examples

```
- agent: add XkbLayout, the PC's layout on the Frame's X servers
- pc: rename FkRemote -> FrameBridge
- protocol: add FBR_HEADSET
- docs: describe the layout setting
```
