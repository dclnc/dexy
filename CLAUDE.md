# Dexy: notes for agents

## Always release after changing the app
Any change that alters what ships in `Dexy.exe` or `DexySetup.exe` (anything under `src/`, `build.ps1` or `build.sh`) must end with a version bump and a release. Do this after the change is committed and pushed to `main`, without waiting to be asked. Changes that only touch docs, tests, `tools/` or this file don't need a release.

Before you push an app change to `main`, commit it and run `/code-review medium origin/main...HEAD`. Fix anything Important before you start the release.

1. Pick the next version with semver from the latest `v*` tag (`git describe --tags --abbrev=0`):
   - Patch (`1.3.0` → `1.3.1`) for fixes and visual tweaks.
   - Minor (`1.3.0` → `1.4.0`) for new features or settings.
   - Major only when the user asks for it.
2. Set the version in both places. They must match, or the release workflow fails:
   - `Product.Version` in `src/Shared.cs`, e.g. `"1.4.0"`.
   - `assemblyIdentity version` in `src/app.manifest`, with a fourth `.0`, e.g. `"1.4.0.0"`.
3. Make one commit titled `Release Dexy vX.Y.Z` containing only those two lines.
4. Tag that commit `vX.Y.Z` and push both: `git push origin main vX.Y.Z`. The tag push starts `.github/workflows/release.yml`, which builds, runs `tests\test.ps1` and publishes the GitHub release with `DexySetup.exe` and `Dexy.exe`.
5. Watch the run (`gh run list --workflow release.yml`, then `gh run watch <id> --exit-status`). Tell the user the release URL, or the failure, when it finishes.

If several app changes land in one session, a single release at the end covers them all.

## Git identity
This machine may have no git `user.name` or `user.email` set. Commit as the repo's existing author without changing the git config:
`git -c user.name=dclnc -c user.email=297354226+dclnc@users.noreply.github.com commit ...`

## Build and test
- Build: `powershell -ExecutionPolicy Bypass -File build.ps1` (writes `dist\Dexy.exe` and `dist\DexySetup.exe`).
- Full test: `powershell -ExecutionPolicy Bypass -File tests\test.ps1`. It installs and uninstalls Dexy and wipes its settings, so don't run it on the user's own profile unless they ask.
