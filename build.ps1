# Builds dist\DexySetup.exe (which carries Dexy.exe inside it).
# Needs only the .NET Framework 4.x compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$src = Join-Path $PSScriptRoot 'src'
$obj = Join-Path $PSScriptRoot 'obj'
$dist = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $obj, $dist | Out-Null

function Compile([string[]]$cscArgs) {
    & $csc /nologo /optimize+ /warn:4 @cscArgs
    if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
}

$common = @("$src\Shared.cs", "$src\Art.cs")
$refs = @('/r:System.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll')

Compile (@('/target:exe', "/out:$obj\IconGen.exe", '/r:System.Drawing.dll', "$src\IconGen.cs", "$src\Art.cs"))
& "$obj\IconGen.exe" "$obj\dexy.ico" "$obj\dexy.png"
if ($LASTEXITCODE -ne 0) { throw 'IconGen failed' }

Compile (@('/target:winexe', '/unsafe', "/out:$obj\Dexy.exe", "/win32icon:$obj\dexy.ico", "/win32manifest:$src\app.manifest",
           "/resource:$obj\dexy.ico,Dexy.ico", "/resource:$src\EyeLayers.bin,Layers.bin", "/resource:$src\Eye.cso,Eye.cso") +
           $refs + @("$src\Dexy.cs", "$src\LivingEye.cs", "$src\EyeDevice.cs") + $common)

Compile (@('/target:winexe', "/out:$dist\DexySetup.exe", "/win32icon:$obj\dexy.ico", "/win32manifest:$src\app.manifest",
           "/resource:$obj\dexy.ico,Dexy.ico", "/resource:$obj\Dexy.exe,Dexy.exe") + $refs + @("$src\Setup.cs") + $common)

Copy-Item "$obj\Dexy.exe" "$dist\Dexy.exe" -Force
Get-Item "$dist\*.exe" | ForEach-Object { '{0,-16} {1,8:N0} bytes' -f $_.Name, $_.Length }
