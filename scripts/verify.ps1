$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$structure = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'docs\STRUCTURE.md')
$files = Get-ChildItem -LiteralPath $root -Recurse -File -Force | Where-Object {
    $_.FullName.Substring($root.Length + 1) -notmatch '(^|[\\/])(\.git|artifacts|releases|runtime|bin|obj)([\\/]|$)'
}
$privateFiles = @($files | Where-Object {
    $_.Name -match '^(AGENTS|CLAUDE|GEMINI)\.md$|^\.env($|\.)|^retry-policy\.json$|\.(dpapi|pdb|log|wav|mp3|lock)$|\.progress\.json$' -or
    $_.FullName.Substring($root.Length + 1) -match '(^|[\\/])(notes|\.codex|\.claude|\.vscode|\.idea|[^\\/]+\.work)([\\/]|$)'
})
if ($privateFiles.Count -gt 0) { throw 'Non-distributable local files found. Remove them from the public source tree before verifying.' }
foreach ($file in $files) {
    $relative = $file.FullName.Substring($root.Length + 1).Replace('\', '/')
    if (-not $structure.Contains('`' + $relative + '`')) { throw "Structure document missing: $relative" }
    if ($file.Extension -eq '.json') { Get-Content -Raw -Encoding UTF8 -LiteralPath $file.FullName | ConvertFrom-Json | Out-Null }
}
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root '.codex-plugin\plugin.json') | ConvertFrom-Json
[xml]$props = Get-Content -Raw -LiteralPath (Join-Path $root 'Directory.Build.props')
if ($manifest.version -ne $props.Project.PropertyGroup.Version) { throw 'Version mismatch.' }
if (-not (Test-Path -LiteralPath (Join-Path $root $manifest.onboardingSkill))) { throw 'Missing onboarding skill.' }
$skill = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'skills\doubao-audio\SKILL.md')
if ($skill -notmatch '(?s)^---\s+name: doubao-audio\s+description: .+?\r?\n---') { throw 'Invalid skill frontmatter.' }
Write-Output ('Structure verified: ' + @($files).Count + ' source files.')
$engine = Join-Path $root 'runtime\win-x64\tools\speech-cli.exe'
$dependency = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'dependencies\speech-cli.json') | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $engine -Algorithm SHA256).Hash -ine $dependency.binarySha256) { throw 'Backend hash mismatch.' }
$runtime = & (Join-Path $root 'runtime\win-x64\doubao-audio.exe') --version
if ($LASTEXITCODE -ne 0) { throw 'Runtime version unavailable.' }
$runtime = $runtime | ConvertFrom-Json
if ($runtime.version -cne $manifest.version -or $runtime.backend -cne $dependency.version) { throw 'Runtime or backend version mismatch.' }
Write-Output 'Runtime version and official backend integrity verified.'
