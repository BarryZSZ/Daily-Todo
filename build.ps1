param([string]$OutputName = '每日待办.exe')
$env:TEMP = $PSScriptRoot
$env:TMP = $PSScriptRoot
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
Set-Location -LiteralPath $PSScriptRoot
& "$fx\csc.exe" /nologo /codepage:65001 /target:winexe "/out:$OutputName" /resource:Main.xaml `
    /win32icon:assets\Daily-Todo.ico /resource:assets\Daily-Todo.png,Daily-Todo.png `
    "/lib:$fx\WPF" /r:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll Daily.cs DesktopWidget.cs Appearance.cs TaskStore.cs Statistics.cs
exit $LASTEXITCODE
