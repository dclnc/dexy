# Dexy eye study

This isolated Windows preview uses the main app's window chrome and icon. It does not issue power requests, show a desktop indicator, write settings or register a startup entry.

Run `obj\realism\DexyRealism.exe`. Move the pointer, pause to let the eye glance away, and click the switch or press Space to close the eye. Z switches between the compact and enlarged views. Esc exits.

## Rebuilding

From the repository root run

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\realism\Build.ps1
```

The study and Dexy share `src/LivingEye.cs` and `src/EyeDevice.cs`. The study build compiles `src/Eye.hlsl` with d3dcompiler_47.dll and uses the existing `src/EyeLayers.bin`. Its output is a single executable with the shader and layers embedded.

After editing the shader, add `-UpdateAssets` to rebuild `src/Eye.cso`. After editing `lids.py`, use `-Render -UpdateAssets` to regenerate both assets with Blender 5.3. Use `-Blender 'path\to\blender.exe'` for a custom installation. Run the root build script again to embed the updated assets in Dexy.

## Measurement

Add `-Sample` to build and run a 265-frame deterministic sweep with a blink and a sharp reversal. It writes PNG frames in obj/realism. The benchmark measures the Direct3D render, readback and synchronous draw into a 240-pixel bitmap. It excludes file output and presentation. Displayed frame rate will vary with the desktop compositor, hardware and refresh rate.

The Blender pass produces 31 lid openings and 20 closed-lid twitch offsets. The compute shader refracts the camera ray through a spherical cap, samples procedural iris tissue, adds studio reflections, and composites the two nearest lid layers. The live window uses the motion study's critically damped tracking and pauses rendering between sleeping twitches.
