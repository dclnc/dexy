# Dexy

Keeps your PC and screen awake while it's on.

**Install:** run `dist\DexySetup.exe`. Installs for the current user only, no admin prompt, into `%LOCALAPPDATA%\Programs\Dexy` with a Start menu entry.
**Uninstall:** use Settings → Apps → Dexy, or run `Uninstall.exe` in the install folder. Removes the app, Start menu entry, startup entry, settings and leftover files.

**Download:** get `DexySetup.exe` from the [latest release](https://github.com/dclnc/dexy/releases/latest).

## Using it
- Click the large eye switch to change between Awake and Idle. Open Preferences below the switch to adjust the awake dot and startup settings. Closing the window keeps Dexy in the tray. Right-click the tray icon to quit.
- While the window is visible, the open eye follows the pointer, blinks and glances around when the pointer stops. The closed lid occasionally twitches. Hiding the window stops the eye animation and releases the graphics device.
- Show awake dot displays a small dot at the top centre of your primary desktop while Dexy is awake. It pulses through rainbow colours, stays clear of the taskbar and lets clicks pass through. Turn it off to hide the dot without changing the power request.
- Start with Windows: launches into the tray at sign-in and restores the last on/off state.
- Right-click the tray icon and choose Theme to switch between Dark (default), Light and Auto.
- Keyboard: Space toggles, Tab moves between controls, Esc hides.
- Global shortcut: Ctrl+Alt+D switches between Awake and Idle from anywhere, even while Dexy is in the tray. If another app already uses that combination, Dexy leaves it alone and the tray menu shows no shortcut.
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

`tests\test.ps1` installs, exercises and uninstalls Dexy, checking files, registry, Start menu, the system power state and idle cost. Use a clean Windows profile since this removes existing Dexy settings. On an interactive desktop add `-Eye` to test the installed main window and save screenshots under `obj\eye-test`.

### Eye artwork
Dexy uses Direct3D 11 to render the eye and interpolate between Blender eyelid layers. Both build scripts embed `src/EyeLayers.bin` and the compiled shader `src/Eye.cso`. No additional software is required to run Dexy. The renderer tries software rendering if hardware acceleration is unavailable. If graphics initialization fails, the switch can still use the vector eye.

See the [eye study](tools/realism/README.md) for shader and artwork regeneration instructions.

## Releasing
Actions → **Release** → Run workflow, with the version from `Product.Version` in `src/Shared.cs` (and the `version` in `src/app.manifest`) (or push a `v1.2.3` tag). It builds on Windows, runs `tests\test.ps1`, and publishes a release with `DexySetup.exe` and `Dexy.exe` attached.
