$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$exe=(Get-Item -LiteralPath '.\dist\PPPoEDialer.exe').FullName
if(Get-Process -Name PPPoEDialer -ErrorAction SilentlyContinue){throw 'PPPoEDialer already running'}
$qa=Join-Path (Get-Location).Path ('qa\test-'+[guid]::NewGuid())
New-Item -ItemType Directory -Path $qa | Out-Null
$qa
# Compile the off-screen mock separately. The shipping EXE has no test entry point.
$fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$ui=Join-Path $qa 'DialerUiTests.exe'
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.CSharp.dll','System.Xaml.dll',"$fw\WPF\WindowsBase.dll","$fw\WPF\PresentationFramework.dll","$fw\WPF\PresentationCore.dll") | ForEach-Object {"/reference:$_"}
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /main:Tests /win32icon:Assets\app.ico /resource:src\Main.xaml,Main.xaml "/out:$ui" $refs src\Program.cs src\Form.cs src\Backend.cs src\Tray.cs src\Worker.cs src\Ras.cs src\Credentials.cs /reference:System.Security.dll tests\Tests.cs
if($LASTEXITCODE){throw 'UI harness compilation failed'}
$proc=Start-Process -FilePath $ui -ArgumentList ('"{0}"' -f $qa) -PassThru -WindowStyle Hidden
if(!$proc.WaitForExit(50000)){throw 'Test timed out'}
if($proc.ExitCode -ne 0){Get-Content -LiteralPath (Join-Path $qa 'error.txt') -Encoding UTF8;throw 'Test failed'}
Get-Content -LiteralPath (Join-Path $qa 'result.txt') -Encoding UTF8
$lines=Get-Content -Path "$qa\*.jsonl" -Encoding UTF8
if($lines -match 'sample@|mock-secret|!TEST!'){throw 'Log contains test credentials'}
$logs=$lines | ForEach-Object {$_ | ConvertFrom-Json}
if($logs[0].event -ne 'start' -or $logs[0].version -ne ((Get-Item -LiteralPath $exe).VersionInfo.FileVersion -replace '\.0$','')){throw 'First event invalid'}
if((Get-FileHash -LiteralPath '.\Assets\app.ico').Hash -ne (Get-Content -LiteralPath '.\Assets\icon.sha256' -Raw).Trim()){throw 'Icon bytes mismatch'}
Add-Type -AssemblyName System.Drawing
$got=[Drawing.Icon]::ExtractAssociatedIcon($exe).ToBitmap()
$want=[Drawing.Icon]::new((Get-Item -LiteralPath '.\Assets\app.ico').FullName,$got.Width,$got.Height).ToBitmap()
for($x=0;$x -lt $got.Width;$x++){for($y=0;$y -lt $got.Height;$y++){if($got.GetPixel($x,$y).ToArgb() -ne $want.GetPixel($x,$y).ToArgb()){throw 'Icon pixels differ'}}}
"PASS icon, version and log privacy"


# Verify real COM error mapping and task XML without registering or starting a task.
$fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$check=Join-Path $qa 'TaskCheck.exe'
& "$fw\csc.exe" /nologo /target:exe /platform:x64 /codepage:65001 "/out:$check" /reference:Microsoft.CSharp.dll /reference:System.Xml.dll tests\TaskCheck.cs src\Worker.cs src\Ras.cs src\Credentials.cs /reference:System.Security.dll
if($LASTEXITCODE){throw 'Scheduler test compilation failed'}
& $check $exe | Tee-Object -FilePath (Join-Path $qa 'scheduler.log')
if($LASTEXITCODE){throw 'Scheduler tests failed'}