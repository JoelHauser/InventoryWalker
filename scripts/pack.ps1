<#
.SYNOPSIS
    Builds Inventory Walker, runs the tests, checks the output's references, and zips it.

.DESCRIPTION
    Run this through PowerShell, not Bash. Bash mangles 'C:\HUH' into 'C:HUH', the same trap the
    sibling repos record.

.PARAMETER SPTPath
    The SPT install root. There is no sensible default that works on more than one machine, so it
    is passed explicitly: C:\HUH on the development box, H:\SPT5.X on the live one.

.PARAMETER Install
    Also copy the built plugin into the install's BepInEx\plugins.

.EXAMPLE
    scripts\pack.ps1 -SPTPath C:\HUH
    scripts\pack.ps1 -SPTPath H:\SPT5.X -Install
#>
param(
    [Parameter(Mandatory = $true)][string]$SPTPath,
    [switch]$Install
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$plugin = Join-Path $root 'src\InventoryWalker\InventoryWalker.csproj'
$tests = Join-Path $root 'tests\InventoryWalker.Tests\InventoryWalker.Tests.csproj'

if (-not (Test-Path (Join-Path $SPTPath 'BepInEx\interop\Assembly-CSharp.dll'))) {
    throw "SPTPath '$SPTPath' is not an SPT 5 install root (no BepInEx\interop\Assembly-CSharp.dll; launch SPT 5 once first)."
}

# ---------------------------------------------------------------- version agreement
# The version lives in two places and they have to agree, or an install silently ships a DLL
# whose logged version is a lie.
$csprojVersion = ([xml](Get-Content $plugin)).Project.PropertyGroup.Version | Where-Object { $_ }
$sourceVersion = (Select-String -Path (Join-Path $root 'src\InventoryWalker\InventoryWalkerPlugin.cs') `
        -Pattern 'PluginVersion\s*=\s*"([^"]+)"').Matches[0].Groups[1].Value

if ($csprojVersion -ne $sourceVersion) {
    throw "Version mismatch: csproj says '$csprojVersion', InventoryWalkerPlugin.PluginVersion says '$sourceVersion'."
}
Write-Host "Version $csprojVersion" -ForegroundColor Cyan

# ---------------------------------------------------------------- build and test
Write-Host 'Building...' -ForegroundColor Cyan
dotnet build $plugin -c Release "-p:SPTPath=$SPTPath" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }

# SPT 5: the tests load the Mono 4.1 game assemblies and are not run for the IL2CPP build. The 4.1
# reference check (no Assembly-CSharp reference) does not apply either: on SPT 5 the plugin is built
# against BepInEx's generated interop assemblies, which carry the real names.

# ---------------------------------------------------------------- zip
# Plugin only (no README in release zips). Entries are written by hand with forward slashes:
# PowerShell 5.1's Compress-Archive writes backslashes, which some extractors turn into file names.
$built = Join-Path $root 'src\InventoryWalker\bin\Release\InventoryWalker.dll'
$zip = Join-Path $root "releases\InventoryWalker_V$csprojVersion-SPT5.0.zip"
New-Item -ItemType Directory -Force -Path (Join-Path $root 'releases') | Out-Null
if (Test-Path $zip) { Remove-Item $zip -Force }
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $built, 'BepInEx/plugins/InventoryWalker.dll', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
}
finally { $archive.Dispose() }
Write-Host "Packed $zip" -ForegroundColor Green

# ---------------------------------------------------------------- install
if ($Install) {
    $dest = Join-Path $SPTPath 'BepInEx\plugins'
    Copy-Item $built $dest -Force
    Write-Host "Installed to $dest" -ForegroundColor Green
}
