# Builds SwitchResW.exe with the C# compiler that ships with Windows (no SDK needed).
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

# Single source of truth for the version: AssemblyVersion in SwitchResW.cs ("1.2.0.0" -> "v1.2").
$m = Select-String -Path "$here\SwitchResW.cs" -Pattern 'AssemblyVersion\("(\d+)\.(\d+)\.(\d+)\.\d+"\)'
if (-not $m) { throw 'AssemblyVersion not found in SwitchResW.cs' }
$g = $m.Matches[0].Groups
$ver = "v$($g[1].Value).$($g[2].Value)"
if ([int]$g[3].Value -gt 0) { $ver += ".$($g[3].Value)" }
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    /out:"$here\SwitchResW.exe" `
    /win32icon:"$here\SwitchResW.ico" /win32manifest:"$here\SwitchResW.manifest" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "$here\SwitchResW.cs" "$here\Popup.cs" "$here\Confirm.cs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Copy-Item "$here\SwitchResW.exe" "$here\SwitchResW-$ver.exe" -Force
Write-Host "Built SwitchResW $ver"
Write-Host "  $here\SwitchResW-$ver.exe  (this is the file to publish in a release)"
Write-Host "  $here\SwitchResW.exe  (same file, unversioned local copy)"
