param([string]$GameDir = (Split-Path -Parent $PSScriptRoot), [string]$UnityZip)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path -LiteralPath $GameDir).Path
$game = Join-Path $root 'GameAssembly.dll'
$loader = Join-Path $root 'MelonLoader'
$gen = Join-Path $loader 'Dependencies\Il2CppAssemblyGenerator'
$files = Join-Path $PSScriptRoot 'files'
$installed = Get-Item -LiteralPath (Join-Path $loader 'net6\MelonLoader.dll')
if ($installed.VersionInfo.ProductVersion -notlike '0.7.3*') { throw 'Install official MelonLoader 0.7.3 x64 first.' }
if ((Get-FileHash "$loader\net6\Il2CppInterop.Generator.dll").Hash -ne '84de44214abf234a419a991f0b9dc91e2e39fceb2cc0a4136a79fa369777ff23') { throw 'Reinstall the official MelonLoader 0.7.3 x64 files first.' }
if ((Get-Item "$root\UnityPlayer.dll").VersionInfo.ProductVersion -notlike '6000.6.10*') { throw 'This fix requires Unity 6000.6.10f1.' }
function Assert-GameClosed {
    foreach ($p in (Get-Process -Name IntoTheDeadOurDarkestDays -ErrorAction SilentlyContinue)) {
        if (!$p.Path -or ($p.Path -eq (Join-Path $root 'IntoTheDeadOurDarkestDays.exe'))) { throw 'Close the game first.' }
    }
}
Assert-GameClosed
foreach ($line in (Get-Content -LiteralPath "$PSScriptRoot\SHA256SUMS.txt")) {
    $hash,$name = $line -split '  ',2
    if ((Get-FileHash -LiteralPath (Join-Path $PSScriptRoot $name)).Hash -ne $hash) { throw "File verification failed for $name" }
}
$work = Join-Path $root ('DDT-Backup-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$unity = Join-Path $work 'UnityDependencies'
$refs = Join-Path $work 'Il2CppAssemblies'
$dummy = Join-Path $work 'Input'
if (!$UnityZip) {
    $UnityZip = Join-Path $work 'Managed.zip'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://github.com/LavaGang/MelonLoader.UnityDependencies/releases/download/6000.6.10/Managed.zip' -OutFile $UnityZip
}
if ((Get-FileHash -LiteralPath $UnityZip).Hash -ne '0E6FFD6F15F18253E136686D4B8FCEDA1E4CAE57B02EA78EA53B465376CF8FB6') { throw 'Unexpected Unity dependency archive.' }
Expand-Archive -LiteralPath $UnityZip -DestinationPath $unity
$cpp = "$files\MelonLoader\Dependencies\Il2CppAssemblyGenerator\Cpp2IL\Cpp2IL.exe"
$gameHash = (Get-FileHash -LiteralPath $game -Algorithm SHA512).Hash
Push-Location -LiteralPath $work
try {
    & $cpp --game-path $root --use-processor attributeanalyzer attributeinjector --output-as dummydll --output-to $dummy
    if ($LASTEXITCODE -ne 0 -or !(Test-Path "$dummy\DRS.Model.dll")) { throw 'Cpp2IL generation failed.' }
    & dotnet "$files\Generator\Il2CppInterop.CLI.dll" generate --input $dummy --output $refs --unity $unity --game-assembly $game --use-opt-out-prefixing --dont-add-prefix-to Unity --dont-add-prefix-to Assembly-CSharp
    if ($LASTEXITCODE -ne 0) { throw 'Reference generation failed.' }
    foreach ($file in 'Il2CppDRS.Model.dll','Il2CppDRS.Game.dll','Il2CppDRS.Presentation.dll','Il2Cppmscorlib.dll','UnityEngine.CoreModule.dll') {
        if (!(Test-Path -LiteralPath "$refs\$file")) { throw "Missing $file" }
    }
} finally { Pop-Location }
Assert-GameClosed
if ((Get-FileHash -LiteralPath $game -Algorithm SHA512).Hash -ne $gameHash) { throw 'Game updated during generation. Start again.' }
$config = @(
    '[Il2CppAssemblyGenerator]'
    "GameAssemblyHash = ""$gameHash"""
    'UnityVersion = "6000.6.10"'
    'DumperVersion = "2022.1.0-pre-release.21"'
    'DumperSCRSVersion = "2022.1.0-pre-release.21"'
    'OldFiles = [ ]'
)
Set-Content -LiteralPath "$work\Config.cfg" -Value $config -Encoding ASCII
$pairs = [ordered]@{}
foreach ($f in (Get-ChildItem -LiteralPath "$files\MelonLoader" -Recurse -File)) {
    $pairs[$f.FullName] = Join-Path $root $f.FullName.Substring($files.Length+1)
}
$pairs[$unity] = "$gen\UnityDependencies"
$pairs[$refs] = "$loader\Il2CppAssemblies"
$pairs["$work\Config.cfg"] = "$gen\Config.cfg"
$previous = Join-Path $work 'Previous'
$undo = New-Object System.Collections.Stack
try {
    foreach ($src in $pairs.Keys) {
        $dest = $pairs[$src]
        $backup = Join-Path $previous $dest.Substring($root.Length+1)
        New-Item -ItemType Directory -Force -Path (Split-Path $dest) | Out-Null
        if (Test-Path -LiteralPath $dest) {
            New-Item -ItemType Directory -Force -Path (Split-Path $backup) | Out-Null
            Move-Item -LiteralPath $dest -Destination $backup
        }
        $undo.Push(@($dest,$backup))
        if ($src.StartsWith($work + '\')) { Move-Item -LiteralPath $src -Destination $dest }
        else { Copy-Item -LiteralPath $src -Destination $dest }
    }
} catch {
    while ($undo.Count) {
        $dest,$backup = $undo.Pop()
        if (Test-Path -LiteralPath $dest) { Move-Item -LiteralPath $dest -Destination (Join-Path $work ([guid]::NewGuid().ToString('N'))) }
        if (Test-Path -LiteralPath $backup) { Move-Item -LiteralPath $backup -Destination $dest }
    }
    throw
}
Write-Host "Compatibility files installed. Keep the backup at $work until the game starts correctly."
