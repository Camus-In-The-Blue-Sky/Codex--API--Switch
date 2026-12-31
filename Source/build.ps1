param([switch]$Test,[string]$OutDir=(Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference="Stop"
$fx=Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319'
$compiler=Join-Path $fx 'csc.exe'
New-Item -Force -ItemType Directory -Path $OutDir | Out-Null
$OutDir=(Resolve-Path -LiteralPath $OutDir).ProviderPath
$opts=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/utf8output','/warn:4','/r:System.dll','/r:System.Core.dll','/r:System.Security.dll','/r:System.Web.Extensions.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Xaml.dll')
foreach($assembly in 'PresentationFramework','PresentationCore','WindowsBase'){$opts+="/r:$fx\WPF\$assembly.dll"}
Push-Location $PSScriptRoot
try {
    $common=@('Store.cs','Launcher.cs','Adapters.cs','Main.cs','Hub.cs','Preferences.cs','ProcessTracker.cs','DshAdapter.cs','Views.cs','Editor.cs','Chat.cs','Network.cs','Workspace.cs','/resource:Theme.xaml,Theme.xaml','/win32icon:Switch.ico','/win32manifest:Switch.manifest')
    if($Test){
        & $compiler @opts /target:exe /main:CodexSwitch.Tests "/out:$OutDir\Tests.exe" @common Tests.cs Regression.cs
    }else{
        & $compiler @opts /target:winexe /main:CodexSwitch.Program "/out:$OutDir\AIDevSwitch.exe" @common
    }
    if($LASTEXITCODE -ne 0){throw "Compilation failed"}
    if(-not $Test){
        # Workspace folders created by restricted hosts can carry a Low integrity
        # label which csc copies onto the rebuilt EXE. Keep the desktop launcher
        # at normal Medium integrity after every build so it can write user data.
        & icacls "$OutDir\AIDevSwitch.exe" /setintegritylevel Medium | Out-Null
        if($LASTEXITCODE -ne 0){throw "Failed to set launcher Medium integrity label"}
    }
}finally{Pop-Location}
