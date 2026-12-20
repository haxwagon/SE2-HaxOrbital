using Hax.Orbits;

namespace Hax.Asteroids;

// Conservative simultaneous force limits along fixed planet-relative axes.
// An adapter must account for attitude, carried mass, power and propellant.
public readonly record struct Propulsion(double Kilograms, Vector3d PositiveNewtons,
    Vector3d NegativeNewtons, double DeltaV, double SpeedCap)
{
    public bool Valid => Kilograms > 0 && DeltaV >= 0 && SpeedCap > 0 &&
        double.IsFinite(Kilograms+DeltaV+SpeedCap) && ValidForce(PositiveNewtons) && ValidForce(NegativeNewtons);
    private static bool ValidForce(Vector3d f) => f.IsFinite && f.X>=0 && f.Y>=0 && f.Z>=0;

    public double Utilization(Vector3d acceleration)
    {
        var f = acceleration*Kilograms;
        static double Axis(double force, double plus, double minus) =>
            force==0 ? 0 : force>0 ? force/plus : -force/minus;
        return Math.Max(Axis(f.X,PositiveNewtons.X,NegativeNewtons.X),
            Math.Max(Axis(f.Y,PositiveNewtons.Y,NegativeNewtons.Y),Axis(f.Z,PositiveNewtons.Z,NegativeNewtons.Z)));
    }
}

public readonly record struct ManeuverPoint(double Seconds, OrbitState Ship, OrbitState Target,
    Vector3d Acceleration, double Spent);
public enum InterceptStatus { Ready, Executing, Arrived, Aborted, Invalid, Obstructed,
    ThrustLimited, FuelLimited, SpeedLimited, SignalLost, Stale, Unverified }

/// <summary>Finite thrust through arrival, including braking. A plan has no control authority.</summary>
public sealed class InterceptPlan
{
    public const double Reserve = .10;
    public const int Frequency = 60;
    public RockIdentity Rock { get; }
    public double TargetRadius { get; }
    public double DeltaV => Path[^1].Spent;
    public double PeakFraction { get; }
    public IReadOnlyList<ManeuverPoint> Path { get; }
    public Propulsion Limits { get; }
    public InterceptStatus Status { get; }

    private InterceptPlan(RockIdentity rock, double targetRadius, Propulsion limits, ManeuverPoint[] path,
        double peak, InterceptStatus status)
    {
        Rock=rock; TargetRadius=targetRadius; Limits=limits; Path=Array.AsReadOnly(path); PeakFraction=peak; Status=status;
    }

    // Pick the least expensive feasible route within the supplied time windows.
    // A failed evaluation can still explain a shortfall to the instrument panel.
    public static InterceptPlan? Recommend(Planet planet, RockIdentity rock, RockTrack target,
        OrbitState ship, double radius, Propulsion limits, IEnumerable<int> windows)
    {
        InterceptPlan? best=null;
        foreach(var seconds in windows)
        {
            var option=Evaluate(planet,rock,target,ship,radius,limits,seconds);
            if(option==null) continue;
            if(best==null || (option.Status==InterceptStatus.Ready && best.Status!=InterceptStatus.Ready) ||
                (option.Status==best.Status && option.DeltaV<best.DeltaV)) best=option;
        }
        return best;
    }

    // A cubic blend of two gravitational coasts reaches the offset with
    // zero relative velocity. Differentiate twice and remove natural gravity.
    public static InterceptPlan? Evaluate(Planet planet, RockIdentity rock, RockTrack target,
        OrbitState ship, double radius, Propulsion limits, int seconds, double clearance=250)
    {
        if (!limits.Valid || !planet.IsValid || rock.Population==Guid.Empty || rock.Id<=0 ||
            target.Id!=rock.Id || seconds is < 1 or > 180 || !(clearance>0 && target.Radius>0 && radius>=0 &&
            double.IsFinite(clearance+target.Radius+radius))) return null;
        try
        {
            if (planet.FirstContact(target.State,target.Radius)?.Seconds<=seconds ||
                planet.FirstContact(ship,radius)?.Seconds<=seconds) return null;
            var extent=target.Radius+radius;
            var offset=planet.Propagate(target.State,seconds).Position.Normalized()*(extent+clearance);
            var path=new ManeuverPoint[seconds*Frequency+1];
            double peak=0, spent=0, speed=0;
            for(int i=0;i<path.Length;i++)
            {
                double t=(double)i/Frequency, u=t/seconds;
                var a=planet.Propagate(ship,t);
                var b=planet.Propagate(target.State,t);
                double s=u*u*(3-2*u), ds=6*u*(1-u)/seconds, dds=(6-12*u)/(seconds*seconds);
                var dp=b.Position+offset-a.Position;
                var dv=b.Velocity-a.Velocity;
                var p=a.Position+s*dp;
                var v=a.Velocity+s*dv+ds*dp;
                var command=(1-s)*planet.Gravity(a.Position)+s*planet.Gravity(b.Position)
                    +2*ds*dv+dds*dp-planet.Gravity(p);
                if(!command.IsFinite || !v.IsFinite) return null;
                if(i>0)
                {
                    var previous=path[i-1];
                    if(Sweep.Sphere(previous.Ship.Position,p,planet.Radius+radius+100).HasValue ||
                        Sweep.Sphere(previous.Ship.Position-previous.Target.Position,p-b.Position,extent+30).HasValue)
                        return null;
                    spent+=(previous.Acceleration.Length+command.Length)*.5/Frequency;
                }
                speed=Math.Max(speed,v.Length);
                peak=Math.Max(peak,limits.Utilization(command));
                path[i]=new(t,new(p,v),b,command,spent);
            }
            var status=speed>limits.SpeedCap ? InterceptStatus.SpeedLimited :
                peak>1-Reserve ? InterceptStatus.ThrustLimited :
                spent>limits.DeltaV*(1-Reserve) ? InterceptStatus.FuelLimited : InterceptStatus.Ready;
            return new(rock,target.Radius,limits,path,peak,status);
        }
        catch(ArgumentException) { return null; }
    }
}

public readonly record struct InterceptSample(long Tick, ShipLifetime Ship, OrbitState Motion,
    RockIdentity Rock, RockTrack Track, Propulsion Limits, bool ControlVerified, bool CorridorClear);

// Transient, one acceleration request per fixed tick. The adapter remains
// responsible for actual thrust allocation and gravity integration.
public sealed class AutoIntercept
{
    public InterceptStatus Status { get; private set; } = InterceptStatus.Aborted;
    private InterceptPlan? plan;
    private ShipLifetime? ship;
    private long next;

    private void Stop(InterceptStatus reason)
    {
        plan=null; ship=null; Status=reason;
    }
    public void Abort() => Stop(InterceptStatus.Aborted);

    private bool Check(InterceptSample live, int index)
    {
        var p=plan!;
        var point=p.Path[index];
        bool Follows(OrbitState current, OrbitState expected) =>
            (current.Position-expected.Position).Length<=.5 && (current.Velocity-expected.Velocity).Length<=.05;
        if(!live.ControlVerified || live.Ship==null || live.Ship!=ship || live.Tick<0)
            Stop(InterceptStatus.Unverified);
        else if(!live.CorridorClear) Stop(InterceptStatus.Obstructed);
        else if(!live.Track.Live || live.Track.Age!=0 || live.Rock!=p.Rock || live.Track.Id!=p.Rock.Id)
            Stop(InterceptStatus.SignalLost);
        else if(live.Track.Radius!=p.TargetRadius || !Follows(live.Motion,point.Ship) || !Follows(live.Track.State,point.Target))
            Stop(InterceptStatus.Stale);
        else if(!live.Limits.Valid || live.Limits with {DeltaV=p.Limits.DeltaV}!=p.Limits)
            Stop(InterceptStatus.Unverified);
        else if(live.Limits.DeltaV+1e-6 < p.DeltaV-point.Spent+p.Limits.DeltaV*InterceptPlan.Reserve)
            Stop(InterceptStatus.FuelLimited);
        return plan!=null;
    }

    public bool Execute(InterceptPlan selected, InterceptSample live)
    {
        Abort();
        if(selected.Status!=InterceptStatus.Ready){ Status=selected.Status; return false; }
        plan=selected; ship=live.Ship;
        if(!Check(live,0))return false;
        index=0;
        next=live.Tick;
        Status=InterceptStatus.Executing;
        return true;
    }

    private int index;
    public Vector3d Take(InterceptSample live)
    {
        if(plan==null)return default;
        if(live.Tick!=next){Stop(InterceptStatus.Stale);return default;}
        if(!Check(live,index))return default;
        if(index==plan.Path.Count-1){Stop(InterceptStatus.Arrived);return default;}
        next++;
        var command=(plan.Path[index].Acceleration+plan.Path[index+1].Acceleration)*.5;
        index++;
        return command;
    }
}
