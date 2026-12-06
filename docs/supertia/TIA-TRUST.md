# TIA Portal's trust

Before TIA Portal lets a program read or change a project over Openness, it checks whether that program is trusted. For Super Tia this is one file: the worker starter `SuperTia.Worker.exe`. TIA Portal V16 and V18 each keep their own list of trusted programs. From V21 on, every TIA Portal reads one list for all versions.

This page is for when TIA Portal asks, a tool says that a version does not trust Super Tia, or the approval seems to be gone.

## What TIA Portal remembers

An entry of the list names three things of the program file, and all three must match when Super Tia connects:

| What | Where it comes from |
|---|---|
| The path of the file | Where Super Tia's worker is installed |
| The date the file was last written | The file itself, in UTC |
| The hash of the file's content (SHA-256) | The file itself |

The lists are in the registry of the computer, so writing them needs administrator rights. Reading them does not.

| TIA Portal | Where its list is |
|---|---|
| V16, V18 and every version before V21 | `HKLM\SOFTWARE\Siemens\Automation\Openness\<version>\Whitelist` — one list per version |
| V21 and every version after it | `HKLM\SOFTWARE\Siemens\Automation\Openness\AllowList` — one list for all of them |

Siemens writes about V21: "The AllowList is version-independent from TIA Portal V21 onwards."

## The two ways to make TIA Portal trust Super Tia

### 1. Approve in TIA Portal

This is the way for a computer where you have administrator rights. It writes the entry into every list that an installed TIA Portal reads, so TIA Portal never asks.

1. Open Super Tia and go to **Settings > TIA Portal**.
2. Click **Approve in TIA Portal**. Windows asks whether the program may change the computer: answer **Yes**. The question names `SuperTia.McpServer.exe` and an unknown publisher, because Super Tia is not digitally signed yet.
3. The dialog that opens lists every list and what was done: `+ approved`, `~ refreshed` or `= already approved`.

**Only tell what would change** shows the same list without writing anything, and needs no administrator rights. On a computer with V15.1, V16, V18 and V21 it says:

```text
TIA Portal versions found: 15.1, 16.0, 18.0, 21.0
Dry run: nothing is written to the allow list.
  [would approve] V15
  [would approve] V16
  [would approve] V18
  [would approve] V21 and later (one list for every TIA Portal from V21 on)

4 would be approved, 0 refreshed, 0 already approved.
```

It names every TIA Portal version that is installed on the computer, also one that Super Tia does not work with (V15.1, for example). The entry there is never used and does no harm.

In a terminal the same command is `supertia tia approve`, or `supertia tia approve --dry-run` to only look.

### 2. Let TIA Portal ask

This is the way for a computer where you have no administrator rights, or when you want to see what TIA Portal asks.

1. Open the project in TIA Portal.
2. In Super Tia, click the **TIA Portal** chip at the top of a session, or run the command **TIA Portal: bind a session to a project**.
3. The version that does not trust Super Tia yet has a card with the badge **Not approved**. Click **Ask in TIA Portal** on that card.
4. Look at the window of that TIA Portal version: it asks whether Super Tia may connect. Answer **Yes to all**. With **Yes** alone it asks again the next time.
5. Super Tia waits up to 50 seconds for the answer and then reads the projects again. When it was not answered in time, it says so: answer the question, then click **Look again**.

TIA Portal itself writes the entry into the list it reads: the list of its own version, or from V21 on the shared list. Super Tia looks in the same list when it checks whether a version trusts it.

Nothing else changes: Super Tia reads what TIA Portal has open, it does not open or change a project for this.

## What you see when a version does not trust Super Tia yet

Super Tia never waits for a question in the window of TIA Portal that nobody may be looking at. Until a version trusts Super Tia:

- The project picker shows a card **TIA Portal V21 — Not approved** for that version, with the two buttons above.
- Every tool that needs that version answers at once:
  > TIA Portal V21 does not trust Super Tia yet: it would ask whether Super Tia may connect, and wait for the answer. Approve Super Tia once (Super Tia > Settings > TIA Portal > Approve in TIA Portal; it needs administrator rights), or pick "Ask in TIA Portal" for V21 in Super Tia's project picker and click "Yes to all" in TIA Portal.

  The agent reads this too and tells you the same.
- Which versions are trusted and which are not is listed by **Only tell what would change** and by **Check this computer** (see below).

## Why TIA Portal asks again

| Situation | What happens | What to do |
|---|---|---|
| First use of Super Tia on this computer | No version trusts it yet | Approve once, or let each version ask once |
| Super Tia was updated | Normally nothing: Super Tia keeps the worker starter that is trusted across updates | Nothing. Only when a new version of Super Tia brings a changed starter does TIA Portal ask once more |
| Super Tia was installed into another folder, or another user account uses it | The path of the worker changed, so the entry no longer matches | Approve once more |
| The entry is older than the worker file, for example after a developer rebuilt the worker | Date or hash changed; **Approve in TIA Portal** shows `~ refreshed` | Approve again |
| A version was approved before with a program other than Super Tia, for example TiaMerge | Each program file has its own entry: the one of TiaMerge does not count for Super Tia | Approve Super Tia |

Super Tia runs its worker from a copy of its own: the starter lies at `%LOCALAPPDATA%\SuperTia\worker\SuperTia.Worker.exe`, and every build of the worker gets a folder under `%LOCALAPPDATA%\SuperTia\worker\builds\`. An update of Super Tia adds a folder there and does not write the starter again when it has the same content, so its path, its date and its content stay what TIA Portal knows.

## Check the computer

**Settings > TIA Portal > Check this computer** (or `supertia tia doctor`) looks for the runtime, TIA Portal, the worker files and the approval, and prints a list with `[OK]`, `[WARN]` and `[FAIL]`. The check `whitelist` names the worker file and says per version whether an entry of the list that version reads counts for it:

```text
[WARN] whitelist
       TIA Portal has no entry for the worker starter yet: it asks whether Super Tia may connect at the first contact. ...
         - starter: C:\Users\<you>\AppData\Local\SuperTia\worker\SuperTia.Worker.exe
         - hash of the file: XkqoB+SiWiqJ
         - v16.0: no allow-list entry — TIA Portal asks at the first contact
         - v18.0: no allow-list entry — TIA Portal asks at the first contact
         - v21.0: no allow-list entry — TIA Portal asks at the first contact (the list every TIA Portal from V21 on reads)
```

## When the approval is fine and it still does not connect

| Symptom | Cause | What to do |
|---|---|---|
| A reading takes long and TIA Portal does not answer | TIA Portal is busy, for example while it saves or compiles, or one of its own windows waits for an answer | Look at the window of TIA Portal and answer it; Super Tia goes on when TIA Portal answers |
| "No project is open in TIA Portal" | No project is open in that version, or the project is still opening | Open the project and wait until TIA Portal is done, then click the refresh button |
| The tool says the version is not installed | Super Tia looks for TIA Portal in the registry | Install that version, or bind the session to a version that is installed |
| "Timed out waiting for the server to respond" | The server did not answer for a long time | Look at the window of TIA Portal (see the first line), then try again |
