# Builds SwitchResW.exe with the C# compiler that ships with Windows (no SDK needed).
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /optimize+ /platform:anycpu `
    /out:"$here\SwitchResW.exe" `
    /win32icon:"$here\SwitchResW.ico" /win32manifest:"$here\SwitchResW.manifest" `
    /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    "$here\SwitchResW.cs"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built $here\SwitchResW.exe ($([math]::Round((Get-Item "$here\SwitchResW.exe").Length/1KB)) KB)"
