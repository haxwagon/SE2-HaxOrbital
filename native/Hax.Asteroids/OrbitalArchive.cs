using System.Text.Json;
using System.Text.Json.Serialization;
using Hax.Orbits;

namespace Hax.Asteroids;

/// <summary>Data for one specific snapshot. The caller owns both streams and the save transaction.</summary>
public sealed record PendingCheckpoint(OrbitKey Key,TransitionPlan Layout,byte[] OrbitalData,Guid[] RemovedStores);

public static class OrbitalArchive
{
    public const string FileName = "Hax.Orbital.json";
    private const int Limit = 4*1024*1024;
    private static readonly JsonSerializerOptions Json = new()
    {
        IgnoreReadOnlyProperties = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 12
    };

    // The primary is a stable identity supplied by the adapter. Never derive a
    // world ID from a display name, temporary directory or latest backup.
    public static OrbitalWorld Load(Planet planet, Guid primary, Stream? record,
        bool confirmedFirstUse = false, OrbitKey? expected = null, Guid? worldId = null)
    {
        OrbitalWorld Refuse(string issue) => new(default,planet,null,issue);
        if (!planet.IsValid || primary == Guid.Empty || worldId == Guid.Empty)
            return Refuse("Unknown primary or invalid gravity model.");
        if (record == null)
        {
            if (!confirmedFirstUse || expected.HasValue)
                return Refuse("Orbital history is unknown or the expected snapshot data is missing.");
            return new(new(worldId ?? Guid.NewGuid(),Guid.NewGuid(),primary),planet,null,null);
        }
        if (confirmedFirstUse || !record.CanRead || (record.CanSeek && record.Position != 0))
            return Refuse("Inconsistent orbital record or stream.");
        try
        {
            // Bound allocation even for non-seekable container streams.
            using var data = new MemoryStream();
            var buffer = new byte[8192];
            int n;
            while (data.Length<=Limit && (n=record.Read(buffer))>0) data.Write(buffer,0,n);
            int length = (int)data.Length;
            if (length == 0 || length > Limit) return Refuse("Invalid orbital record length.");
            var saved = JsonSerializer.Deserialize<OrbitRecord>(data.GetBuffer().AsSpan(0,length),Json);
            if (saved == null || saved.Key.Primary != primary ||
                (worldId.HasValue && saved.Key.World != worldId) || (expected.HasValue && saved.Key != expected))
                return Refuse("Record belongs to a different checkpoint or primary.");
            return new(saved.Key,planet,saved,null);
        }
        catch (JsonException) { return Refuse("Malformed orbital record."); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refuse("Could not read orbital record.");
        }
    }

    // Return both halves of a pending checkpoint, never a partial stream.
    // The caller serializes the native stores and grids at Layout.To in a
    // detached snapshot. Publish both under the same key or discard both.
    public static SurveyResult Prepare(OrbitalWorld world, Survey census, TravelGroup[] groups,
        out PendingCheckpoint? pending, TransferSettings? settings=null)
    {
        pending=null;
        var status=world.CheckpointLayout(census,groups,out var layout,settings);
        if(status!=SurveyResult.Ready)return status;
        using var data=new MemoryStream();
        var key=Save(world,data);
        pending=new(key,layout! with{Snapshot=key},data.ToArray(),world.DestroyedStores.ToArray());
        return SurveyResult.Ready;
    }

    // Only call for a fresh destination in a pending save. On failure the caller
    // must abort that save transaction. No writes are needed for observing worlds.
    public static OrbitKey Save(OrbitalWorld world, Stream destination)
    {
        var saved = world.Capture(Guid.NewGuid());
        if (!destination.CanWrite || (destination.CanSeek && (destination.Position != 0 || destination.Length != 0)))
            throw new InvalidOperationException("Expected an empty snapshot stream.");
        var bytes=JsonSerializer.SerializeToUtf8Bytes(saved,Json);
        if (bytes.Length > Limit) throw new InvalidDataException("Orbital record exceeds size limit.");
        destination.Write(bytes);
        return saved.Key;
    }
}
