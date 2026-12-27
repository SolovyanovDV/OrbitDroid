param([string]$Compiler = 'ISCC.exe',[string]$Destination = "$PSScriptRoot\dist")
$ErrorActionPreference = 'Stop'
$out = [IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Force -Path $out | Out-Null
& "$PSScriptRoot\build.ps1" -Output "$out\OrbitDroid.exe"
& $Compiler --quiet-progress "--define=Payload=$out\OrbitDroid.exe" "--output-dir=$out" "$PSScriptRoot\OrbitDroid.iss"
if($LASTEXITCODE -ne 0){throw 'Installer compilation failed'}
Get-Item -LiteralPath "$out\OrbitDroid-Setup.exe" | Select-Object Name,Length
