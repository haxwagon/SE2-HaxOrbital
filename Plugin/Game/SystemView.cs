using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Player;
using Keen.Game2.Simulation.GameSystems.GPS;
using Keen.VRage.Core.Game.Systems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.GameSystems.Gravity;
using Keen.VRage.Core.Game.GameSystems.GameTimes;
using System.Runtime.CompilerServices;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Physics.Data;
using Keen.VRage.Voxels.Components;
using Hax.Map;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.Physicss;
using Keen.VRage.Core.Game.Utils;
using SE2Core;
using Hax.Orbits;
using V=Hax.Orbits.Vector3d;

namespace HaxOrbital.Game;

internal sealed partial class Instruments
{
    readonly OrbitDisplay display=new(){ShowHud=true,ShowMap=true};
    Hologram? drawing;
    long refresh;
    string detail="";

    string? previousCounts;
    // Never hand a live game entity to the UI. IDs remain stable across range sorting.
    sealed class Track(long id)
    {
        public readonly long Id=id;
        double time=double.NaN;
        V position;
        V? velocity;
        public V? Sample(double now,V point,V? measured)
        {
            double dt=now-time;
            if(dt==0)return measured??velocity;
            velocity=measured??(dt is >0 and <=2?(point-position)/dt:null);
            position=point;
            time=now;
            return velocity is {IsFinite:true}?velocity:null;
        }
    }
    readonly ConditionalWeakTable<Entity,Track> tracks=new();
    long nextId;
    readonly Track observerTrack=new(0);
    V? observerVelocity;
    MapPin[] Traffic(CubeGridComponent? own,Vector3D here,Vector3D center)
    {
        double now=Session.Get<IGameTime>().FrameTime.Ticks/(double)TimeSpan.TicksPerSecond;
        observerVelocity=observerTrack.Sample(now,ToOrbit(here),
            own!=null && own.Data.TryGet<RigidBodyData>(out var observer)?ToOrbit(observer.LinearVelocity):null);
        List<MapPin> found=[];
        foreach(var e in Session.GetEntitiesOfType<CubeGridComponent>()){
            if(e.TryGet<CubeGridComponent>() is not {} grid || grid==own || grid.GridClosing || !Alive(Session,grid))continue;
            var point=BoundingBoxData.TryGetWorldAABB(grid.Data)?.Center??grid.Data.GetWorldTransform().Position;
            if((point-here).Length()>5000)continue;
            bool stationary=e.Components.OfType<GridPhysicsComponent>().FirstOrDefault()?.GridMotionType==BodyArgs.Motion.Static;
            var name=grid.DisplayName.EvaluateText();
            var track=tracks.GetValue(e,_=>new(++nextId));
            var speed=track.Sample(now,ToOrbit(point),stationary?V.Zero:
                grid.Data.TryGet<RigidBodyData>(out var rb)?ToOrbit(rb.LinearVelocity):null);
            found.Add(new(stationary?PinKind.Base:PinKind.Ship,
                string.IsNullOrWhiteSpace(name)?(stationary?"Base":"Ship"):name,ToOrbit(point-center),
                TrackId:track.Id,Velocity:speed));
        }
        foreach(var e in Session.GetEntitiesOfType<VoxelPhysicsComponent>()){
            if(e.Components.OfType<VoxelStorageComponentBase>().FirstOrDefault() is not {} rock ||
                rock is VoxelPlanetComponent || !Alive(Session,rock))continue;
            var point=BoundingBoxData.TryGetWorldAABB(rock.Data)?.Center??rock.Data.GetWorldTransform().Position;
            if((point-here).Length()>5000)continue;
            var track=tracks.GetValue(e,_=>new(++nextId));
            found.Add(new(PinKind.Asteroid,"Asteroid",ToOrbit(point-center),TrackId:track.Id,
                Velocity:track.Sample(now,ToOrbit(point),null)));
        }
        var activeMap=MapPane.Current??navigation;
        long selected=activeMap==null?0:Interlocked.Read(ref activeMap.Target);
        var contacts=MapSurvey.Nearest(ToOrbit(here-center),found,selected);
        var counts=$"{contacts.Count(p=>p.Kind==PinKind.Ship)} ships · {contacts.Count(p=>p.Kind==PinKind.Base)} bases · {contacts.Count(p=>p.Kind==PinKind.Asteroid)} asteroids";
        if(previousCounts!=counts){Log.Write("Nearby map · "+counts);previousCounts=counts;}
        detail+="   ·   "+counts;
        return contacts;
    }

    void Measure(WorldTransform camera,bool mapTick=false)
    {
        drawing=null;
        survey=null;
        var players=Session.SessionComponents.Components.OfType<ClientPlayersSessionComponent>().FirstOrDefault();
        var player=players?.LocalPlayerController;
        var seat=player?.GetBottomControllable()?.Entity.Components.OfType<SeatableComponent>().FirstOrDefault()?.CurrentSeat;
        var grid=seat?.Entity.TryGet<CubeBlockComponent>()?.Grid??(mapTick?null:table?.Grid);
        var here=grid==null?camera.Position:grid.Data.GetWorldTransform().Position;
        var tracker=Session.SessionComponents.Components.OfType<PlanetTrackerSessionComponent>().FirstOrDefault();
        var nearby=tracker?.TryGetClosestPlanet(here);
        if(!nearby.HasValue){
            detail="No tracked primary";
            if(mapTick){
                var contacts=Traffic(grid,here,here);
                survey=new MapSurvey(0,default,contacts,[],detail,observerVelocity);
            }
            return;
        }
        var primary=nearby.Value.Planet;
        if(primary.Lifetime.IsInvalidOrExpired){detail="Waiting for primary";return;}
        var center=primary.Transform.Position;
        double radius=primary.Component.RadiusWithMaxHills;
        var p=ToOrbit(here-center);
        if(!(radius>0 && double.IsFinite(radius+p.Length))){detail="Waiting for terrain";return;}
        detail=$"Altitude {(p.Length-radius)/1000:F2} km   ·   waiting for motion";
        SpatialTrack? path=null;
        if(grid!=null && grid.Data.TryGet<RigidBodyData>(out var body))
        {
            var velocity=ToOrbit(body.LinearVelocity);
            detail=$"Altitude {(p.Length-radius)/1000:F2} km   ·   {velocity.Length:F1} m/s";
            if(p.Length>radius && velocity.Length>.01 &&
               grid.Data.TryGet<GravityEffectData>(out var measured))
            {
                var g=GravitySample.Measure(p,ToOrbit(measured.GravitySum));
                if(g.InwardAcceleration>1e-6 && g.Residual.Length<.01*g.InwardAcceleration)
                {
                    var planet=new Planet(g.InferredMu,radius);
                    var state=new OrbitState(p,velocity);
                    var sample=display.Sample(planet,state,1,Math.Min(86400,planet.Analyze(state).Period??180));
                    path=sample.Map?.Projection.Space;
                    if(sample.Hud is { } hud)
                        detail+=$"   ·   {hud.Elements.Kind}   ·   inverse-square estimate";
                }
            }
        }
        List<MapPin> pins=[];
        if(systemWide || navigation?.Active==true || MapPane.Current!=null)
        {
            foreach(var other in tracker!.Planets)
            {
                if(other.Component==primary.Component || other.Lifetime.IsInvalidOrExpired)continue;
                pins.Add(new(PinKind.Waypoint,$"Planet {pins.Count+2}",ToOrbit(other.Transform.Position-center)));
                if(pins.Count>=32)break;
            }
        }
        if(path==null)pins.Add(new(PinKind.Target,grid==null?"Observer":"Grid",p));
        if(mapTick)
        {
            var markers=new List<MapPin>(pins);
            markers.AddRange(Traffic(grid,here,center));
            if(path!=null)markers.AddRange(path.Pins.Select(pin=>pin.Kind==PinKind.Target?pin with { Label="Ship" }:pin));
            if(players!=null && Session.TryGet<IPerPlayerDataClient>() is {IsReplicated:true} data)
            {
                var gps=data.GetPerPlayerData<GPSMarkersData>(players.LocalPlayerIdentity);
                if(gps!=null){
                    var groups=gps.MarkersGroups.Concat(gps.MarkersGroups.SelectMany(g=>g.SubGroups));
                    var named=gps.GPSMarkers.Concat(groups.SelectMany(g=>g.Markers))
                        .Where(m=>m.ShowOnMap)
                        .Select(m=>new MapPin(PinKind.Beacon,m.Name,ToOrbit(m.Position-center)))
                        .Where(m=>double.IsFinite(m.Position.Length))
                        .DistinctBy(m=>(m.Label,m.Position))
                        .OrderBy(m=>(m.Position-p).Length).Take(32);
                    markers.AddRange(named);
                }
            }
            survey=new MapSurvey(radius,p,markers.ToArray(),path?.Coast.Select(pt=>pt.State.Position).ToArray()??[],detail,observerVelocity);
            if(!systemWide)pins.RemoveAll(pin=>pin.Kind==PinKind.Waypoint);
        }
        if(table!=null || model!=null)drawing=SystemProjector.Build(radius,pins,path,width:width);
    }

    void DrawSystem(WorldTransform view)
    {
        long now=Environment.TickCount64;
        if(now>=refresh){refresh=now+200;Measure(view);}
        if(showHud)mesh!.AddText(Local(view,new(0,.32,-1)),detail,Color(HoloInk.Orbit),.7f);
        if(table!=null)
        {
            var pose=table.Data.GetWorldTransform();
            if((pose.Position-view.Position).Length()<100)
            {
                double top=table.LocalBounds.Max.Y;
                if(drawing!=null)Project(pose,top,view.Position);
                else mesh!.AddText(Local(pose,new(0,top+.35,0)),detail,Color(HoloInk.Rock),.7f);
            }
        }
    }

    void Project(WorldTransform pose,double height,Vector3D eye,
        Func<V,Vector3D>? preview=null)
    {
        Vector3D At(V v)
        {
            if(preview!=null)return preview(v);
            return Local(pose,new(v.X,v.Y+height,v.Z));
        }
        foreach(var line in drawing!.Beams)
        {
            var a=At(line.A);
            var b=At(line.B);
            var start=(Vector3)(a-eye);
            var end=(Vector3)(b-eye);
            var mid=(start+end)*.5f;
            // The SE2 thick-line overload builds a ribbon normal to the eye ray.
            // Degenerate or radial segments cannot produce a finite ribbon.
            var delta=end-start;
            if(!(mid.Length()>1e-5f && delta.Length()>1e-6f))continue;
            var normal=Vector3.Cross(Vector3.Normalize(mid),Vector3.Normalize(delta));
            if(!(normal.Length()>1e-5f))continue;
            double angularWidth=line.Ink switch {
                HoloInk.Grid=>.0018, HoloInk.Globe=>.0027, HoloInk.Base=>.003,
                HoloInk.Orbit or HoloInk.Transfer=>.0045, _=>.005
            };
            var thickness=(float)Math.Min(width*.009,angularWidth*weight*mid.Length());
            mesh!.AddLine(a,b,Color(line.Ink),thickness,true);
        }
        if(labels)
            foreach(var pin in drawing.Captions)
                mesh!.AddText(At(pin.Position),pin.Text,Color(pin.Ink),.55f,depth:true);
    }
}
