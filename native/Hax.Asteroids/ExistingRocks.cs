using Hax.Orbits;

namespace Hax.Asteroids;

// One native voxel store per rock. Origin is in primary-relative world axes,
// while RockCenter and grid poses are in the storage's own coordinates.
public sealed record ExistingRock(StockRock Storage,Vector3d Origin,Rotation Orientation,
    Vector3d RockCenter,GridPart[] Grids);
internal readonly record struct HomeOrbit(Guid Store,Vector3d Origin,Rotation Orientation,bool Destroyed=false);
public readonly record struct ReleasedStructure(Guid Grid,PartPose Pose);

public sealed partial class OrbitalWorld
{
    HomeOrbit[]? homes;
    public bool HasOriginalLocations=>homes!=null;
    public IEnumerable<Guid> DestroyedStores=>homes?.Where(h=>h.Destroyed).Select(h=>h.Store)??[];

    // Arrange safe prograde rings for the whole census, reserving each
    // assembly's swept envelope, including its stations and docked ships.
    public SurveyResult InstallExisting(BeltPlan plan,Survey census,ExistingRock[] rocks)
    {
        if(!enabled || Mode!=OrbitalMode.Observing)return SurveyResult.WrongState;
        var check=Check(census);
        if(check!=SurveyResult.Ready)return check;
        if(census.Belt is not {} data || !ValidSources(data.Sources) || rocks==null ||
            data.Sources.Length!=rocks.Length)return SurveyResult.StockMismatch;
        Dictionary<Guid,(RockAssembly Assembly,HomeOrbit Home,StockRock Stock)> byId=[];
        List<StockRock> shells=[];
        foreach(var input in rocks)
        {
            if(input?.Storage is not {} raw || !ValidSources([raw]) || !input.Origin.IsFinite ||
                input.Grids==null || byId.ContainsKey(raw.Id))return SurveyResult.StockMismatch;
            var storage=raw.Copy();
            var original=data.Sources.SingleOrDefault(r=>r.Id==raw.Id)?.Copy();
            if(original==null || original with{Stations=storage.Stations,Minerals=storage.Minerals}!=storage ||
                !original.Stations.SequenceEqual(storage.Stations) || !original.Minerals.SequenceEqual(storage.Minerals) ||
                !input.Grids.Select(g=>g.Grid).Order().SequenceEqual(storage.Stations))return SurveyResult.StockMismatch;
            var assembly=new RockAssembly(default,storage.Id,storage.Revision,1,storage.Mass,storage.Radius,
                input.RockCenter,input.Orientation,default,input.Grids).Copy();
            if(!assembly.Measure(out var mass,out var center,out var radius))return SurveyResult.InvalidGeometry;
            var home=new HomeOrbit(raw.Id,input.Origin,input.Orientation);
            var bounds=new Exclusion(home.Origin+home.Orientation.Apply(center),radius);
            if((bounds.Center-storage.Bounds.Center).Length+radius>storage.Bounds.Radius+1e-6)
                return SurveyResult.InvalidGeometry;
            shells.Add(storage with{Radius=radius,Mass=mass,Bounds=bounds});
            byId.Add(raw.Id,(assembly,home,storage));
        }
        // No changes to this world until the last ring and joint validate.
        using var staged=new OrbitalWorld(Key,Planet,null,null);
        var status=staged.InstallBelt(plan,census with{Belt=data with{Sources=shells.ToArray()}});
        if(status!=SurveyResult.Ready)return status;
        staged.homes=new HomeOrbit[rocks.Length];
        for(int i=0;i<rocks.Length;i++)
        {
            var entry=byId[staged.belt!.Sources[i].Id];
            staged.belt.Sources[i]=entry.Stock;
            staged.homes[i]=entry.Home;
            staged.assemblies.Add(i+1,entry.Assembly with{Rock=new(staged.population,i+1)});
        }
        if(!staged.ValidHomes() || !staged.UniqueMembers(staged.assemblies.Values))
            return SurveyResult.OwnershipConflict;
        field=staged.field;
        population=staged.population;
        homes=staged.homes;
        assemblies=new(staged.assemblies);
        belt=staged.belt;
        Mode=OrbitalMode.Running;
        return SurveyResult.Ready;
    }

    bool ValidHomes()
    {
        if(homes==null)return !field!.Bodies.Any(b=>b.Removed);
        if(belt==null || homes.Length!=belt.Sources.Length)return false;
        for(int i=0;i<homes.Length;i++)
        {
            var home=homes[i];
            var r=belt.Sources[i];
            if(!home.Origin.IsFinite || !home.Orientation.Valid || r.Id!=home.Store ||
                field!.Bodies[i].Removed!=home.Destroyed)return false;
            bool present=assemblies.TryGetValue(i+1,out var a);
            if(home.Destroyed){if(present)return false;continue;}
            if(a==null || a.VoxelStore!=home.Store || r.Revision!=a.VoxelRevision ||
                r.Mass!=a.RockMass || r.Radius!=a.RockRadius ||
                !a.Grids.Select(g=>g.Grid).Order().SequenceEqual(r.Stations.Order()) ||
                !a.Measure(out _,out var center,out var radius) ||
                (home.Origin+home.Orientation.Apply(center)-r.Bounds.Center).Length+radius>r.Bounds.Radius+1e-6)
                return false;
        }
        return true;
    }

    bool TryUpdateSource(RockAssembly a,double mass,Vector3d center,double radius,Mineral[]? remaining,out StockRock? result)
    {
        result=null;
        var id=a.Rock.Id;
        var source=Source(id);
        if(source==null || mass<a.RockMass || a.VoxelStore!=source.Id ||
           (a.VoxelRevision!=source.Revision && remaining==null) ||
           (a.VoxelRevision==source.Revision && (source.Mass!=a.RockMass || source.Radius!=a.RockRadius)))return false;
        var home=homes![id-1];
        var updated=source with{Revision=a.VoxelRevision,Stations=a.Grids.Select(g=>g.Grid).ToArray(),
            Mass=a.RockMass,Radius=a.RockRadius,Minerals=remaining??source.Minerals,
            Bounds=new(home.Origin+home.Orientation.Apply(center),radius)};
        if(!ValidSources([updated]))return false;
        result=updated.Copy();
        return true;
    }

    // Return the edited store and all surviving grids to the original frame,
    // never the original ore snapshot. The active orbital pose stays untouched.
    public PartPose? HomePose(int id,Guid grid=default)
    {
        if(homes==null || !assemblies.TryGetValue(id,out var a))return null;
        var home=homes[id-1];
        if(grid==default)return new(new(home.Origin,default),home.Orientation,default);
        var part=a.Grids.SingleOrDefault(g=>g.Grid==grid);
        if(part.Grid==default)return null;
        return new(new(home.Origin+home.Orientation.Apply(part.LocalCenter),default),
            home.Orientation*part.LocalOrientation,default);
    }

    // An impact alone does not establish destruction. Only accept a verified
    // empty store and explicit surviving grid IDs from the same physics step.
    public ReleasedStructure[]? DestroyRock(RockIdentity key,long emptyRevision,Guid[] survivors)
    {
        if(Mode!=OrbitalMode.Running || homes==null || !assemblies.TryGetValue(key.Id,out var a) ||
            key!=a.Rock || emptyRevision<=a.VoxelRevision || survivors==null ||
            survivors.Distinct().Count()!=survivors.Length ||
            survivors.Any(id=>!a.Grids.Any(g=>g.Grid==id)))return null;
        var released=survivors.Select(g=>new ReleasedStructure(g,Locate(key.Id,g)!.Value)).ToArray();
        field!.Retire(key.Id);
        homes[key.Id-1]=homes[key.Id-1] with{Destroyed=true};
        assemblies.Remove(key.Id);
        signals.Remove(key.Id);
        DisarmShip();
        return released;
    }
}
