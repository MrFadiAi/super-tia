# Install Super Tia

Super Tia is one program for the terminal and the desktop: it puts the AI agent and everything of TIA Portal in one place. It runs on Windows, next to TIA Portal V16, V18 and V21.

## What the computer needs

| What | Why |
|---|---|
| Windows 10 or 11, 64-bit | TIA Portal runs on Windows only |
| TIA Portal V16, V18 or V21, installed and licensed | Super Tia works with the projects that are open in TIA Portal, through Openness |
| A model | z.ai GLM (one key), or any provider that Super Tia supports (Claude, GPT, Gemini and others) |
| Administrator rights, once | Only to answer TIA Portal's trust question for good (see [TIA trust](TIA-TRUST.md)); without them TIA Portal asks in its own window instead |

No .NET has to be installed: the worker of Super Tia carries its own runtime.

## Install the app

1. Run `SuperTia-Setup-<version>-win-x64.exe`.
2. Windows asks whether the program may change the computer: answer Yes. Super Tia is not digitally signed yet, so Windows names an unknown publisher.
3. Super Tia starts when the installer is done.

The app is installed for the user account that runs the installer. An update is the same installer of the newer version: it replaces the app, and it keeps the worker file that TIA Portal trusts (see [TIA trust](TIA-TRUST.md)), so TIA Portal does not ask again.

To remove Super Tia, use **Settings > Apps** of Windows, as for any other app. What Super Tia learned stays in the folders below until you delete them.

## The first five minutes

1. **Connect a model.** The first screen is a new session with a note under it ("Connect to 75+ providers…"): click it, or go to **Settings > Providers**. For z.ai GLM there is a shorter way: **Settings > TIA Portal > z.ai GLM**, click **Add** next to the way you want (through the model catalogue, or through z.ai's Anthropic-compatible endpoint); Super Tia asks for the z.ai key and configures the rest.
2. **Approve Super Tia in TIA Portal.** Go to **Settings > TIA Portal** and click **Approve in TIA Portal**, or let TIA Portal ask when you first pick a project. Both ways are described in [TIA trust](TIA-TRUST.md).
3. **Check the computer** (optional): **Settings > TIA Portal > Check this computer** looks for TIA Portal, the worker and the approval.
4. **Coming from TIA Agent?** **Settings > TIA Portal > Import from TIA Agent** takes over its model with its key, its MCP servers with their tokens, its rules, its default TIA Portal version and its languages. **Show what would be taken over** tells first, without keys.
5. **Open a project in TIA Portal** and wait until it is open.
6. **Pick the project.** The project picker opens by itself when Super Tia starts (later it is the Super Tia button in the top bar, or **Open TIA Portal project…** in the TIA Portal section of the left menu). Pick the project and, if you want, the devices to work on, then click **Start a new chat**. The chat is now bound to that project, and everything else of TIA Agent and TiaMerge is in the **TIA Portal** section of the left menu.

From there the [user guide](USER-GUIDE.md) goes on.

## The command line

The installer puts the command line program of Super Tia next to the app, in the app's `resources` folder: `supertia-cli.exe`, with the worker in `resources\worker`. To use it in a terminal:

1. Make a folder for it, for example `%LOCALAPPDATA%\SuperTia\bin`.
2. Copy `supertia-cli.exe` there as `supertia.exe`, and copy the folder `worker` next to it.
3. Add the folder to the PATH of your user account.

Then `supertia` starts the terminal interface, `supertia serve` the server that the app and the browser use, `supertia merge …` the roll-out and `supertia tia approve` / `supertia tia doctor` the commands of the worker (see [TIA trust](TIA-TRUST.md)).

## Build it from the sources

| What you need | For |
|---|---|
| [Bun](https://bun.sh) 1.4.4 or later | the agent, the app and the worker's host |
| .NET SDK 10 with the .NET 8 runtime | the worker host (`net8.0`) |
| The targeting pack of .NET Framework 4.8 (part of the Visual Studio Build Tools) | the worker starter and the three version assemblies (`net48`) |
| TIA Portal V16, V18 and V21 | to compile against their Openness DLLs and to run it |

```powershell
git clone <the repository of Super Tia>
cd Super Tia
bun install
dotnet build worker\SuperTia.Worker.sln -c Release
```

| To run | Command |
|---|---|
| The terminal interface against a server from source | `bun run dev` |
| The desktop app from source | `bun run dev:desktop` |
| The server with the web UI, for example on port 4096 | `bun run build` in `packages\app`, then `bun run dev -- serve --port 4096` |
| The tests of the worker | `dotnet test worker\SuperTia.Worker.sln -c Release` |

For the installer, `worker\scripts\build-installer.ps1` at the repository root does all of it:

```powershell
powershell -ExecutionPolicy Bypass -File worker\scripts\build-installer.ps1 -Version 2.4.4
```

By hand it is these steps, in this order:

```powershell
dotnet build worker\SuperTia.Worker.sln -c Release
powershell -ExecutionPolicy Bypass -File worker\scripts\publish.ps1        # the worker for the installer, with the .NET runtime inside
$env:OPENCODE_CHANNEL = "latest"                                             # the release: the background service registers as the one the app looks for
$env:OPENCODE_VERSION = "2.4.4"
cd packages\cli     ; $env:OPENCODE_TARGET = "windows-x64-baseline" ; bun run build        # supertia.exe, the web UI embedded
cd ..\app           ; bun run build                                                   # (the first CLI build does this itself)
cd ..\desktop       ; $env:OPENCODE_TARGET = "windows-x64" ; bun run build ; bun run pack   # the app, unpacked, in dist\desktop\app
Copy-Item ..\..\dist\desktop\app ..\..\dist\supertia-app -Recurse                    # the installer is built from a copy outside dist\desktop
                    ; $env:OPENCODE_DESKTOP_APP = "<repository>\dist\supertia-app" ; Remove-Item dist -Recurse ; bun run pack
                                                                              # packages\desktop\dist\SuperTia-Setup-2.4.4-win-x64.exe
```

`OPENCODE_CHANNEL` picks the app id and the icons: `latest` for a release, `beta` or `dev` for the other channels. `OPENCODE_VERSION` is the version in the name of the installer. The build stops when Super Tia runs from this repository (a server from source, or the unpacked app in the `dist` folder): a running worker keeps the files of the build folder locked. The installed app may stay open while you build, because it runs its server and its worker from copies; close it before you install.

## Where Super Tia keeps its files

| What | Where |
|---|---|
| The app | The folder of the installer, per user (`%LOCALAPPDATA%\Programs\ai.supertia.desktop`) |
| The worker it runs | `%LOCALAPPDATA%\SuperTia\worker\`: the starter `SuperTia.Worker.exe` at the top, which an update does not write again, and a folder per build under `builds\` |
| The state of the roll-out, per project | `%LOCALAPPDATA%\SuperTia\rollout\` |
| The settings of Super Tia, the sessions, the documentation index | `%USERPROFILE%\.local\share\supertia\` |
| The configuration (`supertia.json`: providers, MCP servers), the global rules (`rules.md`) | `%USERPROFILE%\.config\supertia\` |
| The cache (models, downloads) | `%USERPROFILE%\.cache\supertia\` |

The environment variables `XDG_DATA_HOME`, `XDG_CONFIG_HOME` and `XDG_CACHE_HOME` move the last three rows.
