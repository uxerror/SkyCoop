#requires -Version 5.1
param([string]$GameDir)
$ErrorActionPreference='Stop'
$ProgressPreference='SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (!$GameDir) {
 if ([IO.File]::Exists("$PSScriptRoot/tld.exe")) { $GameDir=$PSScriptRoot }
 else {
  Add-Type -AssemblyName System.Windows.Forms
  $dlg=New-Object Windows.Forms.OpenFileDialog
  $dlg.Title='Select tld.exe in your The Long Dark installation folder'; $dlg.Filter='The Long Dark|tld.exe'
  if ($dlg.ShowDialog() -ne 'OK') {exit 1}
  $GameDir=[IO.Path]::GetDirectoryName($dlg.FileName)
 }
}
$game=(Get-Item -LiteralPath $GameDir).FullName
function CheckGame {
 if (Get-Process -Name tld -ErrorAction SilentlyContinue) {throw 'Close The Long Dark.'}
 if (![IO.File]::Exists("$game/tld.exe") -or ![IO.File]::Exists("$game/GameAssembly.dll") -or ![IO.Directory]::Exists("$game/tld_Data")) {throw 'Invalid game folder.'}
 if(Test-Path -LiteralPath "$game/BepInEx"){throw 'BepInEx detected. Automatic replacement of another mod loader is disabled.'}
 foreach($dir in 'Mods','Plugins','UserLibs','MelonLoader','Mods/SkyModData'){
  $p="$game/$dir"
  if(Test-Path -LiteralPath $p){
   $item=Get-Item -LiteralPath $p -Force
   if(!$item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)){throw "Expected a regular directory: $p"}
  }
 }
}
function Inventory {
 $names=@('MelonLoader','winhttp.dll','version.dll','dobby.dll','opus.dll','rnnoise.dll','WebRtcVad.dll',
 'Mods/SkyCoop.dll','Mods/multiplayerstuff.unity3d','Mods/SkyCoopClient.dll','Mods/SkyCoopServer.dll','Mods/SkyCoop.modcomponent','Mods/skycoop','Mods/SkyModData',
 'Mods/ModComponent.dll','Mods/ModSettings.dll','Plugins/AudioCore.dll',
 'UserLibs/SkyCoopHunt.Rules.dll','UserLibs/Carcass.Client.dll','UserLibs/Carcass.Server.dll','UserLibs/Carcass.Shared.dll')
 foreach($lib in 'LiteNetLib','Mono.Nat','NAudio.Core','NAudio.WinMM','OpenVoiceSharp','OpusDotNet','RNNoise.NET','WebRtcVadSharp'){$names+="UserLibs/$lib.dll"}
 foreach($n in $names){
  $p="$game/$n"
  if(!(Test-Path -LiteralPath $p)){continue}
  $i=Get-Item -LiteralPath $p -Force
  if(($i.Attributes -band [IO.FileAttributes]::ReparsePoint) -or ($i.PSIsContainer -and $n -notin 'MelonLoader','Mods/SkyModData')){throw "Unexpected file or directory: $p"}
  $n
 }
}
function VersionText($path){
 try {if([IO.File]::Exists($path)){return [Diagnostics.FileVersionInfo]::GetVersionInfo($path).FileVersion}} catch {}
}
function ConfirmUpgrade {
 $details=foreach($n in $old){
  $ver=$null
  if($n -eq 'MelonLoader'){
   foreach($sub in 'net6','net472','net35','Managed',''){$ver=VersionText "$game/MelonLoader/$sub/MelonLoader.dll";if($ver){break}}
  }elseif($n -like 'Mods/SkyCoop*.dll'){$ver=VersionText "$game/$n"}
  if($ver){"$n  (v$ver)"}else{$n}
 }
 $msg="Game folder: $game`n`nExisting loader, mod or library files found:`n"+($details -join "`n")+"`n`nMove all listed files and directories out of the active installation and install MelonLoader 0.7.4 + SkyCoop Reborn — UX Edition (unofficial fork uxerror/SkyCoop, ux-v1.0.0-test.3.5)?`n`n$saveWarning`n`nListed components will be moved to:`n$backup`n`nShared libraries may be used by other mods. Review the list, especially version.dll and winhttp.dll. Choose No to exit without changes."
 Write-Host $msg
 if($env:OS -eq 'Windows_NT'){
  Add-Type -AssemblyName System.Windows.Forms
  $result=[System.Windows.Forms.MessageBox]::Show($msg,'SkyCoop Reborn — UX Edition - Replace components',[System.Windows.Forms.MessageBoxButtons]::YesNo,[System.Windows.Forms.MessageBoxIcon]::Warning,[System.Windows.Forms.MessageBoxDefaultButton]::Button2)
  return ($result -eq [System.Windows.Forms.DialogResult]::Yes)
 }
 return ((Read-Host 'Type YES to replace components') -ceq 'YES')
}
CheckGame
$old=@(Inventory)
$backup=Join-Path $game ('SkyCoop-Backup-'+(Get-Date -Format 'yyyyMMdd-HHmmss')+'-'+[guid]::NewGuid().ToString('N').Substring(0,6))
$saveWarning='Experimental build: saves may be corrupted. Back up your game and server saves before installing and playing.'
if($old.Count -and !(ConfirmUpgrade)){Write-Host 'Cancelled. Game files have not been changed.';exit 0}
Write-Host "SkyCoop Reborn — UX Edition (unofficial fork uxerror/SkyCoop, ux-v1.0.0-test.3.5) -> $game"
Write-Warning $saveWarning
$tmp=Join-Path ([IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$stage="$tmp/files"
function Fetch($url,$path,$hash) {
 Write-Host ('Downloading: '+($url.Split('/')[-1]))
 [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
 Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $path -TimeoutSec 240
 $algo=if($hash.Length -eq 128){'SHA512'}else{'SHA256'}
 if((Get-FileHash -LiteralPath $path -Algorithm $algo).Hash -ne $hash){throw "Checksum mismatch: $url"}
}
function Part($pkg,$sha,$entry,$target){
 $zip="$tmp/$sha.zip"
 if(![IO.File]::Exists($zip)){Fetch "https://api.nuget.org/v3-flatcontainer/$pkg" $zip $sha}
 $z=[IO.Compression.ZipFile]::OpenRead($zip)
 try {[IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry($entry),"$stage/$target")} finally {$z.Dispose()}
}
try {
 [void][IO.Directory]::CreateDirectory("$stage/UserLibs")
 Fetch 'https://github.com/LavaGang/MelonLoader/releases/download/v0.7.4/MelonLoader.x64.zip' "$tmp/ml.zip" '1cf09689e87b3cd152c64bc6a158f115b7b3492e596cd9ca6a4f6bbfe9d1a03a'
 Fetch 'https://github.com/Filigrani/SkyCoop/releases/download/RebornV1/SkyCoopRebornPublicBeta1.zip' "$tmp/sky.zip" 'd615990de9f174a4a79c3775e0af555af6a4f5065c40dac4f06ee0d8ac04846b'
 $forkZip="$tmp/SkyCoop-uxerror-test3.5.zip"
 $localFork="$PSScriptRoot/SkyCoop-uxerror-test3.5.zip"
 $forkHash='892433528ad4f0d777c41e3c48c260406971dd19768e97cc6e94565338ec9d38'
 if([IO.File]::Exists($localFork)){
  Write-Host "Local fork archive: $localFork"
  [IO.File]::Copy($localFork,$forkZip)
  if((Get-FileHash -LiteralPath $forkZip -Algorithm SHA256).Hash -ne $forkHash){throw "Checksum mismatch: $localFork"}
 }else{
  Fetch 'https://github.com/uxerror/SkyCoop/releases/download/ux-v1.0.0-test.3.5/SkyCoop-uxerror-test3.5.zip' $forkZip $forkHash
 }
 [IO.Compression.ZipFile]::ExtractToDirectory("$tmp/ml.zip",$stage)
 [IO.Compression.ZipFile]::ExtractToDirectory("$tmp/sky.zip","$stage/Mods")
 $z=[IO.Compression.ZipFile]::OpenRead($forkZip)
 try {
  foreach($entry in 'Mods/SkyCoopClient.dll','Mods/SkyCoopServer.dll','UserLibs/Carcass.Client.dll','UserLibs/Carcass.Server.dll','UserLibs/Carcass.Shared.dll'){
   [IO.Compression.ZipFileExtensions]::ExtractToFile($z.GetEntry($entry),"$stage/$entry",$true)
  }
 } finally {$z.Dispose()}
 Fetch 'https://github.com/DigitalzombieTLD/ModSettings/releases/download/v2.2.6/ModSettings.dll' "$stage/Mods/ModSettings.dll" '2826e471091ab63ad2ea6ff500e4f4ed87825957f7e559058e0a69b534658f29'
 Fetch 'https://github.com/dommrogers/ModComponent/releases/download/7.0.0/ModComponent.dll' "$stage/Mods/ModComponent.dll" '72182038dd95ea231d562c5ddbca67f4e608ba5b4df4119b0844f41c9136ad3d'
 Fetch 'https://github.com/DigitalzombieTLD/AudioCore/releases/download/v3.1.5/AudioCore.dll' "$stage/Plugins/AudioCore.dll" '36b2f3d44d8fb6ca5d4baad7fdcdf8ec73a488b1de017ce3a1a26d1302d6e426'
Part 'litenetlib/2.1.4/litenetlib.2.1.4.nupkg' '9d2dd27c43fa1855d2ad306c44c2334bd0917ac9e8b8bc2535f0f781f4173513' 'lib/netstandard2.1/LiteNetLib.dll' 'UserLibs/LiteNetLib.dll'
Part 'mono.nat/3.0.4/mono.nat.3.0.4.nupkg' '35d3aab94d8d68ab42bf4a75f9e63a6b08ce070c337fdd82c002780e0cf6fb83' 'lib/net6.0/Mono.Nat.dll' 'UserLibs/Mono.Nat.dll'
Part 'naudio.core/2.2.1/naudio.core.2.2.1.nupkg' '794645dbfd30e4880663d52d9d9224d55c301fa54228ff623c95d572c7887347' 'lib/netstandard2.0/NAudio.Core.dll' 'UserLibs/NAudio.Core.dll'
Part 'naudio.winmm/2.2.1/naudio.winmm.2.2.1.nupkg' '48da978d715f219489c050ee8c32c64f80ff73718eba237ebcbc636ba5902be3' 'lib/netstandard2.0/NAudio.WinMM.dll' 'UserLibs/NAudio.WinMM.dll'
Part 'openvoicesharp/1.0.3/openvoicesharp.1.0.3.nupkg' 'f672ae77d44b5204b341fd76c7b120e8c7785bb91636207fae90b4fb0685fc12' 'lib/net6.0/OpenVoiceSharp.dll' 'UserLibs/OpenVoiceSharp.dll'
Part 'opusdotnet/1.0.3/opusdotnet.1.0.3.nupkg' '49dbe42a4de223eb9f3f1e5a631c3b40c8a098916a21829cd4af7263923caa35' 'lib/netstandard2.0/OpusDotNet.dll' 'UserLibs/OpusDotNet.dll'
Part 'opusdotnet.opus.win-x64/1.3.1/opusdotnet.opus.win-x64.1.3.1.nupkg' '24a2078d0e7618130411dd8c81d6970a83ea52385a1495f3cae3a4e60264b8dd' 'runtimes/win-x64/native/opus.dll' 'opus.dll'
Part 'webrtcvadsharp/1.3.2/webrtcvadsharp.1.3.2.nupkg' '61e28bb086f1e80b1171999da0b3ca71451353cde42b8029455653eec264fcce' 'lib/netstandard2.0/WebRtcVadSharp.dll' 'UserLibs/WebRtcVadSharp.dll'
Part 'webrtcvadsharp/1.3.2/webrtcvadsharp.1.3.2.nupkg' '61e28bb086f1e80b1171999da0b3ca71451353cde42b8029455653eec264fcce' 'build/win-x64/native/WebRtcVad.dll' 'WebRtcVad.dll'
Part 'yellowdogman.rrnoise.net/0.1.6/yellowdogman.rrnoise.net.0.1.6.nupkg' '8ebf4be84fb6519ac573adfa5f5b2d3563d543d97047371e60c42edb6fa8f15e' 'lib/netstandard2.0/RNNoise.NET.dll' 'UserLibs/RNNoise.NET.dll'
Part 'yellowdogman.rrnoise.net/0.1.6/yellowdogman.rrnoise.net.0.1.6.nupkg' '8ebf4be84fb6519ac573adfa5f5b2d3563d543d97047371e60c42edb6fa8f15e' 'runtimes/win-x64/native/rnnoise.dll' 'rnnoise.dll'
 if ($env:OS -eq 'Windows_NT' -and !(Test-Path "${env:ProgramW6432}/dotnet/shared/Microsoft.WindowsDesktop.App/6.0.36")) {
  Fetch 'https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/6.0.36/windowsdesktop-runtime-6.0.36-win-x64.exe' "$tmp/runtime.exe" '86fa63997e7e0dc6f3bf609e00880388dcf8d985c8f6417d07ebbbb1ecc957bf90214c8ff93f559a0e762b5626ba8c56c581f4d506aa4de7555f9792c2da254d'
  if((Get-AuthenticodeSignature -LiteralPath "$tmp/runtime.exe").Status -ne 'Valid'){throw 'Microsoft signature verification failed.'}
  $p=Start-Process -FilePath "$tmp/runtime.exe" -Wait -PassThru
  if($p.ExitCode -notin 0,3010){throw ".NET installation cancelled or failed: $($p.ExitCode)"}
  if($p.ExitCode -eq 3010){Write-Warning 'Restart your computer before launching the game.'}
 }
 CheckGame
 if((@(Inventory) -join '|') -cne ($old -join '|')){throw 'The existing installation has changed. Run the installer again.'}
 $moved=New-Object 'System.Collections.Generic.List[string]'
 $dirs=New-Object 'System.Collections.Generic.List[string]'
 $created=New-Object 'System.Collections.Generic.List[string]'
 $files=@(Get-ChildItem -LiteralPath $stage -Recurse -File -Force)
 try {
  if($old.Count){
   if(Test-Path -LiteralPath $backup){throw 'The backup directory already exists.'}
   [void][IO.Directory]::CreateDirectory($backup)
   foreach($n in $old){
    $from=Join-Path $game $n; $dest=Join-Path $backup $n
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest))
    if([IO.Directory]::Exists($from)){[IO.Directory]::Move($from,$dest)}else{[IO.File]::Move($from,$dest)}
    $moved.Add($n)
   }
   Write-Host "Backup: $backup"
  }
  foreach($d in (Get-ChildItem -LiteralPath $stage -Directory -Force -Recurse | Sort-Object {$_.FullName.Length})){
   $dir=$game+$d.FullName.Substring($stage.Length)
   if(![IO.Directory]::Exists($dir)){[void][IO.Directory]::CreateDirectory($dir);$dirs.Add($dir)}
  }
  foreach($f in $files){
   $to=$game+$f.FullName.Substring($stage.Length)
   [IO.File]::Copy($f.FullName,$to,$false); $created.Add($to)
   if((Get-FileHash -LiteralPath $to).Hash -ne (Get-FileHash -LiteralPath $f.FullName).Hash){throw "Copy verification failed: $to"}
  }
 } catch {
  $cause=$_
  foreach($item in $created){try{[IO.File]::Delete($item)}catch{Write-Warning $_}}
  for($j=$dirs.Count-1;$j -ge 0;$j--){try{[IO.Directory]::Delete($dirs[$j],$false)}catch{Write-Warning $_}}
  foreach($n in $moved){
   try{
    $src=Join-Path $backup $n; $dest=Join-Path $game $n
    if([IO.Directory]::Exists($src)){[IO.Directory]::Move($src,$dest)}else{[IO.File]::Move($src,$dest)}
   }catch{Write-Warning "Could not restore $n. Check $backup. $_"}
  }
  throw $cause
 }
 Write-Host "Installation complete ($($files.Count) files). Launch the game through Steam and select Multiplayer." -ForegroundColor Green
} finally {if(Test-Path -LiteralPath $tmp){Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction Continue}}
