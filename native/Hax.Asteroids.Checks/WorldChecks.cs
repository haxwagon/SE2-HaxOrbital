using Hax.Asteroids;
using Hax.Orbits;
using System.Text;

static class WorldChecks
{
    public static void Run(Action<string,Action> check)
    {
        var planet=new Planet(1e10,6000);
        var primary=Guid.NewGuid();
        var policy=new Population(7,4,10000,500,10,2500,50);
        OrbitalWorld Existing() => OrbitalArchive.Load(planet,primary,null,true);
        Survey Clear(OrbitalWorld world) => new(world.Key,true,[],[]);
        void Must(bool yes) { if (!yes) throw new Exception("World load assertion failed."); }
        void Reject(Action action)
        {
            try { action(); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Expected refusal.");
        }
        OrbitalWorld Installed()
        {
            var world=Existing();
            Must(world.Install(policy,Clear(world))==SurveyResult.Ready);
            return world;
        }
        (OrbitKey Key, byte[] Bytes, Survey Census) Save(OrbitalWorld world)
        {
            using var stream=new MemoryStream();
            var key=OrbitalArchive.Save(world,stream);
            var ids=world.Bodies.Where(b=>!b.Impacted).Select(b=>new RockIdentity(world.PopulationId,b.Id)).ToArray();
            return (key,stream.ToArray(),new(key,true,[],ids));
        }
        OrbitalWorld Load(byte[] bytes,OrbitKey? key=null) =>
            OrbitalArchive.Load(planet,primary,new MemoryStream(bytes),expected:key);

        check("existing save is read-only until explicit installation", () =>
        {
            using var w=Existing();
            Must(w.Mode==OrbitalMode.Observing && !w.HasRecord && w.Bodies.Count==0);
            Must(!w.AttachTug(1,1e8));
            Reject(()=>w.Step(.1));
            using var destination=new MemoryStream();
            Reject(()=>OrbitalArchive.Save(w,destination));
            Must(destination.Length==0);
        });
        check("missing history and corrupt, truncated, oversized or unsupported records never reseed", () =>
        {
            var save=Save(Installed());
            var text=Encoding.UTF8.GetString(save.Bytes);
            foreach(var w in new[] { OrbitalArchive.Load(planet,primary,null),
                OrbitalArchive.Load(planet,primary,null,true,save.Key), Load([]), Load(new byte[4*1024*1024+1]),
                Load(save.Bytes[..^1]),Load(Encoding.UTF8.GetBytes(text.Replace("\"Version\":2","\"Version\":9"))),
                Load(Encoding.UTF8.GetBytes("{}")), Load(Encoding.UTF8.GetBytes("null")) })
            {
                Must(w.Mode==OrbitalMode.Blocked && w.Issue!=null && !w.HasRecord);
                Must(w.Install(policy,Clear(w))==SurveyResult.WrongState);
            }
        });
        check("survey must be complete and current with no orphaned identities", () =>
        {
            using var w=Existing();
            var survey=Clear(w);
            Must(w.Install(policy,survey with {Complete=false})==SurveyResult.Incomplete);
            Must(w.Install(policy,survey with {Key=Existing().Key})==SurveyResult.WrongCheckpoint);
            Must(w.Install(policy,survey with {Live=[new(Guid.NewGuid(),1)]})==SurveyResult.OwnershipConflict);
            Must(w.Install(policy,survey with {Protected=[new(default,double.NaN)]})==SurveyResult.InvalidGeometry);
            Must(w.Install(policy with {Margin=-1},survey)==SurveyResult.InvalidPopulation);
            Must(w.Install(policy with {Spacing=50},survey)==SurveyResult.InvalidPopulation);
            Must(w.Mode==OrbitalMode.Observing);
        });
        check("full inclined ring avoids a protected rock on its far side", () =>
        {
            using var w=Existing();
            var position=Installed().Bodies[3].State.Position;
            var blocked=Clear(w) with {Protected=[new(-position,20)]};
            Must(w.Install(policy,blocked)==SurveyResult.UnsafePath && w.Bodies.Count==0);
            Must(w.Install(policy,Clear(w) with {Protected=[new(new(0,0,12000),1000)]})==SurveyResult.Ready);
            Must(w.Install(policy,Clear(w))==SurveyResult.WrongState);
        });
        check("changing checkpoint, world, primary or gravity refuses the whole set", () =>
        {
            var save=Save(Installed());
            Must(Load(save.Bytes,save.Key with {Checkpoint=Guid.NewGuid()}).Mode==OrbitalMode.Blocked);
            Must(Load(save.Bytes,save.Key with {World=Guid.NewGuid()}).Mode==OrbitalMode.Blocked);
            Must(OrbitalArchive.Load(planet,Guid.NewGuid(),new MemoryStream(save.Bytes)).Mode==OrbitalMode.Blocked);
            Must(OrbitalArchive.Load(planet with {Mu=3e10},primary,new MemoryStream(save.Bytes)).Mode==OrbitalMode.Blocked);
        });
        check("streaming, conflicting identities and occupied positions pause the population", () =>
        {
            var source=Installed();
            var save=Save(source);
            using var w=Load(save.Bytes);
            var census=save.Census;
            var duplicate=census.Live.ToArray();
            duplicate[0]=duplicate[1];
            Must(w.Mode==OrbitalMode.AwaitingSurvey && w.Bodies.Count==0);
            Must(w.Resume(census with {Complete=false})==SurveyResult.Incomplete);
            Must(w.Resume(census with {Live=duplicate})==SurveyResult.OwnershipConflict);
            Must(w.Resume(census with {Live=census.Live[1..]})==SurveyResult.OwnershipConflict);
            Must(w.Resume(census with {Protected=[new(source.Bodies[2].State.Position,10)]})==SurveyResult.PositionOccupied);
            Reject(()=>w.Step(1));
            Must(w.Resume(census)==SurveyResult.Ready && w.Bodies.SequenceEqual(source.Bodies));
            Must(w.Resume(census)==SurveyResult.WrongState);
        });
        check("rollback and save copies restore exact positions, velocities and simulation time", () =>
        {
            using var w=Installed();
            var old=Save(w);
            var before=w.Bodies.ToArray();
            Must(w.AttachTug(1,3e9));
            w.Step(1,new(0,1e8,0));
            var newer=Save(w);
            Must(newer.Key!=old.Key && newer.Key.World==old.Key.World);
            foreach(var snapshot in new[]{old,newer})
            {
                using var copy=Load(snapshot.Bytes,snapshot.Key);
                Must(copy.Resume(snapshot.Census)==SurveyResult.Ready && copy.TugTarget==null);
                Must(copy.Time==(snapshot.Key==old.Key?0:1));
                Must(copy.Bodies.SequenceEqual(snapshot.Key==old.Key?before:w.Bodies));
                copy.Step(1);
                Must(w.Time==1);
            }
        });
        check("resolved deorbit stays inactive on reload and never reports a second impact", () =>
        {
            using var w=Existing();
            Must(w.Install(policy with {Count=1},Clear(w))==SurveyResult.Ready);
            var rock=w.Bodies.Single();
            var force=planet.Analyze(rock.State).Retrograde*(200*rock.Mass);
            Must(w.AttachTug(1,3e9));
            w.Step(1,force);
            w.DetachTug();
            int hits=0;
            for (int i=0;i<60;i++) hits+=w.Step(1).Count;
            Must(hits==1);
            var saved=Save(w);
            using var copy=Load(saved.Bytes);
            Must(saved.Census.Live.Length==0 && copy.Resume(saved.Census)==SurveyResult.Ready);
            Must(copy.Bodies.Single().Impacted && copy.Step(1).Count==0);
            Must(copy.Install(policy,Clear(copy))==SurveyResult.WrongState);
        });
        RockAssembly Base(OrbitalWorld w)
        {
            var rock=w.Bodies.First();
            return new(new(w.PopulationId,rock.Id),Guid.NewGuid(),2,1,
                rock.Mass*.8,10,new(.2,0,0),Rotation.Identity,new(0,0,.05),
                [new(Guid.NewGuid(),Guid.NewGuid(),1,rock.Mass*.2,5,new(13,0,0),Rotation.Identity)]);
        }
        check("a rotating mobile base moves with its rock and cannot receive separate gravity", () =>
        {
            using var w=Installed();
            var baseRock=Base(w);
            var grid=baseRock.Grids[0].Grid;
            var old=w.Bodies[0];
            var pilot=new ShipSample(new(grid),1,old.State,planet.Gravity(old.State.Position),true,true,true,
                new(true,true,true,true,2000,200));
            Must(w.ArmShip(pilot)==FlightStatus.Ready);
            Must(w.UpdateAssembly(baseRock,true) && !w.FlightArmed);
            Must(w.ArmShip(pilot)==FlightStatus.Unverified);
            Must(Math.Abs(w.Bodies[0].Mass-old.Mass)<.001 && w.Bodies[0].Radius>15);
            var origin=w.Locate(1)!.Value.Motion;
            Must((origin.Position-old.State.Position).Length<1e-8);
            Must((origin.Velocity-old.State.Velocity).Length<1e-8);
            w.Step(2);
            var site=w.Locate(1,grid)!.Value;
            origin=w.Locate(1)!.Value.Motion;
            var arm=site.Motion.Position-origin.Position;
            Must(Math.Abs(arm.Length-13)<1e-8 && Math.Abs(arm.Y-13*Math.Sin(.1))<1e-8);
            Must((site.Motion.Velocity-origin.Velocity-Vector3d.Cross(baseRock.AngularVelocity,arm)).Length<1e-8);
        });
        check("mining shifts COM without moving the voxel origin or attached base", () =>
        {
            using var w=Installed();
            var a=Base(w);
            Must(w.UpdateAssembly(a,true));
            w.Step(2);
            a=w.Assembly(1)!;
            var grid=a.Grids[0].Grid;
            var source=w.Locate(1,grid)!.Value;
            double before=w.Bodies[0].Mass;
            var mined=a with {Revision=2,VoxelRevision=3,RockMass=a.RockMass*.5,RockCenter=new(-2,1,0)};
            Must(w.UpdateAssembly(mined,true) && w.Bodies[0].Mass<before);
            var site=w.Locate(1,grid)!.Value;
            Must((source.Motion.Position-site.Motion.Position).Length<1e-8);
            Must((source.Motion.Velocity-site.Motion.Velocity).Length<1e-8);
            Must(site.Orientation==source.Orientation);
            Must(!w.UpdateAssembly(a,true) && w.Mode==OrbitalMode.AwaitingSurvey);
            Must(w.Assembly(1)!.VoxelRevision==3);
        });
        check("checkpoint waits for exact storage, mine revision, joint, grid and local pose", () =>
        {
            using var w=Installed();
            var a=Base(w);
            Must(w.UpdateAssembly(a,true));
            w.Step(3);
            a=w.Assembly(1)!;
            var before=w.Locate(1,a.Grids[0].Grid);
            var saved=Save(w);
            using var copy=Load(saved.Bytes,saved.Key);
            Must(copy.Mode==OrbitalMode.AwaitingSurvey);
            Must(copy.Resume(saved.Census)==SurveyResult.AssemblyMismatch);
            var part=a.Grids[0];
            foreach(var bad in new[] { a with { Grids=[] },a with {VoxelStore=Guid.NewGuid()},
                a with {VoxelRevision=1},a with {Grids=[part with {Grid=Guid.NewGuid()}]},
                a with {Grids=[part with {Joint=Guid.NewGuid()}]},
                a with {Grids=[part with {Topology=2}]},a with {Grids=[part with {LocalCenter=new(14,0,0)}]} })
            {
                Must(copy.Resume(saved.Census with {Assemblies=[bad]})==SurveyResult.AssemblyMismatch);
                Must(copy.Bodies.Count==0);
            }
            var survey=saved.Census with {Assemblies=[a]};
            var near=new Exclusion(w.Bodies[0].State.Position+new Vector3d(14,0,0),.1);
            Must(copy.Resume(survey with {Protected=[near]})==SurveyResult.PositionOccupied);
            Must(copy.Resume(survey)==SurveyResult.Ready && copy.Locate(1,part.Grid)==before);
            copy.Step(.25);w.Step(.25);
            Must(copy.Locate(1,part.Grid)==w.Locate(1,part.Grid));
        });
        check("detached grid stays detached and mined-only storage remains bound", () =>
        {
            using var w=Installed();
            var a=Base(w);
            var grid=a.Grids[0].Grid;
            Must(w.UpdateAssembly(a,true));
            var solo=a with {Revision=2,Grids=[]};
            Must(w.UpdateAssembly(solo,true) && w.Locate(1,grid)==null);
            var saved=Save(w);
            using var copy=Load(saved.Bytes);
            Must(copy.Resume(saved.Census with {Assemblies=[a]})==SurveyResult.AssemblyMismatch);
            Must(copy.Resume(saved.Census with {Assemblies=[solo]})==SurveyResult.Ready);
            Must(copy.Locate(1,grid)==null && copy.Assembly(1)!.VoxelStore==a.VoxelStore);
        });
        check("conflicting membership, unverified edits and overlapping rebuilds freeze safely", () =>
        {
            foreach(int trial in new[]{0,1,2,3})
            {
                using var w=Installed();
                var a=Base(w);
                Must(w.UpdateAssembly(a,true));
                var change=trial switch {
                    0 => a with {Rock=new(w.PopulationId,2),VoxelStore=Guid.NewGuid()},
                    1 => a with {Revision=2,RockRadius=9999},
                    2 => a with {Revision=2,Orientation=default},
                    _ => a with {Revision=2}
                };
                Must(!w.UpdateAssembly(change,trial!=3));
                Must(w.Mode==OrbitalMode.AwaitingSurvey && w.Assembly(1)!.Revision==1);
                Reject(()=>w.Step(1));
            }
        });
        check("pending state survives autosave and shutdown without replacing a stream", () =>
        {
            var old=Save(Installed());
            var pending=Load(old.Bytes);
            var second=Save(pending);
            using var w=Load(second.Bytes);
            Must(w.Resume(old.Census with {Key=second.Key})==SurveyResult.Ready);
            using var existing=new MemoryStream(old.Bytes);
            Reject(()=>OrbitalArchive.Save(w,existing));
            Must(existing.Position==0);
            w.Dispose();
            Reject(()=>w.Step(1));
            Must(w.Mode==OrbitalMode.Ended && w.Bodies.Count==0);
        });
    }
}
