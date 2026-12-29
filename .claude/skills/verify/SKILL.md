---
name: verify
description: Open the newly built Dexy, press its switches and take screenshots, then put the user's own Dexy and settings back. Use after changing how Dexy looks or behaves, or when asked to see it running.
---

# See Dexy running

1. Build: `powershell -ExecutionPolicy Bypass -File build.ps1`
2. Run: `powershell -ExecutionPolicy Bypass -File .claude\skills\verify\verify.ps1`
   - Add `-Click 'Keep awake','Show border while on'` to press switches in order, with a screenshot after each.
   - It won't press `Start with Windows`, because that changes what runs at sign-in.
3. Open every PNG it lists and check it against the change.

It closes the user's Dexy, so their PC may sleep during the few seconds it runs. It then restores their settings and reopens their copy in the tray if it was running. If it reports that the restore failed, tell the user and give them the backup path it prints.

This doesn't replace `tests\test.ps1`, which runs on the pull request.
