param([string]$AltiumDll, [string]$CircuitMakerDll, [string]$AltiumIns)
$ErrorActionPreference='Stop'
$package=Split-Path -Parent $PSScriptRoot
$staging=Join-Path ([IO.Path]::GetTempPath()) ('SchLibSearchPaths-build-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
$payload=Join-Path $staging 'payload.zip'
$manifest=Join-Path $staging 'PayloadManifest.cs'
try {
if (-not $AltiumDll) { $AltiumDll = Join-Path $package 'SchLibSearchPaths.dll' }
if (-not $AltiumIns) { $AltiumIns = Join-Path $package 'SchLibSearchPaths.ins' }
if (-not $CircuitMakerDll) { $CircuitMakerDll = Join-Path $package 'build/circuitmaker/SchLibSearchPaths.dll' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files=[ordered]@{
    'altium/SchLibSearchPaths.dll' = $AltiumDll
    'altium/SchLibSearchPaths.ins' = $AltiumIns
    'altium/Control.ps1' = (Join-Path $package 'Control.ps1')
    'altium/README.md' = (Join-Path $package 'README.md')
    'altium/LICENSE' = (Join-Path $package 'LICENSE')
    'circuitmaker/SchLibSearchPaths.dll' = $CircuitMakerDll
    'circuitmaker/SchLibSearchPaths.ins' = (Join-Path $package 'SchLibSearchPaths.ins')
}
$zip=[IO.Compression.ZipFile]::Open($payload,[IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($entry in $files.GetEnumerator()) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$entry.Value,$entry.Key) | Out-Null
    }
} finally { $zip.Dispose() }
$hash=(Get-FileHash -LiteralPath $payload).Hash
[IO.File]::WriteAllText($manifest,('namespace LibrarySearchPathsSetup { internal static class PayloadManifest { internal const string Sha256="'+$hash+'"; } }'))
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$output=Join-Path $package 'SchLibSearchPaths-Setup-1.2.0-preview.1.exe'
& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll ('/out:'+$output) ('/resource:'+$payload+',payload.zip') (Join-Path $PSScriptRoot 'Setup.cs') $manifest
if($LASTEXITCODE -ne 0){throw 'Installer compilation failed.'}
Get-Item -LiteralPath $output | Select-Object FullName,Length
} finally {
    foreach($generated in @($payload,$manifest)){if(Test-Path -LiteralPath $generated){Remove-Item -LiteralPath $generated}}
    Remove-Item -LiteralPath $staging
}
