# VAXEE Profile Switcher

This dependency-free Windows command-line utility replays the three WebHID feature reports captured from the VAXEE Control Center for a VAXEE NP-01 Ergo Wireless 8K dongle.

The utility supports manual polling-rate controls and a watcher that enables Competitive Mode while `cs2.exe` is running and restores Standard Mode otherwise. The watcher leaves the stored DPI, polling rate, LOD, click latency, button mappings, and other profile values unchanged.

## Start automatically with Windows

The recommended setup is a per-user Windows Scheduled Task. It starts the watcher invisibly whenever you sign in, runs without administrator privileges, restarts after failures, and avoids duplicate watcher instances.

After publishing the executable, install the task once:

```powershell
.\Install-Startup.ps1
```

To remove it later:

```powershell
.\Uninstall-Startup.ps1
```

The installer copies the executable to `%LOCALAPPDATA%\Programs\VaxeeProfileSwitcher`, registers the task against that stable location, and starts it immediately. A restart is not required.

## Add or remove trigger applications

The watcher reloads its configuration while running. You do not need to restart it after changing the application list.

```powershell
& "$env:LOCALAPPDATA\Programs\VaxeeProfileSwitcher\VaxeeProfileSwitcher.exe" apps list
& "$env:LOCALAPPDATA\Programs\VaxeeProfileSwitcher\VaxeeProfileSwitcher.exe" apps add valorant-win64-shipping.exe
& "$env:LOCALAPPDATA\Programs\VaxeeProfileSwitcher\VaxeeProfileSwitcher.exe" apps add r5apex.exe
& "$env:LOCALAPPDATA\Programs\VaxeeProfileSwitcher\VaxeeProfileSwitcher.exe" apps remove r5apex.exe
```

You can pass either an executable name or a full executable path. The default configuration contains `cs2.exe`.

The editable JSON file is located at:

```text
%LOCALAPPDATA%\VaxeeProfileSwitcher\config.json
```

The background activity log is located beside it as `watcher.log`.

## Build

```powershell
dotnet build .\VaxeeProfileSwitcher.csproj
```

## Inspect the connected HID collections

Close the VAXEE web configurator, then run:

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- list
```

## Preview without touching the dongle

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- set 1000 --dry-run
dotnet run --project .\VaxeeProfileSwitcher.csproj -- set 8000 --dry-run
```

## Hardware test

Only after checking the `list` and dry-run output:

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- set 1000
dotnet run --project .\VaxeeProfileSwitcher.csproj -- set 8000
```

Verify each change using the receiver indicator or by reconnecting to the official VAXEE Control Center. Do not leave the web configurator connected while running this utility because both programs may compete for the same HID collection.

Manual mode controls:

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- mode standard
dotnet run --project .\VaxeeProfileSwitcher.csproj -- mode competitive
```

## Test automatic detection without changing the mouse

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- watch --dry-run
```

Launch and close Counter-Strike 2 and confirm that the console reports the expected transitions. Press `Ctrl+C` to stop it.

## Run automatic switching

```powershell
dotnet run --project .\VaxeeProfileSwitcher.csproj -- watch
```

The watcher enables Competitive Mode when `cs2.exe` appears and restores Standard Mode after the final `cs2.exe` process exits. It only sends reports when the state changes. If the dongle is unavailable, it retries after five seconds.
