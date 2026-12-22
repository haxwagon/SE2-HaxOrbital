using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace HaxOrbital.Game;

// Created and updated only by the map's UI thread.
internal sealed class FlightPanel : Border
{
    readonly StackPanel rows=new(){Spacing=5};
    readonly List<(DockPanel Row, TextBlock Key, TextBlock Value)> cells=[];
    readonly TextBlock status=Text("",17);
    readonly TextBlock note=Text("",14);
    FlightFrame? displayed;
    bool stale;
    int count;

    static TextBlock Text(string text,int size)=>new(){Text=text,FontSize=size,
        Foreground=Brushes.White,TextWrapping=TextWrapping.Wrap};

    public FlightPanel()
    {
        Width=318;
        Background=Brush.Parse("#0E2537");
        Padding=new Thickness(14);
        var stack=new StackPanel{Spacing=10};
        var title=Text("ORBITAL FLIGHT",16);
        title.Foreground=Brush.Parse("#62E4EF");
        stack.Children.Add(title);
        stack.Children.Add(status);
        note.Foreground=Brushes.LightBlue;
        stack.Children.Add(note);
        stack.Children.Add(rows);
        Child=new ScrollViewer{Content=stack};
        Refresh();
    }

    void Row(string label,string value)
    {
        if(count==cells.Count)
        {
            var line=new DockPanel();
            var key=Text("",15);
            key.Foreground=Brushes.LightBlue;
            key.Margin=new Thickness(0,0,8,0);
            var right=Text("",15);
            right.TextAlignment=TextAlignment.Right;
            DockPanel.SetDock(key,Dock.Left);
            line.Children.Add(key);
            line.Children.Add(right);
            cells.Add((line,key,right));
            rows.Children.Add(line);
        }
        var cell=cells[count++];
        cell.Key.Text=label;
        cell.Value.Text=value;
        cell.Row.IsVisible=true;
    }

    internal void Refresh()
    {
        var frame=FlightServer.Latest;
        bool expired=frame.At!=0 && Environment.TickCount64-frame.At>1500;
        if(displayed==frame && expired==stale)return;
        displayed=frame;
        stale=expired;
        status.Text=expired?"Paused or telemetry stale":frame.Status;
        status.Foreground=expired || frame.Affected<0?Brushes.Orange:frame.Active?Brushes.LightGreen:Brushes.White;
        note.Text=frame.Affected<0?"":"Gravity acts on free bodies, including drifting suits. Turn dampeners off to coast. Forecasts assume one primary and no drag.";
        count=0;
        if(!expired && frame.Affected>=0)Row("Free bodies / grids",$"{frame.FreeBodies} / {frame.Affected}");
        if(!expired && frame.Limit>0)
        {
            Row("Primary",frame.Primary);
            Row("Altitude",Km(frame.State.Position.Length-frame.Range.Reference));
            Row(frame.Suit?"Suit mass":"Ship mass",$"{frame.Mass:N0} kg");
            Row("Speed",$"{frame.State.Velocity.Length:N1} m/s");
            Row("Peak measured",$"{frame.PeakSpeed:N1} m/s");
            if(!frame.Suit)Row("Stock limit",$"{frame.Stock:N0} m/s");
            Row("Requested limit",$"{frame.Limit:N0} m/s");
            Row("Gravity scale",$"{frame.Range.GravityScale:0.##}×");
            Row("Stock gravity",$"{frame.Gravity:N4} m/s²");
            Row("Net gravity",frame.NetGravity is >0 and <.001
                ?$"{frame.NetGravity*1e6:N2} µm/s²":$"{frame.NetGravity:N4} m/s²");
            Row("Pull",Hax.Map.FlightDirector.GravityReading(frame.NetGravity));
            Row("Thrust",$"{frame.Thrust/1000:N1} kN");
            var model=frame.Range;
            double radius=frame.State.Position.Length;
            Row("Above hills",Km(radius-model.Hills));
            Row("Above forecast limit",Km(radius-model.Boundary));
            if(frame.Guide is {} guide)
            {
                var e=guide.Elements;
                Row("Radial",$"{guide.RadialSpeed:+0.0;-0.0;0.0} m/s");
                Row("Tangential",$"{guide.TangentialSpeed:N1} m/s");
                Row("Circular target",$"{guide.CircularSpeed:N1} m/s");
                Row("Circularize Δv",$"{guide.CircularDeltaV:N1} m/s");
                Row("Primary gravity",$"{model.Model.Gravity(frame.State.Position).Length:N3} m/s²");
                if(guide.Clearance>0 && frame.Active)
                {
                    Row("Orbit",e.Kind.ToString());
                    Row("Eccentricity",$"{e.Eccentricity:F4}");
                    bool Reachable(double? t)=>guide.Handoff==null || t<guide.Handoff;
                    if(Reachable(e.TimeToPeriapsis))Row("PE above hills",Km(e.Periapsis-model.Hills));
                    if(e.Apoapsis is {} ap && Reachable(e.TimeToApoapsis))Row("AP above hills",Km(ap-model.Hills));
                    if(e.TimeToPeriapsis is {} peTime && Reachable(peTime))Row("To PE",Duration(peTime));
                    if(e.TimeToApoapsis is {} apTime && Reachable(apTime))Row("To AP",Duration(apTime));
                    if(guide.Handoff is {} edge)Row("Forecast ends in",Duration(edge));
                    else if(e.Period is {} period)Row("Period",Duration(period));
                }
                if(frame.Report is {} report)
                {
                    Row("Coasting",Duration(frame.CoastTime));
                    Row("Full orbits",$"{report.Revolutions}");
                    Row("Radius error",$"{report.MaxRelativeRadialError:P3}");
                    if(report.LastPeriod is {} observed)
                    {
                        Row("Last period",Duration(observed));
                        Row("Period error",$"{report.MaxRelativePeriodError:P3}");
                        Row("Two-orbit test",report.MeetsTarget?"Pass":report.Revolutions<2?"Measuring":"Outside 1%");
                    }
                }
            }
        }
        for(int i=count;i<cells.Count;i++)cells[i].Row.IsVisible=false;
    }
    static string Km(double value)=>$"{value/1000:N3} km";
    static string Duration(double seconds)=>seconds<60?$"{seconds:F1} s":$"{Math.Floor(seconds/60):N0}m {Math.Floor(seconds%60):00}s";
}
