using System.Runtime.CompilerServices;
using Hax.Orbits;
using Keen.Game2.Simulation;
using Keen.Game2.Simulation.GameSystems.Identities;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Atmosphere;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Pilotable;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Movement;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.Shared.Movement;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.GameTimes;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.CoreData;
using Keen.VRage.DCS.Internal;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Multiplayer;
using Keen.VRage.Multiplayer.SecureIds;
using Keen.VRage.Physics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Physics.Character;
using Keen.VRage.Voxels.Components;
using SE2Core;
using V=Hax.Orbits.Vector3d;

namespace HaxOrbital.Game;

// The UI observes immutable snapshots. No UI state drives the simulation.
internal sealed record FlightFrame(long At, string Status, bool Active=false,
    string Primary="", V Center=default, FlightRange Range=default, OrbitState State=default,
    FlightGuide? Guide=null, float Limit=0, float Stock=0, double Mass=0, double Thrust=0,
    double Gravity=0, double CoastTime=0, CoastReport? Report=null, double PeakSpeed=0,
    int Affected=-1, double NetGravity=0, bool Suit=false, int FreeBodies=0);

internal sealed class FlightServer(Session server)
{
    static readonly ConditionalWeakTable<Session,FlightServer> worlds=new();
    static volatile FlightFrame latest=new(0,"Waiting for a single-player world");
    static Type? collect;
    static Type? kinematic,sharedMotion;
    int[]? query;
    static Feature feature=null!;
    internal static FlightFrame Latest=>latest;
    internal static void Declare()
    {
        var limits=Feature.Define("Orbital trial speed envelope",FlightLimits.Declare);
        feature=Feature.Define("Orbital trial server step",f=>{
            collect=f.NeedType("Keen.VRage.Physics.Havok.PhysicsUpdate+OnCollectChangesForDynamicBodies");
            kinematic=f.NeedType("Keen.VRage.Physics.Data.KinematicTag");
            sharedMotion=f.NeedType("Keen.VRage.Physics.Havok.MotionSharing.SharedMotionData");
            f.Prefix(typeof(Session),nameof(Session.Update),typeof(FlightServer),nameof(BeforeUpdate),args:[typeof(bool)]);
        },limits);
        ProjectileGravity.Declare(feature);
    }

    // Session.Update also runs during pause, with lifetime updates disabled.
    static void BeforeUpdate(Session __instance,bool doEntityLifetimeUpdates)
    {
        if (!FlightLimits.Requested || !doEntityLifetimeUpdates || __instance!=Sessions.Server ||
            __instance.IsUnloading || feature?.On!=true) return;
        try
        {
            var world=worlds.GetValue(__instance,s=>new(s));
            world.Queue();
        }
        catch(Exception failure){Feature.HookFailed(typeof(FlightServer),nameof(BeforeUpdate),failure);}
    }

    readonly List<Entity> pilots=[];
    readonly FlightRecorder recorder=new();
    long last=-1, nextReport, nextLog, fieldTick=-1;
    internal static ReadOnlySpan<GravitySource> CurrentField(Session session)
    {
        if(!FlightLimits.Requested || feature?.On!=true || session!=Sessions.Server ||
            session.IsUnloading || !worlds.TryGetValue(session,out var world) || world.disabled ||
            session.Get<IGameTime>().FrameTime.Ticks!=world.fieldTick)return default;
        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(world.sources);
    }
    int queued;
    bool checkedOrder, ordered, disabled;
    double peak;
    float gravityScale;

    void Queue()
    {
        if(disabled)return;
        if(!checkedOrder)
        {
            checkedOrder=true;
            var scene=server.Scene;
            int thrust=scene.GetSequenceIndicesOf<ThrustComponent.OnComputeThrust.OnApplyLinearImpulse>().End;
            int step=scene.GetSequenceIndicesOf<ThrustComponent.OnComputeThrust.End>().Begin;
            int physics=scene.GetSequenceIndicesOf(collect!).Begin;
            ordered=thrust<step && step<physics;
            Log.Write($"Flight job order · thrust {thrust}, trial {step}, physics {physics}");
        }
        if(!ordered){Reject("Unsupported physics job order"); disabled=true; return;}
        if(Interlocked.Exchange(ref queued,1)!=0)return;
        server.Scene.MoveToDCS<ThrustComponent.OnComputeThrust.End>().OnCompleted(Step);
    }

    void Step()
    {
        Interlocked.Exchange(ref queued,0);
        try
        {
            if(!server.Scene.IsCurrentThreadDCS() || server!=Sessions.Server || server.IsUnloading ||
                feature.On!=true || server.TryGet<ILoadingPhase>()?.SyncLoading==true)
            { Reject("Waiting for simulation");return; }
            var clock=server.Get<IGameTime>();
            long now=clock.FrameTime.Ticks;
            if(now==last)return;
            var physics=server.Get<IPhysics>();
            double dt=physics.StepDelta;
            bool gap=last>=0 && now-last!=UpdateTime.TIME_PER_FRAME.Ticks;
            last=now;
            if(gap || clock.DeltaTime!=UpdateTime.TIME_PER_FRAME || !double.IsFinite(dt) ||
                Math.Abs(dt-1.0/60)>1e-6){Reject("Interrupted physics step");return;}
            if(FlightLimits.Read(server) is not {Server:true} limits)
            { Reject("Server speed unchanged · check offline host in HaxOrbital log");return; }
            if(Sessions.Client is not {} client)
            { Reject("Waiting for local client");return; }
            if(FlightLimits.Read(client) is not {Server:false} remote || remote.Limit!=limits.Limit || remote.Eva!=limits.Eva)
            { Reject("Client speed mismatch · see HaxOrbital log");return; }
            Sample(limits,physics,dt);
        }
        catch(Exception error)
        {
            disabled=true;
            Reject("Orbital gravity stopped · see HaxOrbital log");
            Log.Write($"Orbital gravity disabled for this world: {error}");
        }
    }

    readonly List<GravitySource> sources=[];
    readonly List<(VoxelPlanetComponent Planet,GravityGeneratorComponent Field)> generators=[];
    readonly ConditionalWeakTable<Entity,GravityImpulse> impulses=new();
    Entity? tracked;
    VoxelPlanetComponent? primary;

    void ResetTrack()
    {
        tracked=null;
        primary=null;
        recorder.Reset();
        peak=0;
        nextReport=0;
    }

    void Reject(string reason)
    {
        fieldTick=-1;
        ResetTrack();
        if(latest.Affected>=0 || latest.Status!=reason || Environment.TickCount64-latest.At>=500)
            latest=new(Environment.TickCount64,reason);
    }

    // The pilot selects telemetry only. Physics must also run while on foot.
    bool LocalWorld(out CubeGridComponent? observed,out Entity? suit)
    {
        observed=null;
        suit=null;
        var parts=server.SessionComponents.Components;
        var ids=parts.OfType<IdentitiesSessionComponent>().SingleOrDefault();
        var local=server.TryGet<IInProcessClientProvider>();
        if(ids==null || local==null || !parts.OfType<SinglePlayerSecureEntityIdsSessionComponent>().Any() ||
            !ids.LocalIdentity.IsValid() || ids.TryGetClientFromIdentity(ids.LocalIdentity)!=local.LocalClientId ||
            ids.GetClientIds().Any(id=>id!=local.LocalClientId))return false;
        pilots.Clear();
        server.TryFillAliveCharacters(pilots);
        foreach(var pilot in pilots)
        {
            if(pilot.AsInterface<IOwnerProvider>()?.Owner!=ids.LocalIdentity)continue;
            var seat=pilot.TryGet<SeatableComponent>()?.CurrentSeat;
            if(seat==null){suit=pilot;break;}
            var b=seat.Entity.TryGet<CubeBlockComponent>();
            if(b!=null && !b.IsDestroyed && !b.Grid.GridClosing &&
                b.Entity.Components.OfType<SeatComponent>().Any(s=>s.HasPilot && s.Pilot==pilot))
            {observed=b.Grid;break;}
        }
        return true;
    }

    static V Vector(Vector3D v)=>new(v.X,v.Y,v.Z);

    readonly record struct Telemetry(Entity Body,bool Suit,VoxelPlanetComponent Planet,V Center,
        FlightRange Range,OrbitState State,float Mass,double Thrust,double StockG,double NetG,
        bool Active,string Status,bool Burning);

    void Sample(FlightLimits.Envelope caps,IPhysics physics,double dt)
    {
        if(!LocalWorld(out var observed,out var suit)){Reject("Requires a local single-player world");return;}
        float scale=physics.GravityMultiplier;
        if(physics.GlobalGravity!=Vector3.Zero)
        {Reject($"Non-planetary world gravity · {physics.GlobalGravity}");return;}
        if(!(scale>0 && float.IsFinite(scale)))
        {Reject($"Invalid gravity scale · {scale}");return;}
        if(scale!=gravityScale)
        {
            gravityScale=scale;
            ResetTrack();
            Log.Write($"Orbital gravity · world {physics.GlobalGravity} · rigid body scale {scale:R}×");
        }
        var tracker=server.SessionComponents.Components.OfType<PlanetTrackerSessionComponent>().FirstOrDefault();
        sources.Clear();
        generators.Clear();
        if(tracker!=null)foreach(var world in tracker.Planets)
        {
            if(world.Lifetime.IsInvalidOrExpired)continue;
            var planet=world.Component;
            if(planet.Entity.TryGet<GravityGeneratorComponent>() is not {GravityShape:GravityShapeType.Spherical} field)continue;
            var range=new FlightRange(planet.Radius,planet.RadiusWithMaxHills,field.GravitationalAcceleration,
                field.AffectDistance,0,scale);
            if(!range.Valid)continue;
            sources.Add(new(Vector(world.Transform.Position),range));
            generators.Add((planet,field));
        }
        if(sources.Count==0){Reject("No tracked spherical bodies");return;}
        fieldTick=last;
        int affected=0,freeBodies=0;
        Telemetry? sample=null;
        // One query over authoritative rigid bodies, independent of their gameplay
        // type. A joint between two free grids does not anchor either of them.
        query??=[
            TypeId<InstanceBind<Entity>>.Value,TypeId<RigidBodyData>.Value,
            TypeId<DynamicTag>.Value,TypeId<IsSimulated>.Value,
            TypeId<StagingTag>.Value,TypeId<ConcurrentInit>.Value,TypeId<TransformDriven>.Value,
            RuntimeDataInfo.Of(kinematic!).TypeId,RuntimeDataInfo.Of(sharedMotion!).TypeId];
        foreach(var id in SceneMarshal.QueryEntities(server.Scene,query,4))
        {
            var entity=Entity.TryGetFromDataEntity(new DEntityContext(server.Scene,id));
            if(entity==null || entity.DEntity!=id || entity.Data.Has<ConnectedToStaticEntity>())continue;
            var grid=entity.TryGet<CubeGridComponent>();
            if(grid!=null && (grid.GridClosing || !Instruments.Alive(server,grid)))continue;
            bool character=entity.Data.Has<CharacterPhysicsData>();
            if(character && entity.TryGet<SeatableComponent>()?.CurrentSeat!=null)continue;
            if(StepBody(entity,entity==suit || grid!=null && grid==observed,character,dt,ref sample))
            {
                if(grid!=null)affected++;
                freeBodies++;
            }
        }
        if(sample is not {} ship)
        {
            if(tracked!=null)ResetTrack();
            if(last>=nextReport)
            {
                nextReport=last+TimeSpan.TicksPerSecond/5;
                latest=new(Environment.TickCount64,observed==null?"Waiting for suit telemetry":"Docked or unavailable ship",
                    Affected:affected,FreeBodies:freeBodies);
            }
        }
        else Report(ship,caps,dt,affected,freeBodies);
        if(last>=nextLog)
        {
            nextLog=last+TimeSpan.TicksPerSecond*5;
            if(latest.Limit<=0)
                Log.Write($"Flight {last} · {latest.Status} · {freeBodies} bodies · {affected} grids · {sources.Count} sources");
            else Log.Write($"Flight {last} · {latest.Status} · {freeBodies} bodies · {affected} grids · {sources.Count} sources · {latest.Primary} · altitude {(latest.State.Position.Length-latest.Range.Reference)/1000:F3} km · radial {latest.Guide?.RadialSpeed:F2} m/s · r {latest.State.Position} v {latest.State.Velocity} · mass {latest.Mass} kg · thrust {latest.Thrust:F0} N · stock g {latest.Gravity:F5} net g {latest.NetGravity:F5} · μ {latest.Range.Model.Mu:R} · requested {caps.Limit}, peak {peak:F2} m/s · {latest.Report}");
        }
    }

    bool StepBody(Entity entity,bool observe,bool suit,double dt,ref Telemetry? sample)
    {
        var data=entity.Data;
        if(!data.Has<IsSimulated>() || !data.Has<DynamicTag>() || data.Has<TransformDriven>() ||
            !data.TryGet<RigidBodyMassProperties>(out var mass) || !(mass.InvMass>0 && mass.Mass>0 && float.IsFinite(mass.Mass)) ||
            !data.TryGet<RigidBodyData>(out var rb))return false;
        var pose=data.GetWorldTransform();
        var com=Vector(WorldTransform.Transform(mass.CenterOfMass,pose));
        var field=GravityField.At(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sources),com);
        if(field.Primary<0)return false;
        var source=sources[field.Primary];
        var state=new OrbitState(com-source.Center,Vector(rb.LinearVelocity));
        if(!state.IsFinite)return false;
        V stock=data.TryGet<CustomGravity>(out var actual)?Vector(actual.Value):default;
        V measured=data.TryGet<GravityEffectData>(out var effect)?Vector(effect.GravitySum):default;
        V natural=default;
        for(int i=0;i<sources.Count;i++)
        {
            if((Vector(pose.Position)-sources[i].Center).Length<=sources[i].Range.Influence)
                natural+=Vector(generators[i].Field.GetGravityAtPoint(pose.Position).GravitySum);
        }
        // Character controllers have their own native gravity. Keep the suit
        // on stock physics when supported, climbing or walking. In free flight
        // target the same field as the ship so an EVA can coast alongside it.
        bool supported=suit && (!data.TryGet<CharacterPhysicsState>(out var controller) ||
            controller.State is not (CharacterState.Floating or CharacterState.Falling or CharacterState.Jumping)
            || controller.Supported);
        bool consistent=stock.IsFinite && measured.IsFinite && (measured-stock).Length<=.001;
        if(!suit)
        {
            stock=source.Range.Stock(stock);
            natural=source.Range.Stock(natural);
        }
        V extra=default;
        string? issue=supported?"Suit · surface contact":field.Weight==0?"Stock surface gravity":
            !consistent || !field.TryCorrection(stock,natural,out extra)?"Unverified gravity field":null;
        if(issue==null && extra.LengthSquared>0)
        {
            var change=impulses.GetValue(entity,static _=>new GravityImpulse())
                .Step(last,UpdateTime.TIME_PER_FRAME.Ticks,state.Velocity,extra*dt);
            var dv=change*mass.Mass;
            var impulse=new Vector3((float)dv.X,(float)dv.Y,(float)dv.Z);
            ref var writable=ref data.TryGetWritePtr<RigidBodyData>();
            if(Unsafe.IsNullRef(ref writable) || !float.IsFinite(impulse.LengthSquared()))issue="Body unavailable";
            else writable.ApplyLinearImpulse(in mass,in impulse);
        }
        if(observe)
        {
            double extent=suit?2:BoundingBoxData.TryGetWorldAABB(data) is {} bounds?Math.Ceiling(bounds.Size.Length()*2):100;
            var range=source.Range with {Extent=extent};
            double thrust=data.TryGet<ActiveThrustData>(out var applied)?applied.ComputedThrustPerFrame.Length()/dt:0;
            bool air=data.TryGet<AirData>(out var gas) && gas.Density!=0;
            bool dampeners=data.Has<DampeningData>() || GameFeatureConfig.ThrustAlwaysDampensGravity;
            string status=issue??(field.Weight<1?"Surface transition":air?"Orbital gravity · in atmosphere":
                dampeners?"Orbital gravity · dampeners on":"Orbital gravity active");
            if(suit && !supported)status="EVA · "+status;
            if(range.Valid)sample=new(entity,suit,generators[field.Primary].Planet,source.Center,range,state,mass.Mass,
                thrust,stock.Length,issue==null?(stock+extra).Length:stock.Length,issue==null,status,
                thrust>0 || air || dampeners || issue!=null);
        }
        return issue==null;
    }

    void Report(Telemetry ship,FlightLimits.Envelope caps,double dt,int affected,int freeBodies)
    {
        if(tracked!=ship.Body || primary!=ship.Planet)
        {
            ResetTrack();
            tracked=ship.Body;
            primary=ship.Planet;
        }
        recorder.Step(ship.Range,ship.State,dt,ship.Burning);
        peak=Math.Max(peak,ship.State.Velocity.Length);
        if(last<nextReport && latest.Status==ship.Status)return;
        nextReport=last+TimeSpan.TicksPerSecond/5;
        FlightGuide? guide=ship.State.Position.Length>ship.Range.Hills?ship.Range.Describe(ship.State):null;
        latest=new(Environment.TickCount64,ship.Status,ship.Active,ship.Planet.Name,ship.Center,
            ship.Range,ship.State,guide,ship.Suit?caps.Eva:caps.Limit,caps.Stock,ship.Mass,ship.Thrust,ship.StockG,
            recorder.Seconds,recorder.Report,peak,affected,ship.NetG,ship.Suit,freeBodies);
    }
}
