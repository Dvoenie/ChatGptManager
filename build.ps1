$ErrorActionPreference = 'Stop'
$fx = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
Set-Location $PSScriptRoot
$icon = if (Test-Path 'assets\GptManager.ico') { 'assets\GptManager.ico' } else { 'GptManager.ico' }
& "$fx\csc.exe" /nologo /target:winexe /optimize+ "/win32icon:$icon" "/resource:$icon,GptManager.ico" /out:GptManager.exe /r:"$fx\WPF\WindowsBase.dll" /r:"$fx\WPF\PresentationCore.dll" /r:"$fx\WPF\PresentationFramework.dll" /r:System.Xaml.dll /r:System.Management.dll /r:System.Web.Extensions.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Manager.cs Dashboard.cs Desktop.cs Options.cs
exit $LASTEXITCODE
