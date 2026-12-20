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
        if(__instance.SubScreens.FirstOrDefault(s=>s.Id==Id) is {} tab)title!.SetValue(tab,"Orbital");
    }
    static void Add(TerminalScreenViewModel __instance)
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
        void ActionKey(string name,Action run,Func<string>? display=null)
        {
            var key=new Border { Background=Brush.Parse("#143346"),Margin=new Thickness(3), Padding=new Thickness(13,7),
                Child=new TextBlock { Text=display?.Invoke()??name,FontSize=15,Foreground=Brush.Parse("#DBF5FC") }};
            key.PointerPressed+=(_,e)=>{e.Handled=true;Hooks.Ui(()=>{run();if(display!=null)((TextBlock)key.Child!).Text=display();plot.Refresh();});};
            actions.Children.Add(key);
        }
        var view=plot.Viewport;
        view.CloseUp();
        ActionKey("Nearby",()=>view.CloseUp());
        ActionKey("5 km",()=>view.CloseUp(true));
        ActionKey("Orbit",()=>view.Fit(false));
        ActionKey("System",()=>view.Fit(true));
        ActionKey("Track ship",()=>view.Center(true));
        ActionKey("−",()=>view.Magnify(-1));
        ActionKey("+",()=>view.Magnify(1));
        void Toggle(string label,Func<bool> enabled,Action change)=>ActionKey(label,change,()=>label+(enabled()?" ✓":" –"));
        Toggle("Labels",()=>plot.Labels,()=>plot.Labels=!plot.Labels);
        Toggle("Solo",()=>plot.Solo,()=>plot.Solo=!plot.Solo);
        Toggle("GPS",()=>plot.Gps,()=>plot.Gps=!plot.Gps);
        Toggle("References",()=>plot.Guides,()=>plot.Guides=!plot.Guides);
        Toggle("Drops",()=>plot.Drops,()=>plot.Drops=!plot.Drops);
        Toggle("Ships",()=>plot.Ships,()=>plot.Ships=!plot.Ships);
        Toggle("Bases",()=>plot.Bases,()=>plot.Bases=!plot.Bases);
        Toggle("Asteroids",()=>plot.Rocks,()=>plot.Rocks=!plot.Rocks);
        Toggle("Coast",()=>plot.Coast,()=>plot.Coast=!plot.Coast);
        Toggle("Vectors",()=>plot.Arrows,()=>plot.Arrows=!plot.Arrows);
        ActionKey("Motion",()=>plot.Relative=!plot.Relative,()=>plot.Relative?"Relative velocity":"World velocity");
        ActionKey("Interval",()=>plot.Seconds=plot.Seconds switch{1=>5,5=>10,10=>30,_=>1},()=>$"Arrows · {plot.Seconds} s");
        ActionKey("Reset",()=>{view.Reset();view.CloseUp();});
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
        DockPanel.SetDock(list,Dock.Right);
        root.Children.Add(list);
        root.Children.Add(plot);
        Child=root;
        plot.Changed=()=>{
            Interlocked.Exchange(ref link.Target,view.Target);
            list.IsVisible=view.Nearby;
            if(view.Nearby)UpdateList();
            footer.Text=$"{(view.Nearby?"NEARBY":view.SystemWide?"SYSTEM":"ORBIT")}    {view.Zoom:0.##}×    {(view.Follow?"TRACKING    ":"")}{link.Frame.Status}\nDrag to rotate   ·   Right drag to pan   ·   Scroll to zoom   ·   "+
                (view.Nearby?"Ship ○    Base ■    Asteroid ●    ·    Orbit shows predicted motion":"Green path shows predicted motion");
        };
        NavFrame? previous=null;
        timer.Tick+=(_,_)=>Hooks.Ui(()=>
        {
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
    internal int Seconds=5;
    readonly List<(Point Dot,long Id)> picks=[];
    internal bool VisibleContact(MapPin pin)=>pin.Kind switch{
        PinKind.Ship=>Ships,PinKind.Base=>Bases,PinKind.Asteroid=>Rocks,_=>false};
    internal void SelectContact(long id){
        if(Frame==null || !Frame.Markers.Any(m=>m.TrackId==id && VisibleContact(m)))return;
        if(Viewport.Target==id)Viewport.CloseUp();else Viewport.Focus(id);
        Refresh();
    }
    internal (string Title,string Hint) Details(MapSurvey sample,Action<string,string> stat){
        if(Viewport.Target==0)return sample.Markers.Any(VisibleContact)?
            ("LOADED   /   5 KM","Select a marker or row to follow."):("No visible contacts within 5 km","");
        if(Viewport.Selected(sample) is not {} target)return ("Contact lost","Track ship to clear");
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
        return (target.Label,"Track ship to clear");
    }
    Point? click;
    Point? drag;
    bool pan;
    readonly IBrush light=Brush.Parse("#DAF8FF"),amber=Brush.Parse("#FFC775"),blue=Brush.Parse("#123C58");
    readonly Pen rim=new(Brush.Parse("#4199BC"),2), coast=new(Brush.Parse("#65F2D1"),3.5),
        far=new(Brush.Parse("#4794A4"),2),guide=new(Brush.Parse("#345872"),1.3);
    internal void Refresh(){
        if(Frame is {} frame && Viewport.Selected(frame) is {} pin && !VisibleContact(pin))Viewport.CloseUp();
        InvalidateVisual();Changed?.Invoke();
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
            Viewport.Magnify(e.Delta.Y,new(p.X-Bounds.Width/2,p.Y-Bounds.Height/2));
            e.Handled=true;Refresh();
        };
    }
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        Hooks.Ui(()=>DrawMap(context));
    }
    internal static string Distance(double m)=>m>=1000?$"{m/1000:0.##} km":$"{m:0.#} m";
    void DrawMap(DrawingContext ctx)
    {
        picks.Clear();
        var size=Bounds.Size;
        ctx.FillRectangle(Brush.Parse("#071725"),new Rect(size));
        if(Frame is not MapSurvey frame || size.Width<1 || size.Height<1)return;
        bool solo=Solo && Viewport.Selected(frame)!=null;
        bool Visible(MapPin pin)=>MapSurvey.IsNearby(pin)?VisibleContact(pin):
            pin.Kind==PinKind.Beacon?Gps:pin.Kind==PinKind.Waypoint || Coast;
        var project=Viewport.Project(frame,size.Width,size.Height,out var scale,Visible,Coast);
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

        if(Guides)
        {
            double range=Unit(.47*Math.Min(size.Width,size.Height)/scale);
            double aspect=Math.Max(.008,Math.Abs(Math.Cos(Viewport.Camera.Tilt)));
            for(int j=1;j<=4;j++){
                double r=range*j/2*scale;
                ctx.DrawEllipse(null,guide,center,r,r*aspect);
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
                ctx.DrawLine(rim,observer,foot);
                ctx.DrawEllipse(null,rim,foot,4,4);
            }
        }
        // Limit complexity on VRage's shared vector page. Decimate only the
        // displayed polyline, leaving the full prediction and event times intact.
        if(!Viewport.Nearby && frame.Radius>0 && radius<8*Math.Max(size.Width,size.Height))
        {
            ctx.DrawEllipse(blue,rim,center,radius,radius);
            ctx.DrawEllipse(null,far,center,radius,radius*Math.Max(.03,Math.Abs(Math.Cos(Viewport.Camera.Tilt))));
            ctx.DrawEllipse(null,far,center,radius*.36,radius);
        }
        int steps=Viewport.Nearby || !Coast?0:Math.Min(64,frame.Coast.Length-1);
        for(int i=0;i<steps;i++)
        {
            var a=project(frame.Coast[i*(frame.Coast.Length-1)/steps]);
            var b=project(frame.Coast[(i+1)*(frame.Coast.Length-1)/steps]);
            if(double.Hypot(a.Point.X-b.Point.X,a.Point.Y-b.Point.Y)>.1)
                ctx.DrawLine(a.BehindPlanet?far:coast,At(a),At(b));
        }
        var here=At(project(frame.Observer));
        if(new Rect(size).Contains(here)){
            ctx.DrawEllipse(amber,null,here,5,5);
            ctx.DrawEllipse(null,new Pen(amber,2.5),here,10,10);
            Label(frame.Markers.FirstOrDefault(m=>m.Kind==PinKind.Target).Label??"You",here,amber);
        }
        if(!Viewport.Nearby && frame.Radius>0 && Guides && new Rect(size).Contains(center))Label("Primary",center,light);
        int index=0;
        var vectorPen=new Pen(Brush.Parse("#B6F86E"),2.3);
        var dropPen=new Pen(Brush.Parse("#669FC4"),1.7);
        void Drop(MapPin pin,Point p,bool focus){
            if(!Drops || Math.Abs(pin.Position.Z-origin.Z)<.01)return;
            var foot=At(project(new(pin.Position.X,pin.Position.Y,origin.Z)));
            var pen=focus?coast:dropPen;
            ctx.DrawLine(pen,p,foot);
            ctx.DrawEllipse(null,pen,foot,3,3);
        }
        foreach(var pin in frame.Markers.Where(VisibleContact)){
            ++index;
            if(solo && pin.TrackId!=Viewport.Target)continue;
            var p=At(project(pin.Position));
            if(!new Rect(size).Contains(p))continue;
            if(pin.TrackId!=0)picks.Add((p,pin.TrackId));
            bool focus=pin.TrackId!=0 && pin.TrackId==Viewport.Target;
            Drop(pin,p,focus);
            if(focus)ctx.DrawEllipse(null,coast,p,12,12);
            if(Arrows && frame.Arrow(pin,Relative,Seconds) is {} end){
                var tip=At(project(end));
                double dx=tip.X-p.X,dy=tip.Y-p.Y;
                double length=double.Hypot(dx,dy);
                if(length>.5){
                    ctx.DrawLine(vectorPen,p,tip);
                    double h=Math.Min(.42,8/length),w=h*.52;
                    ctx.DrawLine(vectorPen,tip,new(tip.X-dx*h+dy*w,tip.Y-dy*h-dx*w));
                    ctx.DrawLine(vectorPen,tip,new(tip.X-dx*h-dy*w,tip.Y-dy*h+dx*w));
                }
            }
            var color=pin.Kind switch{PinKind.Base=>Brushes.Turquoise,PinKind.Asteroid=>Brushes.SandyBrown,_=>light};
            if(pin.Kind==PinKind.Base)ctx.FillRectangle(color,new Rect(p.X-5,p.Y-5,10,10));
            else if(pin.Kind==PinKind.Ship)ctx.DrawEllipse(null,new Pen(color,2.5),p,5,5);
            else ctx.DrawEllipse(color,null,p,6,6);
            if(Labels && Viewport.Nearby)Label($"{index}   {pin.Label}",p,color);
        }
        if(solo)return;
        int count=0;
        foreach(var pin in frame.Markers.OrderBy(p=>p.Kind==PinKind.Waypoint))
        {
            if(MapSurvey.IsNearby(pin) || pin.Kind==PinKind.Target || (!Coast && pin.Kind is not (PinKind.Beacon or PinKind.Waypoint)) || (!Viewport.SystemWide && pin.Kind==PinKind.Waypoint) ||
                (!Gps && pin.Kind==PinKind.Beacon))continue;
            var p=At(project(pin.Position));
            if(!new Rect(size).Contains(p))continue;
            if(pin.Kind==PinKind.Beacon && !Viewport.Nearby)Drop(pin,p,false);
            var color=pin.Kind==PinKind.Contact?amber:pin.Kind==PinKind.Beacon?Brush.Parse("#9AD9FF"):light;
            ctx.DrawEllipse(color,null,p,4,4);
            if(Labels)
            {
                var label=pin.Label+(pin.Seconds is double t?$"  +{t:0}s":"");
                Label(label,p,color);
            }
            if(++count>=18)break;
        }
    }
}
