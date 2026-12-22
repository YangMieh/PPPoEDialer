$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$exe=(Get-Item -LiteralPath '.\dist\PPPoEDialer.exe').FullName
if(Get-Process -Name PPPoEDialer -ErrorAction SilentlyContinue){throw 'PPPoEDialer already running'}
$qa=Join-Path (Get-Location).Path ('qa\test-'+[guid]::NewGuid())
New-Item -ItemType Directory -Path $qa | Out-Null
$qa
$proc=Start-Process -FilePath $exe -ArgumentList @('--test',('"{0}"' -f $qa)) -PassThru -WindowStyle Hidden
if(!$proc.WaitForExit(30000)){throw 'Test timed out'}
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
