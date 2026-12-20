using Hax.Orbits;

namespace Hax.Map;

public enum HoloInk { Base, Grid, Globe, Orbit, Ship, Rock, Alert, Beacon, Transfer }
public readonly record struct Beam(Vector3d A, Vector3d B, HoloInk Ink);
public readonly record struct Caption(Vector3d Position, string Text, HoloInk Ink);
public sealed record Hologram(IReadOnlyList<Beam> Beams, IReadOnlyList<Caption> Captions,
    double MetresPerMetre);

// Coordinates in metres relative to the top of the projector. Y is up.
// Input axes remain inertial. No camera transform or game-space origin enters here.
public static class SystemProjector
{
    public static Hologram Build(double radius, IReadOnlyList<MapPin> markers,
        SpatialTrack? track=null, IReadOnlyList<Vector3d>? transfer=null, double width=1.8)
    {
        if(!(width is >= .5 and <= 6 && radius>0 && double.IsFinite(radius)))
            throw new ArgumentOutOfRangeException(nameof(radius));
        if(markers.Count>128 || track?.Coast.Count>2048 || transfer?.Count>2048)
            throw new ArgumentException("Projector input too large.");
        double range=radius*1.6;
        void Include(Vector3d point)
        {
            if(!double.IsFinite(point.Length)) throw new ArgumentException("Invalid projector coordinate.");
            range=Math.Max(range,point.Length);
        }
        foreach(var p in markers) Include(p.Position);
        if(track!=null)
        {
            foreach(var p in track.Pins) Include(p.Position);
            foreach(var p in track.Coast) Include(p.State.Position);
        }
        if(transfer!=null)foreach(var p in transfer)Include(p);
        var scale=width*.45/range;
        var center=new Vector3d(0,.14+width*.5,0);
        Vector3d At(Vector3d p) => center+new Vector3d(p.X,p.Z,-p.Y)*scale;
        List<Beam> lines=[];
        List<Caption> labels=[];
        void Line(Vector3d a,Vector3d b,HoloInk ink)
        {
            if((a-b).Length>1e-7)lines.Add(new(a,b,ink));
        }
        var x=new Vector3d(1,0,0);
        var y=new Vector3d(0,1,0);
        var z=new Vector3d(0,0,1);
        void Ring(Vector3d origin,Vector3d a,Vector3d b,HoloInk ink,int count=48)
        {
            var last=origin+a;
            for(int i=1;i<=count;i++)
            {
                var (s,c)=Math.SinCos(Math.Tau*i/count);
                var point=origin+c*a+s*b;
                Line(last,point,ink);
                last=point;
            }
        }
        double emitter=Math.Min(width*.21,.36);
        Ring(y*.015,x*emitter,z*emitter,HoloInk.Base);
        Ring(y*.017,x*emitter*.84,z*emitter*.84,HoloInk.Base);
        for(int i=0;i<8;i++)
        {
            var (s,c)=Math.SinCos(i*Math.Tau/8);
            var d=c*x+s*z;
            Line(.02*y+d*emitter,.02*y+d*emitter*.68,HoloInk.Base);
            Line(.02*y+d*emitter*.84,center+d*width*.11,HoloInk.Grid);
        }
        for(int i=1;i<=3;i++)Ring(center,x*(width*.15*i),z*(width*.15*i),HoloInk.Grid,72);
        var globe=Math.Max(width*.014,radius*scale);
        for(int i=0;i<6;i++)
        {
            var (s,c)=Math.SinCos(Math.PI*i/6);
            Ring(center,(c*x+s*z)*globe,y*globe,HoloInk.Globe,32);
        }
        for(int i=-2;i<=2;i++)
        {
            var (s,c)=Math.SinCos(Math.PI*i/6);
            Ring(center+y*(s*globe),x*(c*globe),z*(c*globe),HoloInk.Globe,32);
        }
        void Dot(MapPin pin)
        {
            var p=At(pin.Position);
            var ink=pin.Kind switch {
                PinKind.Contact=>HoloInk.Alert,
                PinKind.Beacon or PinKind.Base=>HoloInk.Beacon,
                PinKind.Asteroid=>HoloInk.Rock,
                PinKind.Target or PinKind.Ship=>HoloInk.Ship,
                PinKind.ShipPass or PinKind.RockPass=>HoloInk.Transfer,
                _=>HoloInk.Orbit
            };
            double d=width*(pin.Kind==PinKind.Target?.016:.009);
            var previous=p+d*x;
            foreach(var dir in new[]{z,-x,-z,x})
            {
                var next=p+d*dir;
                Line(previous,next,ink);
                Line(previous,p+y*d*1.4,ink);
                Line(previous,p-y*d*1.4,ink);
                previous=next;
            }
            Line(p,p with {Y=center.Y},HoloInk.Grid);
            if(labels.Count<24 && !string.IsNullOrWhiteSpace(pin.Label))
                labels.Add(new(p+y*(2*d),pin.Label[..Math.Min(36,pin.Label.Length)],ink));
        }
        if(track!=null)
        {
            for(int i=1;i<track.Coast.Count;i++)
                Line(At(track.Coast[i-1].State.Position),At(track.Coast[i].State.Position),HoloInk.Orbit);
            foreach(var pin in track.Pins)Dot(pin);
        }
        if(transfer!=null)
            for(int i=1;i<transfer.Count;i++)Line(At(transfer[i-1]),At(transfer[i]),HoloInk.Transfer);
        foreach(var pin in markers)Dot(pin);
        return new(lines.AsReadOnly(),labels.AsReadOnly(),1/scale);
    }
}
