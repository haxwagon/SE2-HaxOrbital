using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.Game2.Simulation.GameSystems.Antennas;
using Keen.Game2.Simulation.GameSystems.RangedAffectGenerators.Gravity;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.FloatingObjects;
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
    FlightDirector? director;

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
    MapPin PlanetPin(VoxelPlanetComponent planet,WorldTransform pose, V position,string label)=>
        new(PinKind.Waypoint,label,position,TrackId:tracks.GetValue(planet.Entity,_=>new(++nextId)).Id,
            Velocity:V.Zero,BodyRadius:planet.RadiusWithMaxHills,Axes:Orientation(pose));
    readonly Track observerTrack=new(0);
    V? observerVelocity;
    readonly ConditionalWeakTable<GPSMarker,Track> signals=new();
    static ShipAxes Orientation(WorldTransform pose)=>new(
        ToOrbit(WorldTransform.TransformDirection(new Vector3D(0,0,-1),pose)),
        ToOrbit(WorldTransform.TransformDirection(new Vector3D(0,1,0),pose)));
    MapPin[] Traffic(CubeGridComponent? own,Vector3D here,Vector3D center,ClientPlayersSessionComponent? players,
        PlanetTrackerSessionComponent? planets)
    {
        var player=players?.LocalPlayerController;
        var pilot=player?.GetBottomControllable()?.Entity;
        var observerPosition=ToOrbit(here);
        bool Detected(Vector3D point,double diameter,bool nearby)
        {
            if(!MapSurvey.Detected((point-here).Length(),diameter,focalPixels,nearby))return false;
            if(planets!=null)foreach(var world in planets.Planets)
                if(!world.Lifetime.IsInvalidOrExpired && MapSurvey.Occluded(observerPosition,ToOrbit(point),
                    ToOrbit(world.Transform.Position),world.Component.Radius))return false;
            return true;
        }
        double now=Session.Get<IGameTime>().FrameTime.Ticks/(double)TimeSpan.TicksPerSecond;
        observerVelocity=observerTrack.Sample(now,ToOrbit(here),
            (own?.Entity??pilot) is {} observerEntity && observerEntity.Data.TryGet<RigidBodyData>(out var observer)
                ?ToOrbit(observer.LinearVelocity):null);
        List<MapPin> found=[];
        foreach(var e in Session.GetEntitiesOfType<CubeGridComponent>()){
            if(e.TryGet<CubeGridComponent>() is not {} grid || grid==own || grid.GridClosing || !Alive(Session,grid))continue;
            var bounds=BoundingBoxData.TryGetWorldAABB(grid.Data);
            var point=bounds?.Center??grid.Data.GetWorldTransform().Position;
            if(!Detected(point,bounds?.Size.Length()??0,true))continue;
            bool stationary=e.Components.OfType<GridPhysicsComponent>().FirstOrDefault()?.GridMotionType==BodyArgs.Motion.Static;
            var name=grid.DisplayName.EvaluateText();
            var track=tracks.GetValue(e,_=>new(++nextId));
            var speed=track.Sample(now,ToOrbit(point),stationary?V.Zero:
                grid.Data.TryGet<RigidBodyData>(out var rb)?ToOrbit(rb.LinearVelocity):null);
            found.Add(new(stationary?PinKind.Base:PinKind.Ship,
                string.IsNullOrWhiteSpace(name)?(stationary?"Base":"Ship"):name,ToOrbit(point-center),
                TrackId:track.Id,Velocity:speed,Axes:Orientation(grid.Data.GetWorldTransform())));
        }
        foreach(var e in Session.GetEntitiesOfType<VoxelPhysicsComponent>()){
            if(e.Components.OfType<VoxelStorageComponentBase>().FirstOrDefault() is not {} rock ||
                rock is VoxelPlanetComponent || !Alive(Session,rock))continue;
            var bounds=BoundingBoxData.TryGetWorldAABB(rock.Data);
            var point=bounds?.Center??rock.Data.GetWorldTransform().Position;
            if(!Detected(point,bounds?.Size.Length()??0,true))continue;
            var track=tracks.GetValue(e,_=>new(++nextId));
            found.Add(new(PinKind.Asteroid,"Asteroid",ToOrbit(point-center),TrackId:track.Id,
                Velocity:track.Sample(now,ToOrbit(point),null),Axes:Orientation(rock.Data.GetWorldTransform())));
        }
        void Body(Entity entity,PinKind kind,double diameter)
        {
            if(entity==pilot || !Session.Scene.IsEntityAlive(entity.DEntity))return;
            var data=entity.Data;
            var bounds=BoundingBoxData.TryGetWorldAABB(data);
            var point=bounds?.Center??data.GetWorldTransform().Position;
            if(!Detected(point,bounds?.Size.Length()??diameter,false))return;
            var track=tracks.GetValue(entity,_=>new(++nextId));
            found.Add(new(kind,kind==PinKind.Cargo?"Floating cargo":"Suit",ToOrbit(point-center),TrackId:track.Id,
                Velocity:track.Sample(now,ToOrbit(point),data.TryGet<RigidBodyData>(out var rb)?ToOrbit(rb.LinearVelocity):null),
                Axes:Orientation(data.GetWorldTransform())));
        }
        foreach(var e in Session.GetEntitiesOfType<CharacterComponent>())
            if(e.TryGet<SeatableComponent>()?.CurrentSeat==null)Body(e,PinKind.Character,1.8);
        foreach(var e in Session.GetEntitiesOfType<FloatingObjectComponent>())Body(e,PinKind.Cargo,.5);
        // Reuse the local HUD's replicated signals. Never look up a distant
        // grid on the server or retain its live position after signal loss.
        var hud=Session.SessionComponents.Components.OfType<GPSMarkerRenderSessionComponent>().FirstOrDefault();
        if(player!=null && pilot!=null && Bind.ReadAs<AntennaMarkersSessionComponent.AntennaMarkers>(hud,"_antennas")?.ActiveMarkers is {} active)
        {
            var anchor=GPSMarkerHelpers.GetAnchorPosition(player);
            foreach(var signal in active)
            {
                if(!MapSurvey.Received((signal.Position-anchor).Length(),signal.BroadcastRange,signal.Hidden))
                { signals.Remove(signal);continue; }
                var track=signals.GetValue(signal,_=>new(++nextId));
                found.Add(new(PinKind.Signal,string.IsNullOrWhiteSpace(signal.Name)?"Antenna":signal.Name,
                    ToOrbit(signal.Position-center),TrackId:track.Id,Velocity:track.Sample(now,ToOrbit(signal.Position),null)));
            }
        }
        var contacts=MapSurvey.Contacts(ToOrbit(here-center),found);
        var counts=$"{contacts.Count(p=>p.Kind==PinKind.Ship)} ships · {contacts.Count(p=>p.Kind==PinKind.Base)} bases · {contacts.Count(p=>p.Kind==PinKind.Asteroid)} asteroids";
        if(previousCounts!=counts){Log.Write("Nearby map · "+counts);previousCounts=counts;}
        detail+="   ·   "+counts;
        return contacts;
    }

    IEnumerable<MapPin> SavedLocations(ClientPlayersSessionComponent? players,Vector3D center)
    {
        if(players==null || Session.TryGet<IPerPlayerDataClient>() is not {IsReplicated:true} data ||
           data.GetPerPlayerData<GPSMarkersData>(players.LocalPlayerIdentity) is not {} gps)return [];
        IEnumerable<GPSMarker> GroupMarkers(Group group)=>
            group.Markers.Concat(group.SubGroups.SelectMany(GroupMarkers));
        return gps.GPSMarkers.Concat(gps.MarkersGroups.SelectMany(GroupMarkers))
            .Where(m=>m.ShowOnMap || m.GPSMarkerType?.Editable==true)
            .Select(m=>new MapPin(PinKind.Beacon,m.Name,ToOrbit(m.Position-center),
                TrackId:signals.GetValue(m,_=>new(++nextId)).Id,Velocity:V.Zero))
            .Where(m=>m.Position.IsFinite).DistinctBy(m=>(m.Label,m.Position));
    }

    void Measure(WorldTransform camera,bool mapTick=false)
    {
        director=null;
        drawing=null;
        survey=null;
        var players=Session.SessionComponents.Components.OfType<ClientPlayersSessionComponent>().FirstOrDefault();
        var player=players?.LocalPlayerController;
        var character=player?.GetBottomControllable()?.Entity;
        if(character!=null && !Session.Scene.IsEntityAlive(character.DEntity))character=null;
        var seat=character?.Components.OfType<SeatableComponent>().FirstOrDefault()?.CurrentSeat;
        var suit=seat==null && character?.TryGet<CharacterComponent>()!=null?character:null;
        var viewer=seat?.Entity??suit;
        ShipAxes? cockpit=mapTick?Orientation(viewer==null?camera:viewer.Data.GetWorldTransform()):null;
        var grid=seat?.Entity.TryGet<CubeBlockComponent>()?.Grid??(mapTick || suit!=null?null:table?.Grid);
        var observer=grid?.Entity??suit;
        var here=observer==null?camera.Position:observer.Data.GetWorldTransform().Position;
        var tracker=Session.SessionComponents.Components.OfType<PlanetTrackerSessionComponent>().FirstOrDefault();
        var nearby=tracker?.TryGetClosestPlanet(here);
        if(!nearby.HasValue){
            detail="No tracked primary";
            if(mapTick){
                var contacts=Traffic(grid,here,here,players,tracker);
                survey=new MapSurvey(0,default,[..contacts,..SavedLocations(players,here)],[],detail,observerVelocity,Cockpit:cockpit);
            }
            return;
        }
        var primary=nearby.Value.Planet;
        var trial=FlightServer.Latest;
        bool tracking=FlightLimits.Requested && viewer!=null && (suit!=null)==trial.Suit && trial.Limit>0 &&
            Environment.TickCount64-trial.At<1500 &&
            (trial.Center+trial.State.Position-ToOrbit(here)).Length<1000+trial.Range.Extent;
        // Nearest by distance can be a small moon while a planet dominates.
        if(tracking)
        {
            tracking=false;
            foreach(var candidate in tracker!.Planets)
                if(!candidate.Lifetime.IsInvalidOrExpired && (ToOrbit(candidate.Transform.Position)-trial.Center).Length<1)
                { primary=candidate; tracking=true; break; }
        }
        if(primary.Lifetime.IsInvalidOrExpired){detail="Waiting for primary";return;}
        var center=primary.Transform.Position;
        double radius=primary.Component.RadiusWithMaxHills;
        var p=ToOrbit(here-center);
        if(!(radius>0 && double.IsFinite(radius+p.Length))){detail="Waiting for terrain";return;}
        detail=$"Altitude {(p.Length-radius)/1000:F2} km   ·   waiting for motion";
        SpatialTrack? path=null;
        var activeMap=MapPane.Current??navigation;
        var model=primary.Component.Entity.TryGet<GravityGeneratorComponent>() is {GravityShape:GravityShapeType.Spherical} field
            ? new Planet(field.GravitationalAcceleration*(trial.Range.Valid?trial.Range.GravityScale:1)*(double)primary.Component.Radius*primary.Component.Radius,radius):default;
        if(observer!=null && (tracking || observer.Data.Has<RigidBodyData>()))
        {
            var velocity=tracking?trial.State.Velocity:ToOrbit(observer.Data.Get<RigidBodyData>().LinearVelocity);
            var ship=new OrbitState(p,velocity);
            string source="No orbital path";
            double? boundary=null;
            detail=$"Altitude {(p.Length-radius)/1000:F2} km   ·   {velocity.Length:F1} m/s";
            if(tracking && trial.Guide is {Clearance:>0} guide && (trial.Center-ToOrbit(center)).Length<1)
            {
                model=trial.Range.Model;
                ship=trial.State;
                boundary=guide.Handoff;
                path=display.ShipPath(model,trial.State,trial.Active,false,guide.Handoff);
                string mode=trial.Active?"Orbital gravity":trial.Status;
                source=mode;
                detail=$"{trial.Primary}   ·   {mode}   ·   above hills {(ship.Position.Length-radius)/1000:F2} km   ·   {trial.State.Velocity.Length:F1} m/s   ·   circular {guide.CircularSpeed:F1} m/s";
                if(path!=null && guide.Handoff is {} remaining)detail+=$"   ·   forecast ends in {remaining:F0} s";
            }
            else if(tracking && trial.Active)
            {
                source="Below forecast limit";
                detail+=$"   ·   {source}   ·   net gravity {trial.NetGravity:F3} m/s²";
            }
            else if(p.Length>radius && velocity.Length>.01 &&
               observer.Data.TryGet<GravityEffectData>(out var measured))
            {
                var g=GravitySample.Measure(p,ToOrbit(measured.GravitySum)*(trial.Range.Valid?trial.Range.GravityScale:1));
                if(g.InwardAcceleration>1e-6 && g.Residual.Length<.01*g.InwardAcceleration)
                {
                    var planet=model=new Planet(g.InferredMu,radius);
                    var state=new OrbitState(p,velocity);
                    var sample=display.Sample(planet,state,1,Math.Min(86400,planet.Analyze(state).Period??180));
                    path=sample.Map?.Projection.Space;
                    source="Stock estimate";
                    if(sample.Hud is { } hud)
                        detail+=$"   ·   {hud.Elements.Kind}   ·   inverse-square estimate";
                }
            }
            if(tracking)detail+=$"   ·   {FlightDirector.GravityReading(trial.NetGravity)}";
            if(viewer!=null && ship.IsFinite && ship.Position.Length>0 && (showHud || FlightScreens.Requested))
            {
                director=new FlightDirector(ship,model.IsValid?model:new Planet(0,radius),path,source,boundary,
                    tracking?trial.NetGravity:null,tracking?trial.Range.Reference:null);
                if(FlightScreens.Requested && grid!=null && seat!=null)FlightScreens.Publish(grid,director,seat.Entity.Data.GetWorldTransform());
            }
            if(mapTick && path!=null)
            {
                var orbit=path.Planet.Analyze(path.State);
                string ap=orbit.Apoapsis is {} high?$"{(high-radius)/1000:F2} km":"escape";
                detail+=$"   ·   Pe {(orbit.Periapsis-radius)/1000:F2} km   ·   Ap {ap}";
            }
        }
        List<MapPin> pins=[];
        if(mapTick || systemWide || navigation?.Active==true || MapPane.Current!=null)
        {
            foreach(var other in tracker!.Planets)
            {
                if(other.Component==primary.Component || other.Lifetime.IsInvalidOrExpired)continue;
                var name=other.Component.Name;
                pins.Add(PlanetPin(other.Component,other.Transform,ToOrbit(other.Transform.Position-center),
                    string.IsNullOrWhiteSpace(name)?$"Planet {pins.Count+2}":name));
            }
        }
        if(path==null)pins.Add(new(PinKind.Target,grid==null?"Observer":"Grid",p));
        if(mapTick)
        {
            var markers=new List<MapPin>(pins);
            markers.AddRange(Traffic(grid,here,center,players,tracker));
            if(path!=null)markers.AddRange(path.Pins.Select(pin=>pin.Kind==PinKind.Target?pin with { Label=suit!=null?"Suit":"Ship" }:pin));
            markers.AddRange(SavedLocations(players,center));
            long target=activeMap==null?0:Interlocked.Read(ref activeMap.Target);
            var arc=target!=0 && activeMap?.TargetOrbit==true
                ?display.PredictTarget(model,markers.FirstOrDefault(m=>m.TrackId==target)):null;
            var primaryName=string.IsNullOrWhiteSpace(primary.Component.Name)?"Primary":primary.Component.Name;
            survey=new MapSurvey(radius,p,markers.ToArray(),path?.Coast.Select(pt=>pt.State.Position).ToArray()??[],detail,
                observerVelocity??(tracking?trial.State.Velocity:null),primaryName,arc,cockpit,PlanetPin(primary.Component,primary.Transform,default,primaryName));
            if(!systemWide)pins.RemoveAll(pin=>pin.Kind==PinKind.Waypoint);
        }
        if(table!=null || this.model!=null)drawing=SystemProjector.Build(radius,pins,path,width:width);
    }

    void DrawSystem(WorldTransform view)
    {
        long now=Environment.TickCount64;
        if(now>=refresh){refresh=now+200;Measure(view);}
        if(showHud && MapPane.Current==null && navigation?.Active!=true && director!=null)
            DrawDirector(view,director);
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

    void DrawDirector(WorldTransform view,FlightDirector current)
    {
        // The stock camera looks along local -Z. Place off-axis markers on
        // the rim. Rear bearings get a separate lane and an explicit suffix.
        var occupied=new List<V>();
        foreach(var direction in current.Directions)
        {
            var axis=ToOrbit(WorldTransform.TransformDirectionInv(ToGame(direction.Axis),view));
            double length=double.Hypot(axis.X,axis.Y);
            bool rear=axis.Z>0;
            var unit=length<1e-6?new V(0,1,0):new V(axis.X/length,axis.Y/length,0);
            double distance=rear ? .19 : Math.Clamp(length/Math.Max(.001,-axis.Z),.05,.135);
            var point=unit*distance;
            while(occupied.Any(p=>(point-p).Length<.036))point+=unit*.04;
            occupied.Add(point);
            var color=Color(direction.Code switch{"PRO" or "RET"=>HoloInk.Orbit,
                "N+" or "N-"=>HoloInk.Transfer,_=>HoloInk.Rock});
            var angle=Math.Acos(Math.Clamp(-axis.Z,-1,1))*180/Math.PI;
            string text=direction.Code+(rear?" BACK":angle<8?$" {angle:F1}°":"");
            // Keep labels clear of the crosshair while the aiming cue
            // converges on the true bearing as the ship turns.
            var tip=unit*(rear ? .165 : Math.Min(.11,length/Math.Max(.001,-axis.Z)))+new V(0,0,-1);
            var side=new V(-unit.Y,unit.X,0)*.004;
            var back=tip-unit*.007;
            mesh!.AddLine(Local(view,back+side),Local(view,tip),color,.0015f,false);
            mesh.AddLine(Local(view,tip),Local(view,back-side),color,.0015f,false);
            mesh!.AddText(Local(view,point+new V(0,0,-1)),text,color,.55f);
        }
        int row=0;
        foreach(string line in current.Summary.Split('\n'))
            mesh!.AddText(Local(view,new(0,.325-.028*row++,-1)),line,Color(HoloInk.Ship),.62f);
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
