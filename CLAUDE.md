# Dexy: notes for agents

## Always release after changing the app
Any change that alters what ships in `Dexy.exe` or `DexySetup.exe` (anything under `src/`, `build.ps1` or `build.sh`) must end with a version bump and a release, without waiting to be asked. Changes that only touch docs, tests, `tools/` or this file don't need a release.

1. Commit the change on a branch and run `/code-review medium origin/main...HEAD`. Fix anything Important.
2. Pick the next version with semver from the latest `v*` tag (`git describe --tags --abbrev=0`):
   - Patch (`1.3.0` → `1.3.1`) for fixes and visual tweaks.
   - Minor (`1.3.0` → `1.4.0`) for new features or settings.
   - Major only when the user asks for it.
3. Set the version in both places. They must match, or the release workflow fails:
   - `Product.Version` in `src/Shared.cs`, e.g. `"1.4.0"`.
   - `assemblyIdentity version` in `src/app.manifest`, with a fourth `.0`, e.g. `"1.4.0.0"`.
4. Add a separate commit titled `Release Dexy vX.Y.Z` containing only those two lines.
5. Open a pull request. When its `release` check passes on the latest commit, merge it with a merge commit.
6. Tag the updated `main` as `vX.Y.Z` and push only the tag: `git push origin vX.Y.Z`. That starts `.github/workflows/release.yml`, which builds, runs `tests\test.ps1` and publishes the GitHub release with `DexySetup.exe` and `Dexy.exe`.
7. Watch the run (`gh run list --workflow release.yml`, then `gh run watch <id> --exit-status`). Tell the user the release URL, or the failure, when it finishes.

If several app changes land in one session, a single release at the end covers them all.

## Git identity
This machine may have no git `user.name` or `user.email` set. Commit as the repo's existing author without changing the git config:
`git -c user.name=dclnc -c user.email=297354226+dclnc@users.noreply.github.com commit ...`

## Build and test
- Build: `powershell -ExecutionPolicy Bypass -File build.ps1` (writes `dist\Dexy.exe` and `dist\DexySetup.exe`).
- Full test: `tests\test.ps1`. Every pull request runs it on GitHub.
- See the app: use the `verify` skill.

## Unsafe to run on the user's PC
- `tests\test.ps1`, with or without `-Window`: it uninstalls Dexy and wipes its settings. Let the pull request run it.
- `dist\Dexy.exe`: it shares settings with the installed copy, and only one can run at a time. The `verify` skill handles both.
- Actions → Release → Run workflow: it publishes a real release.

## Don't change
- The names in `Ipc`, the install folder or the registry keys in `src/`. Upgrades use them to find and close older versions.
- Keep to C# 5 (no `$"..."` or `?.`). `build.ps1` uses the old compiler that comes with Windows, and `build.sh` won't catch newer syntax.
