$ErrorActionPreference = 'Stop'
$net = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$net\csc.exe" /nologo /target:winexe /optimize+ "/win32icon:$PSScriptRoot\GameIsland.ico" `
    /codepage:65001 "/lib:$net\WPF" `
    /reference:UIAutomationClient.dll,UIAutomationTypes.dll `
    /reference:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll `
    "/out:$PSScriptRoot\GameIsland.exe" "$PSScriptRoot\GameIsland.cs"
if ($LASTEXITCODE) {
    throw 'Build failed'
}



