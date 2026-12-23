using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Globalization;

public sealed partial class Daily
{
    public readonly Window View;
    readonly DatePicker day;
    readonly TextBox entry;
    readonly Button add;
    readonly StackPanel rows;
    readonly TextBlock status;
    readonly string folder;
    string path;
    XElement list;
    XElement editing;
    ComboBox newLevel;
    string draft;
    int draftLevel;
    string repeat="", draftRepeat="", pendingRule="";
    bool choosingRule;
    bool confirming;
    DateTime today = DateTime.Today;
    enum Mode { Day, Week, Month }
    Mode mode;
    static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(10,103,96));
    static readonly Brush Frost = new SolidColorBrush(Color.FromArgb(221,248,254,255));
    static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(15,67,69));

    T Find<T>(string name) where T : class { return View.FindName(name) as T; }

    public Daily(string directory)
    {
        folder = directory;
        using (var stream = typeof(Daily).Assembly.GetManifestResourceStream("Main.xaml"))
            View = (Window)XamlReader.Load(stream);
        using (var stream = typeof(Daily).Assembly.GetManifestResourceStream("Daily-Todo.png"))
        {
            var icon = new BitmapImage();
            icon.BeginInit();
            icon.CacheOption = BitmapCacheOption.OnLoad;
            icon.StreamSource = stream;
            icon.EndInit();
            icon.Freeze();
            View.Icon = icon;
            Find<Image>("AppIcon").Source = icon;
        }
        day = Find<DatePicker>("Day");
        entry = Find<TextBox>("Entry");
        add = Find<Button>("Add");
        rows = Find<StackPanel>("Rows");
        status = Find<TextBlock>("Status");
        newLevel = LevelPicker(2,"NewPriority");
        SetupRepeat();
        SetupStats();
        Find<ContentControl>("NewLevel").Content = newLevel;
        Find<Button>("CancelEdit").Click += delegate { EndEdit(); };
        View.PreviewKeyDown += (s,e) => {
            if (choosingRule) {
                if (e.Key==Key.Escape) { CloseRule(false); e.Handled=true; }
                return;
            }
            if (editing != null && e.Key == Key.Escape && !newLevel.IsDropDownOpen) {
                EndEdit(); e.Handled=true;
            }
        };
        View.Closing += (s,e) => {
            if (editing != null) {
                e.Cancel=true;
                status.Text = "请先保存或取消编辑再退出";
            }
        };
        SetupAppearance();
        day.DisplayDateStart = new DateTime(1900,1,1);
        day.DisplayDateEnd = new DateTime(9999,12,31);
        day.SelectedDateChanged += delegate {
            if (!day.SelectedDate.HasValue) { day.SelectedDate = DateTime.Today; return; }
            Load();
        };
        Find<Button>("DailyMode").Click += delegate { Switch(Mode.Day); };
        Find<Button>("WeeklyMode").Click += delegate { Switch(Mode.Week); };
        Find<Button>("MonthlyMode").Click += delegate { Switch(Mode.Month); };
        Find<Button>("Prev").Click += delegate { Move(-1); };
        Find<Button>("Next").Click += delegate { Move(1); };
        Find<Button>("Today").Click += delegate { day.SelectedDate = DateTime.Today; };
        Find<Button>("Tomorrow").Click += delegate { day.SelectedDate = DateTime.Today.AddDays(1); entry.Focus(); };
        entry.TextChanged += delegate { UpdateInput(); };
        entry.KeyDown += (s,e) => {
            if (e.Key == Key.Return) { e.Handled = true; Append(); }
        };
        add.Click += delegate { Append(); };
        day.SelectedDate = today;
        Advance(today);
        Find<Button>("Exit").Click += delegate { View.Close(); };
        DesktopWidget.Attach(View, folder);
        var glint = Find<Border>("Glint");
        var glow = ((RadialGradientBrush)glint.Background).Clone();
        glint.Background = glow;
        View.MouseMove += (s,e) => {
            if (e.LeftButton == MouseButtonState.Pressed || View.ActualWidth <= 0 || View.ActualHeight <= 0) return;
            var p = e.GetPosition(View);
            glow.Center = glow.GradientOrigin = new Point(p.X/View.ActualWidth,p.Y/View.ActualHeight);
        };
        View.MouseLeave += delegate { glow.Center = glow.GradientOrigin = new Point(.15,.05); };
        var scroller = Find<ScrollViewer>("CalendarScroll");
        scroller.ScrollChanged += delegate {
            Find<UniformGrid>("Weekdays").Margin = new Thickness(0,0,
                Math.Max(0,scroller.ActualWidth-scroller.ViewportWidth),0);
        };
        View.SizeChanged += delegate { Layout(); };
        Layout();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        timer.Tick += delegate {
            var now = DateTime.Today;
            if (today != now && editing == null && !confirming && !choosingRule) {
                Advance(now);
                if (showingStats) RenderStats();
            }
        };
        View.Closed += delegate { timer.Stop(); };
        timer.Start();
    }

    void Advance(DateTime now)
    {
        bool follow = day.SelectedDate == today && entry.Text.Length == 0;
        var prior = today;
        today = now;
        try {
            int copied = TaskStore.Advance(folder,now);
            if (follow && day.SelectedDate != now) day.SelectedDate = now;
            else if (day.SelectedDate >= prior && day.SelectedDate <= now) Load();
            else Calendar();
            if (copied > 0) status.Text = "已顺延 " + copied + " 条待办到 " + now.ToString("M月d日");
        } catch (Exception ex) {
            Load();
            status.Text = "自动顺延失败，请检查数据后重启。" + ex.Message;
        }
    }

    void Switch(Mode value)
    {
        mode = value;
        Calendar();
    }

    void Layout()
    {
        double w = View.ActualWidth > 0 ? View.ActualWidth : View.Width;
        double h = View.ActualHeight > 0 ? View.ActualHeight : View.Height;
        if (Double.IsNaN(w) || Double.IsNaN(h)) return;
        var calendar = Find<DockPanel>("CalendarPanel");
        bool wide = mode == Mode.Month && w >= 700;
        calendar.Visibility = mode == Mode.Day || editingLook ? Visibility.Collapsed : Visibility.Visible;
        DockPanel.SetDock(calendar, wide ? Dock.Left : Dock.Top);
        calendar.Width = wide ? Math.Min(510,w*0.48) : Double.NaN;
        calendar.Margin = wide ? new Thickness(0,0,14,0) : new Thickness(0,0,0,8);
        int rowsFit = Math.Max(2,(int)Math.Floor((h-326)/38));
        calendar.MaxHeight = wide ? Double.PositiveInfinity : 20 + 38 * rowsFit;
        bool compact = w < 380 || h < 500;
        Find<DockPanel>("Body").Margin = new Thickness(compact ? 10 : 16);
        Find<ProgressBar>("Progress").Margin = compact ? new Thickness(0,6,0,8) : new Thickness(0,12,0,14);
        Find<TextBlock>("Hint").Text = day.SelectedDate.Value.ToString("M月d日") +
            (w < 430 || wide ? " · 输入待办" : " · 输入待办，回车添加");
    }

    void Move(int step)
    {
        var date = day.SelectedDate.Value;
        day.SelectedDate = mode == Mode.Month ? date.AddMonths(step) : date.AddDays(mode == Mode.Week ? 7*step : step);
    }

    void Highlight(Button b, bool active)
    {
        b.Background = active ? Accent : Frost;
        b.Foreground = active ? Brushes.White : Ink;
    }

    void Calendar()
    {
        Highlight(Find<Button>("DailyMode"), mode == Mode.Day);
        Highlight(Find<Button>("WeeklyMode"), mode == Mode.Week);
        Highlight(Find<Button>("MonthlyMode"), mode == Mode.Month);
        var date = day.SelectedDate.Value;
        var first = mode == Mode.Month ? new DateTime(date.Year,date.Month,1) : date;
        int offset = ((int)first.DayOfWeek + 6) % 7;
        int length = mode == Mode.Month ? DateTime.DaysInMonth(date.Year,date.Month) : 7;
        if (mode == Mode.Week) { first = date.AddDays(-offset); offset = 0; }
        var prev = Find<Button>("Prev");
        var next = Find<Button>("Next");
        string unit = mode == Mode.Month ? "月" : mode == Mode.Week ? "周" : "天";
        prev.ToolTip = "上一" + unit;
        next.ToolTip = "下一" + unit;
        prev.IsEnabled = first > day.DisplayDateStart.Value;
        next.IsEnabled = (day.DisplayDateEnd.Value - first).Days >= (mode == Mode.Day ? 1 : length);
        Layout();
        var grid = Find<UniformGrid>("Dates");
        grid.Children.Clear();
        grid.Visibility = mode == Mode.Day ? Visibility.Collapsed : Visibility.Visible;
        if (mode == Mode.Day) return;
        for (int i=0; i<offset; ++i) grid.Children.Add(new Border());
        for (int i=0; i<length && i <= (DateTime.MaxValue-first).Days; ++i) {
            DateTime d = first.AddDays(i);
            var b = new Button { Margin = new Thickness(2), Padding = new Thickness(0), FontSize = 13,
                Height = 34, FontWeight = d == today ? FontWeights.Bold : FontWeights.Normal };
            Highlight(b, d == date);
            if (d == today && d != date) b.Background = new SolidColorBrush(Color.FromRgb(211,239,233));
            string title = mode == Mode.Week ? d.ToString("M/d") : d.Day.ToString();
            if (d == today) title = "今 " + d.Day;
            string summary = "";
            try {
                var data = d == date ? list : TaskStore.Read(folder,d);
                if (data == null) throw new InvalidDataException();
                var items = Ordered(data).ToArray();
                summary = items.Count(t => (bool)t.Attribute("done")) + "/" + items.Length;
                b.ToolTip = d.ToString("M月d日") + (items.Length == 0 ? "  暂无待办" :
                    "\n" + String.Join("\n", items.Take(5).Select(t => ((bool)t.Attribute("done") ? "✓ " : "· ") +
                        (t.Value.Length > 24 ? t.Value.Substring(0,24) + "…" : t.Value))));
            } catch (Exception) { summary = "!"; b.ToolTip = "该日清单读取失败"; }
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = title, HorizontalAlignment = HorizontalAlignment.Center });
            if (summary.Length > 0) lines.Children.Add(new TextBlock { Text = summary, FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center });
            b.Content = new Viewbox { Child = lines, StretchDirection = StretchDirection.DownOnly };
            AutomationProperties.SetAutomationId(b, "Date" + d.ToString("yyyyMMdd",CultureInfo.InvariantCulture));
            AutomationProperties.SetName(b, title + " " + summary);
            b.Click += delegate { day.SelectedDate = d; };
            grid.Children.Add(b);
            if (d == date) b.Loaded += delegate { b.BringIntoView(); };
        }
    }

    void UpdateInput()
    {
        Find<TextBlock>("Hint").Visibility = entry.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
        add.IsEnabled = list != null && !String.IsNullOrWhiteSpace(entry.Text);
    }

    void Load()
    {
        var date = day.SelectedDate.Value;
        path = TaskStore.FileFor(folder,date);
        rows.Children.Clear();
        list = null;
        try {
            list = TaskStore.Read(folder,date);
            status.Text = "更改自动保存在本机";
        } catch (Exception ex) { status.Text = "读取失败，已暂停写入。" + ex.Message; }
        entry.IsEnabled = list != null;
        UpdateInput();
        Summary();
        Find<ScrollViewer>("Scroll").ScrollToTop();
    }

    bool Save(XElement rollback=null)
    {
        try {
            TaskStore.Write(path,list);
            status.Text = "已保存到本机";
            return true;
        } catch (Exception ex) {
            if (rollback!=null) {
                int index=editing==null ? -1 : list.Elements("task").TakeWhile(x=>x!=editing).Count();
                list=rollback;
                if (index>=0) editing=list.Elements("task").ElementAt(index);
                Summary();
            }
            status.Text = "保存失败，本次更改未生效。" + ex.Message;
            return false;
        }
    }

    void Append()
    {
        if (!add.IsEnabled) return;
        var rollback = new XElement(list);
        if (editing != null) {
            editing.Value = entry.Text.Trim();
            editing.SetAttributeValue("priority",newLevel.SelectedIndex+1);
            TaskStore.SetRule(editing,repeat);
            if (!Save(rollback)) return;
            var changed = editing;
            EndEdit();
            Summary(changed);
            return;
        }
        var item = new XElement("task", new XAttribute("done", false),
            new XAttribute("occurrence",Guid.NewGuid().ToString("N")),
            new XAttribute("priority",newLevel.SelectedIndex+1), entry.Text.Trim());
        list.Add(item);
        TaskStore.SetRule(item,repeat);
        if (!Save(rollback)) return;
        entry.Clear();
        SetRepeat("");
        newLevel.SelectedIndex=1;
        Summary(item);
        entry.Focus();
    }

    static System.Collections.Generic.IEnumerable<XElement> Ordered(XElement data)
    {
        // LINQ's stable sort retains the XML insertion order within each level.
        return data.Elements("task").OrderBy(t => (bool)t.Attribute("done")).ThenBy(TaskStore.Level);
    }

    void Summary(XElement reveal = null)
    {
        Calendar();
        rows.Children.Clear();
        int n = list == null ? 0 : list.Elements("task").Count();
        int done = list == null ? 0 : list.Elements("task").Count(x => (bool)x.Attribute("done"));
        if (n > 0) foreach (var group in Ordered(list).GroupBy(t => (bool)t.Attribute("done"))) {
            var title = new TextBlock { Text = (group.Key ? "已完成" : "未完成") + "  " + group.Count(),
                FontSize=12, FontWeight=FontWeights.SemiBold, Foreground=Ink };
            AutomationProperties.SetAutomationId(title,group.Key ? "Completed" : "Pending");
            rows.Children.Add(new Border { Background=Frost, CornerRadius=new CornerRadius(10),
                HorizontalAlignment=HorizontalAlignment.Left, Padding=new Thickness(9,2,9,2),
                Margin=new Thickness(0,0,0,5), Child=title });
            foreach (var item in group) {
                var row=CreateRow(item);
                if (item==reveal) row.Loaded += delegate { row.BringIntoView(); };
            }
        }
        Find<TextBlock>("Count").Text = list == null ? "" : "已完成 " + done + " / " + n;
        Find<ProgressBar>("Progress").Value = n == 0 ? 0 : 100.0 * done / n;
        Find<Border>("Empty").Visibility = n == 0 && list != null ? Visibility.Visible : Visibility.Hidden;
    }

    static string Describe(string pattern)
    {
        if (String.IsNullOrEmpty(pattern)) return "不重复";
        if (pattern=="D") return "每天";
        if (pattern.StartsWith("W:"))
            return "每周"+String.Join("、",pattern.Substring(2).Split(',').Select(n=>"一二三四五六日"[int.Parse(n)-1].ToString()));
        return "每月"+pattern.Substring(2).Replace(",","、")+"日";
    }

    void SetRepeat(string value)
    {
        repeat=value;
        var button=Find<Button>("Repeat");
        button.Content=value.StartsWith("W:") ? "每周" : value.StartsWith("M:") ? "每月" : Describe(value);
        button.ToolTip=Describe(value)+" · 点击修改重复规则";
        Highlight(button,value!="");
    }

    void SetupRepeat()
    {
        Find<Button>("Repeat").Click += delegate {
            choosingRule=true;
            Find<DockPanel>("Body").IsEnabled=false;
            Find<Border>("RulePanel").Visibility=Visibility.Visible;
            ChoosePattern(repeat);
            Find<Button>("Once").Focus();
        };
        Find<Button>("Once").Click += delegate { ChoosePattern(""); };
        Find<Button>("DailyRule").Click += delegate { ChoosePattern("D"); };
        Find<Button>("WeeklyRule").Click += delegate {
            ChoosePattern("W:"+(((int)day.SelectedDate.Value.DayOfWeek+6)%7+1));
        };
        Find<Button>("MonthlyRule").Click += delegate { ChoosePattern("M:"+day.SelectedDate.Value.Day); };
        Find<Button>("AcceptRule").Click += delegate { CloseRule(true); };
        Find<Button>("CancelRule").Click += delegate { CloseRule(false); };
        SetRepeat("");
    }

    void ChoosePattern(string pattern)
    {
        pendingRule=pattern;
        bool weekly=pattern.StartsWith("W:"), monthly=pattern.StartsWith("M:");
        Highlight(Find<Button>("Once"),pattern=="");
        Highlight(Find<Button>("DailyRule"),pattern=="D");
        Highlight(Find<Button>("WeeklyRule"),weekly);
        Highlight(Find<Button>("MonthlyRule"),monthly);
        var grid=Find<UniformGrid>("Choices");
        grid.Children.Clear();
        if (weekly || monthly) {
            var selected=pattern.Substring(2).Split(',').Where(s=>s!="").Select(int.Parse).ToList();
            for (int i=1;i<=(weekly?7:31);i++) {
                int n=i;
                var b=new Button {Content=weekly?"一二三四五六日"[i-1].ToString():i.ToString(),
                    FontSize=13,Padding=new Thickness(0,5,0,5),Margin=new Thickness(2)};
                AutomationProperties.SetAutomationId(b,"Choice"+i);
                Highlight(b,selected.Contains(i));
                b.Click += delegate {
                    if (!selected.Remove(n)) selected.Add(n);
                    selected.Sort();
                    Highlight(b,selected.Contains(n));
                    pendingRule=(weekly?"W:":"M:")+String.Join(",",selected);
                    Find<Button>("AcceptRule").IsEnabled=selected.Count>0;
                };
                grid.Children.Add(b);
            }
        }
        Find<Button>("AcceptRule").IsEnabled=true;
        Find<TextBlock>("RuleNote").Text= (editing==null ? "所选日期为首次任务日期。" : "修改从本次起生效，保留之前的记录。")+
            (weekly ? "可多选，按周一到周日排列。" : monthly ? "可多选，当月没有的日期会跳过。" :
            pattern=="" ? "未完成的任务仍会顺延。" : "未完成顺延与重复日重合时只显示一条。");
    }

    void CloseRule(bool accept)
    {
        if (accept) SetRepeat(pendingRule);
        choosingRule=false;
        Find<Border>("RulePanel").Visibility=Visibility.Collapsed;
        Find<DockPanel>("Body").IsEnabled=true;
        entry.Focus();
    }

    ComboBox LevelPicker(int current,string id)
    {
        var box = new ComboBox { Width=65, Height=30, FontSize=12, VerticalAlignment=VerticalAlignment.Center,
            Template=(ControlTemplate)View.FindResource("LevelStyle"),
            VerticalContentAlignment=VerticalAlignment.Center, ToolTip="紧急程度：1 级最高，4 级最低" };
        AutomationProperties.SetAutomationId(box,id);
        AutomationProperties.SetName(box,"紧急程度");
        string[] names = {"紧急","较急","普通","低"};
        for (int i=0;i<4;i++) {
            var chip = new Border { Background=PriorityBrush(i),
                CornerRadius=new CornerRadius(11),Padding=new Thickness(7,2,7,2),
                Child=new TextBlock { Text=(i+1)+"级", Foreground=Brushes.White, FontWeight=FontWeights.SemiBold } };
            var option = new ComboBoxItem {Content=chip,ToolTip=names[i],Padding=new Thickness(6,3,6,3),Cursor=Cursors.Hand};
            AutomationProperties.SetName(option,(i+1)+"级 "+names[i]);
            box.Items.Add(option);
        }
        box.SelectedIndex=current-1;
        return box;
    }

    void SetEditing(bool active)
    {
        foreach (var name in new[]{"Modes","Day","Prev","Next","CalendarPanel","Settings","Rows"})
            Find<FrameworkElement>(name).IsEnabled=!active;
        Find<Button>("CancelEdit").Visibility=active ? Visibility.Visible : Visibility.Collapsed;
        add.Content=active ? "保存" : "添加";
        entry.Focus();
    }

    void EndEdit()
    {
        editing=null;
        entry.Text=draft;
        newLevel.SelectedIndex=draftLevel;
        SetEditing(false);
        SetRepeat(draftRepeat);
        Calendar();
        entry.CaretIndex=entry.Text.Length;
    }

    Border CreateRow(XElement item)
    {
        var label = new TextBlock { Text = item.Value, TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6,0,0,0),
            Background = textBacking, Padding = new Thickness(3,1,3,1) };
        var check = new CheckBox { Content = label, IsChecked = (bool)item.Attribute("done"),
            VerticalAlignment = VerticalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Cursor = Cursors.Hand };
        Action style = delegate {
            label.TextDecorations = check.IsChecked == true ? TextDecorations.Strikethrough : null;
            label.Foreground = check.IsChecked == true ? Brushes.DarkSlateGray : View.Foreground;
        };
        style();
        bool restoring = false;
        RoutedEventHandler changed = delegate {
            if (restoring) return;
            item.SetAttributeValue("done", check.IsChecked.Value);
            if (!Save()) {
                restoring = true;
                check.IsChecked = !check.IsChecked.Value;
                restoring = false;
                item.SetAttributeValue("done", check.IsChecked.Value);
            }
            style();
            Summary();
        };
        check.Checked += changed;
        check.Unchecked += changed;
        int index = list.Elements("task").TakeWhile(x=>x!=item).Count();
        var level = LevelPicker(TaskStore.Level(item),"Priority"+index);
        level.SelectionChanged += delegate {
            if (level.SelectedIndex < 0 || item.Parent != list || level.SelectedIndex+1 == TaskStore.Level(item)) return;
            var before=new XElement(list);
            item.SetAttributeValue("priority",level.SelectedIndex+1);
            if (item.Attribute("repeat")!=null) TaskStore.SetRule(item,(string)item.Attribute("repeat"));
            if (!Save(before)) return;
            Summary(item);
        };
        var edit = new Button { Content="编辑",FontSize=12,Padding=new Thickness(6,6,6,6),Margin=new Thickness(0,0,4,0) };
        AutomationProperties.SetAutomationId(edit,"Edit"+index);
        edit.Click += delegate {
            if (editingLook) ToggleLook();
            draft=entry.Text;
            draftLevel=newLevel.SelectedIndex;
            draftRepeat=repeat;
            editing=item;
            SetRepeat((string)item.Attribute("repeat")??"");
            entry.Text=item.Value;
            newLevel.SelectedIndex=TaskStore.Level(item)-1;
            SetEditing(true);
            entry.SelectAll();
        };
        var remove = new Button { Content = "删除", FontSize = 12, Foreground = Brushes.Brown, Padding=new Thickness(6,6,6,6) };
        var panel = new DockPanel();
        DockPanel.SetDock(remove, Dock.Right);
        DockPanel.SetDock(edit,Dock.Right);
        panel.Children.Add(remove);
        panel.Children.Add(edit);
        panel.Children.Add(level);
        check.Margin=new Thickness(6,0,3,0);
        string rule=(string)item.Attribute("repeat");
        if (!String.IsNullOrEmpty(rule)) {
            var stack=new StackPanel {VerticalAlignment=VerticalAlignment.Center};
            stack.Children.Add(check);
            var note=new TextBlock {Text="↻ "+Describe(rule),FontSize=11,Foreground=Ink,Background=Frost,
                HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(6,2,0,0),
                TextTrimming=TextTrimming.CharacterEllipsis,ToolTip=Describe(rule)};
            stack.Children.Add(note);
            panel.Children.Add(stack);
        } else panel.Children.Add(check);
        var row = new Border { Background = cardFill, CornerRadius = new CornerRadius(14),
            Margin = new Thickness(0,0,0,7), Padding = new Thickness(7,7,6,7), Child = panel };
        remove.Click += delegate {
            confirming=true;
            bool stop=false;
            try {
                if (!String.IsNullOrEmpty(rule)) {
                    var answer=MessageBox.Show(View,"是否同时停止后续重复？\n\n是：删除本次并停止重复\n否：仅删除本次，保留后续重复",
                        "删除重复待办",MessageBoxButton.YesNoCancel,MessageBoxImage.Question,MessageBoxResult.Cancel);
                    if (answer==MessageBoxResult.Cancel) return;
                    stop=answer==MessageBoxResult.Yes;
                } else if (MessageBox.Show(View, "确定删除这条待办吗？", "删除待办", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            } finally { confirming=false; }
            var before=new XElement(list);
            TaskStore.Delete(item,stop);
            if (!Save(before)) return;
            Summary();
        };
        rows.Children.Add(row);
        return row;
    }

    [STAThread]
    public static void Main()
    {
        string folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
        try {
            Directory.CreateDirectory(folder);
            using (new FileStream(Path.Combine(folder,"app.lock"), FileMode.OpenOrCreate, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose))
                new Application().Run(new Daily(folder).View);
        } catch (Exception ex) {
            MessageBox.Show("启动失败，请检查是否已经打开清单，以及项目目录是否可写。\n" + ex.Message,"每日待办");
        }
    }
}
