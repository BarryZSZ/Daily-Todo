using System;
using System.Linq;
using System.Collections.Generic;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

public sealed class PeriodCounts
{
    public readonly int[] Total=new int[4];
    public readonly int[] Done=new int[4];

    public static PeriodCounts Read(string folder, DateTime first, DateTime last, DateTime today)
    {
        var result=new PeriodCounts();
        var end=last.Date<today.Date ? last.Date : today.Date;
        var occurrences=new Dictionary<string,XElement>();
        for (var date=first.Date;date<=end;) {
            try {
                foreach (var item in TaskStore.Read(folder,date).Elements("task")) {
                    string id=(string)item.Attribute("occurrence");
                    XElement prior;
                    // Completion during the period wins. Otherwise use the latest
                    // record, so changing the level cannot create an extra count.
                    if (!occurrences.TryGetValue(id,out prior) || !(bool)prior.Attribute("done") ||
                        (bool)item.Attribute("done")) occurrences[id]=item;
                }
            } catch (Exception ex) {
                throw new System.IO.InvalidDataException(date.ToString("yyyy年M月d日")+"的清单无法读取，暂无法统计。"+ex.Message,ex);
            }
            if (date==end) break;
            date=date.AddDays(1);
        }
        foreach (var item in occurrences.Values) {
            int index=TaskStore.Level(item)-1;
            result.Total[index]++;
            if ((bool)item.Attribute("done")) result.Done[index]++;
        }
        return result;
    }
}

public sealed partial class Daily
{
    static readonly string[] LevelColors = {"#B62543","#9D5107","#2059A2","#256450"};
    static Brush PriorityBrush(int index)
    {
        return (Brush)new BrushConverter().ConvertFromString(LevelColors[index]);
    }

    bool showingStats, monthStats;
    DateTime focusDate;

    void SetupStats()
    {
        Find<Button>("Stats").Click += delegate {
            focusDate=day.SelectedDate.Value;
            monthStats=mode==Mode.Month;
            showingStats=true;
            Find<DockPanel>("Body").IsEnabled=false;
            Find<Border>("StatsPanel").Visibility=Visibility.Visible;
            RenderStats();
            Find<Button>("CloseStats").Focus();
        };
        Find<Button>("CloseStats").Click += delegate { CloseStats(); };
        View.PreviewKeyDown += (s,e) => {
            if (showingStats && e.Key==Key.Escape) { CloseStats(); e.Handled=true; }
        };
        Find<Button>("StatsWeek").Click += delegate { monthStats=false; RenderStats(); };
        Find<Button>("StatsMonth").Click += delegate { monthStats=true; RenderStats(); };
        Find<Button>("StatsNext").Click += delegate { ShiftStats(1); };
        Find<Button>("StatsPrev").Click += delegate { ShiftStats(-1); };
    }

    void CloseStats()
    {
        showingStats=false;
        Find<Border>("StatsPanel").Visibility=Visibility.Collapsed;
        Find<DockPanel>("Body").IsEnabled=true;
        Find<Button>("Stats").Focus();
    }

    void ShiftStats(int step)
    {
        if (monthStats) focusDate=focusDate.AddMonths(step);
        else {
            var offset=step*7;
            focusDate=(DateTime.MaxValue-focusDate).Days<offset ? DateTime.MaxValue.Date : focusDate.AddDays(offset);
        }
        RenderStats();
    }

    void RenderStats()
    {
        Highlight(Find<Button>("StatsWeek"),!monthStats);
        Highlight(Find<Button>("StatsMonth"),monthStats);
        DateTime first=monthStats ? new DateTime(focusDate.Year,focusDate.Month,1) :
            focusDate.AddDays(-(((int)focusDate.DayOfWeek+6)%7));
        int length=monthStats ? DateTime.DaysInMonth(first.Year,first.Month) :
            Math.Min(7,(DateTime.MaxValue-first).Days+1);
        var last=first.AddDays(length-1);
        var cutoff=DateTime.Today;
        bool current=first<=cutoff && cutoff<=last;
        bool future=first>cutoff;
        var end=current ? cutoff : last;
        Find<Button>("StatsPrev").IsEnabled=first>day.DisplayDateStart.Value;
        Find<Button>("StatsNext").IsEnabled=last<cutoff;
        Find<TextBlock>("StatsRange").Text=monthStats && !current ? first.ToString("yyyy年M月") :
            first.ToString("yyyy.MM.dd")+" – "+end.ToString(first.Year==end.Year ? "MM.dd" : "yyyy.MM.dd");
        Find<TextBlock>("StatsNote").Text=future ? "该时段尚未开始，未来任务不计入统计。" :
            (current ? "截至今天，未计入未来任务。" : "")+
            "同一任务连续顺延只计一次，重复任务按每次计划分别计算。";
        var error=Find<TextBlock>("StatsError");
        var charts=Find<StackPanel>("StatsCharts");
        Find<ScrollViewer>("StatsScroll").ScrollToTop();
        PeriodCounts counts;
        try {
            counts=PeriodCounts.Read(folder,first,last,cutoff);
        } catch (Exception ex) {
            charts.Visibility=Visibility.Collapsed;
            error.Text=ex.Message;
            error.Visibility=Visibility.Visible;
            return;
        }
        var totals=counts.Total;
        var done=counts.Done;
        error.Visibility=Visibility.Collapsed;
        charts.Visibility=Visibility.Visible;
        int n=totals.Sum(), completed=done.Sum();
        Find<TextBlock>("StatsTotal").Text="总任务 "+n;
        Find<TextBlock>("StatsDone").Text="已完成  "+completed;
        Find<TextBlock>("StatsOpen").Text="未完成  "+(n-completed);
        Find<TextBlock>("StatsRate").Text=n==0 ? "暂无任务" : "完成率 "+(100.0*completed/n).ToString("0.#")+"%";
        DrawPie(completed,n);
        var group=Find<UniformGrid>("StatsBars");
        group.Children.Clear();
        int max=Math.Max(1,totals.Max());
        for (int i=0;i<4;i++) {
            var brush=PriorityBrush(i);
            int total=totals[i], count=done[i];
            var column=new StackPanel { ToolTip=(i+1)+" 级 · 已完成 "+count+"，未完成 "+(total-count) };
            var label=new TextBlock { Text=count+" / "+total, FontSize=13, FontWeight=FontWeights.SemiBold };
            AutomationProperties.SetAutomationId(label,"LevelCount"+(i+1));
            column.Children.Add(new Viewbox { Child=label,Height=20,StretchDirection=StretchDirection.DownOnly });
            var plot=new Grid {Height=104,Margin=new Thickness(0,5,0,0)};
            plot.Children.Add(new Border {Height=1,VerticalAlignment=VerticalAlignment.Bottom,Background=Brushes.LightGray});
            var bar=new Grid {Width=32,Height=100.0*total/max,VerticalAlignment=VerticalAlignment.Bottom};
            bar.Children.Add(new Rectangle {Fill=brush,Opacity=.23});
            bar.Children.Add(new Rectangle {Fill=brush,Height=100.0*count/max,VerticalAlignment=VerticalAlignment.Bottom});
            plot.Children.Add(bar);
            column.Children.Add(plot);
            column.Children.Add(new TextBlock {Text=(i+1)+" 级",FontWeight=FontWeights.SemiBold,
                Foreground=brush,FontSize=13,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(0,6,0,0)});
            group.Children.Add(column);
        }
    }

    void DrawPie(int done,int total)
    {
        var pie=Find<Grid>("StatsPie");
        pie.Children.Clear();
        var teal=new SolidColorBrush(Color.FromRgb(16,115,107));
        var open=new SolidColorBrush(Color.FromRgb(191,212,220));
        pie.Children.Add(new Ellipse { Fill=total==0 ? Brushes.WhiteSmoke : done==total ? teal : open,
            ToolTip=total==0 ? "暂无任务" : done==total ? "全部完成" : "未完成 "+(total-done) });
        if (done==0 || done==total) return;
        double angle=2*Math.PI*done/total;
        var figure=new PathFigure { StartPoint=new Point(54,54), IsClosed=true };
        figure.Segments.Add(new LineSegment(new Point(54,0),true));
        figure.Segments.Add(new ArcSegment(new Point(54+54*Math.Sin(angle),54-54*Math.Cos(angle)),
            new Size(54,54),0,angle>Math.PI,SweepDirection.Clockwise,true));
        pie.Children.Add(new Path {Data=new PathGeometry(new[]{figure}),Fill=teal,ToolTip="已完成 "+done});
    }
}
