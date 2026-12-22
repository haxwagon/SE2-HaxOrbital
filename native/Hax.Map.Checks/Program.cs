using Hax.Map;
using Hax.Asteroids;
using Hax.Orbits;

var display = new OrbitDisplay();
var planet = new Planet(1e10,6000);
var ship = new OrbitState(new(10000,0,0), new(0,1100,0));
var period = planet.Analyze(ship).Period!.Value;
int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
    checks++;
}
DisplayFrame Render() => display.Sample(planet, ship, .01, period);

foreach (bool hud in new[] {false,true})
foreach (bool map in new[] {false,true})
{
    display.ShowHud = hud;
    display.ShowMap = map;
    var f = Render();
    Check((f.Hud != null) == hud && (f.Map != null) == map && f.Error == null, $"HUD={hud}, map={map}");
}
var track = Render().Map!;
Check(track.Path.Count == 361 && track.Periapsis != null && track.Apoapsis != null &&
    Math.Abs(track.Apoapsis.Value.Seconds - period/2) < 1e-8, "bound track and times");
Check(Render().Hud!.PeriapsisAltitude is > 3999.99 and < 4000.01, "altitudes measured from the envelope");
display.Center(Focus.Vehicle);
display.Magnify(2);
display.Pan(10,30);
track = Render().Map!;
Check(track.Vehicle == new Pixel(10,30) && track.Center == new Pixel(-190,30)
    && track.PlanetPixels == 120, "vehicle focus and zoom");
display.Center(Focus.Planet);
Check(Render().Map!.Center == default, "center clears pan");

ship = ship with {Velocity = new(0,800,0)};
track = Render().Map!;
Check(track.Impact?.Point == track.Path[^1] && track.Periapsis == null, "contact hides future periapsis");
ship = ship with {Velocity = new(0,1600,0)};
Check(Render().Hud!.Elements.IsBound == false && Render().Map!.Apoapsis == null, "escape has no apoapsis");
ship = ship with {Velocity = default};
Check(Render().Map?.Impact != null, "radial fall projects without an orbit normal");
ship = default;
var bad = Render();
Check(bad.Error != null && bad.Hud == null && bad.Map == null, "invalid sample leaves no stale track");
var rock = new Body(42,BodyKind.Asteroid,1e6,10,new(new(10000,0,0),new(0,1000,0)));
var field = new AsteroidField(planet,[rock]);
DisplayFrame Rock() => display.Sample(field,42,.01,90);
Check(Rock().Map?.Impact==null && Rock().Hud?.Elements.Kind==OrbitKind.Circular,"focus a coasting asteroid");
Check(display.Sample(field,7,.01,90) is { Map:null, Hud:null, Error:not null },"invalid focus clears predictions");
field.AttachTug(42,2e8);
field.Step(1,new(0,-2e8,0));
field.DetachTug();
var expected = Rock().Map?.Impact;
Check(expected.HasValue && Rock().Map?.Periapsis==null,"tug deorbit updates the map");
var contacts=new List<Contact>();
for(int i=0;i<60;i++) contacts.AddRange(field.Step(1));
Check(Math.Abs(contacts.Single().Time-1-expected!.Value.Seconds)<.01 &&
      Rock() is { Map:null,Hud:null,Error:"Surface contact" },"surface contact retires trajectory");
var striker = new Body(43,BodyKind.Ship,10000,2,new(new(10000,40,0),new(0,-19000,0)));
field=new AsteroidField(planet,[rock,striker]);
field.Step(.004);
Check(Rock().Map?.Impact!=null,"ship collision refreshes selected asteroid");
display.ShowMap=false;
// Select a PE of 6005 m on a planet with a 6000 m surface and a 10 m body.
var grazing = new OrbitState(new(10000,0,0),new(0,Math.Sqrt(2*planet.Mu*6005/(10000d*16005)),0));
var onlyHud=display.Sample(planet,grazing,0,0,10).Hud!;
Check(!planet.Analyze(grazing).WillImpact && onlyHud.Elements.WillImpact &&
    onlyHud.TimeToImpact>0 && onlyHud.Elements.TimeToPeriapsis==null,"HUD accounts for body radius without the map");
display.ShowMap=true;
var both=display.Sample(planet,grazing,.01,90,10);
Check(both.Map!.Impact?.Seconds==onlyHud.TimeToImpact && both.Map.Periapsis==null,"HUD and map agree on unreachable apsis");
display.ResetView();
var tilted=new OrbitState(new(10000,0,0),new(0,880,660));
var labels=new MapPin[]{new(PinKind.Waypoint,"Hidden",new(0,0,-8000)),
    new(PinKind.Ship,"Wing",new(0,0,8000))};
var map3=display.Sample(planet,tilted,.01,100,markers:labels).Map!;
var scene=map3.Projection.Space;
Check(scene.Coast.Any(p=>Math.Abs(p.State.Position.Z)>5000) &&
    scene.Pins.Single(p=>p.Kind==PinKind.Apoapsis).Position.X<-15000,
    "inclination and 3D apsides survive projection");
Check(map3.Projection.Pins[^2].BehindPlanet && !map3.Projection.Pins[^1].BehindPlanet,
    "collinear markers on opposite sides of the planet have distinct visibility");
display.Rotate(0,Math.PI/2);
var rotated=display.Project(scene,.01);
Check(Math.Abs(rotated.Projection.Pins[^1].Point.Y+80)<1e-7 &&
    !rotated.Projection.Pins[^2].BehindPlanet && rotated.Path[30]!=map3.Path[30] &&
    ReferenceEquals(rotated.Projection.Space,scene),"drag reprojects one frozen spatial track");
display.Rotate(Math.Tau,Math.PI/2);
Check(!display.Project(scene,.01).Projection.Pins[^2].BehindPlanet &&
    display.Project(scene,.01).Projection.Pins[^1].BehindPlanet,"turning over reverses depth");
var faster=tilted.AfterDeltaV(tilted.Velocity.Normalized()*35);
var slower=tilted.AfterDeltaV(-tilted.Velocity.Normalized()*35);
var camera=display.Camera;
var fast=display.Sample(planet,faster,.01,150);
var slow=display.Sample(planet,slower,.01,150);
Check(fast.Hud!.ApoapsisAltitude>slow.Hud!.ApoapsisAltitude &&
    fast.Map!.Apoapsis!=slow.Map!.Apoapsis && camera==display.Camera,"thrust and drag samples change trajectory in a stable frame");
display.ResetView();
var formationFrame=display.Sample(new AsteroidField(planet,[rock,striker]),rock.Id,.01,80);
var formation=formationFrame.Map ?? throw new Exception("Formation: "+formationFrame.Error);
Check(formation.Projection.Space.Pins.Any(p=>p.Kind==PinKind.Ship && p.Position==striker.State.Position),
    "secondary body retains its inertial position");
var nodes=scene.Pins.Where(p=>p.Kind is PinKind.Ascending or PinKind.Descending).ToArray();
Check(nodes.Length==2 && nodes[0].Kind==PinKind.Ascending && nodes[0].Seconds==0 &&
    nodes[1].Kind==PinKind.Descending && Math.Abs(nodes[1].Position.Z)<1e-5,
    "3D markers locate both inertial plane crossings");
Check(!formation.Projection.Space.Pins.Any(p=>p.Kind is PinKind.Ascending or PinKind.Descending),
    "equatorial path has no isolated crossing");
var outbound=new OrbitState(new(10000,0,0),new(0,1000,0));
var inbound=new OrbitState(new(-10000,0,0),new(0,1000,0));
var crossing=Rendezvous.Closest(planet,outbound,2,new(1,inbound,10,0,true),25);
Check(Math.Abs(crossing.Seconds-5*Math.PI)<1e-6 && crossing.Distance<.001 &&
    Math.Abs(crossing.RelativeSpeed-2000)<.001,"simultaneous crossing is a fast pass, not a rendezvous");
using var surveyWorld=OrbitalArchive.Load(planet,Guid.NewGuid(),null,true);
var stock=new StockRock(Guid.NewGuid(),1,new(new(11900,0,0),10),[],10,1e7,[]);
var census=new Survey(surveyWorld.Key,true,[],[]){Belt=new([stock],true,2100,0)};
Check(surveyWorld.InstallBelt(new(4,2000,10,150,1000),census)==SurveyResult.Ready &&
    display.Sample(surveyWorld,1,.01,40).Map==null &&
    display.SampleShip(surveyWorld,outbound,1,.01,40,1,out var unknown).Map!=null && unknown==null,
    "undiscovered belt has no target markers or encounter data");
surveyWorld.Discover(new(surveyWorld.PopulationId,1),true);
var visible=display.SampleShip(surveyWorld,outbound,1,.01,40,1,out var meeting).Map!.Projection.Space.Pins;
Check(meeting.HasValue && visible.Any(p=>p.Kind==PinKind.Asteroid) &&
    visible.Any(p=>p.Kind==PinKind.ShipPass && p.Position==meeting.Value.Ship.Position) &&
    visible.Any(p=>p.Kind==PinKind.RockPass && p.Position==meeting.Value.Rock.Position),
    "discovery shows the estimate and both 3D pass markers");
var nearTarget=new RockTrack(1,planet.Propagate(outbound,1),24,0,true);
var targetKey=new RockIdentity(Guid.NewGuid(),1);
var authority=new Propulsion(1000,new(2e5,2e5,2e5),new(2e5,2e5,2e5),2000,2100);
InterceptPlan Guidance(Propulsion p) => InterceptPlan.Evaluate(planet,targetKey,nearTarget,outbound,2,p,10)
    ?? throw new Exception("Expected a clear route");
var route=Guidance(authority);
var arrival=route.Path[^1];
Check(route.Status==InterceptStatus.Ready && Math.Abs((arrival.Ship.Position-arrival.Target.Position).Length-276)<.001 &&
    (arrival.Ship.Velocity-arrival.Target.Velocity).Length<.001 && route.DeltaV>0 && route.PeakFraction<.9,
    "finite thrust reaches a stand-off point with matched velocity");
Check(InterceptPlan.Evaluate(planet,targetKey,nearTarget with {State=outbound},outbound,2,authority,10)==null &&
    InterceptPlan.Evaluate(planet,targetKey,nearTarget,outbound,2,authority,0)==null,
    "invalid or colliding transfers are withheld");
var weakBrake=authority with {NegativeNewtons=new(2e5,500,2e5)};
Check(weakBrake.Utilization(route.Path[0].Acceleration)<.9 &&
    Guidance(weakBrake).Status==InterceptStatus.ThrustLimited &&
    Guidance(authority with {Kilograms=1e5}).Status==InterceptStatus.ThrustLimited &&
    Guidance(authority with {DeltaV=route.DeltaV}).Status==InterceptStatus.FuelLimited,
    "adequate initial thrust cannot mask weak braking, excess mass or missing reserve");
var controller=new AutoIntercept();
var pilot=new ShipLifetime();
InterceptSample Reading(int i) => new(i,pilot,route.Path[i].Ship,targetKey,
    nearTarget with {State=route.Path[i].Target},authority with {DeltaV=authority.DeltaV-route.Path[i].Spent},true,true);
Check(controller.Execute(route,Reading(0)) && controller.Take(Reading(0)).Length>0 &&
    controller.Take(Reading(1) with {Track=nearTarget with {Live=false}})==default &&
    controller.Status==InterceptStatus.SignalLost,"losing antenna contact cuts thrust");
Check(controller.Execute(route,Reading(0)) && controller.Take(Reading(0) with {Limits=weakBrake})==default &&
    controller.Status==InterceptStatus.Unverified && !controller.Execute(route,Reading(0) with {CorridorClear=false}),
    "changed ship capability or an obstructed corridor prevents further commands");
if(!controller.Execute(route,Reading(0)))throw new Exception("Execution rejected");
double spent=0;
for(int i=0;i<route.Path.Count;i++)
{
    var command=controller.Take(Reading(i));
    if(authority.Utilization(command)>.9)throw new Exception("Beyond ship capability");
    spent+=command.Length/InterceptPlan.Frequency;
}
Check(controller.Status==InterceptStatus.Arrived && Math.Abs(spent-route.DeltaV)<.1 &&
    controller.Take(Reading(0))==default,"full guidance sequence releases flight control on arrival");
var recommendation=InterceptPlan.Recommend(planet,targetKey,nearTarget,outbound,2,authority,[2,10,12]);
Check(recommendation?.Status==InterceptStatus.Ready && recommendation.DeltaV<=route.DeltaV,
    "recommendation compares complete feasible maneuvers");
var holo=SystemProjector.Build(planet.Radius,[],scene);
Check(holo.Beams.Count>800 && holo.Beams.All(l=>l.A.Y>0 && l.B.Y>0) &&
    holo.Beams.Any(l=>l.Ink==HoloInk.Orbit && Math.Abs(l.A.Y-l.B.Y)>.0001),
    "projected inclined orbit floats entirely above the tabletop");
var planned=SystemProjector.Build(planet.Radius,[new(PinKind.Beacon,"Site",new(0,0,15000))],
    scene,route.Path.Select(s=>s.Ship.Position).ToArray());
Check(planned.Captions.Any(p=>p.Text=="Site" && p.Ink==HoloInk.Beacon && p.Position.Y>1.04)
    && planned.Beams.Any(b=>b.Ink==HoloInk.Transfer),"beacons and the recommendation retain 3D height");
var raw=SystemProjector.Build(planet.Radius,[new(PinKind.Target,"Observer",new(1e8,0,0))]);
Check(raw.Beams.All(b=>Math.Abs(b.A.X)<1 && b.Ink!=HoloInk.Orbit) && raw.MetresPerMetre>1e8,
    "missing gravity produces only measured locations at a bounded scale");
var viewport = new MapViewport();
var survey = new MapSurvey(6000, ship.Position, [new(PinKind.Waypoint,"Far",new(0,0,60000))], [], "Test");
var withGps=survey with { Markers=[new(PinKind.Beacon,"Far beacon",new(0,0,900000))] };
Check(withGps.Extent(false)==survey.Extent(false) && withGps.Extent(true)>=900000,
    "distant GPS pins fit the system without shrinking the local orbit");
viewport.Center(true);
Check(viewport.Project(survey,800,600,out _)(ship.Position).Point==new Pixel(400,300),"follow observer");
viewport.Pan(20,-10);
viewport.Magnify(3,new(20,-10));
Check(viewport.Project(survey,800,600,out _)(ship.Position).Point==new Pixel(420,290),"zoom around pointer after pan");
viewport.Fit(true);
viewport.Project(survey,800,600,out var systemScale);
viewport.Reset();
viewport.Project(survey,800,600,out var localScale);
Check(localScale>systemScale && viewport.Zoom==1 && !viewport.Follow,"local and system framing");
viewport.Turn(500,-700);
viewport.Magnify(1e6);
Check(viewport.Zoom==512 && double.IsFinite(viewport.Camera.Yaw),"bounded navigation");
var distant=survey with{Markers=[new(PinKind.Waypoint,"Outer",new(25_000_000,0,0),BodyRadius:120000)]};
viewport.CloseUp();
viewport.Project(distant,800,600,out var initial);
viewport.Magnify(-40);
var outer=viewport.Project(distant,800,600,out var wideScale);
Check(viewport.SystemWide && !viewport.Nearby && wideScale<initial/10000 &&
    outer(distant.Markers[0].Position).Point is {X:>0 and <800,Y:>0 and <600},"wheel zoom reaches other planets directly from nearby");
viewport.Magnify(40);
Check(viewport.Nearby,"zoom back to nearby without a preset change");
Check(MapViewport.PlanetEdge(new(400,-500000),800,600)==new Pixel(400,22) &&
    MapViewport.PlanetEdge(new(400,380),800,600)==new Pixel(400,380),"off-screen planets keep their bearing and visible planets stay put");
viewport.Fit(false);
viewport.Project(distant,800,600,out _);
viewport.Magnify(-1e6);
Check(viewport.SystemWide && viewport.Project(distant,800,600,out _)(distant.Markers[0].Position).Point
    is {X:>0 and <800,Y:>0 and <600},"orbit zoom reaches system scale");
Check(MapSurvey.Detected(5000,0,0,true) && !MapSurvey.Detected(5001,1,800,true) &&
    MapSurvey.Detected(18000,30,800,true),"nearby range plus visually resolvable distant contacts");
Check(MapSurvey.Detected(600,1,800,false) && !MapSurvey.Detected(2000,1,800,false),
    "suits and cargo use angular size");
Check(MapSurvey.Occluded(new(7000,0,0),new(-7000,0,0),default,6000) &&
    !MapSurvey.Occluded(new(7000,0,0),new(7100,0,0),default,6000),"planet blocks visual contacts across its far side");
Check(MapSurvey.Received(9400,10000,false) && !MapSurvey.Received(10000,10000,false) &&
    !MapSurvey.Received(500,10000,true),"signal requires a working transmitter inside broadcast range");
var nearby=MapSurvey.Contacts(ship.Position,[
    new(PinKind.Asteroid,"Rock",ship.Position+new Vector3d(150,0,0)),
    new(PinKind.Ship,"Skiff",ship.Position+new Vector3d(10,0,0)),
    new(PinKind.Ship,"Tug",ship.Position+new Vector3d(50,0,0)),
    new(PinKind.Base,"Outpost",ship.Position+new Vector3d(0,0,75)),
    new(PinKind.Beacon,"GPS",ship.Position)]);
Check(nearby.Length==4 && nearby[0].Label=="Skiff" && nearby[3].Kind==PinKind.Asteroid,"loaded contacts sorted by range");
var crowd=MapSurvey.Contacts(ship.Position,Enumerable.Repeat(nearby[0],30).Append(nearby[3]));
Check(crowd.Length==31 && crowd.Last().Kind==PinKind.Asteroid,"all visible contacts survive a crowded scene");
viewport.CloseUp();
var close=viewport.Project(survey with{Markers=nearby},800,600,out var closeScale);
Check(closeScale>1 && close(ship.Position).Point==new Pixel(400,300),"nearby follows observer at metre scale");
Check(nearby.All(m=>close(m.Position).Point is {X: >0 and <800,Y: >0 and <600}),"contacts framed");
var late=survey with{Markers=[new(PinKind.Base,"Late",ship.Position+new Vector3d(800,0,0))]};
viewport.Project(late,800,600,out var lateScale);
Check(lateScale<closeScale,"contacts can arrive after the map opens");
viewport.Magnify(1);
viewport.Project(survey,800,600,out var manualScale);
Check(Math.Abs(manualScale-lateScale*1.2)<1e-6,"automatic fit respects manual zoom");
viewport.CloseUp(true);
viewport.Project(new MapSurvey(0,default,[],[],""),800,600,out var emptyScale);
Check(emptyScale>0 && emptyScale<closeScale,"deep space without a primary");
viewport.Fit(false);
Check(!viewport.Nearby && !viewport.Follow,"return to planet");
var cargo=new MapPin(PinKind.Ship,"Cargo",ship.Position+new Vector3d(100,0,0),TrackId:57,Velocity:new Vector3d(-8,0,0));
var fasterShip=cargo with{TrackId=58,Velocity=new Vector3d(-16,0,0)};
var flight=survey with{Markers=[cargo,fasterShip],ObserverVelocity=new Vector3d(2,0,0)};
Check(flight.ObserverArrow(default,wideScale,5)?.Point==new Pixel(44,0) &&
    flight.ObserverArrow(default,10,5)?.Point==new Pixel(100,0) &&
    flight.ObserverArrow(default,1000,5)?.Point==new Pixel(145,0),"observer velocity stays legible at system and local scales");
Check((flight with{ObserverVelocity=new Vector3d(0,0,-2)}).ObserverArrow(default,1,5) is {Depth:<0,Point:{X:0,Y:0}} &&
    (flight with{ObserverVelocity=Vector3d.Zero}).ObserverArrow(default,1,5)==null &&
    survey.ObserverArrow(default,1,5)==null,"observer motion along line of sight, stationary and missing velocity");
var slant=new OrbitCamera(Math.PI/2,Math.PI/3);
double Shaft(OrbitCamera camera,double scale,double size=1){
    var point=flight.ObserverArrow(camera,scale,5,size)!.Value.Point;
    return double.Hypot(point.X,point.Y);
}
Check(Math.Abs(Shaft(slant,wideScale)-22)<1e-8 && Math.Abs(Shaft(slant,1000)-72.5)<1e-8 &&
    Math.Abs(Shaft(slant,10)-50)<1e-8 && Shaft(new(Math.PI/2,Math.PI/2),1000)==0,
    "observer arrow foreshortens continuously from broadside to end-on at every map scale");
Check(Math.Abs(Shaft(slant,10,2)-100)<1e-8 && Math.Abs(Shaft(slant,10,.5)-25)<1e-8,
    "manual arrow size preserves foreshortening");
var lockedView=new MapViewport();
var beforeLock=lockedView.Camera;
lockedView.LockVelocity(true);
var cockpit=new ShipAxes(new(0,0,-1),new(0,1,0));
var steering=flight with{Cockpit=cockpit,ObserverVelocity=new Vector3d(1,2,3)};
var aligned=lockedView.Project(steering,800,600,out _);
var ahead=aligned(steering.Observer+steering.ObserverVelocity!.Value);
var sky=aligned(steering.Observer+cockpit.Up);
Check(Math.Abs(ahead.Point.X-400)<1e-9 && Math.Abs(ahead.Point.Y-300)<1e-9 &&
    ahead.Depth<aligned(steering.Observer).Depth && Math.Abs(sky.Point.X-400)<1e-9 && sky.Point.Y<300,
    "velocity lock looks along travel with projected ship up vertical");
var banked=steering with{Cockpit=new ShipAxes(cockpit.Forward,new(1,0,0)),ObserverVelocity=new Vector3d(0,0,-1)};
var rolled=lockedView.Project(banked,800,600,out _);
Check(rolled(banked.Observer+new Vector3d(1,0,0)).Point.Y<300 &&
    banked.ObserverArrow(lockedView.Camera,1,5) is {Depth:<0,Point:{X:0,Y:0}},
    "velocity lock follows a new heading and cockpit roll");
var climbing=lockedView.Project(steering with{ObserverVelocity=cockpit.Up},800,600,out _);
Check(climbing(steering.Observer+new Vector3d(1,0,0)).Point.X>400,
    "vertical travel keeps cockpit right on the right");
var resting=lockedView.Project(steering with{ObserverVelocity=Vector3d.Zero},800,600,out _);
Check(resting(steering.Observer+cockpit.Forward).Point==new Pixel(400,300),
    "velocity lock falls back to cockpit forward when stationary");
lockedView.LockVelocity(false);
Check(lockedView.Camera==beforeLock,"unlock restores the free view");
var navTarget=cargo with{Axes=new ShipAxes(new(-1,0,0),new(0,0,1))};
var trackingFrame=steering with{Markers=[navTarget]};
lockedView.Focus(navTarget.TrackId);
lockedView.Pan(62,-84);
lockedView.LockVelocity(true);
var targetCamera=lockedView.Project(trackingFrame,800,600,out _);
var targetCenter=targetCamera(navTarget.Position);
var targetAhead=targetCamera(navTarget.Position+navTarget.Velocity!.Value);
Check(lockedView.Target==navTarget.TrackId && targetCenter.Point==new Pixel(400,300) &&
    targetAhead.Depth<targetCenter.Depth && Math.Abs(targetAhead.Point.X-400)<1e-8 &&
    targetCamera(navTarget.Position+cockpit.Up).Point.Y<300 &&
    Math.Abs(targetCamera(navTarget.Position+navTarget.Axes!.Value.Up).Point.Y-300)<1e-8,
    "velocity lock tracks the selected motion with the viewer's up axis");
lockedView.Pan(-30,20);
lockedView.FocusMe();
var myTop=lockedView.Project(trackingFrame,800,600,out _);
var travelPoint=myTop(trackingFrame.Observer+trackingFrame.ObserverVelocity!.Value);
Check(lockedView.Target==0 && myTop(trackingFrame.Observer).Point==new Pixel(400,300) &&
    Math.Abs(travelPoint.Point.X-400)<1e-8 && Math.Abs(travelPoint.Point.Y-300)<1e-8 &&
    travelPoint.Depth<myTop(trackingFrame.Observer).Depth && myTop(trackingFrame.Observer+cockpit.Up).Point.Y<300,
    "focus me looks along my velocity with my own up at the top");
lockedView.Turn(12,64);
Check(!lockedView.VelocityLock && lockedView.Project(trackingFrame,800,600,out _)(trackingFrame.Observer).Point==new Pixel(400,300),
    "drag releases lock and rotates about me");
lockedView.Focus(navTarget.TrackId);
lockedView.LockVelocity(true);
var beaconFrame=trackingFrame with{Markers=[navTarget with{Axes=null,Velocity=null,Kind=PinKind.Beacon}]};
var beaconProjection=lockedView.Project(beaconFrame,800,600,out _);
Check(beaconProjection(navTarget.Position+cockpit.Up).Point.Y<300,
    "stationary markers without a frame use the viewer's orientation");
var primaryFrame=trackingFrame with{Markers=[],PrimaryPin=navTarget with{Kind=PinKind.Waypoint,Position=default,Velocity=default}};
Check(lockedView.Selected(primaryFrame)?.Kind==PinKind.Waypoint &&
    lockedView.Project(primaryFrame,800,600,out _)(default).Point==new Pixel(400,300),
    "a selected planet remains tracked when it becomes the primary");
Check(flight.Closing(cargo)==10,"relative range closes along the line of sight");
Check(flight.Closing(cargo with{Velocity=new Vector3d(4,9,0)})==-2,"opening excludes lateral motion");
Check(flight.Arrow(cargo,false,5)==cargo.Position+new Vector3d(-40,0,0) &&
      flight.Arrow(fasterShip,false,5)==fasterShip.Position+new Vector3d(-80,0,0),"vector length proportional to speed");
Check(flight.Arrow(cargo,true,5)==cargo.Position+new Vector3d(-50,0,0),"relative arrow subtracts observer");
Check(flight.Arrow(cargo with{Velocity=null},false,5)==null &&
      flight.Arrow(cargo with{Velocity=flight.ObserverVelocity},true,5)==null,"missing or matched motion has no vector");
viewport.Focus(cargo.TrackId);
var moved=cargo with{Position=cargo.Position+new Vector3d(80,0,12)};
var reordered=flight with{Markers=[fasterShip,moved]};
Check(viewport.Project(reordered,800,600,out _)(moved.Position).Point==new Pixel(400,300),
    "follow the same entity after contacts reorder");
Check(viewport.Selected(flight with{Markers=[fasterShip]})==null,"losing a target never redirects to a different ship");
viewport.Center(true);
Check(viewport.Target==0 && viewport.Follow,"track ship clears target focus");
var fleet=Enumerable.Range(1,15).Select(i=>cargo with{TrackId=i,Position=ship.Position+new Vector3d(i*10,0,0)});
var pinned=MapSurvey.Contacts(ship.Position,fleet);
Check(pinned.Length==15 && pinned[^1].TrackId==15,"focused contact survives a full nearby list");
var moving=cargo with{Position=new(10000,0,0),Velocity=new Vector3d(0,1100,0)};
var targetArc=display.PredictTarget(planet,moving);
Check(targetArc is {Points.Length:>5} && targetArc.TrackId==moving.TrackId &&
    display.PredictTarget(planet,moving with{Velocity=null})==null,"target coast uses measured motion only");
var paired=flight with{Markers=[moving],Observer=default,TargetOrbit=targetArc};
viewport.Focus(moving.TrackId);
viewport.Fit(false,true);
var primaryView=viewport.Project(paired,800,600,out var withTarget,coast:false,targetOrbit:true);
viewport.Project(paired,800,600,out var withoutTarget,coast:false,targetOrbit:false);
Check(viewport.Selected(paired)==moving && primaryView(default).Point==new Pixel(400,300) &&
    withTarget<withoutTarget,"orbit view preserves target and frames independently toggled curves");
Check(withGps.Extent(true,p=>p.Kind!=PinKind.Beacon)==survey.Extent(false),"hidden GPS cannot shrink fit");
Check(late.CloseExtent(p=>p.Kind!=PinKind.Base)<late.CloseExtent(),"hidden bases excluded from framing");
var still=new OrbitState(moving.Position,default);
Check(display.ShipPath(planet,still,false,false)==null && display.ShipPath(planet,still,false,true)==null &&
    display.ShipPath(planet,still,true,false)!=null,"idle zero-g has no planet line but a gravity-driven fall has a trajectory");
Check(display.ShipPath(planet,tilted,false,false)==null && display.ShipPath(planet,tilted,false,true)!=null &&
    display.ShipPath(planet,tilted,true,false)!=null,"unpowered coast is shown for active gravity or explicit preview");
var stress=Enumerable.Range(1,560).Select(i=>moving with{TrackId=i,Position=new(10000+i%28*4,i/28*4,0)}).ToArray();
var screen=new OrbitCamera().Projector(moving.Position,new(400,300),.02,planet.Radius);
var groups=ContactBubble.Group(stress,screen,800,600,37,false);
Check(groups.Count==2 && groups.Sum(g=>g.Count)==560 && groups.Single(g=>g.Count==1).Anchor.TrackId==37,
    "crowd collapses to a bubble without obscuring the selected ship");
Check(ContactBubble.Group(stress,screen,800,600,37,true).Single().Row==37,"solo filter preserves contact numbers");
viewport.Expand(ContactBubble.Group(stress,screen,800,600,0,false).Single());
var expanded=viewport.Project(paired with{Markers=stress},800,600,out var zoomed);
var individual=ContactBubble.Group(stress,expanded,800,600,0,false,viewport.Expanded);
Check(zoomed>.02 && individual.Count==stress.Length && individual.All(g=>g.Count==1) && viewport.Target==0,
    "zooming into a bubble shows every asset individually without selecting an arbitrary target");
var stack=Enumerable.Range(1,10).Select(i=>cargo with{TrackId=i,Position=moving.Position}).ToArray();
viewport.Expand(ContactBubble.Group(stack,screen,800,600,0,false).Single());
var stackFrame=paired with{Markers=stack,Observer=moving.Position};
var overlap=viewport.Project(stackFrame,800,600,out _);
var singles=ContactBubble.Group(stack,overlap,800,600,0,false,viewport.Expanded);
ContactBubble.Separate(singles,viewport.Expanded,800,600,[new(400,300)]);
Check(singles.Count==10 && singles.Select(g=>g.Marker).Distinct().Count()==10 &&
    singles.All(g=>g.Point==new Pixel(400,300) && g.Marker!=g.Point && g.Anchor.TrackId==g.Row),
    "stacked markers fan out for picking without changing positions or list numbers");
var filtered=stack.Skip(1).Reverse().ToArray();
var regrouped=ContactBubble.Group(filtered,overlap,800,600,0,false,viewport.Expanded);
Check(regrouped.Count==9 && regrouped[0].Anchor.TrackId==10 && regrouped[0].Row==1,
    "expanded membership follows contact IDs across filtering and live reordering");
viewport.Magnify(-6);
Check(ContactBubble.Group(stack,overlap,800,600,0,false,viewport.Expanded).Single().Count==10,
    "zooming back out restores the count bubble");
viewport.Magnify(6);
Check(viewport.Expanded.Count==10,"zooming back in restores the individual markers");
viewport.CloseUp();
Check(viewport.Expanded.Count==0,"a new preset clears the old bubble selection");
var batch=new MapBatch();
int splits=0,maxCost=0;
foreach(var item in stress)
    foreach(var cost in new[]{MapBatch.Ellipse,MapBatch.Line,MapBatch.Ellipse,MapBatch.Line,MapBatch.Line,MapBatch.Line,MapBatch.Rectangle})
    {
        if(batch.BeginShape(cost))splits++;
        maxCost=Math.Max(maxCost,batch.Used);
    }
Check(maxCost<=MapBatch.Limit && splits>100,"dense map splits contacts, drop lines, velocity arrows and labels into small batches");
var burn=new OrbitState(new(10000,0,0),new(0,1100,0));
var director=new FlightDirector(burn,planet,display.ShipPath(planet,burn,true,false),"Orbital gravity");
var axes=director.Directions.ToDictionary(d=>d.Code,d=>d.Axis);
Check(axes.Count==6 && axes["PRO"]==new Vector3d(0,1,0) && axes["N+"]==new Vector3d(0,0,1) &&
    axes["R+"]==new Vector3d(1,0,0) && axes["PRO"]==-axes["RET"] && axes["N+"]==-axes["N-"] &&
    axes["R+"]==-axes["R-"],"director shows velocity, orbital normal and radial pairs");
Check(director.Pe.Contains("4.00 km") && director.Ap.Contains("km") && director.Plot.Length==41 &&
    director.Plot.All(p=>double.Hypot(p.X,p.Y)<=1.000001),"LCD path, periapsis and apoapsis use the same coast");
var adjusted=burn with{Velocity=new(0,1150,0)};
var drift=new FlightDirector(adjusted,planet,display.ShipPath(planet,adjusted,true,false),"Orbital gravity");
Check(drift.Ap!=director.Ap && drift.Pe==director.Pe,"prograde burn at periapsis raises apoapsis");
var stopped=new FlightDirector(still,planet,null,"Gravity off");
Check(stopped.Directions.Count==2 && stopped.Pe=="--" && stopped.Ap=="--" && stopped.Plot.Length==0 &&
    stopped.Text(FlightPage.Path,v=>v).Contains("No orbital path"),"zero-g stop hides undefined bearings and apsides on LCD");
var radialFlight=new FlightDirector(still with{Velocity=new(-10,0,0)},planet,null,"Gravity off");
Check(radialFlight.Directions.Count==4 && radialFlight.Directions.All(d=>d.Axis.IsFinite),
    "radial flight omits undefined normal and antinormal");
Check(Bearing.FromLocal(new(0,0,-1))==new Bearing(0,0) && Bearing.FromLocal(new(1,0,0)).Yaw==90 &&
    Bearing.FromLocal(new(0,1,0)).Pitch==90,"cockpit bearings use forward, right and up");
Check(FlightDirector.Page(" [HaxOrbit] ")==FlightPage.Orbit &&
    FlightDirector.Page("[HaxOrbit:Nav]")==FlightPage.Nav && FlightDirector.Page("[HaxOrbit:Path]")==FlightPage.Path &&
    FlightDirector.Page("notes [HaxOrbit]")==FlightPage.None && FlightDirector.Page(null)==FlightPage.None,
    "only explicit per-surface tags activate LCD pages");
Check(FlightDirector.GravityReading(.22515268).EndsWith(" g") &&
    FlightDirector.GravityReading(.00001).Contains("µg") && FlightDirector.GravityReading(double.NaN)=="--",
    "flight gravity keeps weak fields visible instead of rounding them to zero");
Console.WriteLine($"{checks} map checks passed.");
if(args is ["--preview",var path]) Preview.Export(path);
