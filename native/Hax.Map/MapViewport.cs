using Hax.Orbits;

namespace Hax.Map;

// Engine snapshots have no reference to entities, session state, or UI controls.
public sealed record MapSurvey(double Radius, Vector3d Observer, MapPin[] Markers, Vector3d[] Coast, string Detail,
    Vector3d? ObserverVelocity=null)
{
    public Vector3d? Motion(MapPin pin,bool relative)=>relative?pin.Velocity-ObserverVelocity:pin.Velocity;
    public Vector3d? Arrow(MapPin pin,bool relative,double seconds)=>
        Motion(pin,relative) is {IsFinite:true,Length:>.01} v?pin.Position+v*seconds:null;
    public double? Closing(MapPin pin)
    {
        var range=pin.Position-Observer;
        return range.Length>.001 && Motion(pin,true) is {} v?-Vector3d.Dot(v,range.Normalized()):null;
    }
    public static bool IsNearby(MapPin pin)=>pin.Kind is PinKind.Base or PinKind.Ship or PinKind.Asteroid;
    public static MapPin[] Nearest(Vector3d observer,IEnumerable<MapPin> candidates,long selected=0)=>
        candidates.Where(IsNearby).Select(p=>(Pin:p,Range:(p.Position-observer).Length))
            .Where(x=>x.Range<=5000).OrderBy(x=>x.Range).GroupBy(x=>x.Pin.Kind)
            .SelectMany(g=>g.OrderByDescending(x=>selected!=0 && x.Pin.TrackId==selected).Take(12))
            .OrderBy(x=>x.Range).Select(x=>x.Pin).ToArray();
    public double CloseExtent(Func<MapPin,bool>? visible=null)
    {
        // Frame the nearest of each kind, leaving distant traffic in the list.
        var ranges=Markers.Where(p=>IsNearby(p) && (visible?.Invoke(p)??true)).GroupBy(p=>p.Kind)
            .Select(g=>g.Min(p=>(p.Position-Observer).Length));
        return Math.Max(75,ranges.DefaultIfEmpty(250).Max()*1.15);
    }
    public double Extent(bool system,Func<MapPin,bool>? visible=null,bool coast=true)
    {
        double extent = Math.Max(1,Math.Max(Radius * 1.5, Observer.Length));
        if(coast)foreach (var p in Coast) extent = Math.Max(extent, p.Length);
        foreach (var pin in Markers)
            if ((visible?.Invoke(pin)??true) && (system || pin.Kind is not (PinKind.Waypoint or PinKind.Beacon)))
                extent = Math.Max(extent, pin.Position.Length);
        return extent;
    }
}

public sealed class MapViewport
{
    public OrbitCamera Camera { get; private set; } = new(.35, .72);
    public Pixel Offset { get; private set; }
    public double Zoom { get; private set; } = 1;
    public bool Follow { get; private set; }
    public long Target {get;private set;}
    public MapPin? Selected(MapSurvey frame)
    {
        if(Target!=0)foreach(var p in frame.Markers)if(p.TrackId==Target)return p;
        return null;
    }
    public void Focus(long id){
        CloseUp();
        Target=id;
    }
    public bool Nearby { get; private set; }
    bool autoFrame;
    double? nearbyExtent;
    public void CloseUp(bool all=false)
    {
        Fit(false);
        Nearby=true;
        autoFrame=!all;
        nearbyExtent=all?5000:null;
        Center(true);
    }
    public bool SystemWide { get; private set; }
    public void Turn(double dx, double dy) => Camera = Camera.Turn(dx * .008, dy * .008);
    public void Pan(double dx, double dy)
    {
        autoFrame=false;
        Offset = new(Offset.X + dx, Offset.Y + dy);
    }
    public void Magnify(double steps, Pixel pivot = default)
    {
        autoFrame=false;
        var next = Math.Clamp(Zoom * Math.Pow(1.2, steps), .16, 512);
        var ratio = next / Zoom;
        Offset = new(pivot.X + (Offset.X - pivot.X) * ratio, pivot.Y + (Offset.Y - pivot.Y) * ratio);
        Zoom = next;
    }
    public void Center(bool follow)
    {
        Target=0;
        Follow = follow;
        Offset = default;
    }
    public void Fit(bool system)
    {
        Nearby=false;
        SystemWide = system;
        Center(false);
        Zoom = 1;
    }
    public void Reset()
    {
        Fit(false);
        Camera = new(.35, .72);
    }
    public Func<Vector3d,ScreenPoint> Project(MapSurvey frame, double width, double height, out double pixelsPerMetre,
        Func<MapPin,bool>? visible=null,bool coast=true)
    {
        var selected=Selected(frame);
        if(Nearby && autoFrame){
            var requested=selected is {} pin?Math.Max(25,(pin.Position-frame.Observer).Length*1.1):frame.CloseExtent(visible);
            if(!nearbyExtent.HasValue || requested>nearbyExtent*1.1 || requested<nearbyExtent*.7)
                nearbyExtent=requested;
        }
        double extent=Nearby?(nearbyExtent??=frame.CloseExtent(visible)):frame.Extent(SystemWide,visible,coast);
        pixelsPerMetre = .405 * Math.Min(width, height) * Zoom / extent;
        return Camera.Projector(selected?.Position??(Follow ? frame.Observer : default),
            new(width / 2 + Offset.X, height / 2 + Offset.Y), pixelsPerMetre, Math.Max(1,frame.Radius));
    }
}
