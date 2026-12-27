param([string]$Output = "$PSScriptRoot\OrbitDroid.exe",[string]$Harness = '')
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $fx 'csc.exe'
$name = [IO.Path]::GetFileNameWithoutExtension($Output)
& "$fx\MSBuild.exe" "$PSScriptRoot\UI.proj" '/nologo' '/verbosity:quiet' "/p:AssemblyName=$name"
if ($LASTEXITCODE -ne 0) { throw 'WPF markup compilation failed' }
$flags = @('/nologo','/optimize+','/platform:x64','/codepage:65001',"/out:$Output",
    "/resource:$PSScriptRoot\obj\$name\$name.g.resources,$name.g.resources","/resource:$PSScriptRoot\index.jar,index.jar",
    "/r:$env:SystemRoot\System32\WinMetadata\Windows.UI.winmd","/r:$env:SystemRoot\System32\WinMetadata\Windows.Foundation.winmd",
    '/r:System.Runtime.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll','/r:System.Runtime.WindowsRuntime.dll',
    "/win32icon:$PSScriptRoot\orbit.ico","/win32manifest:$PSScriptRoot\app.manifest",
    '/r:System.Xaml.dll','/r:System.IO.Compression.FileSystem.dll','/r:System.IO.Compression.dll',
    '/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Runtime.Serialization.dll',
    "/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\PresentationCore.dll")
if ($Harness) { $flags += @('/target:exe','/main:Harness',$Harness) } else { $flags += '/target:winexe' }
& $compiler @flags "$PSScriptRoot\Runtime.cs" "$PSScriptRoot\Engine.cs" "$PSScriptRoot\Shortcuts.cs" "$PSScriptRoot\StartMenu.cs" "$PSScriptRoot\Taskbar.cs" "$PSScriptRoot\AppWindows.cs" "$PSScriptRoot\AppTarget.cs" "$PSScriptRoot\Pinning.cs" "$PSScriptRoot\Deployment.cs" "$PSScriptRoot\Tray.cs" "$PSScriptRoot\GitHubUpdates.cs" "$PSScriptRoot\UpdatePanel.cs" "$PSScriptRoot\App.cs"
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
Get-Item -LiteralPath $Output | Select-Object Name,Length
