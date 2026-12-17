param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$msbuild = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (Test-Path $msbuild) {
    & $msbuild (Join-Path $root "Roiddex.csproj") /p:Configuration=$Configuration /p:Platform=x64 /nologo /v:minimal
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
} else {
    $outDir = Join-Path $root "bin\$Configuration"
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
    $sources = Get-ChildItem (Join-Path $root "src") -Recurse -Filter "*.cs" | ForEach-Object { $_.FullName }
    & $csc /nologo /target:winexe /platform:x64 /optimize+ `
        /win32manifest:(Join-Path $root "app.manifest") `
        /out:(Join-Path $outDir "Roiddex.exe") `
        /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
        $sources
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

Write-Host "Built: $(Join-Path $root "bin\$Configuration\Roiddex.exe")"

