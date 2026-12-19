# Baut dist\MedalMover.exe mit dem Compiler, der in Windows enthalten ist.
#   -Test       baut die Tests und führt sie aus
#   -Installer  baut zusätzlich dist\MedalMover-Setup.exe (braucht Inno Setup 6.6 oder neuer, Pfad notfalls in $env:ISCC)
param([switch]$Test, [switch]$Installer)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$core = 'Native', 'MedalLibrary', 'Mover', 'Config', 'Targets', 'Engine' | ForEach-Object { "src\$_.cs" }
$common = '/nologo', '/codepage:65001', '/optimize+', '/platform:x64', '/warn:4', '/r:System.Xml.dll'
New-Item -ItemType Directory -Force bin, dist | Out-Null
if ($Test) {
    & $csc $common /target:exe /out:bin\Tests.exe $core tests\Tests.cs
    if ($LASTEXITCODE) { exit 1 }
    & bin\Tests.exe
    exit $LASTEXITCODE
}
& $csc $common /target:winexe /out:dist\MedalMover.exe /win32icon:src\app.ico /win32manifest:src\app.manifest `
    /resource:src\MainWindow.xaml,MainWindow.xaml /resource:src\app.ico,app.ico `
    "/lib:$fw\WPF" /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll `
    /r:System.Xaml.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    $core src\AssemblyInfo.cs src\MainWindow.cs src\Program.cs
if ($LASTEXITCODE) { exit 1 }
if ($Installer) {
    $iscc = @($env:ISCC, "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
        Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup fehlt. Installieren mit: winget install JRSoftware.InnoSetup' }
    & $iscc /Q installer\MedalMover.iss
    if ($LASTEXITCODE) { exit 1 }
}
Get-ChildItem dist -Filter *.exe | Select-Object FullName, Length
