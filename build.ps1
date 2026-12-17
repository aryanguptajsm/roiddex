param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outDir = Join-Path $root "bin\$Configuration"
$outExe = Join-Path $outDir "Roiddex.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"

# Stop any running Roiddex.exe instance so the output binary is not locked
$running = Get-Process -Name "Roiddex" -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Stopping running Roiddex.exe before build..."
    $running | Stop-Process -Force -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 400
}

New-Item -ItemType Directory -Force -Path $outDir | Out-Null

if (Test-Path $csc) {
    $sources = @(Get-ChildItem (Join-Path $root "src") -Recurse -Filter "*.cs" | ForEach-Object { $_.FullName })
    $optFlag = if ($Configuration -eq "Release") { "/optimize+" } else { "/debug+" }
    $manifestArg = "/win32manifest:" + (Join-Path $root "app.manifest")
    $outArg = "/out:" + $outExe
    & $csc /nologo /target:winexe /platform:x64 $optFlag $manifestArg $outArg `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.IO.Compression.FileSystem.dll /r:System.Windows.Forms.dll `
        $sources
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} elseif (Test-Path $msbuild) {
    & $msbuild (Join-Path $root "Roiddex.csproj") /p:Configuration=$Configuration /p:Platform=x64 /nologo /v:minimal
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    throw "Neither csc.exe nor MSBuild.exe was found under .NET Framework 64-bit v4.0.30319."
}

Write-Host "Built: $outExe"
