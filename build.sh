#!/usr/bin/env bash
# Cross-builds dist/DexySetup.exe (and dist/Dexy.exe) on Linux or macOS.
# Same outputs as build.ps1, for building release binaries without Windows.
# Needs: the .NET SDK (for the Roslyn compiler), Mono with libgdiplus (to run
# the icon generator), curl and unzip (to fetch the .NET Framework 4.8
# reference assemblies from NuGet once, into obj/).
set -euo pipefail
root="$(cd "$(dirname "$0")" && pwd)"
src="$root/src" obj="$root/obj" dist="$root/dist"
mkdir -p "$obj" "$dist"

csc_dll="$(ls -d "$(dirname "$(readlink -f "$(command -v dotnet)")")"/sdk/*/Roslyn/bincore/csc.dll | sort -V | tail -1)"
refdir="$obj/refs/build/.NETFramework/v4.8"
if [ ! -f "$refdir/mscorlib.dll" ]; then
    curl -fsSL -o "$obj/refs.nupkg" \
        https://www.nuget.org/api/v2/package/Microsoft.NETFramework.ReferenceAssemblies.net48/1.0.3
    unzip -q -o "$obj/refs.nupkg" -d "$obj/refs"
fi

compile() {
    dotnet "$csc_dll" -nologo -optimize+ -warn:4 -deterministic -nostdlib+ -noconfig \
        "-r:$refdir/mscorlib.dll" "$@"
}
refs=("-r:$refdir/System.dll" "-r:$refdir/System.Drawing.dll" "-r:$refdir/System.Windows.Forms.dll")
common=("$src/Shared.cs" "$src/Art.cs")

# The icon is drawn by the app's own artwork code, run under Mono.
compile -target:exe "-out:$obj/IconGen.exe" "-r:$refdir/System.Drawing.dll" "$src/IconGen.cs" "$src/Art.cs"
mono "$obj/IconGen.exe" "$obj/dexy.ico" "$obj/dexy.png"

compile -target:winexe -unsafe "-out:$obj/Dexy.exe" "-win32icon:$obj/dexy.ico" "-win32manifest:$src/app.manifest" \
    "-resource:$obj/dexy.ico,Dexy.ico" "-resource:$src/EyeLayers.bin,Layers.bin" "-resource:$src/Eye.cso,Eye.cso" \
    "${refs[@]}" "$src/Dexy.cs" "$src/LivingEye.cs" "$src/EyeDevice.cs" "${common[@]}"

compile -target:winexe "-out:$dist/DexySetup.exe" "-win32icon:$obj/dexy.ico" "-win32manifest:$src/app.manifest" \
    "-resource:$obj/dexy.ico,Dexy.ico" "-resource:$obj/Dexy.exe,Dexy.exe" "${refs[@]}" "$src/Setup.cs" "${common[@]}"

cp -f "$obj/Dexy.exe" "$dist/Dexy.exe"
for f in "$dist"/*.exe; do printf '%-16s %8s bytes\n' "$(basename "$f")" "$(stat -c %s "$f")"; done
