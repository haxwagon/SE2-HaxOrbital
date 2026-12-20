using System.Reflection;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Library;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Client.GameSystems.GPS;
using Keen.VRage.Core.Render;
using Keen.VRage.DCS.Scenes;
using SE2Core;

namespace HaxOrbital.Game;

// This adapter only reads the client scene. Server motion and transfers must
// pass the fixed-step and identity probes before commands can be admitted.
[FeatureDeclarations]
internal static class Hooks
{
    static Feature display=null!;
    static Feature map=null!;
    static FieldInfo? shared;
    static FieldInfo? camera,draw;
    static Instruments? current;
    static readonly object gate=new();
    static bool fired;

    public static void Declare()
    {
        display=Feature.Define("HaxOrbital instruments",f=>{
            var type=typeof(GPSMarkerRenderSessionComponent);
            camera=f.NeedField(type,"_cameraComponent");
            draw=f.NeedField(type,"_debugDraw");
            f.Postfix(typeof(GPSMarkerRenderSessionComponent),"DrawHUDMarkers",typeof(Hooks),nameof(Render));
        });
        map=Feature.Define("HaxOrbital navigation screen",f=>{
            shared=f.NeedField(typeof(SessionInGameUISessionComponent),"_sharedUI");
            f.Postfix(typeof(Scene),"Tick",typeof(Hooks),nameof(MapTick),args:[typeof(bool)]);
        }, display);

    }

    internal static void Ui(Action action)=>map.Run(action);

    private static void MapTick(Scene __instance)
    {
        lock(gate)UpdateMap(__instance);
    }
    static void UpdateMap(Scene __instance)
    {
        var target=current;
        if(target==null || target.Session.Scene!=__instance || target.Session.IsUnloading ||
            !__instance.IsCurrentThreadDCS())return;
        target.MapUpdate(shared);
    }

    public static void Tick()
    {
        lock(gate)Cleanup();
    }
    static void Cleanup()
    {
        if(current!=null && (display==null || !display.On || current.Session!=Sessions.Client || Sessions.Server==null))
        {
            var old=current;
            current=null;
            try { old.Dispose(); }
            catch(Exception e){Log.Write($"Display cleanup failed: {e.Message}");}
        }
    }

    private static void Render(GPSMarkerRenderSessionComponent __instance)
    {
        lock(gate)Draw(__instance);
    }
    static void Draw(GPSMarkerRenderSessionComponent __instance)
    {
        var client=Sessions.Client;
        if(client==null || client.IsUnloading || Sessions.Server==null || !ReferenceEquals(client.SessionComponents,__instance.Entity)
           || camera?.GetValue(__instance) is not CameraComponent view
           || !Instruments.Alive(client,view)
           || draw?.GetValue(__instance) is not IDebugDraw renderer) return;
        if(!fired){Log.Write("Client marker draw fired. Survey mode, no game writes.");fired=true;}
        if(current?.Session!=client)
        {
            current?.Dispose();
            current=new Instruments(client,renderer);
        }
        current.Draw(view);
    }
}
