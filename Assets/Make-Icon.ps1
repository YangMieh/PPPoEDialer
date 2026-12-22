$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$dir=Join-Path $root ('qa\icons-'+[Guid]::NewGuid())
New-Item -ItemType Directory -Path $dir | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$program=Join-Path $dir 'CloudIconBuilder.exe'
if(Get-Process -Name CloudIconBuilder -ErrorAction SilentlyContinue){throw 'Icon tool already running'}
& "$compiler\csc.exe" /nologo /platform:x64 /target:exe /codepage:65001 /r:System.Xml.Linq.dll /r:System.Xaml.dll "/r:$compiler\WPF\WindowsBase.dll" "/r:$compiler\WPF\PresentationCore.dll" "/out:$program" (Join-Path $PSScriptRoot 'CloudIconBuilder.cs')
if($LASTEXITCODE){throw 'Icon compiler failed'}
& $program (Join-Path $root 'src\Main.xaml') $dir
if($LASTEXITCODE){throw 'Icon renderer failed'}
(Get-FileHash -LiteralPath (Join-Path $dir 'app.ico')).Hash | Set-Content -LiteralPath (Join-Path $dir 'icon.sha256') -Encoding ASCII
$dir
