#requires -Version 7.0
[CmdletBinding()]
param([string]$SdkRoot, [switch]$FullSdk)
$ErrorActionPreference = 'Stop'
if (!$SdkRoot) {
    $game = (& "$PSScriptRoot/Plugin/tools/find-game.ps1" -First | Select-Object -First 1) -split '\|'
    if ($game[0] -eq 'Steam') {
        $common = Split-Path (Split-Path $game[1])
        $SdkRoot = Join-Path $common 'Space Engineers 2 - Mod SDK'
    }
}
if (!$SdkRoot -or !(Test-Path "$SdkRoot/Editor/VRage.ContentPipeline.Builder.dll")) {
    throw 'Supply -SdkRoot pointing to the installed Space Engineers 2 - Mod SDK folder.'
}
$SdkRoot = (Resolve-Path $SdkRoot).Path
$editor = Join-Path $SdkRoot 'Editor'
$source = Get-Item "$PSScriptRoot/Mod/*/*.vrgproj"
$name = $source.BaseName
$build = Join-Path $PSScriptRoot ('bin/build-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
$package = Join-Path $build $name
$project = Join-Path $package "$name.vrgproj"
$tool = "$PSScriptRoot/bin/tool"
$reference = "$SdkRoot/GameData"

dotnet build "$PSScriptRoot/tools/ContentBuilder/ContentBuilder.csproj" "-p:EditorDir=$editor" -o $tool --nologo -v:q
if ($LASTEXITCODE) { throw 'Failed to build the local SDK host.' }
New-Item -ItemType Directory -Path $package | Out-Null
foreach ($entry in @($source.Name, 'Assets.meta', 'Assets')) {
    Copy-Item -LiteralPath (Join-Path $source.DirectoryName $entry) -Destination $package -Recurse
}
# Local -projectPaths builds load at startup. English strings must be present
# before TextManager initializes. Keep the editable World project usable for
# late-mounted mods, which cannot push another Core definition set.
$localeMeta = Join-Path $package "Assets/${name}_Locale.def.meta"
$locale = Get-Content -LiteralPath $localeMeta -Raw | ConvertFrom-Json -AsHashtable
$locale.'$Value'.InternalItems = @($locale.'$Value'.InternalItems | Where-Object { !$_.DefinitionSetName }) + @(
    [ordered]@{ '$Type'='VRage:Keen.VRage.ContentPipeline.Definitions.DefinitionSetItem'; DefinitionSetName='Core' }
)
$locale | ConvertTo-Json -Depth 64 | Set-Content -LiteralPath $localeMeta -Encoding utf8NoBOM
$startupProject = Get-Content -LiteralPath $project -Raw | ConvertFrom-Json -AsHashtable
$startupProject.'$Value'.DefinitionSetNames = @('World','Core')
$startupProject | ConvertTo-Json -Depth 64 | Set-Content -LiteralPath $project -Encoding utf8NoBOM
if (!$FullSdk) {
    # A clean copy of the SDK templates and materials needed for inheritance avoids
    # re-indexing the entire game. These inputs stay outside the mod's package.
    $reference = Join-Path $build 'References'
    function Copy-SdkInput([string]$RelativePath) {
        $file = Join-Path $reference $RelativePath
        if (Test-Path -LiteralPath $file) { return }
        $null = New-Item -ItemType Directory -Path (Split-Path $file) -Force
        Copy-Item -LiteralPath "$SdkRoot/GameData/$RelativePath" -Destination $file
    }
    foreach ($base in 'Engine','Vanilla') {
        Copy-SdkInput "$base/$base.vrgproj"
        Copy-SdkInput "$base/Assets.meta"
        $null = New-Item -ItemType Directory "$reference/$base/Assets"
    }
    foreach ($file in Get-Content "$PSScriptRoot/tools/sdk-inputs.txt") {
        Copy-SdkInput $file
        Copy-SdkInput "$file.meta"
        $parent = Split-Path $file
        while ($parent -and (Split-Path $parent -Leaf) -ne 'Assets') {
            if (Test-Path "$SdkRoot/GameData/$parent.meta") { Copy-SdkInput "$parent.meta" }
            $parent = Split-Path $parent
        }
        $compiled = $file -replace '/Assets/','/Content/' -replace '\.partialdef$','.def'
        if (Test-Path "$SdkRoot/GameData/$compiled") { Copy-SdkInput $compiled }
    }
}
$opts = @('--project',$project,'--globalProjectDirs',$reference,'--globalAssemblyDirs',$editor,'--verbose')
function Invoke-Pipeline([string]$Stage, [string[]]$Extra) {
    $log = "$build/$Stage.log"
    Write-Host "Running SDK $Stage for $name. Log at $log"
    & dotnet "$tool/ContentBuilder.dll" $editor @opts @Extra *> $log
    if ($LASTEXITCODE -or (Select-String -Path $log -Pattern '(?:fail|crit|error): ' -Quiet)) {
        throw "SDK $Stage failed. See $log"
    }
}
$pathBefore = $env:PATH
try {
    $env:PATH = "$editor\runtimes\win-x64\native;$editor;$env:PATH"
    Invoke-Pipeline 'build'
    Invoke-Pipeline 'cache' @('--generateCaches','--metadata')
} finally {
    $env:PATH = $pathBefore
}
function Assert-Output([string]$File) {
    $path = Join-Path "$package/Content" $File
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or !(Get-Item -LiteralPath $path).Length) {
        throw "Missing SDK output $path. See $build/build.log"
    }
}
$blocks = @(Get-ChildItem "$package/Assets" -Directory)
foreach ($block in $blocks) {
    $key = $block.Name
    Assert-Output "$key/Geometry/$key.vrm"
    foreach ($part in 'Block','Binding','Model','Server','Client','ServerComposition','ClientComposition','Kind') {
        Assert-Output "$key/$($key)_$part.def"
    }
}
Assert-Output "SystemProjector/SystemProjector_Group.def"
Assert-Output "HaxOrbital_Locale.def"
Assert-Output 'definitionsets.vrb'
Assert-Output 'contentcache.vrb'
$warnings = 0
foreach ($meta in Get-ChildItem "$package/Assets" -Recurse -Filter '*.meta') {
    $doc = Get-Content $meta.FullName -Raw | ConvertFrom-Json -AsHashtable
    foreach ($item in $doc.'$Value'.InternalItems) {
        foreach ($problem in $item.Problems) {
            if ($problem.Severity -eq 'Warning') { $warnings++ }
            if ($problem.Severity -in 'Error','Fatal') { throw "SDK error in $($meta.FullName). See $build/build.log" }
        }
    }
}
if ($warnings) { Write-Warning "$warnings SDK warnings. Review $build/build.log before using this build." }
Write-Host "Verified $($blocks.Count) models, block and menu definitions and both caches."
Write-Output $project
