param([switch]$NoInstaller)
Set-Location $PSScriptRoot
$fx = "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fx csc.exe
$refs = @("/r:$fx\WPF\PresentationFramework.dll", "/r:$fx\WPF\PresentationCore.dll", "/r:$fx\WPF\WindowsBase.dll", "/r:System.Xaml.dll", "/r:System.Core.dll", "/r:System.Xml.dll")
$ErrorActionPreference = 'Stop'
$tlb = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft SDKs\Windows" -Filter TlbImp.exe -Recurse | Where-Object { $_.FullName -match 'NETFX 4.8 Tools\\x64' } | Select-Object -First 1
if (!$tlb) { throw 'Type library importer missing' }
New-Item -ItemType Directory -Force interop | Out-Null
& $tlb.FullName "$env:SystemRoot\system32\mstscax.dll" /out:interop\MSTSCLib.dll /namespace:MSTSCLib /machine:Agnostic /silent
if ($LASTEXITCODE) { throw 'RDP interop generation failed' }
npm ci --prefix assets --ignore-scripts --no-audit --no-fund
if ($LASTEXITCODE) { throw 'Terminal assets restore failed' }
Copy-Item assets/node_modules/@xterm/xterm/lib/xterm.js terminal/
Copy-Item assets/node_modules/@xterm/xterm/css/xterm.css terminal/
Copy-Item assets/node_modules/@xterm/addon-fit/lib/addon-fit.js terminal/
Copy-Item assets/node_modules/@xterm/xterm/LICENSE terminal/xterm-LICENSE.txt
Copy-Item assets/node_modules/@xterm/addon-fit/LICENSE terminal/fit-LICENSE.txt
dotnet build GlobalDesk.csproj -c Release -o appdist
if ($LASTEXITCODE) { throw 'Desktop compilation failed' }
Copy-Item LICENSE,THIRD-PARTY.md appdist/
$assets = Get-Content obj/project.assets.json -Raw | ConvertFrom-Json
$pkgRoot = @($assets.packageFolders.psobject.Properties.Name)[0]
foreach ($lib in $assets.libraries.psobject.Properties) {
  if ($lib.Value.type -ne 'package') { continue }
  $src = Join-Path $pkgRoot $lib.Value.path
  $notice = Join-Path appdist/notices ($lib.Name -replace '/', '-')
  New-Item -Force -ItemType Directory $notice | Out-Null
  Get-ChildItem $src -File | Where-Object { $_.Name -match '^(license|licence|notice|copying)|\.nuspec$' } | Copy-Item -Destination $notice
}

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 /win32icon:GlobalDesk.ico /win32manifest:app.manifest /main:GlobalDesk.InfoProgram /resource:ConnectionInfo.xaml,ConnectionInfo.xaml /resource:GlobalDesk.ico,GlobalDesk.ico /out:GlobalDesk_GetInfo.exe @refs HostInfo.cs ConnectionCard.cs QuickAssist.cs AssemblyInfo.cs
if ($LASTEXITCODE) { throw 'Portable helper compilation failed' }
if (!$NoInstaller) {
  & "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" GlobalDesk.iss
  if ($LASTEXITCODE) { throw 'Installer build failed' }
}
