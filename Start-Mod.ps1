#requires -Version 7.0
[CmdletBinding()]
param([switch]$WithPlugin, [switch]$CheckOnly, [switch]$FlightTest)
$ErrorActionPreference = 'Stop'
$finder = Join-Path $PSScriptRoot 'Plugin/tools/find-game.ps1'
$found = (& $finder -First | Select-Object -First 1) -split '\|'
if ($found[0] -ne 'Steam' -or $found[2] -ne '4.1.1.97') {
    throw "Expected Steam SE2 4.1.1.97. Found $found. Check compatibility before changing versions."
}
$game = $found[1]
$root = Split-Path $game -Parent
$name = (Get-Item "$PSScriptRoot/Mod/*/*.vrgproj").BaseName
function Assert-File([string]$File) {
    if (!(Test-Path -LiteralPath $File -PathType Leaf) -or !(Get-Item -LiteralPath $File).Length) {
        throw "Missing $File. Rebuild before launch."
    }
}
Assert-File "$game/SpaceEngineers2.exe"
if ($FlightTest) {
    $WithPlugin = $true
    $options = @()
} else {
    $latest = Get-ChildItem "$PSScriptRoot/bin" -Directory -Filter 'build-*' | Sort-Object Name -Descending | Select-Object -First 1
    if (!$latest) { throw 'Run Build-Mod.ps1 first.' }
    $mod = Join-Path $latest.FullName $name
    $project = Join-Path $mod "$name.vrgproj"
    Assert-File $project
    Assert-File "$mod/Content/definitionsets.vrb"
    Assert-File "$mod/Content/contentcache.vrb"
    Assert-File "$root/GameData/Vanilla/Vanilla.vrgproj"
    Assert-File "$root/VRage/GameData/Engine/Engine.vrgproj"
    foreach ($block in Get-ChildItem "$mod/Assets" -Directory) {
        $key = $block.Name
        Assert-File "$mod/Content/$key/$($key)_Block.def"
        Assert-File "$mod/Content/$key/Geometry/$key.vrm"
    }
    $options = @(
        "-projectPaths:$project"
        "-globalProjectDirs:$root\GameData;$root\VRage\GameData"
    )
}
if ($WithPlugin) {
    Write-Warning 'Orbital gravity starts on all free ships, including unattended ones. Experimental speed limits apply to all bodies and EVA. Use a disposable single-player save.'
    $config = if ($FlightTest) { 'FlightTest' } else { 'Debug' }
    $plugin = Join-Path $PSScriptRoot "Plugin/bin/$config/$name.dll"
    Assert-File "$PSScriptRoot/Plugin/bin/$config/0Harmony.dll"
    Assert-File $plugin
    $options += "-plugins:$plugin"
}
if ($CheckOnly) {
    Write-Output "Local files verified for $name. Plugin requested = $WithPlugin"
    Write-Output $options
    return
}
if (Get-Process -Name SpaceEngineers2 -ErrorAction SilentlyContinue) { throw 'Close SE2 before launching.' }
$arguments = $options | ForEach-Object { '"' + $_ + '"' }
Start-Process -FilePath "$game/SpaceEngineers2.exe" -WorkingDirectory $game -ArgumentList $arguments
