#Requires -Version 7.0
param(
    [string]$VsGamePath=(Join-Path $PSScriptRoot '../../vs_client_linux-x64_1.22.7/vintagestory'),
    [string]$NativeLibraryPath='D:/Vintagestory/Lib',
    [int]$Port=42673,
    [string]$RealSmokePath="",
    [string]$SlssPath="",
    [string]$HerbalInfusionsPath="",
    [string]$BricklayersPath="",
    [string]$ExpandedMatterPath="",
    [string[]]$AdditionalMods=@(),
    [switch]$Integration
)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$game=(Resolve-Path $VsGamePath).Path
$run=Join-Path $root ('obj/smoke/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff'))
$data=Join-Path $run 'data'
$mods=Join-Path $run 'mods'
New-Item -ItemType Directory -Path $mods,$data | Out-Null
if (Get-ChildItem "$game/Mods" -File | Where-Object Name -NotMatch '^(VS(SurvivalMod|CreativeMod|Essentials)\.(dll|pdb)|do_not_add_mods_here\.txt)$') { throw 'Use an unmodified game installation.' }
Copy-Item -LiteralPath "$root/artifacts/betterbonfires-1.0.2.zip" -Destination $mods
if ($AdditionalMods) { Copy-Item -LiteralPath $AdditionalMods -Destination $mods }
if ($BricklayersPath) {
    if (!$ExpandedMatterPath) { throw 'Bricklayers requires Expanded Matter.' }
    Copy-Item -LiteralPath $BricklayersPath,$ExpandedMatterPath -Destination $mods
}
if ($HerbalInfusionsPath) { Copy-Item -LiteralPath $HerbalInfusionsPath -Destination $mods }
if ($SlssPath) {
    if ([IO.Path]::GetFileName($SlssPath) -notmatch '^vsslssmod-\d+\.\d+\.\d+\.zip$') { throw 'Expected SLSS release ZIP' }
    Copy-Item -LiteralPath $SlssPath -Destination $mods
}
if ($RealSmokePath) {
    if ([IO.Path]::GetFileName($RealSmokePath) -ne "Real Smoke-2.0.0.zip") { throw 'Expected Real Smoke 2.0.0' }
    Copy-Item -LiteralPath $RealSmokePath -Destination $mods
}
if ($Integration) {
    $project="$root/tests/BetterBonfires.ServerTests"
    dotnet build "$project/BetterBonfires.ServerTests.csproj" -c Release "-p:VsGamePath=$game" --nologo
    if($LASTEXITCODE){throw 'Server tests failed to compile'}
    $probe=New-Item -ItemType Directory -Path "$mods/bonfiretests"
    Copy-Item -LiteralPath "$project/bin/Release/net10.0/BetterBonfires.ServerTests.dll","$project/modinfo.json" -Destination $probe.FullName
}
$start=[Diagnostics.ProcessStartInfo]::new()
$start.FileName=(Get-Command dotnet -CommandType Application | Select-Object -First 1).Source
$start.WorkingDirectory=$game
$start.CreateNoWindow=$true
$start.UseShellExecute=$false
$start.RedirectStandardInput=$start.RedirectStandardOutput=$start.RedirectStandardError=$true
if ($NativeLibraryPath) { $start.Environment['PATH']=$NativeLibraryPath+[IO.Path]::PathSeparator+$start.Environment['PATH'] }
foreach ($a in @("$game/VintagestoryServer.dll",'--dataPath',$data,'--addModPath',$mods,'--ip','127.0.0.1','--port',"$Port")) {$start.ArgumentList.Add($a)}
if ($Integration) { $start.Environment['BETTERBONFIRES_TEST_WORLD']='1' }
$child=[Diagnostics.Process]::Start($start)
$stdout=$child.StandardOutput.ReadToEndAsync()
$stderr=$child.StandardError.ReadToEndAsync()
Write-Host "Server test data $data"
$ok=$false
try {
    $deadline=[DateTime]::UtcNow.AddSeconds($(if ($BricklayersPath) {200} else {115}))
    while (!$child.HasExited -and [DateTime]::UtcNow -lt $deadline) {
        Start-Sleep -Milliseconds 500
        if(!(Test-Path "$data/Logs/server-main.log")){continue}
        $main=Get-Content "$data/Logs/server-main.log" -Raw
        if($main -match 'BONFIRE_TEST_FAILED|\[Fatal\]'){break}
        if($main -match 'Dedicated Server now running' -and (!$Integration -or $main -match 'BONFIRE_TEST_PASSED')){
            $ok=$true
            break
        }
    }
} finally {
    if (!$child.HasExited) {
        $child.StandardInput.WriteLine('/stop')
        $child.StandardInput.Flush()
        if(!$child.WaitForExit(25000)){$child.Kill($true);$child.WaitForExit();$ok=$false}
    }
    $stdout.Result | Set-Content "$run/stdout.log"
    $stderr.Result | Set-Content "$run/stderr.log"
}
$main=Get-Content "$data/Logs/server-main.log" -Raw
$main -split "\r?\n" | Where-Object {$_ -match 'bonfire|\[Error\]|Dedicated Server now running|\[Fatal\]'} | Select-Object -First 24
if ($HerbalInfusionsPath -and $Integration -and $main -notmatch 'BONFIRE_TEA_PASSED') { $ok=$false }
if ($SlssPath -and $Integration -and $main -notmatch 'BONFIRE_ASH_PASSED SLSS True') { $ok=$false }
if ($RealSmokePath -and $Integration -and $main -notmatch 'real smoke True') { $ok=$false }
if ($Integration -and $main -notmatch 'BONFIRE_SETTING_PASSED') { $ok=$false }
if ($Integration -and $main -notmatch 'BONFIRE_RECIPES_PASSED') { $ok=$false }
if ($Integration -and ($main -notmatch 'BONFIRE_HEATING_PASSED' -or $main -notmatch 'BONFIRE_INPUTS_PASSED')) { $ok=$false }
if ($BricklayersPath -and $Integration -and $main -notmatch 'BONFIRE_SLATE_PASSED charcoal and bricklayers:wateringcancolored-burnt-malachite') { $ok=$false }
if ($Integration -and $main -notmatch 'BONFIRE_RELOAD_PASSED') { $ok=$false }
if ($Integration -and ($main -notmatch 'BONFIRE_MODES_PASSED' -or $main -notmatch 'BONFIRE_STACKS_PASSED' -or $main -notmatch 'BONFIRE_RING_PASSED' -or $main -notmatch 'BONFIRE_ROTATION_PASSED' -or $main -notmatch 'BONFIRE_COLLISIONS_PASSED' -or $main -notmatch 'BONFIRE_HANDBOOK_PASSED')) { $ok=$false }
if(!$ok -or $child.ExitCode -ne 0 -or $main -notmatch 'Loaded 11 designs' -or $main -match '\[Error\]|\[Fatal\]|BONFIRE_TEST_FAILED') {throw "Server smoke test failed. Logs in $run"}
Write-Host 'Server started and stopped cleanly.'
