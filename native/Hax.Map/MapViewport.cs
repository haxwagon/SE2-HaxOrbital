using Hax.Orbits;

namespace Hax.Map;

// Engine snapshots have no reference to entities, session state, or UI controls.
public sealed record TargetArc(long TrackId,Vector3d[] Points);
public sealed record MapSurvey(double Radius, Vector3d Observer, MapPin[] Markers, Vector3d[] Coast, string Detail,
    Vector3d? ObserverVelocity=null,string Primary="Primary",TargetArc? TargetOrbit=null,ShipAxes? Cockpit=null,MapPin? PrimaryPin=null)
{
    // The observer always uses world velocity, even when contact arrows
    // subtract it. Preserve direction at system scale and when nearly end-on.
    public ScreenPoint? ObserverArrow(OrbitCamera camera,double scale,double seconds,double size=1)
        =>VelocityArrow(ObserverVelocity,camera,scale,seconds,size);
    public static ScreenPoint? VelocityArrow(Vector3d? velocity,OrbitCamera camera,double scale,double seconds,double size=1)
    {
        if(velocity is not {IsFinite:true,Length:>.01} v)return null;
        var motion=camera.Projector(default,default,1,1)(v);
        var (x,y)=motion.Point;
        double length=double.Hypot(x,y);
        if(length<.001*v.Length)return motion with{Point=default};
        // Bound the 3D length before projection. The side-on length stays
        // legible and the visible shaft shrinks as it turns into the view.
        double factor=Math.Clamp(v.Length*scale*seconds,44,145)*size/v.Length;
        return motion with{Point=new(x*factor,y*factor)};
    }
    public Vector3d? Motion(MapPin pin,bool relative)=>relative?pin.Velocity-ObserverVelocity:pin.Velocity;
    public Vector3d? Arrow(MapPin pin,bool relative,double seconds)=>
        Motion(pin,relative) is {IsFinite:true,Length:>.01} v?pin.Position+v*seconds:null;
    public double? Closing(MapPin pin)
    {
        var range=pin.Position-Observer;
        return range.Length>.001 && Motion(pin,true) is {} v?-Vector3d.Dot(v,range.Normalized()):null;
    }
    public static bool IsNearby(MapPin pin)=>pin.Kind is PinKind.Base or PinKind.Ship or PinKind.Asteroid
        or PinKind.Character or PinKind.Cargo or PinKind.Signal;
    public static bool Received(double distance,double range,bool hidden)=>
        !hidden && double.IsFinite(range) && distance>=0 && distance<range;
    public static bool Detected(double distance,double diameter,double focalPixels,bool nearby)=>
        double.IsFinite(distance) && distance>=0 &&
        ((nearby && distance<=5000) || (diameter>0 && focalPixels>0 && diameter*focalPixels>=distance));
    public static bool Occluded(Vector3d observer,Vector3d target,Vector3d center,double radius)
    {
        var ray=target-observer;
        double length=ray.Length;
        if(length<.01 || !(radius>0))return false;
        var direction=ray/length;
        double along=Vector3d.Dot(center-observer,direction);
        if(along<=0 || along>=length)return false;
        // Avoid treating surface observers in valleys as buried.
        radius=Math.Min(radius,Math.Min((center-observer).Length,(center-target).Length));
        return (observer+direction*along-center).Length<radius-1;
    }
    public static MapPin[] Contacts(Vector3d observer,IEnumerable<MapPin> candidates)=>
        candidates.Where(p=>IsNearby(p) && p.Position.IsFinite).OrderBy(p=>(p.Position-observer).Length).ToArray();
    public double CloseExtent(Func<MapPin,bool>? visible=null)
    {
        // Frame the nearest of each kind, leaving distant traffic in the list.
        var ranges=Markers.Where(p=>IsNearby(p) && (p.Position-Observer).Length<=5000 && (visible?.Invoke(p)??true)).GroupBy(p=>p.Kind)
            .Select(g=>g.Min(p=>(p.Position-Observer).Length));
        return Math.Max(75,ranges.DefaultIfEmpty(250).Max()*1.15);
    }
    public double Extent(bool system,Func<MapPin,bool>? visible=null,bool coast=true)
    {
        double extent = Math.Max(1,Math.Max(Radius * 1.5, Observer.Length));
        if(coast)foreach (var p in Coast) extent = Math.Max(extent, p.Length);
        foreach (var pin in Markers)
            if ((visible?.Invoke(pin)??true) && (system || pin.Kind is not (PinKind.Waypoint or PinKind.Beacon or PinKind.Signal)))
                extent = Math.Max(extent, pin.Position.Length+pin.BodyRadius);
        return extent;
    }
}

public sealed class MapViewport
{
    public static Pixel PlanetEdge(Pixel point,double width,double height)
    {
        double x=point.X-width/2,y=point.Y-height/2;
        double ratio=Math.Max(1,Math.Max(Math.Abs(x)/Math.Max(1,width/2-22),Math.Abs(y)/Math.Max(1,height/2-22)));
        return new(width/2+x/ratio,height/2+y/ratio);
    }
    OrbitCamera freeCamera=new(.35,.72);
    OrbitCamera? lockedCamera;
    public OrbitCamera Camera=>lockedCamera??freeCamera;
    public bool VelocityLock {get;private set;}
    public void LockVelocity(bool enabled)
    {
        VelocityLock=enabled;
        if(enabled)
        {
            Follow=true;
            members.Clear();
            Offset=default;
        }
        else lockedCamera=null;
    }
    public Pixel Offset { get; private set; }
    public double Zoom { get; private set; } = 1;
    public bool Follow { get; private set; }
    public long Target {get;private set;}
    public MapPin? Selected(MapSurvey frame)
    {
        if(Target!=0 && frame.PrimaryPin is {} primary && primary.TrackId==Target)return primary;
        if(Target!=0)foreach(var p in frame.Markers)if(p.TrackId==Target)return p;
        return null;
    }
    public void FocusMe()
    {
        Center(true);
        // Recenter at the current zoom, even from a panned orbit/system view.
        autoFrame=false;
    }
    public void Focus(long id){
        CloseUp();
        Target=id;
    }
    bool closePreset,systemPreset;
    double extent=1, orbitExtent=1, systemExtent=1;
    public bool Nearby => closePreset && (nearbyExtent??0)/Zoom<=6000;
    public bool ShowContacts => Nearby || (Follow && Target!=0) || Expanded.Count>0;
    bool autoFrame;
    double? nearbyExtent;
    static readonly HashSet<long> none=[];
    readonly HashSet<long> members=[];
    public IReadOnlySet<long> Expanded=>Zoom>=.5?members:none;
    public void Expand(ContactBubble group)
    {
        if(group.Count<2)return;
        var center=group.Members.Aggregate(Vector3d.Zero,(sum,p)=>sum+p.Position)/group.Count;
        var project=Camera.Projector(center,default,1,1);
        double radius=group.Members.Max(pin=>{
            var p=project(pin.Position).Point;
            return double.Hypot(p.X,p.Y);
        });
        CloseUp();
        autoFrame=false;
        nearbyExtent=Math.Max(5,radius*1.15);
        foreach(var pin in group.Members)members.Add(pin.TrackId);
    }
    public void CloseUp(bool all=false)
    {
        Fit(false);
        closePreset=true;
        autoFrame=!all;
        nearbyExtent=all?5000:null;
        Center(true);
    }
    public bool SystemWide => systemPreset || (!Nearby && extent/Zoom>orbitExtent);
    public void Turn(double dx, double dy)
    {
        if(VelocityLock)
        {
            freeCamera=Camera;
            LockVelocity(false);
        }
        freeCamera=freeCamera.Turn(dx*.008,dy*.008);
    }
    public void Pan(double dx, double dy)
    {
        autoFrame=false;
        Offset = new(Offset.X + dx, Offset.Y + dy);
    }
    public void Magnify(double steps, Pixel pivot = default)
    {
        autoFrame=false;
        // Accelerate between local and planetary distances. Allow the full
        // system even when the pivot is on the far side from the primary.
        var floor=Math.Min(.16,extent/(2.5*systemExtent));
        double ticks=Math.Log(Zoom*2,Zoom<.5?1.6:1.2)+steps;
        var next = Math.Clamp(.5*Math.Pow(ticks<0?1.6:1.2,ticks), floor, 512);
        var ratio = next / Zoom;
        Offset = new(pivot.X + (Offset.X - pivot.X) * ratio, pivot.Y + (Offset.Y - pivot.Y) * ratio);
        Zoom = next;
    }
    public void Center(bool follow)
    {
        Target=0;
        members.Clear();
        Follow = follow;
        Offset = default;
    }
    public void Fit(bool system,bool retainTarget=false)
    {
        long keep=retainTarget?Target:0;
        closePreset=false;
        systemPreset = system;
        Center(false);
        Target=keep;
        Zoom = 1;
    }
    public void Reset()
    {
        Fit(false);
        LockVelocity(false);
        freeCamera = new(.35, .72);
    }
    public Func<Vector3d,ScreenPoint> Project(MapSurvey frame, double width, double height, out double pixelsPerMetre,
        Func<MapPin,bool>? visible=null,bool coast=true,bool targetOrbit=false)
    {
        var selected=Selected(frame);
        // Use the viewer's roll reference even when following a banked target.
        var axes=frame.Cockpit??selected?.Axes??ShipAxes.World;
        var velocity=Target==0?frame.ObserverVelocity:selected?.Velocity;
        if(Target!=0 && velocity is not {IsFinite:true,Length:>.01})velocity=selected?.Axes?.Forward;
        lockedCamera=VelocityLock && (Target==0 || selected!=null)
            ?OrbitCamera.AlongVelocity(axes,velocity):null;
        if(closePreset && autoFrame){
            var requested=selected is {} pin?Math.Max(25,(pin.Position-frame.Observer).Length*1.1):frame.CloseExtent(visible);
            if(!nearbyExtent.HasValue || requested>nearbyExtent*1.1 || requested<nearbyExtent*.7)
                nearbyExtent=requested;
        }
        orbitExtent=frame.Extent(false,visible,coast);
        systemExtent=frame.Extent(true,visible,coast);
        if(targetOrbit && frame.TargetOrbit is {} arc && arc.TrackId==selected?.TrackId)
        {
            foreach(var p in arc.Points)orbitExtent=Math.Max(orbitExtent,p.Length);
            systemExtent=Math.Max(systemExtent,orbitExtent);
        }
        extent=closePreset?(nearbyExtent??=frame.CloseExtent(visible)):systemPreset?systemExtent:orbitExtent;
        pixelsPerMetre = .405 * Math.Min(width, height) * Zoom / extent;
        var focus=Follow ? selected?.Position??frame.Observer : default;
        if(members.Count>0)
        {
            Vector3d sum=default;
            int count=0;
            foreach(var pin in frame.Markers)
                if(members.Contains(pin.TrackId) && (visible?.Invoke(pin)??true))
                {sum+=pin.Position;count++;}
            if(count>0)focus=sum/count;
            else members.Clear();
        }
        return Camera.Projector(focus,
            new(width / 2 + Offset.X, height / 2 + Offset.Y), pixelsPerMetre, Math.Max(1,frame.Radius));
    }
}
