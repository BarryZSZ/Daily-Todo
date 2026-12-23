using namespace System.Windows.Automation
param([string]$Program = '每日待办.exe',[switch]$TasksOnly,[switch]$RepeatOnly,[switch]$StatsOnly)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
$dir = Join-Path $PSScriptRoot ("test-" + [guid]::NewGuid())
New-Item -ItemType Directory -Path $dir | Out-Null
$exe = Join-Path $dir 'test.exe'
Copy-Item -LiteralPath "$PSScriptRoot\$Program" -Destination $exe
Add-Type @'
using System;
using System.Runtime.InteropServices;
public class WidgetTest {
    [DllImport("user32")] public static extern IntPtr GetDlgItem(IntPtr hwnd,int id);
    [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd,int msg,IntPtr w,IntPtr l);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,int flags);
    [DllImport("user32")] public static extern bool SetCursorPos(int x,int y);
    [DllImport("user32")] public static extern bool GetCursorPos(out long point);
    [DllImport("user32")] public static extern IntPtr WindowFromPoint(long point);
    [DllImport("user32")] public static extern void mouse_event(int flags,int x,int y,int data,IntPtr extra);
    [DllImport("user32")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,int flags);
    public static void Drag(IntPtr hwnd,int x,int y,int dx,int dy) {
        long initial, current;
        GetCursorPos(out initial);
        try {
            SetCursorPos(x,y);
            System.Threading.Thread.Sleep(150);
            SetWindowPos(hwnd,IntPtr.Zero,0,0,0,0,19);
            System.Threading.Thread.Sleep(70);
            GetCursorPos(out current);
            if (WindowFromPoint(current)!=hwnd || Math.Abs((int)current-x)>1 || Math.Abs((int)(current>>32)-y)>1)
                throw new Exception("Test title is covered: "+WindowFromPoint(current)+" expected "+hwnd+" at "+(int)current+","+(int)(current>>32));
            mouse_event(2,0,0,0,IntPtr.Zero);
            try {
                System.Threading.Thread.Sleep(180);
                for(int i=1;i<=10;i++) {
                    SetCursorPos(x+dx*i/10,y+dy*i/10);
                    System.Threading.Thread.Sleep(35);
                }
            } finally { mouse_event(4,0,0,0,IntPtr.Zero); }
        } finally {
            System.Threading.Thread.Sleep(200);
            SetCursorPos((int)initial,(int)(initial>>32));
        }
    }
    [DllImport("user32")] public static extern IntPtr GetTopWindow(IntPtr hwnd);
    [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd,int cmd);
    [DllImport("user32")] public static extern int GetWindowThreadProcessId(IntPtr hwnd,out int pid);
    [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] public static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32")] public static extern bool SystemParametersInfo(int action,int param,[Out] int[] rect,int flags);
    [DllImport("user32")] public static extern bool GetWindowRect(IntPtr hwnd,[Out] int[] rect);
    public static IntPtr Find(int id) {
        for (var h=GetTopWindow(IntPtr.Zero); h!=IntPtr.Zero; h=GetWindow(h,2)) {
            int p;
            GetWindowThreadProcessId(h,out p);
            if(p==id && IsWindowVisible(h)) return h;
        }
        return IntPtr.Zero;
    }
}
'@
function Find-Control($name) {
    $condition = [PropertyCondition]::new([AutomationElement]::AutomationIdProperty,$name)
    $root.FindFirst([TreeScope]::Descendants,$condition)
}
function Invoke-Control($name) {
    (Find-Control $name).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 300
}
function Get-Checks {
    $condition = [PropertyCondition]::new([AutomationElement]::ControlTypeProperty,[ControlType]::CheckBox)
    $root.FindAll([TreeScope]::Descendants,$condition)
}
function Assert-Item($state) {
    $all = @(Get-Checks)
    if ($all.Count -ne 1 -or $all[0].Current.Name -ne '测试 & 核对' -or
        $all[0].GetCurrentPattern([TogglePattern]::Pattern).Current.ToggleState.ToString() -ne $state) {
        throw "Expected one item $state, got $($all.Count) items $($all.Current.Name)"
    }
}
function Switch-Item {
    @(Get-Checks)[0].GetCurrentPattern([TogglePattern]::Pattern).Toggle()
    Start-Sleep -Milliseconds 250
}
$today = [datetime]::Today
$tomorrow = $today.AddDays(1)
$key = 'Date'+$tomorrow.ToString('yyyyMMdd')
$tomorrowFile = Join-Path $dir ('data\'+$tomorrow.ToString('yyyy-MM-dd')+'.xml')
New-Item -ItemType Directory -Path "$dir\data" | Out-Null
$legacy = Join-Path $dir ('data\'+$today.AddDays(-1).ToString('yyyy-MM-dd')+'.xml')
Set-Content -LiteralPath $legacy -Value '<tasks><task done="true">测试 &amp; 核对</task></tasks>' -Encoding utf8
$legacyHash = (Get-FileHash $legacy).Hash
function Assert-Cells($count) {
    $buttons = $root.FindAll([TreeScope]::Descendants,[PropertyCondition]::new([AutomationElement]::ControlTypeProperty,[ControlType]::Button))
    $cells = @($buttons | Where-Object { $_.Current.AutomationId -match '^Date\d{8}$' })
    if ($cells.Count -ne $count) { throw "Expected $count dates, found $($cells.Count)" }
}
function Resize-Widget($edge,[int]$dx,[int]$dy) {
    $before = $moved.Clone()
    $inset = if ($edge.Length -eq 2) {16} else {4}
    $x = if ($edge.Contains('L')) {$before[0]+$inset} elseif ($edge.Contains('R')) {$before[2]-$inset} else {($before[0]+$before[2])/2}
    $y = if ($edge.Contains('T')) {$before[1]+$inset} elseif ($edge.Contains('B')) {$before[3]-$inset} else {($before[1]+$before[3])/2}
    foreach ($attempt in 1..3) {
        (Find-Control Entry).SetFocus()
        Start-Sleep -Milliseconds 120
        [void][WidgetTest]::GetWindowRect($handle,$moved)
        if ("$before" -ne "$moved") {throw 'Test window moved'}
        try { [WidgetTest]::Drag($handle,$x,$y,$dx,$dy) }
        catch { if ($attempt -eq 3) {throw} }
        Start-Sleep -Milliseconds 280
        [void][WidgetTest]::GetWindowRect($handle,$moved)
        if ("$before" -ne "$moved") {break}
    }
    $edges = 'L','T','R','B'
    foreach ($i in 0..3) {
        $change = $moved[$i]-$before[$i]
        if ($edge.Contains($edges[$i])) {
            if ($change * @($dx,$dy)[$i%2] -le 0) {throw "Resize $edge failed: $before -> $moved"}
        } elseif ([Math]::Abs($change) -gt 2) {throw "Opposite edge moved: $before -> $moved"}
    }
    "PASS $edge resize: $moved"
}
function Assert-Layout($label) {
    $controls = 'Exit','Entry','Add','Day','DailyMode','WeeklyMode','MonthlyMode','Scroll','Settings'
    if ($label -like 'look-*') {$controls='GlassLevel','CardLevel','Hex','ResetLook','Settings','Tint5','Scroll'}
    if ($label -like 'stats-*') {$controls='CloseStats','StatsWeek','StatsMonth','StatsRange','StatsScroll'}
    foreach ($name in $controls) {
        $control = Find-Control $name
        $box = $control.Current.BoundingRectangle
        if (!$control -or $box.Width -lt 15 -or $box.Height -lt 15 -or $box.Right -gt $moved[2] -or $box.Bottom -gt $moved[3]) {throw "$label $name clipped: $box"}
    }
    $image = [System.Drawing.Bitmap]::new(($moved[2]-$moved[0]),($moved[3]-$moved[1]))
    $g = [System.Drawing.Graphics]::FromImage($image)
    $dc = $g.GetHdc()
    [void][WidgetTest]::PrintWindow($handle,$dc,2)
    $g.ReleaseHdc($dc)
    $g.Dispose()
    $image.Save("$dir\$label.png")
    $image.Dispose()
    "PASS layout $label"
}
function Set-Level($name,$value) {
    (Find-Control $name).GetCurrentPattern([RangeValuePattern]::Pattern).SetValue($value)
    Start-Sleep -Milliseconds 125
}
function Assert-Look($g,$c,$color) {
    if ((Find-Control GlassValue).Current.Name -ne "$g%" -or (Find-Control CardValue).Current.Name -ne "$c%" -or
        (Find-Control Hex).GetCurrentPattern([ValuePattern]::Pattern).Current.Value -ne $color) {throw 'Appearance mismatch'}
}
function Select-Level($name,$level) {
    $box = Find-Control $name
    $box.GetCurrentPattern([ExpandCollapsePattern]::Pattern).Expand()
    Start-Sleep -Milliseconds 180
    $options = $box.FindAll([TreeScope]::Descendants,[PropertyCondition]::new([AutomationElement]::ControlTypeProperty,[ControlType]::ListItem))
    if ($options.Count -ne 4) {throw "Missing levels on $name"}
    $options[$level-1].GetCurrentPattern([SelectionItemPattern]::Pattern).Select()
    Start-Sleep -Milliseconds 250
    if ($name -eq 'NewPriority') {$box.GetCurrentPattern([ExpandCollapsePattern]::Pattern).Collapse()}
}
function Assert-Order([string]$expected) {
    $actual = (@(Get-Checks) | ForEach-Object {$_.Current.Name}) -join ','
    if ($actual -ne $expected) {throw "Order expected $expected, got $actual"}
}
function Set-Entry([string]$value) {
    (Find-Control Entry).GetCurrentPattern([ValuePattern]::Pattern).SetValue($value)
}
if ($RepeatOnly) {
    [void][Reflection.Assembly]::LoadFile($exe)
    $seriesDir=Join-Path $dir 'series'
    New-Item -ItemType Directory $seriesDir | Out-Null
    $start=[datetime]::new(2028,2,27)
    Set-Content "$seriesDir\last-day.txt" '2028-02-27'
    $tasks=[System.Xml.Linq.XElement]::Parse('<tasks><task done="false">同名</task><task done="false">同名</task><task done="false">周</task><task done="false">月</task></tasks>')
    $patterns='D','D','W:1,3','M:29,31'
    $i=0
    foreach ($task in @($tasks.Elements('task'))) { [TaskStore]::SetRule($task,$patterns[$i++]) }
    [TaskStore]::Write([TaskStore]::FileFor($seriesDir,$start),$tasks)
    function Read-Series([int]$days) { [TaskStore]::Read($seriesDir,$start.AddDays($days)) }
    function Check-Series([int]$days,[int]$n) {
        $found=@((Read-Series $days).Elements('task'))
        if ($found.Count -ne $n -or @($found | ForEach-Object {$_.Attribute('series').Value} | Sort-Object -Unique).Count -ne $n) {throw "Incorrect series on offset $days $found"}
    }
    Check-Series 1 3
    Check-Series 2 3
    Check-Series 3 3
    Check-Series 33 3
    Check-Series 63 2
    [void][TaskStore]::Advance($seriesDir,$start.AddDays(3))
    foreach ($offset in 1..3) {Check-Series $offset 4}
    $third=Read-Series 3
    $row=@($third.Elements('task') | Where-Object Value -eq '周')[0]
    $row.SetAttributeValue('done','true')
    [TaskStore]::Write([TaskStore]::FileFor($seriesDir,$start.AddDays(3)),$third)
    $fourth=Read-Series 4
    [TaskStore]::Delete(@($fourth.Elements('task'))[0],$false)
    [TaskStore]::Write([TaskStore]::FileFor($seriesDir,$start.AddDays(4)),$fourth)
    [void][TaskStore]::Advance($seriesDir,$start.AddDays(4))
    Check-Series 4 2
    Check-Series 5 2
    $fifth=Read-Series 5
    [TaskStore]::Delete(@($fifth.Elements('task'))[0],$true)
    [TaskStore]::Write([TaskStore]::FileFor($seriesDir,$start.AddDays(5)),$fifth)
    Check-Series 6 1
    Check-Series 3 4
    'PASS leap day, missing month date, multiple weekdays, same names, carry overlap, skip and stop'
}
if ($TasksOnly) {
    # Run the compiled carry code with fixed dates, independent of the OS clock.
    [void][Reflection.Assembly]::LoadFile($exe)
    $roll = Join-Path $dir 'rollover'
    New-Item -ItemType Directory -Path $roll | Out-Null
    Set-Content "$roll\last-day.txt" '2026-12-30'
    Set-Content "$roll\2026-12-30.xml" '<tasks><task done="false" priority="3">同名</task><task done="false">同名</task><task done="true">结束</task></tasks>'
    Set-Content "$roll\2027-01-01.xml" '<tasks><task done="false" priority="4">元旦</task></tasks>'
    $end = [datetime]::new(2027,1,2)
    if ([TaskStore]::Advance($roll,$end) -ne 3) {throw 'Missed days'}
    $final = "$roll\2027-01-02.xml"
    $entries=([xml](Get-Content $final -Raw)).tasks.task
    if (($entries.priority -join ',') -ne '4,3,2') {throw 'Lost priorities or same-name tasks'}
    Set-Content $final '<tasks carriedFrom="2027-01-01"/>'
    Set-Content "$roll\last-day.txt" '2026-12-30'
    [void][TaskStore]::Advance($roll,$end)
    if ((Select-Xml -Path $final -XPath '/tasks/task') -or (Test-Path "$roll\2027-01-03.xml")) {throw 'Replay resurrected a deletion or wrote future tasks'}
    'PASS missed days, new year, equal names, interrupted retry and deletion'
    $current = Join-Path $dir ('data\'+$today.ToString('yyyy-MM-dd')+'.xml')
    Set-Content $legacy '<tasks><task done="false">旧任务</task><task done="true">已处理</task><task done="false" priority="4">急件</task></tasks>'
    Set-Content $current '<tasks><task done="false" priority="2">预先安排</task></tasks>'
    $priorHash = (Get-FileHash $legacy).Hash
    $currentKey = 'Date'+$today.ToString('yyyyMMdd')
}
function Assert-Stats($n,$done,$levels) {
    $names='StatsTotal','StatsDone','StatsOpen','LevelCount1','LevelCount2','LevelCount3','LevelCount4'
    $actual=($names | ForEach-Object {(Find-Control $_).Current.Name -replace '\s',''}) -join ','
    if ($actual -ne "总任务$n,已完成$done,未完成$($n-$done),$levels") {throw "Wrong statistics $actual"}
    "PASS $actual"
}
if ($StatsOnly) {
    [void][Reflection.Assembly]::LoadFile($exe)
    $countsDir=Join-Path $dir 'counts'
    New-Item -ItemType Directory $countsDir | Out-Null
    $monday=[datetime]::new(2026,4,6)
    Set-Content "$countsDir\last-day.txt" '2026-04-06'
    $seed=[System.Xml.Linq.XElement]::Parse('<tasks><task done="false" priority="2">同名</task><task done="false" priority="1">同名</task><task done="false" priority="3">每天</task><task done="false" priority="4">每周</task><task done="false" priority="3">每月</task></tasks>')
    $choices=@($seed.Elements('task'))
    [TaskStore]::SetRule($choices[2],'D')
    [TaskStore]::SetRule($choices[3],'W:1,4')
    [TaskStore]::SetRule($choices[4],'M:6,9')
    [TaskStore]::Write([TaskStore]::FileFor($countsDir,$monday),$seed)
    Set-Content "$countsDir\2026-04-11.xml" '<tasks><task done="true">提前完成</task><task done="false">未来</task></tasks>'
    foreach ($i in 1..4) {
        $on=$monday.AddDays($i)
        [void][TaskStore]::Advance($countsDir,$on)
        $data=[TaskStore]::Read($countsDir,$on)
        foreach ($item in $data.Elements('task')) {
            if ($i -eq 2 -and $item.Value -eq '同名' -and [TaskStore]::Level($item) -eq 2) {
                $item.Value='已修改'
                $item.SetAttributeValue('priority','4')
                $item.SetAttributeValue('done','true')
            }
            if (($i -in 1,4 -and $item.Value -eq '每周') -or ($i -eq 2 -and $item.Value -eq '每天')) {
                $item.SetAttributeValue('done','true')
            }
        }
        [TaskStore]::Write([TaskStore]::FileFor($countsDir,$on),$data)
    }
    function Check-Period($start,$end,$cutoff,$expected) {
        $counts=[PeriodCounts]::Read($countsDir,$monday.AddDays($start),$monday.AddDays($end),$monday.AddDays($cutoff))
        $actual=($counts.Total -join ',')+' / '+($counts.Done -join ',')
        if ($actual -ne $expected) {throw "Period $start..$end to $cutoff expected $expected got $actual"}
        "PASS period $start..$end to $cutoff totals/completed by level $actual"
    }
    Check-Period 0 6 4 '1,0,7,3 / 0,0,1,3'
    Check-Period -5 24 4 '1,0,7,3 / 0,0,1,3'
    Check-Period 1 6 4 '1,0,6,3 / 0,0,1,3'
    Check-Period 0 1 4 '1,1,3,1 / 0,0,0,1'
    Check-Period 5 6 4 '0,0,0,0 / 0,0,0,0'
    Set-Content "$countsDir\2026-03-30.xml" '<tasks><task done="false">旧任务</task></tasks>'
    Set-Content "$countsDir\2026-03-31.xml" '<tasks carriedFrom="2026-03-30"><task done="false">旧任务</task></tasks>'
    Set-Content "$countsDir\2026-04-01.xml" '<tasks carriedFrom="2026-03-31"><task done="true">旧任务</task></tasks>'
    Check-Period -7 -1 4 '0,1,0,0 / 0,1,0,0'
    Check-Period -7 -6 4 '0,1,0,0 / 0,0,0,0'
    Check-Period -5 -1 4 '0,1,0,0 / 0,1,0,0'
    Set-Content "$dir\data\last-day.txt" $today.ToString('yyyy-MM-dd')
    $older=$today.AddDays(-2).ToString('yyyy-MM-dd')
    $prior=$today.AddDays(-1).ToString('yyyy-MM-dd')
    $nowKey=$today.ToString('yyyy-MM-dd')
    Set-Content "$dir\data\$older.xml" '<tasks><task occurrence="a" done="false">测试</task></tasks>'
    Set-Content "$dir\data\$prior.xml" '<tasks><task occurrence="a" done="false">测试</task></tasks>'
    Set-Content "$dir\data\$nowKey.xml" '<tasks><task occurrence="a" done="true">测试</task><task done="false" priority="3" series="live" repeat="D">每天</task><rule series="live" repeat="D" priority="3">每天</rule></tasks>'
    Set-Content $tomorrowFile '<tasks><task done="true">提前完成</task><task done="false">未来</task></tasks>'
    Set-Content "$dir\data\2024-12-01.xml" '<tasks><task done="true" priority="1">A</task></tasks>'
    Set-Content "$dir\data\2024-12-30.xml" '<tasks><task done="true" priority="1">B</task></tasks>'
    Set-Content "$dir\data\2024-12-31.xml" '<tasks><task series="r" repeat="D" done="true">C</task><rule series="r" repeat="D">C</rule><task done="false" priority="3">D</task><task done="true" priority="4">E</task></tasks>'
    Set-Content "$dir\data\2025-01-01.xml" '<tasks><task done="false" priority="1">F</task></tasks>'
    Set-Content "$dir\data\2025-01-06.xml" '<tasks><rule series="r">C</rule></tasks>'
    $original=(Get-FileHash "$dir\data\*.xml").Hash -join ','
}
foreach ($round in 1..3) {
    $process = Start-Process -FilePath $exe -WorkingDirectory $dir -PassThru
    try {
        for ($i=0; $i -lt 50; $i++) {
            Start-Sleep -Milliseconds 100
            $handle = [WidgetTest]::Find($process.Id)
            if ($handle -ne 0) { break }
        }
        $root = [AutomationElement]::FromHandle($handle)
        Start-Sleep -Milliseconds 500
        if ($StatsOnly) {
            $moved=[int[]]::new(4)
            [void][WidgetTest]::GetWindowRect($handle,$moved)
            Invoke-Control Stats
            Assert-Stats 2 1 '0/0,1/1,0/1,0/0'
            if ((Find-Control StatsNext).Current.IsEnabled) {throw 'Future statistics enabled'}
            Assert-Layout stats-today
            Invoke-Control StatsMonth
            Assert-Stats 2 1 '0/0,1/1,0/1,0/0'
            Invoke-Control CloseStats
            $dateBox=(Find-Control Day).GetCurrentPattern([ValuePattern]::Pattern)
            $dateBox.SetValue('2024/12/31')
            Start-Sleep -Milliseconds 400
            Assert-Layout glass-date
            Invoke-Control OpenCalendar
            $popup=(Find-Control Day).GetCurrentPattern([ExpandCollapsePattern]::Pattern)
            if ($popup.Current.ExpandCollapseState.ToString() -ne 'Expanded') {throw 'Calendar did not open'}
            $popup.Collapse()
            'PASS date input and calendar popup'
            Set-Entry '保留草稿'
            Invoke-Control Stats
            Assert-Stats 10 3 '1/2,1/6,0/1,1/1'
            Assert-Layout stats-week
            Invoke-Control StatsMonth
            Assert-Stats 5 4 '2/2,1/1,0/1,1/1'
            Assert-Layout stats-month
            Invoke-Control StatsPrev
            Assert-Stats 0 0 '0/0,0/0,0/0,0/0'
            Invoke-Control StatsNext
            Invoke-Control CloseStats
            if ((Find-Control Entry).GetCurrentPattern([ValuePattern]::Pattern).Current.Value -ne '保留草稿') {throw 'Lost draft'}
            if (((Get-FileHash "$dir\data\*.xml").Hash -join ',') -ne $original) {throw 'Viewing charts changed files'}
            Invoke-Control MonthlyMode
            Invoke-Control Stats
            Assert-Stats 5 4 '2/2,1/1,0/1,1/1'
            Invoke-Control StatsNext
            Assert-Stats 6 0 '0/1,0/5,0/0,0/0'
            Invoke-Control CloseStats
            Switch-Item
            Invoke-Control Stats
            Assert-Stats 5 5 '2/2,1/1,1/1,1/1'
            [void][WidgetTest]::SetWindowPos($handle,0,0,0,332,412,22)
            Start-Sleep -Milliseconds 500
            [void][WidgetTest]::GetWindowRect($handle,$moved)
            Assert-Layout stats-small
            $scroll=(Find-Control StatsScroll).GetCurrentPattern([ScrollPattern]::Pattern)
            if (!$scroll.Current.VerticallyScrollable) {throw 'Expected scrollable charts'}
            $scroll.SetScrollPercent(-1,100)
            Start-Sleep -Milliseconds 350
            Assert-Layout stats-bottom
            Invoke-Control CloseStats
            Invoke-Control Exit
            if (!$process.WaitForExit(3000)) {throw 'Exit failure'}
            break
        }
        if ($RepeatOnly) {
            if ($round -eq 1) {
                Set-Entry '重复测试'
                Invoke-Control Repeat
                Invoke-Control DailyRule
                Invoke-Control AcceptRule
                Invoke-Control Add
                Invoke-Control Tomorrow
                Assert-Order '重复测试'
                if (Test-Path $tomorrowFile) {throw 'Preview wrote a future file'}
                Switch-Item
                Invoke-Control Today
                if (@(Get-Checks)[0].GetCurrentPattern([TogglePattern]::Pattern).Current.ToggleState.ToString() -ne 'Off') {throw 'Shared completion'}
                Invoke-Control Edit0
                Invoke-Control Repeat
                Invoke-Control WeeklyRule
                $weekday=(([int]$today.DayOfWeek+6)%7)+1
                Invoke-Control ('Choice'+(($weekday%7)+1))
                Invoke-Control AcceptRule
                Invoke-Control Add
                Invoke-Control Tomorrow
                Assert-Order '重复测试'
                Invoke-Control Next
                Assert-Order ''
                Invoke-Control Today
                Invoke-Control Edit0
                Invoke-Control Repeat
                Invoke-Control MonthlyRule
                if ($today.Day -ne 31) {Invoke-Control Choice31}
                $moved=[int[]]::new(4)
                [void][WidgetTest]::GetWindowRect($handle,$moved)
                Assert-Layout month-rule
                Invoke-Control AcceptRule
                Invoke-Control Add
                Assert-Layout recurring
                'PASS create daily, independent completion, edit to weekly and monthly'
            } else {
                Invoke-Control Edit0
                if ($round -eq 2) {
                    if ((Find-Control Repeat).Current.Name -ne '每月') {throw 'Monthly rule lost'}
                    Invoke-Control Repeat
                    Invoke-Control Once
                    Invoke-Control AcceptRule
                    Invoke-Control Add
                } else {
                    if ((Find-Control Repeat).Current.Name -ne '不重复') {throw 'Stop lost'}
                    Invoke-Control CancelEdit
                }
                'PASS restart and rule edit'
            }
            Invoke-Control Exit
            if (!$process.WaitForExit(3000)) {throw 'Exit failure'}
            continue
        }
        if ($TasksOnly) {
            if ($round -eq 1) {
                Assert-Order '预先安排,旧任务,急件'
                if ((Get-FileHash $legacy).Hash -ne $priorHash -or (Test-Path $tomorrowFile)) {throw 'Changed other dates'}
                Set-Entry '默认'
                Invoke-Control Add
                Select-Level NewPriority 3
                Set-Entry '新任务'
                Invoke-Control Add
                Assert-Order '预先安排,旧任务,默认,新任务,急件'
                Select-Level Priority0 1
                Assert-Order '预先安排,旧任务,默认,新任务,急件'
                Set-Entry '原草稿'
                Invoke-Control Edit1
                Set-Entry '已改名'
                Select-Level NewPriority 4
                Invoke-Control Add
                if ((Find-Control Entry).GetCurrentPattern([ValuePattern]::Pattern).Current.Value -ne '原草稿') {throw 'Draft lost'}
                Set-Entry ''
                Assert-Order '预先安排,默认,新任务,已改名,急件'
                Invoke-Control Edit1
                Set-Entry '不要保存'
                Invoke-Control CancelEdit
                @(Get-Checks)[3].GetCurrentPattern([TogglePattern]::Pattern).Toggle()
                Start-Sleep -Milliseconds 350
                Assert-Order '预先安排,默认,新任务,急件,已改名'
                if (!(Find-Control Pending) -or !(Find-Control Completed)) {throw 'Missing section'}
                foreach ($m in 'WeeklyMode','MonthlyMode') {
                    Invoke-Control $m
                    if ((Find-Control $currentKey).Current.Name -notmatch '1/5') {throw 'Count mismatch'}
                    $cells=$root.FindAll([TreeScope]::Descendants,[PropertyCondition]::new([AutomationElement]::ControlTypeProperty,[ControlType]::Button))
                    foreach ($cell in $cells) {
                        if ($cell.Current.AutomationId -match '^Date\d{8}$' -and $cell.Current.Name -notmatch '\d+/\d+') {throw 'Missing count'}
                    }
                }
                $moved=[int[]]::new(4)
                [void][WidgetTest]::GetWindowRect($handle,$moved)
                Assert-Layout grouped
                'PASS carry only unfinished, legacy default, preplanned tasks, order, priority changes, edit, cancel, draft, groups and counts'
            } elseif ($round -eq 2) {
                Assert-Order '预先安排,默认,新任务,急件,已改名'
                $items = ([xml](Get-Content $current -Raw)).tasks.task
                if (($items.priority -join ',') -ne '1,4,4,2,3') {throw 'Priority storage'}
                @(Get-Checks)[4].GetCurrentPattern([TogglePattern]::Pattern).Toggle()
                Start-Sleep -Milliseconds 350
                Assert-Order '预先安排,默认,新任务,已改名,急件'
                'PASS restart, no duplicate carry, uncheck and stable order'
            } else {
                Assert-Order '预先安排,默认,新任务,已改名,急件'
                'PASS second restart'
            }
            Invoke-Control Exit
            if (!$process.WaitForExit(3000)) {throw 'Exit failure'}
            continue
        }
        $area = [int[]]::new(4)
        $rect = [int[]]::new(4)
        if (![WidgetTest]::SystemParametersInfo(48,0,$area,0) -or ![WidgetTest]::GetWindowRect($handle,$rect) -or
            ($rect[0] -le $area[0]) -or ($rect[3] -gt $area[3]) -or ([WidgetTest]::GetWindowLong($handle,-20) -band 8)) {
            throw "Widget position or style failed: $rect / $area"
        }
        "PASS non-topmost: $rect / $area"
        if ($round -eq 1) {
            if ($area[2]-$rect[2] -notin 1..80 -or $rect[1]-$area[1] -notin 1..80) {throw 'Default position'}
            (Find-Control Entry).SetFocus()
            Start-Sleep -Milliseconds 200
            [WidgetTest]::Drag($handle,($rect[0]+80),($rect[1]+38),-500,120)
            Start-Sleep -Milliseconds 800
            $moved = [int[]]::new(4)
            [void][WidgetTest]::GetWindowRect($handle,$moved)
            if ($rect[0]-$moved[0] -lt 100 -or !(Test-Path "$dir\data\position.txt")) {throw "Drag failed: $moved"}
            "PASS drag: $moved"
            Resize-Widget T 0 30
            Resize-Widget R 50 0
            Resize-Widget B 0 40
            Resize-Widget TL -60 -50
            Resize-Widget TR 60 50
            Resize-Widget BL -60 40
            Resize-Widget BR -340 -500
            Assert-Cells 0
            Assert-Layout small-day
            Invoke-Control WeeklyMode
            Assert-Cells 7
            Invoke-Control Tomorrow
            (Find-Control Entry).GetCurrentPattern([ValuePattern]::Pattern).SetValue('测试 & 核对')
            Invoke-Control Add
            Assert-Item Off
            Switch-Item
            Assert-Item On
            Assert-Layout small-week
            $taskHash = (Get-FileHash $tomorrowFile).Hash
            Invoke-Control Settings
            Assert-Look 80 13 '#D6F5F4'
            Invoke-Control Tint5
            Set-Level GlassLevel 0
            Set-Level CardLevel 0
            Assert-Look 0 0 '#BFAEF3'
            Assert-Layout look-opaque
            Set-Level GlassLevel 100
            Assert-Look 100 0 '#BFAEF3'
            Set-Level CardLevel 100
            Assert-Look 100 100 '#BFAEF3'
            Assert-Layout look-clear
            Set-Level GlassLevel 43
            Set-Level CardLevel 65
            Assert-Look 43 65 '#BFAEF3'
            (Find-Control Hex).GetCurrentPattern([ValuePattern]::Pattern).SetValue('#485785')
            Start-Sleep -Milliseconds 180
            Assert-Look 43 65 '#485785'
            Assert-Layout look-custom
            Invoke-Control Settings
            if ((Get-FileHash $tomorrowFile).Hash -ne $taskHash) {throw 'Task file changed'}
            Assert-Item On
            'PASS sliders, swatch, custom color and task isolation'
            if (!(Test-Path $tomorrowFile) -or (Find-Control $key).Current.Name -notmatch '1/1') {throw 'Tomorrow count'}
            Invoke-Control Today
            if (@(Get-Checks).Count) { throw 'Day isolation failed' }
            Invoke-Control MonthlyMode
            Assert-Cells ([datetime]::DaysInMonth($today.Year,$today.Month))
            if ($today.Month -ne $tomorrow.Month) {Invoke-Control Next}
            Invoke-Control $key
            Assert-Item On
            Assert-Layout small-month
            Resize-Widget L -620 0
            Assert-Layout wide-month
            Resize-Widget B 0 240
            Assert-Layout large-month
            Invoke-Control Next
            Invoke-Control Prev
            Invoke-Control $key
            Assert-Item On
            Invoke-Control DailyMode
            Assert-Cells 0
            Assert-Item On
            'PASS day/week/month, tomorrow, month navigation, selection and count'
        } else {
            foreach ($i in 0..3) {if ([math]::Abs($rect[$i]-$moved[$i]) -gt 1) {throw 'Lost position or size'}}
            if (@(Get-Checks).Count) { throw 'Today changed' }
            Invoke-Control Settings
            if ($round -eq 2) {
                Assert-Look 43 65 '#485785'
                Invoke-Control ResetLook
            }
            Assert-Look 80 13 '#D6F5F4'
            Invoke-Control Settings
            'PASS appearance restart and defaults'
            Invoke-Control Next
            Invoke-Control WeeklyMode
            Invoke-Control $key
            'PASS restored position and weekly selection'
        }
        if ($round -eq 2) {
            Assert-Item On
            Switch-Item
            Assert-Item Off
            'PASS restart and uncheck'
        } elseif ($round -eq 3) {
            Assert-Item Off
            'PASS second restart'
            Invoke-Control DailyMode
            Invoke-Control Today
            Invoke-Control Prev
            Assert-Item On
            if ((Get-FileHash $legacy).Hash -ne $legacyHash) {throw 'Legacy data changed on load'}
            $nameCondition = [PropertyCondition]::new([AutomationElement]::NameProperty,'删除')
            $root.FindFirst([TreeScope]::Descendants,$nameCondition).GetCurrentPattern([InvokePattern]::Pattern).Invoke()
            Start-Sleep -Milliseconds 500
            $popup = [WidgetTest]::Find($process.Id)
            if ($popup -eq $handle) {throw 'Confirmation missing'}
            $yes = [WidgetTest]::GetDlgItem($popup,6)
            if (!$yes -or ![WidgetTest]::PostMessage($yes,0xF5,0,0)) {throw 'Missing Yes button'}
            Start-Sleep -Milliseconds 400
            if (@(Get-Checks).Count -or (Select-Xml -Path $legacy -XPath '/tasks/task')) {throw 'Delete failed'}
            Invoke-Control Tomorrow
            Assert-Item Off
            'PASS legacy XML, confirmed deletion, other date intact'
        }
        Invoke-Control Exit
        if (!$process.WaitForExit(3000) -or $process.ExitCode -ne 0) { throw 'Exit failed' }
        'PASS exit'
    } finally {
        if (!$process.HasExited) { $process.Kill() }
    }
}
