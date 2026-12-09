# Dexy

Keeps your PC and screen awake while it's on.

**Install:** run `dist\DexySetup.exe`. Installs for the current user only, no admin prompt, into `%LOCALAPPDATA%\Programs\Dexy` with a Start menu entry.
**Uninstall:** use Settings → Apps → Dexy, or run `Uninstall.exe` in the install folder. Removes the app, Start menu entry, startup entry, settings and leftover files.

## Using it
- Big switch: awake on/off. Closing the window keeps Dexy in the tray; right-click the tray icon to quit.
- Start with Windows: launches into the tray at sign-in and restores the last on/off state.
- Theme button (bottom right): Auto → Light → Dark.
- Keyboard: Space toggles, Tab moves between controls, Esc hides.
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

`tests\test.ps1` installs, exercises and uninstalls Dexy, checking files, registry, Start menu, the system power state and idle cost.
