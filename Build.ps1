param([string]$Destination = '.\bin', [switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
    $csc = Join-Path $fx 'csc.exe'
    if (!(Test-Path -LiteralPath 'daily.ico')) {
        & $csc /nologo /codepage:65001 /r:System.Drawing.dll Brand.cs
        if ($LASTEXITCODE) {throw 'Icon build failed'}
        & '.\Brand.exe'
    }
    if (!(Test-Path -LiteralPath $Destination)) {
        New-Item -ItemType Directory -Path $Destination | Out-Null
    }
    $flags = @('/nologo','/codepage:65001','/optimize+','/platform:x64',"/lib:$fx\WPF",'/r:PresentationCore.dll,PresentationFramework.dll,WindowsBase.dll,System.Xaml.dll,System.Web.Extensions.dll,UIAutomationClient.dll,UIAutomationTypes.dll,System.Drawing.dll,System.Management.dll','/resource:Main.xaml,Main.xaml','/resource:Edit.xaml,Edit.xaml','/resource:Float.xaml,Float.xaml','/resource:Calendar.xaml,Calendar.xaml','/resource:Figures.xaml,Figures.xaml')
    & $csc @flags '/target:winexe' "/out:$Destination\DailyQueue.exe" '/win32manifest:app.manifest' '/win32icon:daily.ico' Core.cs Engine.cs App.cs Batch.cs Session.cs Dialogs.cs View.cs Daily.cs Calendar.cs Overlay.cs Figures.cs FigureView.cs
    if ($LASTEXITCODE) {throw 'Build failed'}
    if ($Test) {
        if (!(Test-Path -LiteralPath 'MockPlayer')) {New-Item -ItemType Directory -Path 'MockPlayer' | Out-Null}
        & $csc /nologo /codepage:65001 /out:MockPlayer\MuMuManager.exe FakePlayer.cs
        if ($LASTEXITCODE) {throw 'Player mock build failed'}
        & $csc /nologo /codepage:65001 /target:winexe /out:QueueMock.exe Fake.cs
        if ($LASTEXITCODE) {throw 'Mock build failed'}
        Copy-Item -LiteralPath 'QueueMock.exe' -Destination 'SecondMock.exe' -Force
        & $csc @flags '/target:exe' '/define:TEST' '/out:Tests.exe' '/main:Tests' Core.cs Engine.cs App.cs Batch.cs Session.cs Dialogs.cs View.cs Daily.cs Calendar.cs Overlay.cs Figures.cs FigureView.cs Tests.cs More.cs DayTests.cs
        if ($LASTEXITCODE) {throw 'Test build failed'}
        & '.\Tests.exe'
        if ($LASTEXITCODE) {throw 'Tests failed'}
    }
} finally {Pop-Location}
