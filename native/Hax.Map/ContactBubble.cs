using Hax.Orbits;

namespace Hax.Map;

// Membership is rebuilt from the visible contacts for each projection.
// The list keeps its original indices, including contacts outside the viewport.
public sealed class ContactBubble(MapPin anchor,Pixel point,int row)
{
    public MapPin Anchor { get; }=anchor;
    public Pixel Point { get; }=point;
    public int Row { get; }=row;
    readonly List<MapPin> members=[anchor];
    public IReadOnlyList<MapPin> Members=>members;
    public int Count=>members.Count;
    public Pixel Marker { get; private set; }=point;

    public static List<ContactBubble> Group(IEnumerable<MapPin> contacts,Func<Vector3d,ScreenPoint> project,
        double width,double height,long target,bool solo,IReadOnlySet<long>? expanded=null)
    {
        const double spacing=38;
        var buckets=new Dictionary<(int,int),List<ContactBubble>>();
        var result=new List<ContactBubble>();
        int row=0;
        foreach(var pin in contacts)
        {
            ++row;
            if(solo && pin.TrackId!=target)continue;
            var p=project(pin.Position).Point;
            if(p.X<0 || p.Y<0 || p.X>width || p.Y>height)continue;
            if((target!=0 && pin.TrackId==target) || expanded?.Contains(pin.TrackId)==true)
            {
                result.Add(new(pin,p,row));
                continue;
            }
            int x=(int)(p.X/spacing),y=(int)(p.Y/spacing);
            ContactBubble? match=null;
            double best=spacing;
            for(int i=x-1;i<=x+1;i++)
                for(int j=y-1;j<=y+1;j++)
                    if(buckets.TryGetValue((i,j),out var bucket))
                        foreach(var other in bucket)
                        {
                            double d=double.Hypot(other.Point.X-p.X,other.Point.Y-p.Y);
                            if(d<best){best=d;match=other;}
                        }
            if(match==null)
            {
                var bubble=new ContactBubble(pin,p,row);
                if(!buckets.TryGetValue((x,y),out var cell))buckets[(x,y)]=cell=[];
                cell.Add(bubble);
                result.Add(bubble);
            }
            else match.members.Add(pin);
        }
        return result;
    }

    // Keep measured positions for vectors, range and height. Only move the
    // clickable symbols when their hit areas would overlap in projection.
    public static void Separate(List<ContactBubble> groups,IReadOnlySet<long> expanded,
        double width,double height,IEnumerable<Pixel> reserved)
    {
        if(expanded.Count==0)return;
        const int pitch=28;
        var occupied=new HashSet<(int,int)>();
        void Block(Pixel p)
        {
            int x=(int)Math.Round(p.X/pitch),y=(int)Math.Round(p.Y/pitch);
            for(int i=x-1;i<=x+1;i++)
                for(int j=y-1;j<=y+1;j++)
                    if(double.Hypot(i*pitch-p.X,j*pitch-p.Y)<pitch)occupied.Add((i,j));
        }
        foreach(var p in reserved)Block(p);
        var singles=groups.Where(g=>g.Count==1 && expanded.Contains(g.Anchor.TrackId))
            .OrderBy(g=>g.Anchor.TrackId);
        foreach(var g in groups)
            if(g.Count==1 && !expanded.Contains(g.Anchor.TrackId))Block(g.Point);
        int cols=(int)((width-12)/pitch),rows=(int)((height-12)/pitch);
        if(cols<1 || rows<1)return;
        foreach(var g in singles)
        {
            int x=Math.Clamp((int)Math.Round(g.Point.X/pitch),1,cols);
            int y=Math.Clamp((int)Math.Round(g.Point.Y/pitch),1,rows);
            if(!occupied.Contains((x,y)) && g.Point.X>=12 && g.Point.Y>=12 &&
               g.Point.X<=width-12 && g.Point.Y<=height-12)
            {
                Block(g.Point);
                continue;
            }
            bool TryPlace(int i,int j)
            {
                if(i<1 || i>cols || j<1 || j>rows || !occupied.Add((i,j)))return false;
                g.Marker=new(i*pitch,j*pitch);
                return true;
            }
            bool placed=TryPlace(x,y);
            for(int r=1;!placed && r<=Math.Max(cols,rows);r++)
                for(int d=-r;!placed && d<r;d++)
                    placed=TryPlace(x+d,y-r) || TryPlace(x+r,y+d) || TryPlace(x-d,y+r) || TryPlace(x-r,y-d);
        }
    }
}
