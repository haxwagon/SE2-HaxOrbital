using System.Text.Json;
using Hax.Asteroids;
using Hax.Orbits;
using Hax.Map;

// Offline design review. Paths, markers and times come from the same libraries
// as the standalone build. The preview advances its own disposable copy.
internal static class Preview
{
    public static void Export(string path)
    {
        var primary=Guid.NewGuid();
        var planet=new Planet(1e10,6000);
        var display=new OrbitDisplay {ShowHud=true,ShowMap=true};
        var cards=new List<object>();
        void Add(string name,string target,string status,string note,DisplayFrame frame,object? site=null)
        {
            if (frame.Error!=null || frame.Hud==null || frame.Map==null)
                throw new InvalidOperationException(frame.Error);
            var map=frame.Map;
            var hud=frame.Hud;
            var space=map.Projection.Space;
            static double[] V(Vector3d p) => [p.X,p.Y,p.Z];
            cards.Add(new {mu=space.Planet.Mu,planetRadius=space.Planet.Radius,bodyRadius=space.BodyRadius,
                position=V(space.State.Position),velocity=V(space.State.Velocity),
                pins=space.Pins.Select(p=>new {kind=p.Kind.ToString(),position=V(p.Position),time=p.Seconds}),
                name,target,status,note,site,kind=hud.Elements.Kind.ToString(),altitude=hud.Altitude,
                speed=hud.Speed,period=hud.Elements.Period,ecc=hud.Elements.Eccentricity,
                pe=hud.PeriapsisAltitude,ap=hud.ApoapsisAltitude,contact=hud.TimeToImpact,
                points=space.Coast.Select(p=>V(p.State.Position))});
        }
        using var world=OrbitalArchive.Load(planet,primary,null,true);
        var ship=planet.Propagate(new(new(10000,0,0),new(0,1100,0)),12);
        Add("Existing save","Survey ship","Survey exercise",
            "Scan to discover nearby rocks. Cut a simulated beacon, test a tug burn, then reconnect to see the revised orbit. Reset flight returns both rocks to scan range.",
            display.Sample(planet,ship,.015,planet.Analyze(ship).Period!.Value));
        if(world.Install(new(7,1,10000,500,10,2500,50),new(world.Key,true,[],[]))!=SurveyResult.Ready)
            throw new InvalidOperationException();
        world.Step(3);
        using var stream=new MemoryStream();
        var key=OrbitalArchive.Save(world,stream);
        var id=new RockIdentity(world.PopulationId,1);
        string rock="Asteroid 01";
        DisplayFrame Field(OrbitalWorld source)
        {
            var duration=planet.Analyze(source.Bodies.Single().State).Period??120;
            return display.Sample(source,1,.015,duration);
        }
        Add("Clear orbit",rock,"Stable orbit",
            "This test rock starts in a prograde circular orbit with 3° inclination. An active belt parks the original asteroids and attached stations.",Field(world));
        var initial=world.Bodies.Single();
        var direction=planet.Analyze(initial.State).Prograde;
        if(!world.AttachTug(1,3e9))throw new InvalidOperationException();
        world.Step(1,direction*(100*initial.Mass));
        world.DetachTug();
        Add("Tug burn",rock,"Prograde thrust",
            "One second of forward thrust raises apoapsis. The coast prediction uses the new measured velocity after the tug detaches.",Field(world));
        stream.Position=0;
        using var copy=OrbitalArchive.Load(planet,primary,stream,expected:key);
        if(copy.Resume(new(key,true,[],[id]))!=SurveyResult.Ready || copy.Bodies.Single()!=initial)
            throw new InvalidOperationException();
        Add("Load backup",rock,"Restored at T + 3 s",
            "The earlier checkpoint restores the original rock, before the burn. No time passes during loading and no second rock is generated.",Field(copy));
        stream.Position=0;
        using var colony=OrbitalArchive.Load(planet,primary,stream,expected:key);
        var grid=new GridPart(Guid.NewGuid(),Guid.NewGuid(),1,2100000,5,new(13,0,0),Rotation.Identity);
        var assembly=new RockAssembly(id,Guid.NewGuid(),4,1,initial.Mass*.8,10,new(-.4,0,0),
            Rotation.Identity,new(0,0,.05),[grid]);
        if(colony.Resume(new(key,true,[],[id]))!=SurveyResult.Ready || !colony.UpdateAssembly(assembly,true))
            throw new InvalidOperationException();
        colony.Step(2);
        using var populated=new MemoryStream();
        var home=OrbitalArchive.Save(colony,populated);
        populated.Position=0;
        using var restored=OrbitalArchive.Load(planet,primary,populated,expected:home);
        var survey=new Survey(home,true,[],[id]) {Assemblies=[colony.Assembly(1)!]};
        if(restored.Resume(survey)!=SurveyResult.Ready)throw new InvalidOperationException();
        var basePose=restored.Locate(1,grid.Grid)!.Value;
        var root=restored.Locate(1)!.Value;
        var loaded=restored.Assembly(1)!;
        Add("Mobile base","Asteroid 01 + base","Assembly restored",
            "After mining and construction, the saved base and rock resume together. Missing grids or a different mine revision would keep the assembly paused.",Field(restored),
            new { mass=restored.Bodies.Single().Mass, clearance=restored.Bodies.Single().Radius,
                revision=loaded.VoxelRevision, offset=(basePose.Motion.Position-root.Motion.Position).Length,
                grids=loaded.Grids.Length,spin=new[]{loaded.AngularVelocity.X,loaded.AngularVelocity.Y,loaded.AngularVelocity.Z} });
        if(!copy.AttachTug(1,3e9))throw new InvalidOperationException();
        copy.Step(1,-direction*(200*initial.Mass));
        copy.DetachTug();
        Add("Deorbit",rock,"Surface intercept",
            "A retrograde burn puts the rock on an impact trajectory. The line stops at first contact. The later mathematical periapsis is unreachable.",Field(copy));
        Add("Escape","Survey ship","Unbound trajectory",
            "Escape has no apoapsis or orbital period. The path shows the first 45 seconds of unpowered flight.",
            display.Sample(planet,new(new(10000,0,0),new(0,1500,0)),.015,45));
        var json=JsonSerializer.Serialize(cards,new JsonSerializerOptions {PropertyNamingPolicy=JsonNamingPolicy.CamelCase});
        File.WriteAllText(path,"const samples = "+json+";\n");
    }
}
