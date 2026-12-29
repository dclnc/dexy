# Dexy

Keeps your PC and screen awake while it's on.

**Install:** run `dist\DexySetup.exe`. Installs for the current user only, no admin prompt, into `%LOCALAPPDATA%\Programs\Dexy` with a Start menu entry.
**Uninstall:** use Settings → Apps → Dexy, or run `Uninstall.exe` in the install folder. Removes the app, Start menu entry, startup entry, settings and leftover files.

**Download:** get `DexySetup.exe` from the [latest release](https://github.com/dclnc/dexy/releases/latest).

## Using it
- Turn on Keep awake to stop your PC and screen from sleeping. Closing the window keeps Dexy in the tray. Right-click the tray icon to quit.
- Turn on Let the screen turn off to keep only the PC awake. Windows then turns the screen off after the idle time in its own power settings, unless another app keeps it on. This is off by default.
- Show border while on puts a faint orange line around the edge of your primary desktop while Dexy is on. It pulses slowly, or stays steady if animation effects are off in Windows. It stays clear of the taskbar and lets clicks pass through.
- Start with Windows: launches into the tray at sign-in and restores the last on/off state.
- Keyboard: Tab moves between the switches, Space changes the focused one, Esc hides the window.
- Global shortcut: Ctrl+Alt+D turns Dexy on or off from anywhere, even while Dexy is in the tray. If another app already uses that combination, Dexy leaves it alone and the tray menu shows no shortcut.
- Command line: `Dexy.exe --on | --off | --toggle | --quit`.

## Build & test
Needs only the .NET Framework 4.x compiler that ships with Windows.

```bash
powershell -ExecutionPolicy Bypass -File build.ps1
```

```bash
powershell -ExecutionPolicy Bypass -File tests\test.ps1
```

To build the same binaries on Linux or macOS (needs the .NET SDK, Mono with libgdiplus, curl and unzip):

```bash
./build.sh
```

`tests\test.ps1` installs, exercises and uninstalls Dexy, checking files, registry, Start menu, the system power state and idle cost. Use a clean Windows profile since this removes existing Dexy settings. On an interactive desktop add `-Window` to test the installed main window and save screenshots under `obj\window-test`.

## Releasing
Actions → **Release** → Run workflow, with the version from `Product.Version` in `src/Shared.cs` (and the `version` in `src/app.manifest`) (or push a `v1.2.3` tag). It builds on Windows, runs `tests\test.ps1`, and publishes a release with `DexySetup.exe` and `Dexy.exe` attached.
