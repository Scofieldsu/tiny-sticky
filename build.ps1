# Rebuild TinySticky.exe. Usage:
#   powershell -ExecutionPolicy Bypass -File build.ps1 [-Version v0.1.0]
param([string]$Version = "")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$dist = Join-Path $root "dist"
New-Item -ItemType Directory -Force -Path $dist | Out-Null

$jsonPath = Join-Path $root "services.json"
$json = [System.IO.File]::ReadAllText($jsonPath)
$bytes = [System.Text.Encoding]::UTF8.GetBytes($json)
$b64 = [Convert]::ToBase64String($bytes)
$embedded = @"
namespace TinySticky {
    internal static class EmbeddedJson {
        internal const string B64 = "$b64";
        internal static string Text {
            get { return System.Text.Encoding.UTF8.GetString(System.Convert.FromBase64String(B64)); }
        }
    }
}
"@
$utf8Bom = New-Object System.Text.UTF8Encoding $true
[System.IO.File]::WriteAllText((Join-Path $src "EmbeddedJson.cs"), $embedded, $utf8Bom)

if (-not $Version) {
    $ErrorActionPreference = "Continue"
    try { $Version = [string](git -C $root describe --tags --always --dirty 2>$null) } catch { $Version = "" }
    $ErrorActionPreference = "Stop"
}
$Version = ($Version.Trim() -replace '[^0-9A-Za-z._+-]', '')
if (-not $Version) { $Version = "dev" }
$numeric = "0.0.0.0"
if ($Version -match '(\d+)\.(\d+)(?:\.(\d+))?') {
    $patch = if ($Matches[3]) { $Matches[3] } else { "0" }
    $numeric = "{0}.{1}.{2}.0" -f $Matches[1], $Matches[2], $patch
}
$buildInfo = @"
using System.Reflection;

[assembly: AssemblyTitle("Tiny Sticky")]
[assembly: AssemblyProduct("Tiny Sticky")]
[assembly: AssemblyVersion("$numeric")]
[assembly: AssemblyFileVersion("$numeric")]
[assembly: AssemblyInformationalVersion("$Version")]

namespace TinySticky {
    internal static class BuildInfo {
        internal const string Version = "$Version";
    }
}
"@
[System.IO.File]::WriteAllText((Join-Path $src "BuildInfo.cs"), $buildInfo, $utf8Bom)

function Find-Csc {
    $fixed = "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\MSBuild\Current\Bin\Roslyn\csc.exe"
    if (Test-Path -LiteralPath $fixed) { return $fixed }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} "Microsoft Visual Studio\Installer\vswhere.exe"
    if (Test-Path -LiteralPath $vswhere) {
        $found = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\Roslyn\csc.exe"
        $hit = @($found) | Where-Object { $_ -and (Test-Path -LiteralPath $_) } | Select-Object -First 1
        if ($hit) { return [string]$hit }
    }
    throw "csc.exe not found. Install Visual Studio 2022 with MSBuild."
}
$csc = Find-Csc
$fx = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $dist "TinySticky.exe"
$manifest = Join-Path $src "app.manifest"
$icon = Join-Path $src "app.ico"
$sources = @(Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName })
$argList = @(
    "/nologo",
    "/target:winexe",
    "/optimize+",
    "/langversion:10",
    "/platform:x64",
    "/codepage:65001",
    "/utf8output",
    "/lib:$fx",
    "/win32manifest:$manifest",
    "/out:$out"
)
if (Test-Path -LiteralPath $icon) { $argList += "/win32icon:$icon" }
$argList += $sources

& $csc @argList
if ($LASTEXITCODE -ne 0) { throw "csc exited $LASTEXITCODE" }
Copy-Item $jsonPath (Join-Path $dist "services.json") -Force
$item = Get-Item $out
Write-Output ("built {0} {1} ({2} KB)" -f $item.FullName, $Version, [Math]::Round($item.Length / 1KB, 1))
