[CmdletBinding()]
param([switch]$Plugin,[switch]$NoRestore,[string]$Game2Dir,[switch]$Blender)
$ErrorActionPreference='Stop'
$project=Get-Item "$PSScriptRoot/Mod/*/*.vrgproj"
$name=$project.BaseName
function Invoke-Checked([string]$Exe, [string[]]$Arguments) {
    & $Exe @Arguments
    if($LASTEXITCODE){throw "$Exe exited with code $LASTEXITCODE"}
}
$build=@('-c','Debug','-m:1','--nologo','-v:q')
if($NoRestore){$build+='--no-restore'}
Invoke-Checked node @("$PSScriptRoot/tests/content.cjs")
foreach($checks in Get-ChildItem "$PSScriptRoot/native/*.Checks/*.Checks.csproj"){
    Invoke-Checked dotnet (@('build',$checks.FullName)+$build)
    Invoke-Checked dotnet @('run','--project',$checks.FullName,'--no-build','-c','Debug')
}
if(Test-Path "$PSScriptRoot/tests/orbital.test.cjs"){Invoke-Checked node @("$PSScriptRoot/tests/orbital.test.cjs")}
if($Blender){Invoke-Checked blender @('-b','--factory-startup','--python-exit-code','1','--python',"$PSScriptRoot/tests/blocks.py")}
if($Plugin){
    if(!$Game2Dir){
        $game=(& "$PSScriptRoot/Plugin/tools/find-game.ps1" -First | Select-Object -First 1) -split '\|'
        if($game[0] -ne 'Steam'){throw 'Supply -Game2Dir with the path to the retail Game2 folder.'}
        $Game2Dir=$game[1]
    }
    Invoke-Checked dotnet (@('build',"$PSScriptRoot/Plugin/$name.csproj","-p:Game2Dir=$Game2Dir")+$build)
    & "$PSScriptRoot/tests/inspection.test.ps1"
    Invoke-Checked dotnet (@('build',"$PSScriptRoot/tests/compat-host/compat-host.csproj")+$build)
    $hostDll=(Get-ChildItem "$PSScriptRoot/tests/compat-host/bin/Debug" -Filter compat-host.dll -File -Recurse | Select-Object -First 1).FullName
    $result=& dotnet $hostDll "$PSScriptRoot/Plugin/bin/Debug/$name.dll" $Game2Dir
    $result
    if($LASTEXITCODE -or ($result -match '^(WARN|OFF|CRASH|NOFEATURES)\|') -or !($result -match '^OK\|')){throw 'Plugin compatibility check failed'}
    $trialBuild=$build | ForEach-Object {if($_ -eq 'Debug'){'FlightTest'}else{$_}}
    Invoke-Checked dotnet (@('build',"$PSScriptRoot/Plugin/$name.csproj","-p:Game2Dir=$Game2Dir")+$trialBuild)
    $trial=& dotnet $hostDll "$PSScriptRoot/Plugin/bin/FlightTest/$name.dll" $Game2Dir
    $trial
    if($LASTEXITCODE -or ($trial -match '^(WARN|OFF|CRASH|NOFEATURES)\|') -or
        !($trial -match '^OK\|Orbital trial server step') -or !($trial -match '^OK\|Orbital trial speed envelope')){
        throw 'Flight test compatibility check failed'
    }
    foreach($config in 'Debug','FlightTest'){
        Invoke-Checked pwsh @('-NoProfile','-File',"$PSScriptRoot/tests/flight-limits.ps1",
            '-Configuration',$config,'-Game2Dir',$Game2Dir)
    }
}
