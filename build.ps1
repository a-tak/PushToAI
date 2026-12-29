$ErrorActionPreference='Stop'
$fx="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fx\csc.exe" /nologo /platform:x64 /target:winexe /codepage:65001 /optimize+ /r:"$fx\WPF\UIAutomationClient.dll" /r:"$fx\WPF\UIAutomationTypes.dll" /r:"$fx\WPF\WindowsBase.dll" /out:"$PSScriptRoot\PushToAI.exe" "$PSScriptRoot\PushToAI.cs"
if($LASTEXITCODE){throw 'Build failed'}
