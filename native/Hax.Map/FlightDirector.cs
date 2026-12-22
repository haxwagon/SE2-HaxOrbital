using Hax.Orbits;
using V=Hax.Orbits.Vector3d;

namespace Hax.Map;

public readonly record struct FlightDirection(string Name,string Code,V Axis);
public readonly record struct Bearing(double Yaw,double Pitch)
{
    public static Bearing FromLocal(V axis)=>new(
        double.Hypot(axis.X,axis.Z)<1e-8?0:Math.Atan2(axis.X,-axis.Z)*180/Math.PI,
        Math.Atan2(axis.Y,double.Hypot(axis.X,axis.Z))*180/Math.PI);
}

public enum FlightPage { None, Orbit, Nav, Path }

public sealed class FlightDirector
{
    public static FlightPage Page(string? text)
    {
        var tag=text.AsSpan().Trim();
        if(tag.Equals("[HaxOrbit]",StringComparison.OrdinalIgnoreCase))return FlightPage.Orbit;
        if(tag.Equals("[HaxOrbit:Nav]",StringComparison.OrdinalIgnoreCase))return FlightPage.Nav;
        if(tag.Equals("[HaxOrbit:Path]",StringComparison.OrdinalIgnoreCase))return FlightPage.Path;
        return FlightPage.None;
    }
    public readonly List<FlightDirection> Directions=[];
    public readonly string Mode,Pe,Ap,Speed,Altitude,Radial,Target,Gravity;
    public static string GravityReading(double acceleration)
    {
        if(!double.IsFinite(acceleration) || acceleration<0)return "--";
        double g=acceleration/9.80665;
        return g is >0 and <.001?$"{g*1e6:0.##} µg":$"{g:0.0000} g";
    }
    public readonly Pixel[] Plot=[];
    public readonly double Globe;
    public FlightDirector(OrbitState ship,Planet primary,SpatialTrack? coast,string mode,double? handoff=null,double? netGravity=null,double? referenceRadius=null)
    {
        var r=ship.Position.Normalized();
        var v=ship.Velocity;
        var n=V.Cross(r,v);
        void Pair(string positive,string negative,string first,string second,V axis)
        {
            Directions.Add(new(positive,first,axis));
            Directions.Add(new(negative,second,-axis));
        }
        if(v.Length>.01)Pair("Prograde","Retrograde","PRO","RET",v.Normalized());
        if(n.Length>.01)Pair("Normal","Antinormal","N+","N-",n.Normalized());
        Pair("Radial out","Radial in","R+","R-",r);
        Mode=mode;
        Speed=$"{v.Length:F1} m/s";
        Altitude=$"{(ship.Position.Length-(referenceRadius??primary.Radius))/1000:F2} km";
        Gravity=netGravity is {} acceleration?"   "+GravityReading(acceleration):"";
        Radial=$"{V.Dot(r,v):+0.0;-0.0;0.0} m/s";
        Target=primary.IsValid?$"{primary.CircularSpeed(ship.Position.Length):F1} m/s":"--";
        Pe=Ap="--";
        if(coast==null)return;
        var elements=coast.Planet.Analyze(coast.State);
        var contact=coast.Coast.LastOrDefault();
        string Event(double height,double? time)
        {
            if(time is not {} t)return $"{height/1000:F2} km";
            if(handoff is {} exit && t>=exit)return "beyond field";
            if(contact.Impact && t>=contact.Seconds)return "impact first";
            return $"{height/1000:F2} km  T-{(int)(t/60)}:{(int)(t%60):00}";
        }
        Pe=Event(elements.Periapsis-coast.Planet.Radius,elements.TimeToPeriapsis);
        Ap=elements.Apoapsis is {} ap?Event(ap-coast.Planet.Radius,elements.TimeToApoapsis):"escape";
        var tangent=n.Length>.01?V.Cross(n.Normalized(),r):V.Zero;
        double extent=Math.Max(primary.Radius,coast.Coast.Max(p=>p.State.Position.Length));
        Globe=primary.Radius/extent;
        int steps=Math.Min(40,coast.Coast.Count-1);
        if(steps<1)return;
        Plot=new Pixel[steps+1];
        for(int i=0;i<=steps;i++){
            var p=coast.Coast[i*(coast.Coast.Count-1)/steps].State.Position/extent;
            Plot[i]=new(V.Dot(p,tangent),-V.Dot(p,r));
        }
    }
    public string Summary=>$"{Mode}   Alt {Altitude}   {Speed}{Gravity}\nPe  {Pe}    Ap  {Ap}\nRadial {Radial}    Circular {Target}";
    public string Text(FlightPage page,Func<V,V> local)
    {
        if(page==FlightPage.Nav)
        {
            var lines=Directions.Select(d=>{
                var b=Bearing.FromLocal(local(d.Axis));
                return $"{d.Code}   {b.Yaw:+0;-0;0} / {b.Pitch:+0;-0;0}";
            });
            return "**Yaw / pitch (deg)**  \n"+string.Join("  \n",lines);
        }
        if(page==FlightPage.Path)return Plot.Length==0?"**No orbital path**":"**"+Mode+"**";
        return $"**{Mode}**  \nAlt {Altitude}   {Speed}{Gravity}  \nPe {Pe}  \nAp {Ap}  \nRadial {Radial}  \nCircular {Target}";
    }
}
