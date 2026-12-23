$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fw=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$src=Get-Content -LiteralPath .\src\Program.cs -Encoding UTF8 -Raw
$ver=[regex]::Match($src,'const string VERSION="(\d+\.\d+\.\d+)"').Groups[1].Value
if(!$ver){throw 'No version'}
$manifest=(Get-Content -LiteralPath .\src\manifest.template -Encoding UTF8 -Raw).Replace('@VERSION@',$ver)
$readme=Get-Content -LiteralPath .\README.md -Encoding UTF8 -Raw
if(!$readme.Contains("版本：v$ver")){throw 'README version mismatch'}
if(!(Test-Path -LiteralPath .\dist)){New-Item -ItemType Directory -Path .\dist | Out-Null}
if(!(Test-Path -LiteralPath .\qa)){New-Item -ItemType Directory -Path .\qa | Out-Null}
$exe=Join-Path $PSScriptRoot 'dist\PPPoEDialer.exe'
if(Get-Process -Name PPPoEDialer -ErrorAction SilentlyContinue | Where-Object {$_.Path -eq $exe}){throw 'Application in use'}
if(Test-Path -LiteralPath $exe){$snapshot=Join-Path $PSScriptRoot ('qa\build-'+[guid]::NewGuid());New-Item -ItemType Directory -Path $snapshot | Out-Null;Copy-Item -LiteralPath $exe,'.\src\app.manifest' -Destination $snapshot}
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'src\app.manifest'),$manifest)
$refs=@('System.dll','System.Core.dll','System.Drawing.dll','System.Windows.Forms.dll','Microsoft.CSharp.dll','System.Xaml.dll',"$fw\WPF\WindowsBase.dll","$fw\WPF\PresentationFramework.dll","$fw\WPF\PresentationCore.dll") | ForEach-Object {"/reference:$_"}
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 /win32icon:Assets\app.ico /win32manifest:src\app.manifest /resource:src\Main.xaml,Main.xaml /out:dist\PPPoEDialer.exe $refs src\Program.cs src\Form.cs src\Backend.cs src\Tray.cs src\Worker.cs src\Ras.cs src\Credentials.cs /reference:System.Security.dll
if($LASTEXITCODE){throw 'Build failed'}
if([Diagnostics.FileVersionInfo]::GetVersionInfo($exe).FileVersion -ne "$ver.0"){throw 'Wrong version'}
"Built $exe v$ver"