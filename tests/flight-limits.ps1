# Run in a fresh PowerShell process for each assembly, so the loader cannot reuse
# a different configuration of HaxOrbital with the same assembly name.
param([Parameter(Mandatory)][string]$Game2Dir,
      [Parameter(Mandatory)][ValidateSet('Debug','FlightTest')][string]$Configuration)
$ErrorActionPreference='Stop'
foreach($name in 'VRage.Library','VRage.DCS','VRage.Core','VRage.Multiplayer','VRage.Core.Game','VRage.Physics','Game2.Simulation','Game2.Game'){
    [void][Reflection.Assembly]::LoadFrom("$Game2Dir/$name.dll")
}
$dll=[Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot/../Plugin/bin/$Configuration/HaxOrbital.dll"))
$limits=$dll.GetType('HaxOrbital.Game.FlightLimits',$true)
$configure=$limits.GetMethod('Configure',[Reflection.BindingFlags]'Static,NonPublic')
$mp=[Keen.VRage.Multiplayer.IInProcessClientProvider].Assembly
$transport='Keen.VRage.Multiplayer.Transport'
function New-Fixture([type]$Type){
    [Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($Type)
}
function Set-FixtureField([type]$Type,$Target,$Field,$Value){
    $Type.GetField($Field,'Instance,NonPublic,Public').SetValue($Target,$Value)
}
$hostType=[Keen.VRage.Core.Services.GameSessions.IHostedGameSessionProvider]
$offline=[Keen.VRage.Core.Services.GameSessions.DummyGameSession]::new([Keen.VRage.Core.Services.Networking.DummyPeerToPeerSession]::new())
$hostComponent=New-Fixture ([Keen.Game2.Game.RuntimeSystems.GameSessions.GameSessionHostComponent])
$ready=[Keen.VRage.Library.Threading.Task]::FromResult[Keen.VRage.Core.Services.GameSessions.IHostedGameSession]($offline)
Set-FixtureField $hostComponent.GetType() $hostComponent '_hostedGameSessionTask' $ready
$count=0
foreach($mode in 'Local','PrivateSteam','Remote','MixedClient','OtherWorld','Mismatched','MissingHost','RejectedServer','NoPeer','NoProvider'){
    $handoff=$null
    foreach($side in 'Server','Client'){
        # A real SceneBuilder requires a running DCS engine. Populate only the
        # builder fields the prefix reads, with the installed game's actual types.
        $b=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject([Keen.VRage.Core.Game.Systems.SessionBuilder])
        $b.IsServer=$side -eq 'Server'
        $components=$b.SessionComponents
        $components.Components=[Collections.Generic.List[Keen.VRage.DCS.Builders.EntityBuilder+ComponentBuildInfo]]::new()
        $services=$b.ExternalServices
        if($b.IsServer -and $mode -notin 'MissingHost','Remote'){
            $null=$services.Set($hostType,$hostComponent)
        }
        if($mode -notin 'Remote','NoPeer'){
            $peer=$mp.GetType("$transport.InProcess.InProcess${side}PeerTransportSessionComponent",$true)
            $components.Components.Add([Keen.VRage.DCS.Builders.EntityBuilder+ComponentBuildInfo]::new($peer,$null,$handoff,$null))
        }
        if($mode -notin 'Remote','NoProvider'){
            $provider=[Runtime.CompilerServices.RuntimeHelpers]::GetUninitializedObject($mp.GetType('Keen.VRage.Multiplayer.InProcessClientProvider',$true))
            $null=$services.Set([Keen.VRage.Multiplayer.IInProcessClientProvider],$provider)
        }
        if($mode -in 'Remote','MixedClient','MissingHost' -or ($mode -eq 'PrivateSteam' -and $b.IsServer)){
            $peer=$mp.GetType("$transport.OutOfProcess.$side.OutOfProcess${side}PeerTransportSessionComponent",$true)
            $components.Components.Add([Keen.VRage.DCS.Builders.EntityBuilder+ComponentBuildInfo]::new($peer,$null,$null,$null))
        }
        $stock=[Keen.Game2.Simulation.GameSystems.Movement.VelocityLimitProvider]::new(310,300,6.28)
        $null=$services.Set([Keen.Game2.Simulation.GameSystems.Movement.IVelocityLimitProvider],$stock)
        $b.ExternalServices=$services
        $b.SessionComponents=$components
        $s=[Keen.VRage.Physics.SceneSettings]::new()
        if($mode -ne 'OtherWorld'){$s.WorldManager=[Keen.VRage.Physics.World.LargeWorldManagerSettings]::new()}
        $s.EnableBreakHandler=$b.IsServer
        $s.LinearSpeedLimit=if($mode -eq 'Mismatched' -or ($mode -eq 'RejectedServer' -and $b.IsServer)){350}else{300}
        $s.CharacterSpeedLimit=310
        $liveServices=[Keen.VRage.Core.Game.Systems.SessionExternalServices]::new($services)
        $params=[object[]]@($b,$s)
        $configure.Invoke($null,$params)
        $actual=$params[1]
        $provided=$b.ExternalServices.TryGet[Keen.Game2.Simulation.GameSystems.Movement.IVelocityLimitProvider]()
        if($b.IsServer){
            $server=New-Fixture ([Keen.VRage.Core.Game.Systems.Session])
            Set-FixtureField $server.GetType() $server '<ExternalServices>k__BackingField' $liveServices
            $scene=New-Fixture ([Keen.VRage.DCS.Scenes.Scene])
            Set-FixtureField $scene.GetType() $scene '<UserObject>k__BackingField' $server
            $data=[Keen.VRage.DCS.Accessors.DEntityContext]::new($scene,(New-Fixture ([Keen.VRage.DCS.Accessors.DEntity])))
            $entity=New-Fixture ([Keen.VRage.DCS.Components.Entity])
            Set-FixtureField $entity.GetType() $entity '<Data>k__BackingField' $data
            $handoff=New-Fixture ($mp.GetType("$transport.InProcess.InProcessServerPeerTransportSessionComponent",$true))
            Set-FixtureField ([Keen.VRage.DCS.Components.Component]) $handoff '<Entity>k__BackingField' $entity
        }
        $active=($mode -in 'Local','PrivateSteam' -or ($mode -eq 'MixedClient' -and $b.IsServer))
        $count++
        $change=if($active){2200}else{0}
        if($actual.LinearSpeedLimit -ne ($s.LinearSpeedLimit+$change) -or
           $actual.CharacterSpeedLimit -ne (310+$change) -or
           $provided.LinearVelocityLimit -ne (300+$change) -or
           $provided.LinearVelocityLimitCharacter -ne (310+$change) -or
           $provided.AngularVelocityLimit -ne $stock.AngularVelocityLimit -or $stock.LinearVelocityLimit -ne 300){
            throw "Unexpected limits for $Configuration $side $mode, got $($actual.LinearSpeedLimit) and $($provided.LinearVelocityLimit)"
        }
    }
}
Write-Output "PASS $Configuration managed scene limits, $count cases"
