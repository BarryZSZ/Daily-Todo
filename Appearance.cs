using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

public sealed partial class Daily
{
    const string Ice = "#D6F5F4";
    readonly SolidColorBrush cardFill = new SolidColorBrush();
    readonly SolidColorBrush textBacking = new SolidColorBrush();
    readonly DispatcherTimer saveLook = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
    Slider glassLevel, cardLevel;
    TextBox hex;
    string lookFile, tint = Ice;
    bool editingLook, changing, dirty;
    LinearGradientBrush glass;
    GradientStopCollection original;

    static bool ValidColor(string s)
    {
        if (s.Length != 7 || s[0] != '#') return false;
        for (int i=1; i<7; i++) if (!Uri.IsHexDigit(s[i])) return false;
        return true;
    }

    void SetupAppearance()
    {
        lookFile = Path.Combine(folder,"appearance.txt");
        glassLevel = Find<Slider>("GlassLevel");
        cardLevel = Find<Slider>("CardLevel");
        hex = Find<TextBox>("Hex");
        var surface = Find<Border>("Glass");
        glass = ((LinearGradientBrush)surface.Background).Clone();
        original = glass.GradientStops.Clone();
        surface.Background = glass;
        int background = 80, cards = 13;
        try {
            if (File.Exists(lookFile)) {
                var values = File.ReadAllLines(lookFile);
                int a,b;
                if (values.Length != 3 || !ValidColor(values[0]) ||
                    !int.TryParse(values[1],out a) || !int.TryParse(values[2],out b) ||
                    a < 0 || a > 100 || b < 0 || b > 100) throw new InvalidDataException();
                tint = values[0]; background = a; cards = b;
            }
        } catch (Exception) {
            Find<Button>("Settings").ToolTip = "外观设置读取失败，已使用默认值";
        }
        string[] colors = {Ice,"#A3CEFF","#B4E7C3","#FFD3AF","#F6BAD1","#BFAEF3"};
        string[] names = {"冰蓝","晴空","薄荷","杏橙","樱粉","浅紫"};
        for (int i=0; i<colors.Length; i++) {
            string code = colors[i];
            var button = new Button { Content = names[i], FontSize = 12, Padding = new Thickness(0,6,0,6),
                Margin = new Thickness(2,0,2,0), Background = new SolidColorBrush(ParseTint(code)), Foreground = View.Foreground };
            AutomationProperties.SetAutomationId(button,"Tint"+i);
            button.Click += delegate { hex.Text = code; };
            Find<UniformGrid>("Swatches").Children.Add(button);
        }
        LoadLook(tint,background,cards);
        glassLevel.ValueChanged += delegate { ChangeLook(); };
        cardLevel.ValueChanged += delegate { ChangeLook(); };
        hex.TextChanged += delegate { ChangeLook(); };
        saveLook.Tick += delegate { SaveLook(); };
        Find<Button>("Settings").Click += delegate { ToggleLook(); };
        Find<Button>("ResetLook").Click += delegate { LoadLook(Ice,80,13); ChangeLook(); };
        View.PreviewKeyDown += (s,e) => {
            if (editingLook && e.Key == Key.Escape) { ToggleLook(); e.Handled=true; }
        };
        View.Closing += delegate { SaveLook(); };
    }

    void ToggleLook()
    {
        editingLook = !editingLook;
        Find<Border>("Appearance").Visibility = editingLook ? Visibility.Visible : Visibility.Collapsed;
        Find<Button>("Settings").Content = editingLook ? "完成" : "设置";
        foreach (string name in new [] {"Modes","DateBar","Editor"})
            Find<DockPanel>(name).Visibility = editingLook ? Visibility.Collapsed : Visibility.Visible;
        if (!editingLook) {
            LoadLook(tint,(int)glassLevel.Value,(int)cardLevel.Value);
            SaveLook();
        }
        Layout();
        PreviewEmpty();
    }

    void PreviewEmpty()
    {
        var empty = Find<Border>("Empty");
        var text = (TextBlock)empty.Child;
        empty.Background = editingLook ? (Brush)cardFill : Frost;
        text.Background = editingLook ? textBacking : Brushes.Transparent;
        text.Text = editingLook ? "任务卡片预览" : "这一天还没有待办";
    }

    void LoadLook(string color,int a,int b)
    {
        changing = true;
        hex.Text = tint = color;
        glassLevel.Value = a; cardLevel.Value = b;
        changing = false;
        PaintLook();
    }

    void ChangeLook()
    {
        if (changing) return;
        if (ValidColor(hex.Text)) tint = hex.Text.ToUpperInvariant();
        PaintLook();
        dirty = true;
        saveLook.Stop();
        saveLook.Start();
    }

    static Color ParseTint(string code)
    {
        return (Color)ColorConverter.ConvertFromString(code);
    }

    static byte Channel(double value)
    {
        return (byte)Math.Max(0,Math.Min(255,Math.Round(value)));
    }

    void PaintLook()
    {
        double a = glassLevel.Value, b = cardLevel.Value;
        var color = ParseTint(tint);
        Find<TextBlock>("GlassValue").Text = a + "%";
        Find<TextBlock>("CardValue").Text = b + "%";
        Find<Border>("Sample").Background = new SolidColorBrush(color);
        Find<TextBlock>("LookNote").Text = ValidColor(hex.Text) ?
            "向右更透明 · 自动保存 · 可输入 #RRGGBB" : "请输入 # 和六位十六进制色值，例如 #D6F5F4";
        // Keep the original highlights at the default transparency.
        for (int i=0; i<original.Count; i++) {
            var c = original[i].Color;
            double alpha = a <= 80 ? 255-(255-c.A)*a/80 : c.A*(100-a)/20;
            // One alpha step keeps the transparent resize edges hit-testable.
            glass.GradientStops[i].Color = Color.FromArgb(Channel(Math.Max(1,alpha)),
                Channel(color.R+c.R-214),Channel(color.G+c.G-245),Channel(color.B+c.B-244));
        }
        Find<Border>("Glint").Opacity = Math.Min(1,(100-a)/20);
        cardFill.Color = Color.FromArgb(Channel(Math.Max(1,255*(100-b)/100)),
            Channel(210+color.R*.176),Channel(210+color.G*.176),Channel(210+color.B*.176));
        // Maintain a light backing only under the text on dark or busy wallpapers.
        double floor = (1-b/100)*210;
        textBacking.Color = Color.FromArgb(Channel(255*(193-floor)/(255-floor)),255,255,255);
    }

    void SaveLook()
    {
        saveLook.Stop();
        if (!dirty) return;
        try {
            string temp = lookFile+".tmp";
            File.WriteAllLines(temp,new [] { tint, ((int)glassLevel.Value).ToString(), ((int)cardLevel.Value).ToString() });
            if (File.Exists(lookFile)) File.Replace(temp,lookFile,null);
            else File.Move(temp,lookFile);
            dirty = false;
        } catch (Exception ex) {
            status.Text = "外观未保存。" + ex.Message;
        }
    }
}
