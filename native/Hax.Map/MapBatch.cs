namespace Hax.Map;

// SE2 4.1.1 can start a vector batch on the last free texture row.
// Count source curves, including separate fill and stroke passes. Keep each
// group well below one 4096-texel row even after stroke expansion.
public struct MapBatch
{
    public const int Limit=64;
    public const int Line=1, Rectangle=4, Ellipse=8;
    public int Used { get; private set; }

    public bool BeginShape(int curves)
    {
        if(curves is <1 or >Limit)throw new ArgumentOutOfRangeException(nameof(curves));
        bool split=Used+curves>Limit;
        Used=split?curves:Used+curves;
        return split;
    }
}
