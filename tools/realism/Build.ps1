param([switch]$Render, [switch]$UpdateAssets, [switch]$Sample, [string]$Blender = 'C:\Program Files\Blender Foundation\Blender 5.3\blender.exe')
$ErrorActionPreference='Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$src = Join-Path $root src
$out = (New-Item -ItemType Directory -Force "$root\obj\realism").FullName
if ($Render) {
    & $Blender -b --factory-startup --python-exit-code 1 -P "$PSScriptRoot\lids.py"
    if ($LASTEXITCODE) {throw 'Blender render failed'}
} else {
    Copy-Item "$src\EyeLayers.bin" "$out\Layers.bin" -Force
}
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /optimize+ /target:exe "/out:$out\ShaderCompiler.exe" "$PSScriptRoot\ShaderCompiler.cs"
if ($LASTEXITCODE) {throw 'Shader compiler build failed'}
& "$out\ShaderCompiler.exe" "$src\Eye.hlsl" "$out\Eye.cso"
if ($LASTEXITCODE) {throw 'Shader compilation failed'}
& $csc /nologo /optimize+ /target:exe "/out:$out\IconGen.exe" /r:System.Drawing.dll "$src\IconGen.cs" "$src\Art.cs"
if ($LASTEXITCODE) {throw 'Icon build failed'}
& "$out\IconGen.exe" "$out\dexy.ico" "$out\dexy.png"
if ($LASTEXITCODE) {throw 'Icon generation failed'}
& $csc /nologo /unsafe /optimize+ /target:winexe "/out:$out\DexyRealism.exe" "/win32manifest:$src\app.manifest" `
    "/win32icon:$out\dexy.ico" "/resource:$out\dexy.ico,Dexy.ico" "/resource:$out\Layers.bin,Layers.bin" `
    "/resource:$out\Eye.cso,Eye.cso" /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "$PSScriptRoot\Study.cs" "$src\LivingEye.cs" "$src\EyeDevice.cs" "$src\Shared.cs" "$src\Art.cs"
if ($LASTEXITCODE) {throw 'Study build failed'}
Get-Item "$out\DexyRealism.exe"
if ($Sample) {
    & $csc /nologo /unsafe /optimize+ /target:exe "/out:$out\Sample.exe" "/resource:$out\Layers.bin,Layers.bin" `
        "/resource:$out\Eye.cso,Eye.cso" /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        "$PSScriptRoot\Sample.cs" "$src\LivingEye.cs" "$src\EyeDevice.cs"
    if ($LASTEXITCODE) {throw 'Benchmark build failed'}
    & "$out\Sample.exe" "$out"
    if ($LASTEXITCODE) {throw 'Benchmark failed'}
}

if ($UpdateAssets) {
    Copy-Item "$out\Eye.cso" "$src\Eye.cso" -Force
    if ($Render) {Copy-Item "$out\Layers.bin" "$src\EyeLayers.bin" -Force}
}
