using Hax.Orbits;

namespace Hax.Asteroids;

// One rigid group includes its pilots, passengers, cargo and mechanical parts.
// Docked groups and people standing on a structure name its grid/store as Parent.
public readonly record struct TravelGroup(Guid Id,PartPose Pose,double Radius,
    Guid Parent=default,bool Mobile=true,bool CanFollow=true);
public enum TransferReason { Rock, AttachedGrid, Aboard, Nearby, Obstruction }
public readonly record struct Transfer(Guid Id,PartPose From,PartPose To,TransferReason Reason);
public sealed record TransitionPlan(OrbitKey Snapshot,double Seconds,bool ToStock,Transfer[] Moves);
public readonly record struct TransferSettings(double Proximity,double MaxRelativeSpeed,double Margin)
{
    public static TransferSettings Default=>new(100,5,2);
}

public sealed partial class OrbitalWorld
{
    internal SurveyResult CheckpointLayout(Survey census,TravelGroup[] groups,out TransitionPlan? layout,
        TransferSettings? settings)
    {
        layout=null;
        if(homes==null || Mode!=OrbitalMode.Running)return SurveyResult.WrongState;
        var status=VerifyMembers(census);
        if(status!=SurveyResult.Ready)return status;
        status=VerifyBelt(census,true);
        return status==SurveyResult.Ready?PlanTransition(true,groups,census.Protected,out layout,settings):status;
    }

    // When native transforms come from a stock-compatible save, attitudes
    // belong to the home frame. Verify them there before restoring motion.
    public SurveyResult ResumeFromHome(Survey census,TravelGroup[] groups,out TransitionPlan? layout,
        TransferSettings? settings=null)
    {
        layout=null;
        if(homes==null || !enabled || Mode!=OrbitalMode.AwaitingSurvey)return SurveyResult.WrongState;
        var check=Check(census);
        if(check!=SurveyResult.Ready)return check;
        if(census.Assemblies==null)return SurveyResult.Incomplete;
        var local=new List<RockAssembly>();
        foreach(var a in census.Assemblies)
        {
            if(a==null || !assemblies.TryGetValue(a.Rock.Id,out var saved) ||
               a.Orientation!=homes[a.Rock.Id-1].Orientation || a.AngularVelocity!=default)
                return SurveyResult.AssemblyMismatch;
            local.Add(a with{Orientation=saved.Orientation,AngularVelocity=saved.AngularVelocity});
        }
        var result=Resume(census with{Assemblies=local.ToArray()});
        if(result!=SurveyResult.Ready)return result;
        result=PlanTransition(false,groups,census.Protected,out layout,settings);
        if(result!=SurveyResult.Ready)Mode=OrbitalMode.AwaitingSurvey;
        return result;
    }

    // Change the frame of a passenger without creating an orbital-speed kick.
    // Relative velocity includes the tangential velocity of a spinning base.
    static PartPose InFrame(PartPose point,PartPose from,PartPose to)
    {
        var rotation=to.Orientation*from.Orientation.Inverse();
        var offset=point.Motion.Position-from.Motion.Position;
        var destination=rotation.Apply(offset);
        var localVelocity=point.Motion.Velocity-from.Motion.Velocity-
            Vector3d.Cross(from.AngularVelocity,offset);
        return new(new(to.Motion.Position+destination,
                to.Motion.Velocity+Vector3d.Cross(to.AngularVelocity,destination)+rotation.Apply(localVelocity)),
            rotation*point.Orientation,to.AngularVelocity+rotation.Apply(point.AngularVelocity-from.AngularVelocity));
    }

    // Plan against one frozen, complete census. Do not mutate a running world
    // while writing the stock projection of a pending checkpoint.
    public SurveyResult PlanTransition(bool toStock,TravelGroup[] groups,Exclusion[] fixedSites,
        out TransitionPlan? plan,TransferSettings? settings=null)
    {
        plan=null;
        var config=settings??TransferSettings.Default;
        if(Mode!=OrbitalMode.Running || homes==null || belt==null)return SurveyResult.WrongState;
        if(groups==null || fixedSites==null || !(config.Proximity>=0 && config.MaxRelativeSpeed>=0 &&
            config.Margin>=0) || !double.IsFinite(config.Proximity+config.MaxRelativeSpeed+config.Margin) ||
            fixedSites.Any(p=>!double.IsFinite(p.Center.Length+p.Radius) || p.Radius<0))
            return SurveyResult.InvalidGeometry;

        HashSet<Guid> ids=[Guid.Empty];
        List<Transfer> moves=[];
        List<(Transfer Move,double Radius,int Rock)> fixedParts=[];
        List<(Exclusion Bounds,int Rock)> reserved=[];
        bool AddPart(int id,Guid store,Guid grid,double radius)
        {
            Guid key=grid==default?store:grid;
            if(!ids.Add(key) || HomePose(id,grid) is not {} home || Locate(id,grid) is not {} orbit)return false;
            var move=new Transfer(key,toStock?orbit:home,toStock?home:orbit,
                grid==default?TransferReason.Rock:TransferReason.AttachedGrid);
            fixedParts.Add((move,radius,id));
            moves.Add(move);
            return true;
        }
        foreach(var pair in assemblies.OrderBy(p=>p.Key))
        {
            var a=pair.Value;
            if(!AddPart(pair.Key,a.VoxelStore,default,a.RockRadius))return SurveyResult.OwnershipConflict;
            foreach(var g in a.Grids)
                if(!AddPart(pair.Key,a.VoxelStore,g.Grid,g.Radius))return SurveyResult.OwnershipConflict;
        }
        // Reserve mandatory destinations first. Same-assembly overlaps are
        // intentional (e.g. a foundation sunk into mined terrain).
        bool Overlaps(Exclusion p,Exclusion q)=>(p.Center-q.Center).Length<p.Radius+q.Radius+config.Margin;
        bool Clear(Exclusion b,int own=-1)=>b.Center.Length>Planet.Radius+b.Radius+config.Margin &&
            !fixedSites.Any(q=>Overlaps(b,q)) &&
            !reserved.Any(q=>(own==-1 || q.Rock!=own) && Overlaps(b,q.Bounds));
        foreach(var part in fixedParts)
        {
            var b=new Exclusion(part.Move.To.Motion.Position,part.Radius);
            if(!Clear(b,part.Rock))return SurveyResult.PositionOccupied;
            reserved.Add((b,part.Rock));
        }
        var loose=new List<(TravelGroup Group,PartPose Goal,TransferReason? Reason)>();
        foreach(var group in groups.OrderBy(g=>g.Id))
        {
            if(!ids.Add(group.Id))return SurveyResult.OwnershipConflict;
            if(!group.Pose.Motion.IsFinite || !group.Pose.Orientation.Valid ||
                !double.IsFinite(group.Pose.AngularVelocity.Length+group.Radius) || !(group.Radius>0))
                return SurveyResult.InvalidGeometry;
            var pose=group.Pose;
            var goal=pose;
            var reason=(TransferReason?)null;
            if(group.Parent!=default)
            {
                var host=fixedParts.FirstOrDefault(p=>p.Move.Id==group.Parent);
                if(host.Move.Id==default)return SurveyResult.AssemblyMismatch;
                goal=InFrame(pose,host.Move.From,host.Move.To);
                var bounds=new Exclusion(goal.Motion.Position,group.Radius);
                if(!Clear(bounds,host.Rock))return SurveyResult.PositionOccupied;
                reserved.Add((bounds,host.Rock));
                moves.Add(new(group.Id,pose,goal,TransferReason.Aboard));
                continue;
            }
            if(group.CanFollow && group.Mobile)
            {
                double closest=double.PositiveInfinity;
                foreach(var part in fixedParts)
                {
                    double gap=(pose.Motion.Position-part.Move.From.Motion.Position).Length-part.Radius-group.Radius;
                    if(gap>config.Proximity || gap>=closest)continue;
                    var local=InFrame(pose,part.Move.From,new(default,Rotation.Identity,default));
                    if(local.Motion.Velocity.Length>config.MaxRelativeSpeed)continue;
                    goal=InFrame(pose,part.Move.From,part.Move.To);
                    closest=gap;
                    reason=TransferReason.Nearby;
                }
            }
            loose.Add((group,goal,reason));
        }
        // Park unaffected groups first. Move a conflict as a whole, never
        // separating crew from their ship. Use only verified clear destinations.
        var blocked=new List<(TravelGroup Group,PartPose Goal)>();
        foreach(var (group,goal,reason) in loose.OrderBy(x=>x.Group.Mobile).ThenBy(x=>x.Reason!=null))
        {
            var bounds=new Exclusion(goal.Motion.Position,group.Radius);
            // Ignore pre-existing overlaps unrelated to an asteroid return.
            // A ship that is staying put must not be relocated because a
            // conservative sphere touches another unrelated parked ship.
            bool conflict=reason!=null?!Clear(bounds):
                reserved.Any(q=>q.Rock!=0 && Overlaps(bounds,q.Bounds));
            if(conflict)
            {
                if(!group.Mobile)return SurveyResult.PositionOccupied;
                blocked.Add((group,goal));
                continue;
            }
            reserved.Add((bounds,reason.HasValue?-2:0));
            if(reason.HasValue)moves.Add(new(group.Id,group.Pose,goal,reason.Value));
        }
        foreach(var (group,goal) in blocked)
        {
            bool placed=false;
            double stride=Math.Max(5,group.Radius+config.Margin);
            for(int ring=0;ring<18 && !placed;ring++)
            {
                double distance=stride*(1<<ring);
                if(distance>50000)break;
                for(int i=0;i<48;i++)
                {
                    double z=1-(2*i+1)/48d,r=Math.Sqrt(1-z*z);
                    var (s,c)=Math.SinCos(i*2.399963229728653);
                    var point=goal.Motion.Position+new Vector3d(r*c,r*s,z)*distance;
                    var bounds=new Exclusion(point,group.Radius);
                    if(!Clear(bounds))continue;
                    reserved.Add((bounds,0));
                    moves.Add(new(group.Id,group.Pose,goal with{Motion=goal.Motion with{Position=point}},
                        TransferReason.Obstruction));
                    placed=true;
                    break;
                }
            }
            if(!placed)return SurveyResult.PositionOccupied;
        }
        if(toStock && moves.Any(m=>m.To.Motion.Velocity.Length>belt.StockLimit))return SurveyResult.SpeedLimited;
        plan=new(Key,Time,toStock,moves.ToArray());
        return SurveyResult.Ready;
    }
}
