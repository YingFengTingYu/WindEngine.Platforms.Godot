param(
    [string]$Godot = $env:GODOT4,
    [string]$Project = "$PSScriptRoot/../samples/Hello.Godot/Hello.Godot.csproj",
    [string]$Output = "$PSScriptRoot/../artifacts/godot-player/Hello.exe",
    [string]$WindEngineSourceRoot = $env:WindEngineSourceRoot,
    [switch]$Verify
)
$ErrorActionPreference = 'Stop'
if (!$WindEngineSourceRoot) { $WindEngineSourceRoot = "$PSScriptRoot/../../WindEngine" }
$WindEngineSourceRoot = (Resolve-Path -LiteralPath $WindEngineSourceRoot).Path
$packer = Join-Path $WindEngineSourceRoot 'tools/WindEngine.Pack/WindEngine.Pack.csproj'
if (!$Godot) { $Godot = (Get-Command godot -ErrorAction Stop).Source }
$editor = (Get-Command $Godot -ErrorAction Stop).Source
$console = Join-Path (Split-Path $editor) ([IO.Path]::GetFileNameWithoutExtension($editor) + '_console.exe')
if (Test-Path -LiteralPath $console) { $editor = $console }
$version = (& $editor --version | Out-String).Trim()
if (!$version.StartsWith('4.8.rc1.mono.')) { throw "Expected Godot 4.8 RC1 .NET. Found $version" }
$game = (Resolve-Path -LiteralPath $Project).Path
$projectDir = Split-Path $game
$player = [IO.Path]::GetFullPath($Output)
$outputDir = Split-Path $player
$data = Join-Path $projectDir 'BuildData'
$stage = Join-Path $data ([Guid]::NewGuid().ToString('N'))
$exportDir = Join-Path $outputDir ('.godot-export-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $stage,$exportDir -Force
$previousSourceRoot = $env:WindEngineSourceRoot
$env:WindEngineSourceRoot = $WindEngineSourceRoot
try {
    # Keep staging out of the Godot asset database and load the final archive by file range.
    $null = New-Item -ItemType File -Path "$data/.gdignore" -Force
    dotnet publish $game -c Release -o $stage -p:NuGetAudit=false -p:WindEnginePublishContentArchive=false -p:_WindOwnNoticeCopyMode=PreserveNewest --nologo
    if ($LASTEXITCODE) { throw 'Godot game assembly build failed.' }
    if (!(Test-Path -LiteralPath "$stage/wind-assets/engine.catalog")) { throw 'Missing engine.catalog in game output.' }
    dotnet run --project $packer -c Release -p:NuGetAudit=false -- content "$stage/wind-assets" "$stage/Game.content"
    if ($LASTEXITCODE) { throw 'Godot Game.content build failed.' }
    [IO.File]::Move("$stage/Game.content","$data/Game.content",$true)
    dotnet run --project "$PSScriptRoot/../tools/WindEngine.Godot.ShaderCheck" -c Release -p:NuGetAudit=false -- "$data/Game.content" "$projectDir/WindEngine/Effects" "$PSScriptRoot/../src/platforms/WindEngine.Platforms.Godot/Shaders/Effects" | ForEach-Object { Write-Warning $_ }
    if ($LASTEXITCODE) { throw 'Unable to inspect packaged Godot effects.' }
    & $editor --headless --path $projectDir --import | Out-Host
    if ($LASTEXITCODE) { throw 'Godot resource import failed.' }
    $exported = Join-Path $exportDir ([IO.Path]::GetFileName($player))
    & $editor --headless --path $projectDir --export-release 'Windows Desktop' $exported | Out-Host
    $managed = @(Get-ChildItem -LiteralPath $exportDir -Directory -Filter 'data_*_windows_x86_64')
    if ($LASTEXITCODE -or !(Test-Path -LiteralPath $exported) -or $managed.Count -ne 1) {
        throw 'Godot Windows .NET export failed. Check the game solution and matching Windows export templates.'
    }
    # Godot merges into an existing data directory, retaining removed DLLs and loose bundles.
    $managedPath = Join-Path $outputDir $managed[0].Name
    $backup = Join-Path $exportDir 'previous-managed-data'
    if (Test-Path -LiteralPath $managedPath) { [IO.Directory]::Move($managedPath, $backup) }
    try { [IO.Directory]::Move($managed[0].FullName, $managedPath) }
    catch {
        if (Test-Path -LiteralPath $backup) { [IO.Directory]::Move($backup, $managedPath) }
        throw
    }
    foreach ($file in Get-ChildItem -LiteralPath $exportDir -File) {
        [IO.File]::Move($file.FullName, (Join-Path $outputDir $file.Name), $true)
    }
    Copy-Item -LiteralPath "$data/Game.content" -Destination $outputDir -Force
    if (Test-Path -LiteralPath "$stage/licenses") { Copy-Item -LiteralPath "$stage/licenses" -Destination $outputDir -Force -Recurse }
} finally {
    $env:WindEngineSourceRoot = $previousSourceRoot
    $resolved = (Resolve-Path -LiteralPath $stage).Path
    if ([IO.Path]::GetDirectoryName($resolved) -ne (Resolve-Path -LiteralPath $data).Path) { throw "Unexpected staging path: $resolved" }
    Remove-Item -LiteralPath $resolved -Recurse -Force
    $resolvedExport = (Resolve-Path -LiteralPath $exportDir).Path
    if ([IO.Path]::GetDirectoryName($resolvedExport) -ne (Resolve-Path -LiteralPath $outputDir).Path) { throw "Unexpected export path: $resolvedExport" }
    Remove-Item -LiteralPath $resolvedExport -Recurse -Force
}
if ($Verify) {
    $log = Join-Path $data 'windows-verification.log'
    $process = Start-Process $player -WindowStyle Hidden -PassThru -ArgumentList @('--log-file',('"' + $log + '"'),'--','--verify')
    if (!$process.WaitForExit(120000)) { $process.Kill(); throw "Godot Player timed out. See $log" }
    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'PASS WindEngine Godot Windows GPU' -Quiet)) {
        throw "Godot Player verification failed. See $log"
    }
}
Write-Output $player
