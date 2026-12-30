# Builds StayDesk.exe with the C# compiler that comes with Windows. Nothing to install.
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$src = (Get-ChildItem "$PSScriptRoot\src\*.cs").FullName
# 649: TestTag is only set by the tests.
& $csc /nologo /optimize /target:winexe /nowarn:649 "/out:$PSScriptRoot\StayDesk.exe" "/win32icon:$PSScriptRoot\assets\StayDesk.ico" /r:System.Management.dll $src
if ($LASTEXITCODE) { Write-Host 'Build failed. If StayDesk is running, exit it first.'; exit 1 }
Write-Host "Built $PSScriptRoot\StayDesk.exe"
