#Requires -Version 7.0
[CmdletBinding()]
param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [string]$VsGamePath = (Join-Path $PSScriptRoot '../vs_client_linux-x64_1.22.7/vintagestory'),
    [switch]$RunTests
)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $game = (Resolve-Path -LiteralPath $VsGamePath).Path
    $info = Get-Content -Raw -LiteralPath modinfo.json | ConvertFrom-Json
    if ($info.modid -cne 'betterbonfires' -or $info.version -cne '1.0.2' -or $info.name -cne 'Better Bonfires' -or ($info.authors -join ',') -cne 'HansJack') { throw 'Incorrect release metadata' }
    dotnet build BetterBonfires.slnx -c $Configuration "-p:VsGamePath=$game" --nologo
    if ($LASTEXITCODE) {throw 'Build failed'}
    if ($RunTests) {
        dotnet "tests/BetterBonfires.Tests/bin/$Configuration/net10.0/BetterBonfires.Tests.dll" $PSScriptRoot $game
        if ($LASTEXITCODE) {throw 'Tests failed'}
    }
    $binary = "src/BetterBonfires/bin/$Configuration/net10.0"
    $files = [ordered]@{
        'modinfo.json' = 'modinfo.json'
        'modicon.png' = 'modicon.png'
        'LICENSE' = 'LICENSE'
    }
    foreach ($dll in @('betterbonfires','BetterBonfires.Core','BetterBonfires.Application')) {
        $path = "$binary/$dll.dll"
        if ([Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $path)).Version.ToString(3) -ne $info.version) {throw 'Assembly version mismatch'}
        $files["$dll.dll"] = $path
    }
    foreach ($file in Get-ChildItem 'assets/betterbonfires' -Recurse -File -Include '*.json','*.png') {
        $name = [IO.Path]::GetRelativePath($PSScriptRoot,$file.FullName).Replace('\','/')
        $files[$name]=$file.FullName
    }
    $out = Join-Path $PSScriptRoot 'artifacts'
    [IO.Directory]::CreateDirectory($out) | Out-Null
    $zip = Join-Path $out "betterbonfires-$($info.version).zip"
    $tmp = "$zip.$([guid]::NewGuid().ToString('N')).tmp"
    $archive = [IO.Compression.ZipFile]::Open($tmp, 'Create')
    try {
        foreach ($name in $files.Keys) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Resolve-Path -LiteralPath $files[$name]).Path,$name,'Optimal') | Out-Null
        }
    } finally { $archive.Dispose() }
    $check = [IO.Compression.ZipFile]::OpenRead($tmp)
    try {
        if ($check.Entries.Count -ne $files.Count) {throw 'Missing package entries'}
        if (!$check.GetEntry('LICENSE') -or $check.Entries.FullName -match '\.(md|txt)$') {
            throw 'The release must include LICENSE and exclude .md and .txt files.'
        }
        foreach ($entry in $check.Entries) {
            $stream = $entry.Open()
            try { $actual = (Get-FileHash -InputStream $stream).Hash } finally { $stream.Dispose() }
            if ($actual -ne (Get-FileHash -LiteralPath $files[$entry.FullName]).Hash) {throw "Mismatch in $($entry.FullName)"}
        }
    } finally { $check.Dispose() }
    [IO.File]::Move($tmp,$zip,$true)
    Write-Host "Verified $zip ($($files.Count) entries)"
} finally { Pop-Location }
