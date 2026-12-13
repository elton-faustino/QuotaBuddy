# QuotaBuddy

<img src="docs/mascot.png" width="96" align="right" alt="The QuotaBuddy canary">

A small Windows widget that sits on the desktop and shows how much of your Claude and ChatGPT Codex allowance is still available, plus a combined average of the two. Everything runs locally on your machine.

This file is the manual. The Portuguese version lives in [LEIA-ME.md](LEIA-ME.md).

<img src="docs/widget-expanded.png" width="382" alt="The expanded panel showing Claude, Codex and the combined average">

## What the numbers mean

Every percentage is what you have left, which is 100 minus what you have used. Each service gets its own section with two windows: the rolling 5 hour window and the weekly one. Under each percentage the widget shows when that window renews.

The Codex numbers come from Codex usage on your ChatGPT account. They do not track ordinary ChatGPT conversations.

A reading older than 10 minutes is treated as stale: the bar fades and the status line says when it arrived. When a reset time passes, the widget waits for the next reading instead of assuming the window went back to zero.

## Requirements

Windows with the .NET Desktop Runtime 8 installed, Node.js for the collector script, a Claude Pro or Max account signed in through Claude Code, and the Codex app signed in with your ChatGPT account.

An API key is not enough for either service, because an API key has no subscription quota behind it.

## Install

Sign in to Claude Code once from a terminal:

```powershell
claude
/login
```

Then run the installer from the project folder:

```powershell
.\Instalar.ps1
```

It copies `bin\QuotaBuddy.exe` and the icon into your local application folder, creates the desktop shortcut, records the Codex paths in `location.json`, and adds a `statusLine` entry to the Claude Code settings while keeping a backup of the original. Automatic startup stays off until you turn it on yourself.

Open the QuotaBuddy shortcut. The Claude numbers appear within a few seconds, and Codex follows on its own schedule.

## Daily use

<img src="docs/widget-compact.png" width="200" align="right" alt="The compact view with Claude, Codex and average rows">

Drag the canary or the header to move the window. The dot in the top corner toggles always on top, the minus button collapses the panel, and × closes it.

Collapsed, the widget keeps three rows: Claude, Codex, and the average, with the 5 hour and weekly columns side by side. Click it to open the panel again. Faded numbers mean the reading behind them is old.

Position, compact state, always on top, opacity and language are saved when the window closes, so the widget comes back the way you left it.

## The right-click menu

<img src="docs/context-menu.png" width="400" alt="The context menu with the Language submenu open">

Refresh now asks both services immediately. Open / collapse does the same as the minus button. Always on top keeps the widget above other windows. The opacity slider runs from 20% to 100% and applies to both the panel and the compact view, so you can keep the widget readable over whatever is behind it.

<img src="docs/opacity.gif" width="640" alt="The opacity slider taking the widget from 100% down to 35% and back">

The level is saved with the rest of the preferences. Start with Windows adds or removes the registry entry under `Software\Microsoft\Windows\CurrentVersion\Run`. The last group opens the Claude usage page, the Codex usage page, or the data folder, and closes the widget.

## Language

The widget ships in English and switches to Portuguese from the Language submenu. The choice applies at once to every label, tooltip, menu entry and error message, and it is stored in `preferences.json` as `"language": "en"` or `"pt"`.

The language also decides how numbers and dates are formatted, so Portuguese shows `74,5%` and `04/12 15:30` while English shows `74.5%` and `12/04 15:30`.

Adding a third language means editing `src/Strings.cs`, where every string is a call to `Strings.T(english, portuguese)`.

## The combined average

For each window, `combined available = (Claude available + Codex available) / 2`.

Claude at 80% and Codex at 40% give 60%. Treat it as an index for comparison. Each service keeps its own quota, capacity and reset time, so the average is not a pool of tokens or messages you can spend.

The average needs two valid readings that arrived in the last 10 minutes and whose reset has not passed. When one is missing the widget shows a dash (—) rather than assuming zero or falling back to the other service. The 5 hour and weekly windows are calculated independently.

## How the Claude reading works

Every 5 minutes the widget calls `https://api.anthropic.com/api/oauth/usage`, the same endpoint behind the `/usage` command in Claude Code, using the sign-in that Claude Code saved in `%USERPROFILE%\.claude\.credentials.json`. The endpoint is undocumented and can change without notice.

Anthropic limits how often a single sign-in may ask, roughly once every 2.5 minutes. On HTTP 429 the widget keeps the last reading and doubles its wait, up to 30 minutes.

When the token expires the widget refreshes it and writes the new tokens back to the same file in the same format, so Claude Code keeps working with the same sign-in. To avoid fighting an open session for the refresh, it skips the refresh while a Claude Code `claude` process is running and waits for that session to do it. The Claude desktop app is ignored for this check. If Claude Code ever asks you to sign in again, run `claude` and `/login`.

The status line integration stays installed, so every answer you get in the terminal also refreshes the widget.

## How the Codex reading works

The widget calls the official `codex app-server` interface, method `account/rateLimits/read`, with the sign-in already configured in Codex, once every 5 minutes and independently of Claude. It sends no prompts, creates no tasks, spends no credits, and never reads or copies the Codex authentication tokens.

If the section says the connection is unavailable, open Codex and sign in with your ChatGPT account. Windows that the account does not report stay unavailable in the panel.

The Codex executable path and configuration folder are recorded in `location.json` during installation. Run the installer again if Codex moves. The widget also looks for the executable on the PATH, in the local application folder, and inside the Microsoft Store package of the Codex app (`app\resources\codex.exe`), which it finds again after every Codex update.

Reference: [Codex App Server rate limits](https://learn.chatgpt.com/docs/app-server#6-rate-limits-chatgpt).

## Files, data and privacy

The data folder is under your local application data, and right-click then Open data folder takes you there. The paths are also written in `location.json`.

| File | What it holds |
| --- | --- |
| `usage.json` | The Claude limits, timestamps, version and local markers that stop a repeated reading from looking new |
| `codex-usage.json` | The same for Codex |
| `preferences.json` | Window position, compact state, always on top, opacity and language |
| `widget-error.log` | Written only when the widget fails to start |
| `location.json` | Machine specific paths, resolved at install time and excluded from Git |

The widget reads the Claude Code sign-in file and updates it when it refreshes a token. It does not read cookies, transcripts, or the desktop app sign-in, and nothing leaves your machine except the two usage calls described above.

Two environment variables help while developing: `QUOTA_BUDDY_OFFLINE=1` stops every network call and shows test data, and `QUOTA_BUDDY_DATA_DIR` points the widget at another data folder.

## Build and test

Close the widget first, since the executable stays locked while it runs.

```powershell
dotnet publish .\src\QuotaBuddy.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o .\bin
```

Then run `Instalar.ps1` again to copy the new build and icon into place.

The checks cover the maths, the validity rules for readings and the way limits are interpreted:

```powershell
dotnet run --project .\tests\Checks.csproj
```

They call no external service unless you pass `--live-codex` with an output folder.

## Branching

`main` is merge-only. Work happens on a branch and lands through a pull request, with the CI build and the checks green.

```powershell
git switch -c feature-name
git push -u origin feature-name
```

A ruleset on the repository enforces this on the server. The hooks in `.githooks` catch the mistake earlier, on your own machine, and every clone turns them on once:

```powershell
git config core.hooksPath .githooks
```

They refuse a commit on `main` and a push to `main`. `ALLOW_MAIN=1` in front of the command gets past them when you really mean it.

## Releases

Every merge into `main` that touches the code, the tests, the assets, the scripts or the release workflow publishes a release on its own. Changes to the manuals alone do not. Versions follow SemVer and the tag carries a `v` prefix.

The workflow takes the newest `vX.Y.Z` tag and raises the patch number, so the merge after `v1.4.0` becomes `v1.4.1`. `<Version>` in `src/QuotaBuddy.csproj` is the floor: to start a new minor or major line, raise it in the pull request, and the merge publishes exactly that version, `1.5.0` for example. The executable is built with the version of its tag. Running the workflow again on a commit that already has a tag republishes that tag instead of creating a new one.

A tag pushed by hand still works, which is the way to publish a prerelease:

```powershell
git tag -a v1.5.0-beta1 -m "QuotaBuddy 1.5.0-beta1"
git push origin v1.5.0-beta1
```

A tag older than `<Version>` is refused. A tag with a suffix such as `-beta1` is marked as a prerelease.

Each release runs the checks on a Windows runner, publishes the widget and attaches two assets with generated notes: `QuotaBuddy-<version>-win-x64.zip`, which carries the executable, the icon, the scripts and both manuals, and `QuotaBuddy-<version>.exe` on its own for anyone who only wants to run the widget. When the release already exists, the workflow uploads the assets over it and regenerates the notes instead of failing. Releases run one at a time, so two quick merges get consecutive versions.

Commit messages, branch names and release notes are written in English.

Every push to `main` also builds the project and runs the checks.

## Troubleshooting

| What you see | What to do |
| --- | --- |
| A sign-in message in the Claude section | Run `claude` in a terminal, use `/login` with a Pro or Max account, then Refresh now |
| "Anthropic is rate limiting the request" | Nothing. The widget keeps the last reading and backs off on its own |
| "Codex not found" | Open the Codex app, sign in with ChatGPT, and run `Instalar.ps1` again if Codex moved |
| Faded numbers | The reading is more than 10 minutes old. Refresh now asks again |
| A dash (—) in the combined section | One of the two services has no fresh reading yet |
| The widget does not open | Look for `widget-error.log` in the data folder |
| A second window does not appear | Only one instance runs per data folder, by design |

## Project layout

```
assets/        Icons and the mascot artwork, including the source SVGs
bin/           The compiled widget, produced by dotnet publish
docs/          Images used by this file
src/           The WPF application
  Strings.cs           Every user-facing string, in English and Portuguese
  UsageFetcher.cs      The Claude reading and token refresh
  CodexUsageFetcher.cs The Codex reading
  UsageMath.cs         Validity, freshness and the combined average
  MainWindow.xaml      The panel, the compact view and the canary
tests/         The check project
capture.cjs    Receives the official data from the status line
integrate.cjs  Sets up the local connection
Instalar.ps1   Installer
Desconectar.ps1 Removes the integration and the automatic start
```

## The mascot

The canary is drawn as WPF shapes in `MainWindow.xaml`, so it scales with the window and needs no image file. Its eyes blink every few seconds, and the dot on the headset follows the status: green when both services answered, amber while a reading is missing, red when any window drops below 10%.

The same bird, as SVG and PNG, is in `assets/mascote/`, and `assets/QuotaBuddy.ico` is the application icon.

## Uninstall

```powershell
.\Desconectar.ps1
```

It removes the status line integration if it is still the one the widget installed, turns off the automatic start, and leaves your other Claude Code settings alone. Close the window with × afterwards.
