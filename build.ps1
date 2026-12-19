# Baut dist\MedalMover.exe mit dem Compiler, der in Windows enthalten ist.
param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$csc = "$fw\csc.exe"
$core = 'Native', 'MedalLibrary', 'Mover', 'Config', 'Engine' | ForEach-Object { "src\$_.cs" }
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
Get-Item dist\MedalMover.exe | Select-Object FullName, Length
