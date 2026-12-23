$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
& (Join-Path $PSScriptRoot 'build.ps1')
& (Join-Path $PSScriptRoot 'verify.ps1')
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root '.codex-plugin\plugin.json') | ConvertFrom-Json
$staging = Join-Path $root ('artifacts\package-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $staging | Out-Null
# An allowlist keeps source, local configuration and build caches out of releases.
$items = @('.codex-plugin', '.agents', 'skills', 'runtime', 'README.md', 'LICENSE', 'THIRD_PARTY_NOTICES.md', 'docs', 'tests\trigger-cases.json')
foreach ($item in $items) {
    $source = Join-Path $root $item
    $files = if (Test-Path -LiteralPath $source -PathType Container) { Get-ChildItem -LiteralPath $source -Recurse -File -Force } else { Get-Item -LiteralPath $source }
    foreach ($file in $files) {
        if ($file.Extension -ieq '.pdb') { continue }
        $relative = $file.FullName.Substring($root.Length + 1)
        if ($file.Name -match '^(AGENTS|CLAUDE|GEMINI)\.md$|^\.env($|\.)|^retry-policy\.json$|\.(dpapi|log|wav|mp3|lock)$|\.progress\.json$' -or
            $relative -match '(^|[\\/])(notes|\.codex|\.claude|\.vscode|\.idea|[^\\/]+\.work)([\\/]|$)') {
            throw 'Non-distributable local file found in package inputs.'
        }
        $destination = Join-Path $staging $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $destination
    }
}
$releases = Join-Path $root 'releases'
New-Item -ItemType Directory -Force -Path $releases | Out-Null
$output = Join-Path $releases ('doubao-audio-' + $manifest.version + '-windows-x64.zip')
if (Test-Path -LiteralPath $output) { throw 'Release exists. Bump the version or archive the previous package first.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::CreateFromDirectory($staging, $output, [IO.Compression.CompressionLevel]::Optimal, $false)
$archive = [IO.Compression.ZipFile]::OpenRead($output)
try {
    $bad = @($archive.Entries | Where-Object {
        $_.FullName -match '(?i)\.(pdb|dpapi|log|wav|mp3|lock)$|\.progress\.json$|(^|/)(AGENTS|CLAUDE|GEMINI)\.md$|(^|/)retry-policy\.json$|(^|/)\.env($|\.)|(^|/)(notes|\.codex|\.claude|\.vscode|\.idea|[^/]+\.work)/'
    })
    if ($bad.Count -gt 0) { throw 'Forbidden file detected in release.' }
} finally { $archive.Dispose() }
$hash = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($output + '.sha256', $hash + '  ' + [IO.Path]::GetFileName($output) + [Environment]::NewLine)
Write-Output $output
Write-Output ('SHA256: ' + $hash)
