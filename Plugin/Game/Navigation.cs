using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Hax.Map;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Library;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.VRage.Library.Localization;
using Keen.VRage.Core;
using Keen.VRage.Library.Utils;
using Keen.VRage.UI.Screens;
using SE2Core;

namespace HaxOrbital.Game;

internal sealed partial class Instruments
{
    NavigationLink? navigation;
    WorldTransform lastView;
    MapSurvey? survey;
    bool mapDown;
    long nextSample;

    // The HUD draw can be suspended by a native screen. Sample on the client
    // simulation thread independently so opening the map never freezes the orbit.
    internal void MapUpdate(FieldInfo? field)
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out var pid);
        bool down=GetAsyncKeyState(keys[1])<0;
        bool toggle=pid==Environment.ProcessId && down && !mapDown && GetAsyncKeyState(0xA4)<0;
        mapDown=down;
        if(toggle)
        {
            if(navigation?.Active==true){navigation.Close();return;}
            var ui=Session.SessionComponents.Components.OfType<SessionInGameUISessionComponent>().FirstOrDefault();
            if(ui==null || field?.GetValue(ui) is not SharedUIComponent host){Notice("Navigation screen unavailable");return;}
            navigation=new NavigationLink();
            navigation.Open(host,ui.Definition.TerminalScreenViewModelDefinition.InputLayer);
            nextSample=0;
        }
        long now=Environment.TickCount64;
        if((navigation?.Active!=true && MapPane.Current==null) || now<nextSample)return;
        nextSample=now+200;
        if(!Valid(table))table=null;
        Measure(lastView,true);
        // Back off while crowded scenes are expensive to sample.
        nextSample=now+Math.Clamp((Environment.TickCount64-now)*50,200,1000);
        refresh=nextSample;
        var frame=new NavFrame(survey,detail);
        if(navigation?.Active==true)navigation.Frame=frame;
        if(MapPane.Current is {} pane)pane.Frame=frame;
    }
}

internal sealed record NavFrame(MapSurvey? MapSurvey,string Status);
internal sealed class NavigationLink
{
    internal long Target;
    internal volatile bool TargetOrbit;
    internal volatile NavFrame Frame=new(null,"Acquiring orbit…");
    internal volatile bool Active=true;
    IObservableDisposable? screen;
    internal void Open(SharedUIComponent host,string? layer)=>Dispatcher.UIThread.Post(()=>Hooks.Ui(()=>
    {
        try
        {
            if(!Active || host.TryGetTopScreenNeedingInput()!=null)return;
            screen=host.CreateScreen<NavigationScreen>(new NavigationModel(this,layer),showCursor:true);
            screen.OnDisposed+=_=>{Active=false;screen=null;};
        }
        finally {if(screen==null)Active=false;}
    }));
    internal void Close()
    {
        Active=false;
        Dispatcher.UIThread.Post(()=>
        {
            try{screen?.Dispose();}
            catch(Exception ex){Log.Write("Map close failed: "+ex.Message);}
        });
    }
}

internal sealed class NavigationModel : ScreenViewModel
{
    internal readonly NavigationLink Link;
    internal NavigationModel(NavigationLink link,string? layer)
    {
        Link=link;
        KeepsOtherScreensVisible=false;
        AllowsInputBelowUI=false;
        AllowsInputFromLowerScreens=false;
        NeedsGeneralUIInput=true;
        InitializeInputContext(layer:layer);
    }
}

public sealed class NavigationScreen : ScreenView
{
    public NavigationScreen()
    {
        var model=(NavigationModel)DataContext!;
        Content=new MapPane(model.Link);
        AddHandler(InputElement.KeyDownEvent,(_,e)=>
        {
            if(e.Key==Key.Enter){e.Handled=true;model.Link.Close();}
        },RoutingStrategies.Tunnel,true);
    }
}

[FeatureDeclarations]
internal sealed class MapPane : Border,ITerminalScreenLifecycle,ITerminalScreenClose
{
    static FieldInfo? header,tabs;
    static PropertyInfo? title;
    static readonly TerminalScreenId Id=new("Map/Orbital");
    internal static volatile NavigationLink? Current;
    readonly NavigationLink link;
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(100)};
    public static void Declare()=>Feature.Define("Orbital map tab",f=>{
        header=f.NeedField(typeof(TerminalSubScreen),"_header");
        title=f.NeedProperty(typeof(TerminalSubScreen),"LocalizedHeader");
        tabs=f.NeedField(typeof(TerminalScreenViewModel),"<SubScreens>k__BackingField");
        f.Postfix(typeof(TerminalScreenViewModel),"BuildScreenTree",typeof(MapPane),nameof(Add));
        f.Postfix(typeof(TerminalScreenViewModel),"OnCultureChanged",typeof(MapPane),nameof(Localize));
        f.Postfix(typeof(TerminalScreenViewModel),"IsMapSub",typeof(MapPane),nameof(StockCanvas));
    });
    static void Localize(TerminalScreenViewModel __instance)
    {
        try { LocalizeCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(MapPane), nameof(Localize), failure); }
    }

    static void LocalizeCore(TerminalScreenViewModel __instance)
    {
        if(__instance.SubScreens.FirstOrDefault(s=>s.Id==Id) is {} tab)title!.SetValue(tab,"Orbital");
    }
    static void Add(TerminalScreenViewModel __instance)
    {
        try { AddCore(__instance); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(MapPane), nameof(Add), failure); }
    }

    static void AddCore(TerminalScreenViewModel __instance)
    {
        var pages=__instance.SubScreens.ToList();
        int i=pages.FindIndex(s=>s.Id.Value=="Map/GPS");
        if(i<0 || pages.Any(s=>s.Id==Id) || header!.GetValue(pages[i]) is not LocKey key)return;
        var tab=new TerminalSubScreen(pages[i].Category,Id,key,true,typeof(MapPane),_=>new MapPane(null));
        title!.SetValue(tab,"Orbital");
        pages.Insert(i+1,tab);
        tabs!.SetValue(__instance,pages.ToArray());
    }
    // Keep the stock map surface and its input bindings off this canvas.
    static void StockCanvas(TerminalSubScreen? sub,ref bool __result)
    {
        try { StockCanvasCore(sub, ref __result); }
        catch (Exception failure) { SE2Core.Feature.HookFailed(typeof(MapPane), nameof(StockCanvas), failure); }
    }

    static void StockCanvasCore(TerminalSubScreen? sub,ref bool __result)
    {
        if(sub?.Id==Id)__result=false;
    }
    public void OnEnter(TerminalScreenViewModel terminal){Current=link;timer.Start();}
    public void OnExit(TerminalScreenViewModel terminal)=>OnClose();
    public void OnClose(){timer.Stop();if(Current==link)Current=null;}
    internal MapPane(NavigationLink? standalone)
    {
        link=standalone??new NavigationLink();
        var plot=new NavigationPlot();
        var root=new DockPanel { Background=Brush.Parse("#05101C"),LastChildFill=true };
        var actions=new WrapPanel {Margin=new Thickness(16,12)};
        var heading=new TextBlock {Foreground=Brush.Parse("#62E4EF"),FontSize=21,
            Text="ORBITAL  /  NAVIGATION",Margin=new Thickness(12,6,30,6)};
        actions.Children.Add(heading);
        TextBlock ActionKey(string name,Action run,Func<string>? display=null)
        {
            var key=new Border { Background=Brush.Parse("#143346"),Margin=new Thickness(3), Padding=new Thickness(13,7),
                Child=new TextBlock { Text=display?.Invoke()??name,FontSize=15,Foreground=Brush.Parse("#DBF5FC") }};
            key.PointerPressed+=(_,e)=>{e.Handled=true;Hooks.Ui(()=>{run();if(display!=null)((TextBlock)key.Child!).Text=display();plot.Refresh();});};
            actions.Children.Add(key);
            return (TextBlock)key.Child!;
        }
        var view=plot.Viewport;
        view.CloseUp();
        ActionKey("Nearby",()=>view.CloseUp());
        ActionKey("5 km",()=>view.CloseUp(true));
        ActionKey("Orbit",()=>view.Fit(false,true));
        ActionKey("System",()=>view.Fit(true,true));
        ActionKey("Focus me",view.FocusMe);
        var lockButton=ActionKey("Velocity lock –",()=>view.LockVelocity(!view.VelocityLock));
        ActionKey("−",()=>view.Magnify(-1));
        ActionKey("+",()=>plot.Zoom(1,new(plot.Bounds.Width/2,plot.Bounds.Height/2)));
        void Toggle(string label,Func<bool> enabled,Action change)=>ActionKey(label,change,()=>label+(enabled()?" ✓":" –"));
        Toggle("Labels",()=>plot.Labels,()=>plot.Labels=!plot.Labels);
        Toggle("Solo",()=>plot.Solo,()=>plot.Solo=!plot.Solo);
        Toggle("GPS",()=>plot.Gps,()=>plot.Gps=!plot.Gps);
        Toggle("Signals",()=>plot.Signals,()=>plot.Signals=!plot.Signals);
        Toggle("Suits & cargo",()=>plot.Objects,()=>plot.Objects=!plot.Objects);
        Toggle("References",()=>plot.Guides,()=>plot.Guides=!plot.Guides);
        Toggle("Drops",()=>plot.Drops,()=>plot.Drops=!plot.Drops);
        Toggle("Ships",()=>plot.Ships,()=>plot.Ships=!plot.Ships);
        Toggle("Bases",()=>plot.Bases,()=>plot.Bases=!plot.Bases);
        Toggle("Asteroids",()=>plot.Rocks,()=>plot.Rocks=!plot.Rocks);
        Toggle("My orbit",()=>plot.Coast,()=>plot.Coast=!plot.Coast);
        Toggle("Flight director",()=>Instruments.showHud,()=>Instruments.showHud=!Instruments.showHud);
        Toggle("Target orbit",()=>plot.TargetOrbit,()=>plot.TargetOrbit=!plot.TargetOrbit);
        Toggle("Vectors",()=>plot.Arrows,()=>plot.Arrows=!plot.Arrows);
        ActionKey("Arrow size",()=>plot.ArrowSize=plot.ArrowSize switch{1=>1.5,1.5=>2,2=>.5,_=>1},
            ()=>$"My arrow · {plot.ArrowSize:0.#}×");
        ActionKey("Motion",()=>plot.Relative=!plot.Relative,()=>plot.Relative?"Relative velocity":"World velocity");
        ActionKey("Interval",()=>plot.Seconds=plot.Seconds switch{1=>5,5=>10,10=>30,_=>1},()=>$"Arrows · {plot.Seconds} s");
        ActionKey("Reset",()=>{view.Reset();view.CloseUp();});
        var flight=FlightLimits.Requested?new FlightPanel():null;
        if(flight!=null)
            Toggle("Flight data",()=>flight.IsVisible,()=>flight.IsVisible=!flight.IsVisible);
        if(standalone!=null)ActionKey("Exit",link.Close);
        DockPanel.SetDock(actions,Dock.Top);
        root.Children.Add(actions);
        var footer=new TextBlock { Margin=new Thickness(24,12),FontSize=16,Foreground=Brush.Parse("#A4D9EB"),
            TextWrapping=TextWrapping.Wrap };
        DockPanel.SetDock(footer,Dock.Bottom);
        root.Children.Add(footer);
        var contacts=new StackPanel{Spacing=3};
        var summary=new StackPanel{Spacing=2,Margin=new Thickness(12)};
        var headingText=new TextBlock{FontSize=16,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap,Text="Scanning…"};
        summary.Children.Add(headingText);
        var stats=new List<(DockPanel Row,TextBlock Label,TextBlock Value)>();
        int used=0;
        void Stat(string label,string value)
        {
            if(used==stats.Count){
                var row=new DockPanel();
                var left=new TextBlock{FontSize=15,Foreground=Brushes.LightBlue,Margin=new Thickness(0,0,8,0),
                    TextAlignment=TextAlignment.Left};
                var right=new TextBlock{FontSize=15,Foreground=Brushes.White,TextAlignment=TextAlignment.Right,
                    TextWrapping=TextWrapping.Wrap,HorizontalAlignment=HorizontalAlignment.Stretch};
                DockPanel.SetDock(left,Dock.Left);
                row.Children.Add(left);
                row.Children.Add(right);
                stats.Add((row,left,right));
                summary.Children.Add(row);
            }
            var entry=stats[used++];
            entry.Row.IsVisible=true;
            entry.Label.Text=label;
            entry.Value.Text=value;
        }
        var hint=new TextBlock{FontSize=14,Foreground=Brushes.LightBlue,TextWrapping=TextWrapping.Wrap};
        var detailPane=new StackPanel();
        detailPane.Children.Add(summary);
        detailPane.Children.Add(hint);
        hint.Margin=new Thickness(12,0,12,10);
        var rail=new DockPanel{Width=275,Background=Brush.Parse("#0E2537")};
        DockPanel.SetDock(detailPane,Dock.Top);rail.Children.Add(detailPane);
        rail.Children.Add(new ScrollViewer{Content=contacts});
        var list=rail;
        var rows=new List<(Border Button,TextBlock Caption,long Id)>();
        void UpdateList()
        {
            used=0;
            var info=plot.Frame is {} frame ? plot.Details(frame,Stat) : ("Scanning…","");
            headingText.Text=info.Item1;
            hint.Text=info.Item2;
            hint.IsVisible=info.Item2.Length!=0;
            for(int j=used;j<stats.Count;j++)stats[j].Row.IsVisible=false;
            contacts.IsVisible=plot.Frame!=null;
            if(plot.Frame is not {} sample)return;
            int i=0;
            foreach(var m in sample.Markers.Where(plot.VisibleContact)){
                if(rows.Count<=i){
                    var caption=new TextBlock{FontSize=15,Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};
                    var button=new Border{Child=caption,Padding=new Thickness(10,6)};
                    int slot=i;
                    button.PointerPressed+=(_,e)=>{e.Handled=true;Hooks.Ui(()=>plot.SelectContact(rows[slot].Id));};
                    rows.Add((button,caption,0));
                    contacts.Children.Add(button);
                }
                var (box,text,_)=rows[i];
                rows[i]=(box,text,m.TrackId);
                box.IsVisible=true;
                box.Background=m.TrackId==view.Target?Brush.Parse("#235D69"):Brush.Parse("#163348");
                text.Text=$"{i+1}    {m.Kind}    {NavigationPlot.Distance((m.Position-sample.Observer).Length)}"+
                    (m.Kind==PinKind.Asteroid?"":"\n"+m.Label);
                i++;
            }
            for(;i<rows.Count;i++)rows[i].Button.IsVisible=false;
        }
        if(flight!=null)
        {
            DockPanel.SetDock(flight,Dock.Left);
            root.Children.Add(flight);
        }
        DockPanel.SetDock(list,Dock.Right);
        root.Children.Add(list);
        root.Children.Add(plot);
        Child=root;
        plot.Changed=()=>{
            Interlocked.Exchange(ref link.Target,view.Target);
            link.TargetOrbit=plot.TargetOrbit;
            list.IsVisible=view.ShowContacts;
            if(view.ShowContacts)UpdateList();
            lockButton.Text=view.VelocityLock?"Velocity lock ✓":"Velocity lock –";
            var target=plot.Frame==null?null:view.Selected(plot.Frame);
            string subject=view.Target==0?"Me":target?.Label??"Contact lost";
            var velocity=view.Target==0?plot.Frame?.ObserverVelocity:target?.Velocity;
            string direction=velocity is {Length:>.01}?"World velocity":"Forward";
            string orientation=!view.VelocityLock?"Drag to rotate":
                direction+" ahead · your up vertical · drag to unlock";
            if(view.Follow)orientation=subject+" · "+orientation;
            footer.Text=$"{(view.Nearby?"NEARBY":view.SystemWide?"SYSTEM":"ORBIT")}    {view.Zoom:G3}×    {(view.Follow?"TRACKING    ":"")}{link.Frame.Status}\n{orientation}   ·   Right drag to pan   ·   Scroll to zoom   ·   "+
                (view.Nearby?"Ship ○    Base ■    Asteroid ●    ·    Orbit shows predicted motion":
                    "Green = your prediction   ·   Violet = target prediction   ·   Amber = your velocity");
        };
        NavFrame? previous=null;
        timer.Tick+=(_,_)=>Hooks.Ui(()=>
        {
            if(flight?.IsVisible==true)flight.Refresh();
            var frame=link.Frame;
            if(ReferenceEquals(previous,frame))return;
            previous=frame;
            plot.Frame=frame.MapSurvey;
            plot.Refresh();
        });
        Loaded+=(_,_)=>{if(standalone!=null || Current==link){timer.Start();plot.Focus();}};
        Unloaded+=(_,_)=>timer.Stop();
    }
}

internal sealed class NavigationPlot : Control
{
    internal MapViewport Viewport {get;}=new();
    internal MapSurvey? Frame;
    internal Action? Changed;
    internal bool Labels=true;
    internal bool Guides=true;
    internal bool Gps=true;
    internal bool Solo=true,Drops=true,Ships=true,Bases=true,Rocks=true,Coast=true,Arrows=true,Relative;
    internal bool Signals=true,Objects=true,TargetOrbit=true;
    internal int Seconds=5;
    internal double ArrowSize=1;
    readonly List<(Point Dot,long Id)> picks=[];
    readonly List<(Point Dot,double Radius,ContactBubble Group)> bubbles=[];
    internal bool VisibleContact(MapPin pin)=>pin.Kind switch{
        PinKind.Ship=>Ships,PinKind.Base=>Bases,PinKind.Asteroid=>Rocks,PinKind.Signal=>Signals,
        PinKind.Character or PinKind.Cargo=>Objects,_=>false};
    bool Selectable(MapPin pin)=>pin.Kind==PinKind.Waypoint || (pin.Kind==PinKind.Beacon?Gps:VisibleContact(pin));
    internal void SelectContact(long id){
        if(id==-1){Viewport.FocusMe();Refresh();return;}
        if(Frame==null || (Frame.PrimaryPin?.TrackId!=id && !Frame.Markers.Any(m=>m.TrackId==id && Selectable(m))))return;
        if(Viewport.Target==id)Viewport.CloseUp();else Viewport.Focus(id);
        Refresh();
    }
    internal (string Title,string Hint) Details(MapSurvey sample,Action<string,string> stat){
        if(Viewport.Target==0 && Viewport.Follow){
            if(sample.ObserverVelocity is {} speed)stat("World speed",$"{speed.Length:0.0} m/s");
            return ("ME","Select a marker or row to follow it.");
        }
        if(Viewport.Target==0)return sample.Markers.Any(VisibleContact)?
            ("CONTACTS","Select a marker or row to follow."):("No visible contacts","");
        if(Viewport.Selected(sample) is not {} target)return ("Contact lost","Focus me to return");
        var delta=target.Position-sample.Observer;
        stat("Range",Distance(delta.Length));
        stat("Z offset",$"{delta.Z:+0.0;-0.0;0} m");
        if(target.Velocity is {} v)stat("World speed",$"{v.Length:0.0} m/s");
        if(sample.Motion(target,true) is {} rel){
            stat("Relative speed",$"{rel.Length:0.0} m/s");
            if(sample.Closing(target) is double c){
                if(Math.Abs(c)<.05)stat("Range rate","Steady");
                else stat(c>0?"Closing":"Opening",$"{Math.Abs(c):0.0} m/s");
            }
            stat("Relative X",$"{rel.X:0.0} m/s");
            stat("Relative Y",$"{rel.Y:0.0} m/s");
            stat("Relative Z",$"{rel.Z:0.0} m/s");
        }else stat("Velocity","Measuring…");
        return (target.Label,"Focus me to return");
    }
    Point? click;
    Point? drag;
    bool pan;
    readonly IBrush light=Brush.Parse("#DAF8FF"),amber=Brush.Parse("#FFC775"),blue=Brush.Parse("#123C58");
    readonly Pen rim=new(Brush.Parse("#4199BC"),2), coast=new(Brush.Parse("#65F2D1"),3.5),
        far=new(Brush.Parse("#4794A4"),2),guide=new(Brush.Parse("#345872"),1.3);
    internal void Refresh(){
        if(Frame is {} frame && Viewport.Selected(frame) is {} pin && !Selectable(pin))Viewport.CloseUp();
        InvalidateVisual();Changed?.Invoke();
    }
    bool ExpandAt(Point p)
    {
        foreach(var bubble in bubbles)
        {
            if(double.Hypot(bubble.Dot.X-p.X,bubble.Dot.Y-p.Y)>bubble.Radius)continue;
            Viewport.Expand(bubble.Group);
            bubbles.Clear();
            picks.Clear();
            return true;
        }
        return false;
    }
    internal void Zoom(double steps,Point p)
    {
        if(steps>0 && ExpandAt(p))return;
        Viewport.Magnify(steps,new(p.X-Bounds.Width/2,p.Y-Bounds.Height/2));
    }
    public NavigationPlot()
    {
        Focusable=true;
        ClipToBounds=true;
        PointerPressed+=(_,e)=>
        {
            drag=e.GetPosition(this);
            pan=e.GetCurrentPoint(this).Properties.IsRightButtonPressed;
            click=pan?null:drag;
            e.Pointer.Capture(this);e.Handled=true;Focus();
        };
        PointerReleased+=(_,e)=>{
            var start=click;
            drag=click=null;e.Pointer.Capture(null);
            if(start is {} pos)Hooks.Ui(()=>{
                if(ExpandAt(pos)){Refresh();return;}
                var nearest=picks.Where(p=>double.Hypot(p.Dot.X-pos.X,p.Dot.Y-pos.Y)<=13).OrderBy(p=>double.Hypot(p.Dot.X-pos.X,p.Dot.Y-pos.Y)).FirstOrDefault();
                if(nearest.Id!=0)SelectContact(nearest.Id);
            });
        };
        PointerCaptureLost+=(_,_)=>drag=null;
        PointerMoved+=(_,e)=>
        {
            if(drag is not Point last)return;
            var pos=e.GetPosition(this);
            if(click is {} start && double.Hypot(pos.X-start.X,pos.Y-start.Y)<4)return;
            click=null;
            var delta=pos-last;
            if(pan)Viewport.Pan(delta.X,delta.Y);else Viewport.Turn(delta.X,delta.Y);
            drag=pos;Refresh();
        };
        PointerWheelChanged+=(_,e)=>
        {
            var p=e.GetPosition(this);
            Zoom(e.Delta.Y,p);
            e.Handled=true;Refresh();
        };
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        Hooks.Ui(()=>DrawMap(context));
    }
    internal static string Distance(double m)=>m>=1000?$"{m/1000:0.##} km":$"{m:0.#} m";
    // VRage closes the current vector batch on every scissor push/pop.
    // Isolate our geometry from the terminal and split it before the render
    // thread runs out of texture space. Every clip covers the same plot.
    sealed class PlotDrawing : IDisposable
    {
        readonly DrawingContext context;
        readonly Rect bounds;
        DrawingContext.PushedState clip;
        MapBatch batch;
        public PlotDrawing(DrawingContext context,Size size)
        {
            this.context=context;
            bounds=new Rect(size);
            clip=context.PushClip(bounds);
        }
        void Reserve(int curves)
        {
            if(!batch.BeginShape(curves))return;
            clip.Dispose();
            clip=default;
            clip=context.PushClip(bounds);
        }
        public void Dispose()=>clip.Dispose();
        public void DrawText(FormattedText text,Point at)=>context.DrawText(text,at);
        public void FillRectangle(IBrush brush,Rect rect)
        {
            Reserve(MapBatch.Rectangle);
            context.FillRectangle(brush,rect);
        }
        public void DrawEllipse(IBrush? brush,IPen? pen,Point point,double x,double y)
        {
            Reserve(MapBatch.Ellipse*(brush!=null && pen!=null?2:1));
            context.DrawEllipse(brush,pen,point,x,y);
        }
        public void DrawLine(IPen pen,Point start,Point end)
        {
            if(start==end)return;
            Reserve(MapBatch.Line);
            context.DrawLine(pen,start,end);
        }
    }
    void DrawMap(DrawingContext context)
    {
        picks.Clear();
        bubbles.Clear();
        var size=Bounds.Size;
        if(size.Width<1 || size.Height<1)return;
        using var ctx=new PlotDrawing(context,size);
        ctx.FillRectangle(Brush.Parse("#071725"),new Rect(size));
        if(Frame is not MapSurvey frame)return;
        bool Visible(MapPin pin)=>MapSurvey.IsNearby(pin)?VisibleContact(pin):
            pin.Kind==PinKind.Beacon?Gps:pin.Kind==PinKind.Waypoint || Coast;
        var project=Viewport.Project(frame,size.Width,size.Height,out var scale,Visible,Coast,TargetOrbit);
        bool solo=Solo && Viewport.Nearby && Viewport.Selected(frame)!=null;
        static Point At(ScreenPoint p)=>new(p.Point.X,p.Point.Y);
        var origin=Viewport.Nearby?frame.Observer:default;
        var center=At(project(origin));
        double radius=Math.Max(3,frame.Radius*scale);
        var occupied=new List<Rect>();
        void Label(string label,Point p,IBrush color)
        {
            var text=new FormattedText(label,System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,Typeface.Default,15,color);
            foreach(var dy in new[]{-12,9,-32,30}){
                var r=new Rect(Math.Clamp(p.X+10,3,Math.Max(3,size.Width-text.Width-10)),p.Y+dy,text.Width+8,text.Height+3);
                if(r.Top<0 || r.Bottom>size.Height || occupied.Any(box=>box.Intersects(r)))continue;
                occupied.Add(r);
                ctx.FillRectangle(Brush.Parse("#E505101C"),r);
                ctx.DrawText(text,new Point(r.X+4,r.Y+1));
                break;
            }
        }
        double Unit(double meters)
        {
            double p=Math.Pow(10,Math.Floor(Math.Log10(meters)));
            return p*(meters/p>=5?5:meters/p>=2?2:1);
        }

        // Avalonia's SE2 ellipse primitive is axis-aligned. Rotate the
        // projected reference plane with the cockpit in the locked view.
        void Ring(Pen pen,double x,double y)
        {
            if(Viewport.Camera.Roll==0){ctx.DrawEllipse(null,pen,center,x,y);return;}
            var (s,c)=Math.SinCos(Viewport.Camera.Roll);
            Point AtAngle(int i){
                var (a,b)=Math.SinCos(i*Math.Tau/48);
                return new(center.X+c*x*b-s*y*a,center.Y+s*x*b+c*y*a);
            }
            var last=AtAngle(0);
            for(int i=1;i<=48;i++){
                var next=AtAngle(i);
                ctx.DrawLine(pen,last,next);
                last=next;
            }
        }
        if(Guides)
        {
            double range=Unit(.47*Math.Min(size.Width,size.Height)/scale);
            double aspect=Math.Max(.008,Math.Abs(Math.Cos(Viewport.Camera.Tilt)));
            for(int j=1;j<=4;j++){
                double r=range*j/2*scale;
                Ring(guide,r,r*aspect);
            }
            void Axis(Hax.Orbits.Vector3d delta,string name)
            {
                var start=At(project(origin-delta));
                var tip=At(project(origin+delta));
                ctx.DrawLine(guide,start,tip);
                if(new Rect(size).Contains(tip))Label(name,tip,light);
            }
            Axis(new(range*1.4,0,0),"+X");
            Axis(new(0,range*1.4,0),"+Y");
            Axis(new(0,0,range*1.4),"+Z");
            double bar=Unit(Math.Min(165,size.Width*.22)/scale);
            ctx.DrawLine(rim,new Point(20,35),new Point(20+bar*scale,35));
            Label(Distance(bar)+"    ·    rings every "+Distance(range*.5),new Point(6,18),light);
            if(!Viewport.Nearby && Drops){
                var foot=At(project(new(frame.Observer.X,frame.Observer.Y,0)));
                var observer=At(project(frame.Observer));
                // Short dashes distinguish the altitude guide from a coast.
                var delta=foot-observer;
                int pieces=(int)Math.Clamp(double.Hypot(delta.X,delta.Y)/12,1,32);
                for(int i=0;i<pieces;i++)
                    ctx.DrawLine(guide,observer+delta*((double)i/pieces),observer+delta*((i+.5)/pieces));
                ctx.DrawEllipse(null,rim,foot,4,4);
            }
        }
        // Limit complexity on VRage's shared vector page. Decimate only the
        // displayed polyline, leaving the full prediction and event times intact.
        if(!Viewport.Nearby && frame.Radius>0 && radius<8*Math.Max(size.Width,size.Height))
        {
            ctx.DrawEllipse(blue,rim,center,radius,radius);
            Ring(far,radius,radius*Math.Max(.03,Math.Abs(Math.Cos(Viewport.Camera.Tilt))));
            Ring(far,radius*.36,radius);
        }
        // Planets remain available even in contact focus and at metre scale.
        void PlanetMarker(Hax.Orbits.Vector3d position,string name,double bodyRadius,bool primary,long id)
        {
            var point=project(position).Point;
            var edge=MapViewport.PlanetEdge(point,size.Width,size.Height);
            var at=new Point(edge.X,edge.Y);
            if(Math.Abs(point.X-edge.X)+Math.Abs(point.Y-edge.Y)>.01)
            {
                double dx=point.X-edge.X,dy=point.Y-edge.Y;
                double k=14/double.Hypot(dx,dy);
                ctx.DrawLine(rim,at,new(at.X+dx*k,at.Y+dy*k));
                ctx.DrawEllipse(blue,rim,at,5,5);
            }
            else if(!primary || Viewport.Nearby || radius>=8*Math.Max(size.Width,size.Height))
            {
                double r=Viewport.Nearby?6:Math.Clamp(bodyRadius*scale,6,2*Math.Max(size.Width,size.Height));
                if(primary)r=6;
                ctx.DrawEllipse(blue,rim,at,r,r);
            }
            if(id!=0)picks.Add((at,id));
            if(Labels)Label(name+" · "+Distance((position-frame.Observer).Length),at,light);
        }
        if(frame.Radius>0)PlanetMarker(default,frame.Primary,frame.Radius,true,frame.PrimaryPin?.TrackId??0);
        foreach(var planet in frame.Markers.Where(m=>m.Kind==PinKind.Waypoint))
            PlanetMarker(planet.Position,planet.Label,planet.BodyRadius,false,planet.TrackId);
        void OrbitLine(Hax.Orbits.Vector3d[] path,Pen pen,bool own)
        {
            int steps=Math.Min(64,path.Length-1);
            for(int i=0;i<steps;i++){
                var a=project(path[i*(path.Length-1)/steps]);
                var b=project(path[(i+1)*(path.Length-1)/steps]);
                if(double.Hypot(a.Point.X-b.Point.X,a.Point.Y-b.Point.Y)>.1)
                    ctx.DrawLine(own && a.BehindPlanet?far:pen,At(a),At(b));
            }
        }
        if(!Viewport.Nearby && Coast)OrbitLine(frame.Coast,coast,true);
        if(!Viewport.Nearby && TargetOrbit && frame.TargetOrbit is {} arc && arc.TrackId==Viewport.Target)
            OrbitLine(arc.Points,new Pen(Brush.Parse("#D6A4FF"),3),false);
        var here=At(project(frame.Observer));
        var selected=Viewport.Selected(frame) is {} target?At(project(target.Position)):here;
        var groups=ContactBubble.Group(frame.Markers.Where(VisibleContact),project,size.Width,size.Height,Viewport.Target,solo,Viewport.Expanded);
        foreach(var group in groups)
        {
            if(group.Count<2)continue;
            var number=new FormattedText(group.Count.ToString(),System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,Typeface.Default,15,Brushes.White);
            double r=Math.Max(16,number.Width/2+5);
            var at=new Point(group.Point.X,group.Point.Y);
            // Leave the observer and the selected marker readable even when
            // the local fleet collapses to one point at system scale.
            bool Clear(Point q)=>double.Hypot(q.X-here.X,q.Y-here.Y)>r+14 &&
                double.Hypot(q.X-selected.X,q.Y-selected.Y)>r+14;
            for(int i=0;i<8 && !Clear(at);i++)
            {
                double angle=i*Math.PI/4;
                at=new Point(Math.Clamp(group.Point.X+(r+20)*Math.Cos(angle),r,Math.Max(r,size.Width-r)),
                    Math.Clamp(group.Point.Y+(r+20)*Math.Sin(angle),r,Math.Max(r,size.Height-r)));
            }
            occupied.Add(new(at.X-r,at.Y-r,2*r,2*r));
            bubbles.Add((at,r,group));
            ctx.DrawEllipse(blue,rim,at,r,r);
            ctx.DrawText(number,new Point(at.X-number.Width/2,at.Y-number.Height/2));
        }
        ContactBubble.Separate(groups,Viewport.Expanded,size.Width,size.Height,
            bubbles.Select(b=>new Pixel(b.Dot.X,b.Dot.Y)).Append(new(here.X,here.Y)));
        foreach(var group in groups)
            if(group.Count==1 && Viewport.Expanded.Contains(group.Anchor.TrackId))
                occupied.Add(new(group.Marker.X-7,group.Marker.Y-7,14,14));
        var vectorPen=new Pen(Brush.Parse("#B6F86E"),2.3);
        void Arrow(Pen pen,Point p,Point tip){
            double dx=tip.X-p.X,dy=tip.Y-p.Y;
            double length=double.Hypot(dx,dy);
            if(length<=.5)return;
            ctx.DrawLine(pen,p,tip);
            double h=Math.Min(.42,9/length),w=h*.52;
            ctx.DrawLine(pen,tip,new(tip.X-dx*h+dy*w,tip.Y-dy*h-dx*w));
            ctx.DrawLine(pen,tip,new(tip.X-dx*h-dy*w,tip.Y-dy*h+dx*w));
        }
        var dropPen=new Pen(Brush.Parse("#669FC4"),1.7);
        void Drop(MapPin pin,Point p,bool focus){
            if(!Drops || Math.Abs(pin.Position.Z-origin.Z)<.01)return;
            var foot=At(project(new(pin.Position.X,pin.Position.Y,origin.Z)));
            var pen=focus?coast:dropPen;
            ctx.DrawLine(pen,p,foot);
            ctx.DrawEllipse(null,pen,foot,3,3);
        }
        foreach(var group in groups){
            if(group.Count!=1)continue;
            var pin=group.Anchor;
            var p=new Point(group.Marker.X,group.Marker.Y);
            var actual=new Point(group.Point.X,group.Point.Y);
            if(actual!=p)ctx.DrawLine(guide,actual,p);
            if(pin.TrackId!=0)picks.Add((p,pin.TrackId));
            bool focus=pin.TrackId!=0 && pin.TrackId==Viewport.Target;
            Drop(pin,actual,focus);
            if(focus)ctx.DrawEllipse(null,coast,p,12,12);
            if(Arrows && focus && Viewport.VelocityLock){
                if(MapSurvey.VelocityArrow(pin.Velocity,Viewport.Camera,scale,Seconds) is {} heading){
                    var (x,y)=heading.Point;
                    if(double.Hypot(x,y)>11)Arrow(vectorPen,actual,new(actual.X+x,actual.Y+y));
                    else if(heading.Depth<0){
                        ctx.DrawLine(vectorPen,new(actual.X-4,actual.Y-4),new(actual.X+4,actual.Y+4));
                        ctx.DrawLine(vectorPen,new(actual.X-4,actual.Y+4),new(actual.X+4,actual.Y-4));
                    }
                }
            }
            else if(Arrows && frame.Arrow(pin,Relative,Seconds) is {} end)Arrow(vectorPen,actual,At(project(end)));
            var color=pin.Kind switch{PinKind.Base=>Brushes.Turquoise,PinKind.Asteroid=>Brushes.SandyBrown,
                PinKind.Signal=>Brushes.Violet,PinKind.Character or PinKind.Cargo=>Brushes.PaleGreen,_=>light};
            if(pin.Kind==PinKind.Base)ctx.FillRectangle(color,new Rect(p.X-5,p.Y-5,10,10));
            else if(pin.Kind==PinKind.Ship)ctx.DrawEllipse(null,new Pen(color,2.5),p,5,5);
            else ctx.DrawEllipse(color,null,p,6,6);
            if(Labels && (Viewport.ShowContacts || focus || pin.Kind==PinKind.Signal))Label($"{group.Row}   {pin.Label}",p,color);
        }
        if(new Rect(size).Contains(here)){
            picks.Insert(0,(here,-1));
            var own=new Pen(amber,3);
            ctx.DrawEllipse(null,own,here,10,10);
            string name=frame.Markers.FirstOrDefault(m=>m.Kind==PinKind.Target).Label??"You";
            if(Arrows && frame.ObserverArrow(Viewport.Camera,scale,Seconds,ArrowSize) is {} arrow){
                var (dx,dy)=arrow.Point;
                double speed=frame.ObserverVelocity!.Value.Length;
                double length=double.Hypot(dx,dy);
                if(length>11)
                    Arrow(own,new Point(here.X+dx*10/length,here.Y+dy*10/length),new Point(here.X+dx,here.Y+dy));
                name+=$" · {speed:0.0} m/s";
                if(arrow.Depth < -.02*speed){
                    ctx.DrawLine(own,new(here.X-4,here.Y-4),new(here.X+4,here.Y+4));
                    ctx.DrawLine(own,new(here.X-4,here.Y+4),new(here.X+4,here.Y-4));
                    name+=Viewport.VelocityLock && Viewport.Target==0 && frame.Cockpit!=null?" forward":" away";
                }else if(arrow.Depth>.02*speed){
                    ctx.DrawEllipse(amber,null,here,4,4);
                    name+=" toward you";
                }
                if(dx>0 && Math.Abs(dy)<24)here=new(here.X,here.Y+25);
            }else ctx.DrawEllipse(amber,null,here,5,5);
            Label(name,here,amber);
        }
        foreach(var pin in frame.Markers)
        {
            if(MapSurvey.IsNearby(pin) || pin.Kind is PinKind.Target or PinKind.Waypoint || (!Coast && pin.Kind!=PinKind.Beacon) ||
                (!Gps && pin.Kind==PinKind.Beacon))continue;
            var p=At(project(pin.Position));
            if(!new Rect(size).Contains(p))continue;
            if(pin.Kind==PinKind.Beacon && pin.TrackId!=0)picks.Add((p,pin.TrackId));
            if(pin.Kind==PinKind.Beacon && !Viewport.Nearby)Drop(pin,p,false);
            var color=pin.Kind==PinKind.Contact?amber:pin.Kind==PinKind.Beacon?Brush.Parse("#9AD9FF"):light;
            ctx.DrawEllipse(color,null,p,4,4);
            if(Labels)
            {
                var label=pin.Label+(pin.Seconds is double t?$"  +{t:0}s":"");
                Label(label,p,color);
            }
        }
    }
}
