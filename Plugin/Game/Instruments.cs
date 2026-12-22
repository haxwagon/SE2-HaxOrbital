using System.Runtime.InteropServices;
using Keen.Game2.Client.GameSystems.CameraSystems;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Game.Utils;
using Keen.VRage.Core.Render;
using Keen.VRage.DCS.Accessors;
using Keen.VRage.DCS.Components;
using Keen.VRage.Library.Mathematics;
using Hax.Map;
using SE2Core;
using V=Hax.Orbits.Vector3d;

namespace HaxOrbital.Game;

internal sealed partial class Instruments(Session session,IDebugDraw renderer):IDisposable
{
    internal Session Session { get; }=session;
    MeshBuilder? mesh;
    readonly WeakComponentReference<CubeBlockComponent> tableRef=new();
    CubeBlockComponent? table {get=>tableRef.Component; set=>tableRef.Component=value;}
    double width=1.8;
    internal static volatile bool showHud;
    string status="";
    long expires;
    static readonly Guid TableId=new("2e6fa024-1ae5-4d97-be3d-77054bdb658d");
    static readonly Guid ProjectorId=new("c83739a8-31ff-8c82-92ee-118ed12fad39");
    static readonly string[] Bindings=["release","map","labels","table","scale","hud"];
    const string Letters="XMNTZH";
    readonly int[] keys=Bindings.Select((id,i)=>PluginKeys.GetVirtualKey(id,"Keyboard::"+Letters[i])).ToArray();
    int held;
    bool labels=true;
    bool systemWide;
    readonly int scopeKey=PluginKeys.GetVirtualKey("scope","Keyboard::V");
    readonly int modelKey=PluginKeys.GetVirtualKey("model","Keyboard::F");
    readonly int pinKey=PluginKeys.GetVirtualKey("pin","Keyboard::P");
    readonly int playKey=PluginKeys.GetVirtualKey("play","Keyboard::O");
    readonly int weightKey=PluginKeys.GetVirtualKey("weight","Keyboard::Q");
    double weight=1;
    bool incomplete;

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);

    static V ToOrbit(Vector3D p)=>new(p.X,p.Y,p.Z);
    static Vector3D ToGame(V p)=>new(p.X,p.Y,p.Z);
    static Vector3D Local(WorldTransform pose,V point)=>WorldTransform.Transform(ToGame(point),pose);
    internal static bool Alive(Session session,Component? component)=>component?.Entity is { } entity &&
        ReferenceEquals(entity.Scene,session.Scene) && session.Scene.IsEntityAlive(entity.DEntity);
    internal static bool Valid(Session session,CubeBlockComponent? block)=>block!=null &&
        Alive(session,block) && !block.IsDestroyed && Alive(session,block.Grid) && !block.Grid.GridClosing;
    bool Valid(CubeBlockComponent? block)=>Valid(Session,block);
    static Vector3D Position(CubeBlockComponent b)=>b.Data.GetWorldTransform().Position;
    static ColorSRGB Color(HoloInk ink)=>ink switch {
        HoloInk.Grid=>new(77,165,200,184), HoloInk.Globe=>new(76,181,255,235),
        HoloInk.Base=>new(54,255,220), HoloInk.Alert=>new(255,103,54),
        HoloInk.Beacon=>new(250,126,227), HoloInk.Rock=>new(255,184,70),
        HoloInk.Ship=>new(255,252,211), HoloInk.Transfer=>new(91,255,160),
        _=>new(77,229,255)
    };

    // Use the exact block intersection in each grid's local coordinates.
    // A short selection ray prevents choosing a distant grid across the scene.
    CubeBlockComponent? Aim(WorldTransform view)
    {
        incomplete=false;
        var end=Local(view,new(0,0,-12));
        CubeBlockComponent? best=null;
        double nearest=1.001;
        int count=0;
        foreach(var entity in Session.GetEntitiesOfType<CubeGridComponent>())
        {
            if(++count>128){incomplete=true;return null;}
            var grid=entity.TryGet<CubeGridComponent>();
            if(grid==null || grid.GridClosing)continue;
            MatrixD transform=grid.Data.GetWorldTransform();
            var inverse=MatrixD.Invert(transform);
            var a=(Vector3)Vector3D.Transform(view.Position,inverse);
            var b=(Vector3)Vector3D.Transform(end,inverse);
            if(grid.TryGetClosestIntersectedBlock(a,b,out var t,out var block).HasValue &&
                t>=0 && t<nearest && Valid(block)) {nearest=t;best=block;}
        }
        return best;
    }

    void Notice(string text)
    {
        status=text; expires=Environment.TickCount64+4200;
        Log.Write(text);
    }

    void Input(WorldTransform view)
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        if(pid!=Environment.ProcessId || navigation?.Active==true){held=-1;return;}
        if(GetAsyncKeyState(0xA4)>=0){held=0;return;} // Left Alt
        int down=0;
        if(GetAsyncKeyState(scopeKey)<0)down|=1<<10;
        if(GetAsyncKeyState(modelKey)<0)down|=1<<14;
        if(GetAsyncKeyState(pinKey)<0)down|=1<<15;
        if(GetAsyncKeyState(playKey)<0)down|=1<<16;
        if(GetAsyncKeyState(weightKey)<0)down|=1<<17;
        for(int i=0;i<keys.Length;i++)if(GetAsyncKeyState(keys[i])<0)down|=1<<i;
        var pressed=down&~held;held=down;
        // Filter the rising edge only. Releasing a modifier while a key is held
        // must not trigger the corresponding action in another active plugin.
        int previewModifiers=(GetAsyncKeyState(0x10)<0?1:0)|(GetAsyncKeyState(0x11)<0?2:0);
        if(previewModifiers!=2)pressed&=~((1<<15)|(1<<16)|1);
        if(pressed==0)return;
        bool Hit(int i)=>(pressed&(1<<i))!=0;
        if(Hit(14))NextModel(GetAsyncKeyState(0x10)<0?-1:1);
        if(Hit(15) && model!=null){pinned=pinned.HasValue?null:view;Notice(pinned.HasValue?"Preview pinned · no collision":"Preview follows camera");}
        if(Hit(16) && model!=null)model.Toggle();
        if(Hit(17)){weight=weight==1?1.5:weight>1?.7:1;Notice($"Line width {weight:P0}");}
        if(Hit(10)){systemWide=!systemWide;refresh=0;Notice(systemWide?"System view":"Local orbit");}
        if(Hit(0))
        {
            table=null;showHud=false;refresh=0;
            model=null;pinned=null;modelIndex=-1;
            Notice("HaxOrbital · cleared");return;
        }
        if(Hit(2))labels=!labels;
        if(Hit(3))
        {
            var hit=Aim(view);
            if(hit!=null && IsProjector(hit))
            {
                table=ReferenceEquals(table,hit)?null:hit;
                Notice(table==null?"Projector off":"System projector on");
            }
            else Notice("Aim at a Table or Hax projector within 12 m");
        }
        if(Hit(4)){width=width<1.5?1.8:width<2?3.0:1.2;refresh=0;Notice($"Projection {width:F1} m");}
        if(Hit(5)){showHud=!showHud;Notice(showHud?"Flight HUD on":"Flight HUD off");}
        if(incomplete){Notice("Selection unavailable · survey exceeds 128 grids");incomplete=false;}
    }

    static bool IsProjector(CubeBlockComponent b)=>b.Definition.Guid==TableId || b.Definition.Guid==ProjectorId;
    double focalPixels;
    internal void Draw(CameraComponent camera)
    {
        var view=camera.Data.GetWorldTransform();
        focalPixels=.5*camera.Resolution.Y*Math.Abs(camera.ProjectionMatrix.M22);
        lastView=view;
        if(!Valid(table)) table=null;
        Input(view);
        if(FlightScreens.Requested && Environment.TickCount64>=refresh)
        {
            refresh=Environment.TickCount64+200;
            Measure(view);
        }
        bool feedback=Environment.TickCount64<expires;
        if(model==null && table==null && !showHud && !feedback)
        {
            mesh?.Dispose();mesh=null;return;
        }
        mesh??=renderer.MeshBuilderFactory.CreateMeshBuilder(MeshBuilder.Type.UI3D,0,4096,"HaxOrbital");
        mesh.SetPrimitiveOffset(view.Position);
        mesh.UpdateEntityTransform(new WorldTransform(view.Position));
        if(feedback)mesh.AddText(Local(view,new(0,-.34,-1)),status,Color(HoloInk.Ship),.75f);
        if(model!=null)DrawModel(view);
        if(table!=null || showHud)DrawSystem(view);
        mesh.Commit();
    }

    public void Dispose()
    {
        FlightScreens.Clear();
        navigation?.Close();
        tableRef.Dispose();
        var old=mesh;mesh=null;old?.Dispose();
    }
}
