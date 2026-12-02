param([string]$OutputExe='build/Vespr.exe', [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version='1.2.1')
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$buildDir = Join-Path $PSScriptRoot 'build'
New-Item -ItemType Directory -Force -Path $buildDir | Out-Null
$refs = @('System.dll','System.Core.dll','System.Xml.dll','System.Xaml.dll','System.Windows.Forms.dll','System.Net.Http.dll','System.Web.Extensions.dll','System.IO.Compression.dll','System.IO.Compression.FileSystem.dll','WPF\System.Speech.dll','WPF\PresentationFramework.dll','WPF\PresentationCore.dll','WPF\WindowsBase.dll')
$refArgs = $refs | ForEach-Object { '/reference:' + (Join-Path $framework $_) }
$versionSource = Join-Path $buildDir "VesprVersion.cs"
@"
using System.Reflection;
[assembly: AssemblyVersion("$Version.0")]
[assembly: AssemblyFileVersion("$Version.0")]
"@ | Set-Content -LiteralPath $versionSource -Encoding ascii
$source = Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName
& (Join-Path $framework 'csc.exe') /nologo /target:winexe /platform:x64 /optimize+ /utf8output /win32manifest:src/App.manifest /win32icon:src/Vespr.ico /reference:src/vendor/NAudio.dll /resource:src/vendor/NAudio.dll,NAudio.dll /resource:src/vendor/NAudio-LICENSE.txt,NAudio-LICENSE.txt /resource:src/Shell.xaml,Shell.xaml /resource:src/Chatterbox.assets,Chatterbox.assets /resource:src/chatterbox_voice.py,chatterbox_voice.py /resource:src/british_voice.npz,british_voice.npz /resource:src/american_voice.npz,american_voice.npz "/out:$OutputExe" $refArgs $source $versionSource
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed.' }
Get-Item -LiteralPath $OutputExe | Select-Object FullName,Length
