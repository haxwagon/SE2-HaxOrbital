using System.Runtime.CompilerServices;
using Hax.Map;
using Keen.Game2.Client.WorldObjects.CubeBlocks.Render.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Lcd;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Render.Contracts;
using SE2Core;

namespace HaxOrbital.Game;

// A screen's saved text is always the player's tag. Only the local renderer's
// temporary surface copy is formatted, inside the normal LCD render budget.
internal static class FlightScreens
{
    sealed record Reading(CubeGridComponent Grid,FlightDirector Data,WorldTransform Seat,long Time);
    sealed class Screen { public long Next; public bool Live; }
    static readonly ConditionalWeakTable<LcdPanelSurfaceContext,Screen> screens=new();
    static volatile Reading? latest;
    static long demand;
    static Feature feature=null!;
    static Action<LcdPanelSurfaceRenderComponent,LcdPanelSurfaceContext>? rebuild;
    [ThreadStatic] static LcdPanelSurfaceContext? pending;
    [ThreadStatic] static Reading? drawing;
    [ThreadStatic] static FlightPage page;
    internal static bool Requested=>Environment.TickCount64<Interlocked.Read(ref demand);
    internal static void Clear(){latest=null;Interlocked.Exchange(ref demand,0);}
    internal static void Publish(CubeGridComponent grid,FlightDirector data,WorldTransform seat)=>
        latest=new(grid,data,seat,Environment.TickCount64);

    internal static void Declare(Feature display)
    {
        feature=Feature.Define("Orbital cockpit and LCD instruments",f=>{
            var type=typeof(LcdPanelSurfaceRenderComponent);
            if(f.NeedMethod(type,"RebuildSurfaceContent",[typeof(LcdPanelSurfaceContext)]) is System.Reflection.MethodInfo method)
                rebuild=method.CreateDelegate<Action<LcdPanelSurfaceRenderComponent,LcdPanelSurfaceContext>>();
            f.Postfix(type,"TickFsrMask",typeof(FlightScreens),nameof(Refresh));
            f.Prefix(typeof(LcdContentRendererSessionComponent),"Render",typeof(FlightScreens),nameof(Format));
            f.Postfix(typeof(LcdContentRendererSessionComponent),"Render",typeof(FlightScreens),nameof(Plot));
        },display);
    }

    static void Refresh(LcdPanelSurfaceRenderComponent __instance,LcdPanelSurfaceContext[]? ____surfaces)
    {
        if(feature?.On!=true || ____surfaces==null || pending!=null || Sessions.Server==null)return;
        try
        {
            long now=Environment.TickCount64;
            foreach(var surface in ____surfaces)
            {
                if(surface?.CurrentMaterialState!=LcdPanelRenderState.CustomRender || surface.RenderTarget==null)continue;
                var status=screens.GetValue(surface,_=>new());
                if(now<status.Next)continue;
                status.Next=now+250;
                ref var state=ref surface.State;
                var tag=state.Content==LcdPanelContent.TextAndImage && state.Images is not {Length:>0}
                    ?FlightDirector.Page(state.Text):FlightPage.None;
                if(tag==FlightPage.None){status.Live=false;continue;}
                Interlocked.Exchange(ref demand,now+1000);
                var sample=latest;
                if(sample==null || now-sample.Time>750 ||
                    __instance.Entity.TryGet<CubeBlockComponent>()?.Grid!=sample.Grid)
                {
                    if(status.Live){status.Live=false;rebuild!(__instance,surface);}
                    continue;
                }
                var saved=state;
                pending=surface;drawing=sample;page=tag;
                try {rebuild!(__instance,surface);status.Live=true;}
                finally {state=saved;pending=null;drawing=null;page=FlightPage.None;}
            }
        }
        catch(Exception e){Feature.HookFailed(typeof(FlightScreens),nameof(Refresh),e);}
    }

    static void Format(LcdPanelSurfaceContext surface)
    {
        if(!ReferenceEquals(surface,pending) || drawing is not {} sample)return;
        try
        {
            if(FlightDirector.Page(surface.State.Text)!=page){page=FlightPage.None;return;}
            surface.State.Text=sample.Data.Text(page,v=>{
                var local=WorldTransform.TransformDirectionInv(new Vector3D(v.X,v.Y,v.Z),sample.Seat);
                return new(local.X,local.Y,local.Z);
            });
        }
        catch(Exception e){Feature.HookFailed(typeof(FlightScreens),nameof(Format),e);}
    }

    static void Plot(IDrawBatch batch,LcdPanelSurfaceContext surface)
    {
        if(!ReferenceEquals(surface,pending) || page!=FlightPage.Path || drawing?.Data is not {Plot.Length:>1} data)return;
        try
        {
            var res=surface.Definition.Resolution;
            int w=res.X,h=res.Y;
            if(surface.State.Orientation is LcdScreenOrientation.Deg90 or LcdScreenOrientation.Deg270)(w,h)=(h,w);
            float scale=Math.Min(w*.44f,h*.37f);
            if(scale<1)return;
            Vector2 At(double x,double y)=>new(w*.5f+(float)x*scale,h*.56f+(float)y*scale);
            float stroke=Math.Max(1,scale*.015f);
            batch.ScissorPush(new BoundingBox2I(new Vector2I(0,0),new Vector2I(w,h)));
            try
            {
                Vector2 Rim(int i)=>At(data.Globe*Math.Cos(i*Math.Tau/20),data.Globe*Math.Sin(i*Math.Tau/20));
                for(int i=1;i<=20;i++)batch.DrawLine(Rim(i-1),Rim(i),new ColorSRGB(70,161,210),stroke);
                var last=At(data.Plot[0].X,data.Plot[0].Y);
                float mark=stroke*2;
                batch.DrawLine(last-new Vector2(mark,0),last+new Vector2(mark,0),new ColorSRGB(255,190,70),mark*2);
                foreach(var point in data.Plot.AsSpan(1))
                {
                    var next=At(point.X,point.Y);
                    if((next-last).Length()>.1f)batch.DrawLine(last,next,new ColorSRGB(101,242,209),stroke);
                    last=next;
                }
            }
            finally {batch.ScissorPop();}
        }
        catch(Exception e){Feature.HookFailed(typeof(FlightScreens),nameof(Plot),e);}
    }
}
