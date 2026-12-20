$ErrorActionPreference='Stop'
$framework=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc=Join-Path $framework 'csc.exe'
$app=Join-Path (Get-Location).Path 'outputs\SoXemPhim.exe'
$temp=Join-Path (Get-Location).Path 'work\SoXemPhim.exe'
$ico=(Resolve-Path -LiteralPath 'work/SoXemPhim.ico').Path
$resources=@('week-snapshot.json','posters.zip','dwebp.exe','webp-COPYING','webp-PATENTS','imported-film-names.txt','player.js','WebView2Loader.dll','WebView2-LICENSE.txt') | ForEach-Object {"/resource:work/$_,$_"}
$sources=@('SoXemPhim.cs','PlaybackBridge.cs','WebSchedule.cs','FilmPlayer.cs') | ForEach-Object {(Resolve-Path -LiteralPath (Join-Path 'work' $_)).Path}
& $csc /nologo /target:winexe /platform:x64 "/out:$temp" "/win32icon:$ico" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Net.Http.dll /reference:System.Web.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:work/webview2/lib/net462/Microsoft.Web.WebView2.Core.dll /reference:work/webview2/lib/net462/Microsoft.Web.WebView2.WinForms.dll @resources /resource:work/webview2/lib/net462/Microsoft.Web.WebView2.Core.dll,Microsoft.Web.WebView2.Core.dll /resource:work/webview2/lib/net462/Microsoft.Web.WebView2.WinForms.dll,Microsoft.Web.WebView2.WinForms.dll @sources
if($LASTEXITCODE -ne 0){exit $LASTEXITCODE}
$test=Start-Process -FilePath $temp -ArgumentList '--test' -Wait -PassThru -WindowStyle Hidden
if($test.ExitCode -ne 0){exit $test.ExitCode}
$test=Start-Process -FilePath $temp -ArgumentList '--player-test' -Wait -PassThru -WindowStyle Hidden
if($test.ExitCode -ne 0){exit $test.ExitCode}
foreach($p in @(Get-Process SoXemPhim -ErrorAction SilentlyContinue)){
 if($p.Path -ne $app){continue}
 if($p.CloseMainWindow() -and $p.WaitForExit(2000)){continue}
 if(!$p.HasExited){Stop-Process -Id $p.Id -Force;$p.WaitForExit(5000)|Out-Null}
}
Copy-Item -LiteralPath $temp -Destination $app -Force
foreach($name in 'manifest.json','watch.js','bridge.js'){Copy-Item -LiteralPath (Join-Path 'work' $name) -Destination 'work/EdgeLink' -Force}
Get-Item -LiteralPath $app | Select-Object Name,Length



