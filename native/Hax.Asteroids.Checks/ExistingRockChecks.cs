using Hax.Asteroids;
using Hax.Orbits;

static class ExistingRockChecks
{
    public static void Run(Action<string,Action> check)
    {
        var planet=new Planet(1e10,6000);
        var primary=Guid.NewGuid();
        var plan=new BeltPlan(141,2000,50,150,1000);
        var store=Guid.NewGuid();
        var city=Guid.NewGuid();
        var docked=Guid.NewGuid();
        var origin=new Vector3d(10500,0,0);
        var orientation=new Rotation(0,0,Math.Sin(.4),Math.Cos(.4));
        var raw=new StockRock(store,5,new(origin,110),[city,docked],20,1e7,[new("Iron",1e6)]);
        var town=new GridPart(city,Guid.NewGuid(),3,1e5,10,new(24,0,0),Rotation.Identity);
        var ship=new GridPart(docked,Guid.NewGuid(),8,1e4,4,new(38,0,0),Rotation.Identity);
        var existing=new ExistingRock(raw,origin,orientation,default,[town,ship]);
        void Must(bool ok){if(!ok)throw new Exception("Native rock transition failed");}
        Survey Census(OrbitalWorld w)=>new(w.Key,true,[],[]){Belt=new([raw],true,2500,100)};
        OrbitalWorld Start()
        {
            var w=OrbitalArchive.Load(planet,primary,null,true);
            Must(w.InstallExisting(plan,Census(w),[existing])==SurveyResult.Ready);
            return w;
        }
        OrbitalWorld Load(OrbitalWorld w)
        {
            using var stream=new MemoryStream();
            var key=OrbitalArchive.Save(w,stream);
            stream.Position=0;
            var loaded=OrbitalArchive.Load(planet,primary,stream,expected:key);
            Must(loaded.Mode==OrbitalMode.AwaitingSurvey);
            return loaded;
        }
        check("existing mined rock, attached city and docked ship share one stable orbit and one voxel store",()=>{
            using var w=Start();
            Must(!w.DormantStock.Any() && w.Assembly(1)!.VoxelStore==store);
            Must(w.Bodies.Single().Mass==10110000 && planet.Analyze(w.Bodies.Single().State).Kind==OrbitKind.Circular);
            Must(w.HomePose(1)!.Value.Motion.Position==origin);
            Must(w.HomePose(1,docked)!.Value.Motion.Position==origin+orientation.Apply(ship.LocalCenter));
            for(int i=0;i<130;i++)w.Step(1);
            Must((w.Locate(1,docked)!.Value.Motion.Position-w.Locate(1)!.Value.Motion.Position).Length>37.999);
            Must(w.HomePose(1)!.Value.Motion.Position==origin);
        });
        check("edit ore and undock without restoring old stock on next checkpoint",()=>{
            using var w=Start();
            w.Step(2);
            var pose=w.Locate(1)!.Value;
            var a=w.Assembly(1)! with{VoxelRevision=6,Revision=2,Grids=[town],RockMass=9e6,RockCenter=new(1,0,0)};
            Must(w.UpdateAssembly(a,true,[new("Iron",500000)]));
            Must((w.Locate(1)!.Value.Motion.Position-pose.Motion.Position).Length<1e-6);
            Must(w.HomePose(1,docked)==null && w.Source(1)!.Minerals.Single().Kilograms==500000);
            using var next=Load(w);
            var inv=new Survey(next.Key,true,[],[a.Rock]){Assemblies=[a],Belt=new([w.Source(1)!],true,2500,0)};
            Must(next.Resume(inv)==SurveyResult.Ready && next.Locate(1)==w.Locate(1));
            Must(next.HomePose(1,city)==w.HomePose(1,city) && next.HomePose(1)!.Value.Motion.Position==origin);
            Must(next.Source(1)!.Stations.SequenceEqual([city]));
        });
        check("crew, passengers and slow nearby ship follow both ways while a fast flyby stays free",()=>{
            using var w=Start();
            var a=w.Assembly(1)!;
            Must(w.UpdateAssembly(a with{Revision=2,AngularVelocity=new(0,0,.01)},true));
            w.Step(.5);
            var rock=w.Locate(1)!.Value;
            var guest=new TravelGroup(Guid.NewGuid(),w.Locate(1,docked)!.Value,1,docked);
            var nearby=new TravelGroup(Guid.NewGuid(),rock with{
                Motion=rock.Motion with{Position=rock.Motion.Position+new Vector3d(0,0,70)}},3);
            var passing=nearby with{Id=Guid.NewGuid(),Pose=rock with{Motion=new(rock.Motion.Position+new Vector3d(0,0,90),
                rock.Motion.Velocity+new Vector3d(30,0,0))}};
            Must(w.PlanTransition(true,[guest,nearby,passing],[],out var off)==SurveyResult.Ready);
            var moves=off!.Moves;
            Must(moves.Length==5 && moves.All(m=>m.Id!=passing.Id));
            var parked=moves.Single(m=>m.Id==nearby.Id);
            var crew=moves.Single(m=>m.Id==guest.Id);
            Must(parked.Reason==TransferReason.Nearby && crew.Reason==TransferReason.Aboard);
            Must((crew.To.Motion.Position-w.HomePose(1,docked)!.Value.Motion.Position).Length<1e-6);
            Must(w.PlanTransition(false,[guest with{Pose=crew.To},nearby with{Pose=parked.To}],[],out var on)==SurveyResult.Ready);
            var back=on!.Moves.Single(m=>m.Id==nearby.Id);
            Must((back.To.Motion.Position-nearby.Pose.Motion.Position).Length<1e-6 &&
                (back.To.Motion.Velocity-nearby.Pose.Motion.Velocity).Length<1e-6);
        });
        check("blocked original site moves the obstruction, impossible sites change nothing",()=>{
            using var w=Start();
            var before=w.Locate(1);
            var blocker=new TravelGroup(Guid.NewGuid(),w.HomePose(1)!.Value,8);
            Must(w.PlanTransition(true,[blocker],[],out var off)==SurveyResult.Ready);
            var relocation=off!.Moves.Single(m=>m.Id==blocker.Id);
            Must(relocation.Reason==TransferReason.Obstruction && (relocation.To.Motion.Position-origin).Length>=30);
            Must(w.PlanTransition(true,[],[new(origin,100)],out var bad)==SurveyResult.PositionOccupied && bad==null);
            Must(w.Locate(1)==before && w.HomePose(1)!.Value.Motion.Position==origin);
        });
        check("multiple off-center winches, direct propulsion and impacts transfer momentum and spin",()=>{
            using var w=Start();
            var a=w.Assembly(1)!;
            var b=w.Bodies.Single();
            var arm=new Vector3d(0,2,0);
            var pull=new Vector3d(b.Mass,0,0);
            Must(!w.ApplyImpulses(a.Rock,a.Revision,[new(b.State.Position,pull,Guid.NewGuid())]));
            Must(w.ApplyImpulses(a.Rock,a.Revision,[new(b.State.Position+arm,pull,town.Joint),
                new(b.State.Position-arm,pull,ship.Joint)]));
            Must(w.Assembly(1)!.AngularVelocity==default);
            Must((w.Bodies.Single().State.Velocity-b.State.Velocity-2*pull/b.Mass).Length<1e-7);
            Must(w.ApplyImpulses(a.Rock,a.Revision,[new(b.State.Position+arm,pull)]));
            Must(w.Assembly(1)!.AngularVelocity.Z<0);
            Must(w.AttachTug(1,1e7));
            w.Step(.5,pull*.1);
            Must(w.Assembly(1)!.Orientation!=a.Orientation);
        });
        check("paired checkpoint keeps the native home pose and resumes exact spin, velocity and position",()=>{
            using var w=Start();
            var a=w.Assembly(1)!;
            Must(w.UpdateAssembly(a with{Revision=2,AngularVelocity=new(.12,.2,.3)},true));
            w.Step(2);
            var live=w.Assembly(1)!;
            var observed=Census(w) with{Live=[live.Rock],Assemblies=[live],
                Belt=new([w.Source(1)!],true,2500,0)};
            Must(OrbitalArchive.Prepare(w,observed with{Assemblies=[a]},[],out var stale)!=SurveyResult.Ready && stale==null);
            Must(OrbitalArchive.Prepare(w,observed,[],out var pending)==SurveyResult.Ready);
            var home=pending!.Layout.Moves.Single(m=>m.Id==store);
            Must(home.To.Motion.Position==origin && home.To.Orientation==orientation && home.To.AngularVelocity==default);
            Must(w.Locate(1)==home.From && pending.Layout.Snapshot==pending.Key);
            using var stream=new MemoryStream(pending.OrbitalData);
            using var copy=OrbitalArchive.Load(planet,primary,stream,expected:pending.Key);
            var snapshot=observed with{Key=copy.Key,Assemblies=[live with{AngularVelocity=default,Orientation=orientation}]};
            Must(copy.ResumeFromHome(snapshot,[],out var restored)==SurveyResult.Ready);
            Must(restored!.Moves.Single(m=>m.Id==store).To==home.From && copy.Locate(1,docked)==w.Locate(1,docked));
            w.Step(.5);
            copy.Step(.5);
            Must(copy.Locate(1,city)==w.Locate(1,city));
        });
        check("destroyed asteroid releases surviving grids and remains absent after reload",()=>{
            using var w=Start();
            var expected=w.Locate(1,city);
            var key=w.Assembly(1)!.Rock;
            Must(w.DestroyRock(key,5,[city])==null);
            var survivor=w.DestroyRock(key,6,[city])!.Single();
            Must(survivor.Grid==city && survivor.Pose==expected && w.Bodies.Count==0 && w.Source(1)==null);
            using var copy=Load(w);
            Must(copy.Resume(new(copy.Key,true,[],[]){Belt=new([],true,2500,0)})==SurveyResult.Ready);
            Must(copy.DestroyedStores.Single()==store && copy.HomePose(1)==null && copy.Bodies.Count==0);
        });
    }
}
