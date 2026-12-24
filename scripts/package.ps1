$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root '.codex-plugin\plugin.json') | ConvertFrom-Json
if ($manifest.version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version.' }
$releases = Join-Path $root 'releases'
$output = [IO.Path]::GetFullPath((Join-Path $releases ('doubao-audio-' + $manifest.version + '-windows-x64')))
if (Test-Path -LiteralPath $output) { throw 'Release exists. Bump the version or archive the previous package first.' }
& (Join-Path $PSScriptRoot 'build.ps1')
& (Join-Path $PSScriptRoot 'verify.ps1')
$staging = [IO.Path]::GetFullPath((Join-Path $root ('artifacts\package-' + [Guid]::NewGuid().ToString('N'))))
New-Item -ItemType Directory -Path $staging | Out-Null
# Only runtime files, plugin discovery/skills and licenses belong in the portable directory.
$allowlist = @(
    '.codex-plugin\plugin.json', '.agents\plugins\marketplace.json',
    'skills\doubao-audio\SKILL.md', 'skills\doubao-audio\agents\openai.yaml', 'skills\doubao-audio\references\runtime.md',
    'runtime\win-x64\doubao-audio.exe', 'runtime\win-x64\tools\speech-cli.exe',
    'runtime\win-x64\tools\LICENSE', 'runtime\win-x64\tools\Third-party software notice.md',
    'runtime\win-x64\licenses\Microsoft.AspNetCore.App.Runtime.win-x64\LICENSE.txt',
    'runtime\win-x64\licenses\Microsoft.AspNetCore.App.Runtime.win-x64\THIRD-PARTY-NOTICES.TXT',
    'runtime\win-x64\licenses\Microsoft.NETCore.App.Runtime.win-x64\LICENSE.TXT',
    'runtime\win-x64\licenses\Microsoft.NETCore.App.Runtime.win-x64\THIRD-PARTY-NOTICES.TXT',
    'runtime\win-x64\licenses\Microsoft.WindowsDesktop.App.Runtime.win-x64\LICENSE',
    'LICENSE', 'THIRD_PARTY_NOTICES.md'
)
foreach ($relative in $allowlist) {
    $source = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $source -PathType Leaf) -or [IO.Path]::GetExtension($source) -ieq '.pdb') { throw 'Missing or forbidden release file.' }
    $destination = Join-Path $staging $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination -Exclude '*.pdb'
}
$files = @(Get-ChildItem -LiteralPath $staging -Recurse -File -Force)
$actual = @($files | ForEach-Object { $_.FullName.Substring($staging.Length + 1) })
if (Compare-Object -ReferenceObject $allowlist -DifferenceObject $actual -CaseSensitive) { throw 'Release does not match the exact file allowlist.' }
if ($files | Where-Object { $_.Extension -ieq '.pdb' }) { throw 'Forbidden PDB in release.' }
$audit = @($files | ForEach-Object {
    [ordered]@{ path=$_.FullName.Substring($staging.Length + 1); bytes=$_.Length; sha256=(Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
})
[IO.File]::WriteAllText((Join-Path $root ('artifacts\release-files-' + $manifest.version + '.json')), (ConvertTo-Json -InputObject $audit), [Text.UTF8Encoding]::new($false))
if (-not $staging.StartsWith([IO.Path]::GetFullPath((Join-Path $root 'artifacts')) + '\', [StringComparison]::OrdinalIgnoreCase) -or
    -not $output.StartsWith([IO.Path]::GetFullPath($releases) + '\', [StringComparison]::OrdinalIgnoreCase)) { throw 'Package move escaped release directories.' }
New-Item -ItemType Directory -Force -Path $releases | Out-Null
Move-Item -LiteralPath $staging -Destination $output
Write-Output ('Portable release verified: ' + $files.Count + ' files; no PDB, source, user data or development documents.')
Write-Output $output
