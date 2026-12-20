using Hax.Asteroids;
using Hax.Orbits;

static class BeltChecks
{
    public static void Run(Action<string,Action> check)
    {
        var planet = new Planet(1e10,6000);
        var primary = Guid.NewGuid();
        var plan = new BeltPlan(72,2000,50,150,1000);
        var station = Guid.NewGuid();
        StockRock Stock(double distance,double radius,double mass,Guid[] stations) =>
            new(Guid.NewGuid(),7,new(new(distance,0,0),radius+80),stations,radius,mass,
                [new("Iron",mass*.12),new("Nickel",mass*.017)]);
        StockRock[] sources = [Stock(10500,20,8e7,[station]),Stock(10500,10,1e7,[]),Stock(12400,15,3e7,[])];
        var census = new BeltSurvey(sources,true,2100,120);
        void Must(bool ok) { if(!ok) throw new Exception("Belt check failed."); }
        OrbitalWorld Empty() => OrbitalArchive.Load(planet,primary,null,true);
        Survey Clear(OrbitalWorld w) => new(w.Key,true,[],[]){Belt=census};
        OrbitalWorld Installed()
        {
            var w = Empty();
            Must(w.InstallBelt(plan,Clear(w)) == SurveyResult.Ready);
            return w;
        }
        Survey Inventory(OrbitalWorld w) => Clear(w) with {
            Live=w.Bodies.Select(b=>new RockIdentity(w.PopulationId,b.Id)).ToArray(),
            Assemblies=w.Bodies.Select(b=>w.Assembly(b.Id)).OfType<RockAssembly>().ToArray()
        };
        OrbitalWorld Reload(OrbitalWorld w)
        {
            using var stream = new MemoryStream();
            var key = OrbitalArchive.Save(w,stream);
            stream.Position=0;
            return OrbitalArchive.Load(planet,primary,stream,expected:key);
        }

        check("speed budget includes escape margin and leaves higher limits intact", () =>
        {
            var speed=OrbitalSpeed.For(planet,150);
            Must(speed.Requested==2009 && !speed.Verified(2008) && speed.Verified(2010));
            Must(OrbitalSpeed.For(planet,3000).Requested==3000);
            using var w=Empty();
            Must(w.InstallBelt(plan,Clear(w) with { Belt=census with {EffectiveLimit=150} })==SurveyResult.SpeedLimited);
            Must(!w.StockHidden && !w.HasRecord);
        });
        check("stock swap rejects incomplete, occupied, duplicate and overcrowded sets atomically", () =>
        {
            using var w=Empty();
            Must(w.InstallBelt(plan,Clear(w) with {Complete=false})==SurveyResult.Incomplete);
            Must(w.InstallBelt(plan,Clear(w) with {Belt=census with {CanSuspend=false}})==SurveyResult.OccupiedAssembly);
            Must(w.InstallBelt(plan,Clear(w) with {Belt=census with {Sources=[sources[0],sources[0]]}})==SurveyResult.StockMismatch);
            Must(w.InstallBelt(plan with {BandWidth=50},Clear(w))==SurveyResult.BeltTooCrowded);
            Must(w.InstallBelt(plan,Clear(w) with {Protected=[new(default,50000)]})==SurveyResult.BeltTooCrowded);
            Must(w.InstallBelt(plan with {DragCeiling=7000},Clear(w))==SurveyResult.BeltTooCrowded);
            Must(!w.HasBelt && !w.HasRecord && !w.StockHidden);
        });
        check("one prograde rock per source preserves radial counts, bulk density and remaining ore", () =>
        {
            using var w=Installed();
            using var other=Empty();
            Must(other.InstallBelt(plan,Clear(other) with {Belt=census with {Sources=sources.Reverse().ToArray()}})==SurveyResult.Ready);
            Must(w.Bodies.SequenceEqual(other.Bodies) && w.Bodies.Count==sources.Length && w.RequestedLimit==2009);
            Must(w.DormantStock.ToHashSet().SetEquals(sources.Select(s=>s.Id).Append(station)));
            foreach(var b in w.Bodies)
            {
                var source=w.Source(b.Id)!;
                var original=sources.Single(s=>s.Id==source.Id);
                Must(source.Minerals.SequenceEqual(original.Minerals) && original.Mass==b.Mass && original.Radius==b.Radius);
                source.Minerals[0]=default;
                Must(w.Source(b.Id)!.Minerals[0]!=default);
                var orbit=planet.Analyze(b.State);
                var axis=Vector3d.Cross(b.State.Position,b.State.Velocity).Normalized();
                Must(axis.Z>=Math.Cos(3*Math.PI/180) && orbit.Kind==OrbitKind.Circular && !orbit.WillImpact);
                Must(Math.Floor((b.State.Position.Length-planet.Radius)/plan.BandWidth)==
                    Math.Floor((original.Bounds.Center.Length-planet.Radius)/plan.BandWidth));
            }
            var initial=w.Bodies.ToArray();
            for(int i=0;i<1900;i++) Must(w.Step(.1).Count==0);
            Must(w.Bodies.Zip(initial).All(p=>Math.Abs(p.First.State.Position.Length/p.Second.State.Position.Length-1)<.001));
        });
        check("restore refuses buried stations, occupied bases and fast ships without changing state", () =>
        {
            using var w=Installed();
            var s=Inventory(w);
            Must(w.RestoreStock(s with {Protected=[sources[0].Bounds]})==SurveyResult.PositionOccupied);
            Must(w.RestoreStock(s with {Belt=census with {CanSuspend=false}})==SurveyResult.OccupiedAssembly);
            Must(w.RestoreStock(s with {Belt=census with {FastestRemaining=151}})==SurveyResult.SpeedLimited);
            Must(w.StockHidden && w.Mode==OrbitalMode.Running && w.Bodies.Count==3);
            var before=w.Bodies.ToArray();
            Must(w.RestoreStock(s)==SurveyResult.Ready);
            Must(!w.StockHidden && !w.DormantStock.Any() && w.RequestedLimit==150 && w.Bodies.Count==0);
            using var copy=Reload(w);
            Must(!copy.StockHidden && copy.HasBelt);
            s=s with {Key=copy.Key};
            var changed=census with {Sources=[sources[0] with {Stations=[]},sources[1],sources[2]]};
            Must(copy.Resume(s with {Belt=changed})==SurveyResult.StockMismatch);
            Must(copy.Resume(s with {Belt=census with {CanSuspend=false}})==SurveyResult.OccupiedAssembly);
            Must(copy.Resume(s)==SurveyResult.Ready && copy.StockHidden && copy.Bodies.SequenceEqual(before));
        });
        check("discovery and antenna require observation or a verified attached transmitter", () =>
        {
            using var w=Installed();
            var key=new RockIdentity(w.PopulationId,1);
            var grid=Guid.NewGuid();
            var signal=new AntennaSignal(grid,true,true,true,true);
            Must(!w.Tracks().Any() && !w.Discover(key,false) && !w.Receive(key,signal));
            Must(w.Discover(key,true) && !w.Tracks().Single().Live);
            var b=w.Bodies[0];
            var site=new RockAssembly(key,Guid.NewGuid(),2,1,b.Mass*.9,b.Radius,default,Rotation.Identity,default,
                [new(grid,Guid.NewGuid(),1,100,2,new(12,0,0),Rotation.Identity)]);
            Must(w.UpdateAssembly(site,true));
            Must(!w.Receive(key,signal with {Powered=false}) && !w.Receive(key,signal with {Authorized=false}) &&
                !w.Receive(key,signal with {Broadcasting=false}) && !w.Receive(key,signal with {InRange=false}));
            Must(w.Receive(key,signal) && w.Tracks().Single().Live);
            Must(w.AttachTug(1,1e9));
            w.Step(.5,new(1e8,0,0));
            var stale=w.Tracks().Single();
            Must(!stale.Live && stale.Age==.5 && (stale.State.Velocity-w.Bodies[0].State.Velocity).Length>.5);
            Must(w.Receive(key,signal) && w.Tracks().Single().State==w.Bodies[0].State);
            using var copy=Reload(w);
            Must(copy.StockHidden && copy.Resume(Inventory(w) with {Key=copy.Key})==SurveyResult.Ready);
            Must(!copy.Tracks().Single().Live && copy.Receive(key,signal));
            Must(copy.UpdateAssembly(site with {Revision=2,Grids=[]},true));
            Must(!copy.Receive(key,signal) && !copy.Tracks().Single().Live);
        });
    }
}
