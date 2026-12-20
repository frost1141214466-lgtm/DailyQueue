$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    & .\Build.ps1 -Destination .\bin
    $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    & $compiler /nologo /codepage:65001 /optimize+ /platform:x64 /target:winexe /r:System.Windows.Forms.dll,System.Drawing.dll,Microsoft.CSharp.dll /win32manifest:app.manifest /win32icon:daily.ico /resource:bin\DailyQueue.exe,DailyQueue.exe /out:bin\DailyQueue-Setup.exe Setup.cs
    if($LASTEXITCODE){throw 'Setup build failed'}
} finally {Pop-Location}
