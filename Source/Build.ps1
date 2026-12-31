param([switch]$Test)
$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    if (-not (Test-Path -LiteralPath $compiler)) {
        $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    }
    $out = Join-Path $PSScriptRoot 'Build'
    [void][System.IO.Directory]::CreateDirectory($out)
    $sources = @('Program.cs','Appearance.cs','StillWindow.cs','MouseSession.cs','PauseGate.cs')
    $common = @('/nologo','/optimize+','/platform:anycpu','/warn:4','/warnaserror+','/codepage:65001')
    & $compiler @common /target:exe /main:StillMouse.MakeIcon /out:Build\MakeIcon.exe MakeIcon.cs @sources
    if ($LASTEXITCODE -ne 0) { throw 'Icon compiler failed' }
    & '.\Build\MakeIcon.exe' 'Build\StillMouse.ico'
    if ($LASTEXITCODE -ne 0) { throw 'Icon creation failed' }
    $win32 = @('/win32manifest:StillMouse.manifest','/win32icon:Build\StillMouse.ico')
    & $compiler @common @win32 /target:winexe /out:Build\StillMouse.exe @sources
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    if ($Test) {
        & $compiler @common @win32 /target:winexe /define:STILLMOUSE_SMOKE /out:Build\Smoke.exe @sources
        if ($LASTEXITCODE -ne 0) { throw 'Smoke test compiler failed' }
        & $compiler @common @win32 /target:exe /main:StillMouse.TestRunner /out:Build\Checks.exe @sources Tests\*.cs
        if ($LASTEXITCODE -ne 0) { throw 'Test compiler failed' }
        & '.\Build\Checks.exe'
        if ($LASTEXITCODE -ne 0) { throw 'Checks failed' }
    }
    Copy-Item -LiteralPath '.\Build\StillMouse.exe' -Destination '..\StillMouse.exe' -Force
    Write-Output 'Built StillMouse.exe'
}
finally { Pop-Location }
