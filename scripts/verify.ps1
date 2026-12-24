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
& dotnet run --project (Join-Path $root 'tests\DoubaoAudio.Tests\DoubaoAudio.Tests.csproj') -c Release
if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
$engine = Join-Path $root 'runtime\win-x64\tools\speech-cli.exe'
$dependency = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'dependencies\speech-cli.json') | ConvertFrom-Json
if ((Get-FileHash -LiteralPath $engine -Algorithm SHA256).Hash -ine $dependency.binarySha256) { throw 'Backend hash mismatch.' }
foreach ($prompt in @('Five seconds of gentle rain, no voices.', 'A warm voice says: Hello, welcome.')) {
    $preview = & $engine audio create --model $dependency.model --prompt $prompt --output (Join-Path $root ('artifacts\preview-' + [Guid]::NewGuid() + '.wav')) --auth api-key --dry-run
    if ($LASTEXITCODE -ne 0) { throw 'Official CLI dry-run failed.' }
    $result = $preview | ConvertFrom-Json
    if ($result.network_called -ne $false -or $result.payload.model -ne $dependency.model) { throw 'Unexpected preview behavior.' }
}
Write-Output 'Official CLI speech and sound-effect dry-runs passed; no paid API calls.'
$previewDirectory = Join-Path $root ('artifacts\reference-preview-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $previewDirectory | Out-Null
$audioPath = Join-Path $previewDirectory 'reference audio.wav'
$videoPath = Join-Path $previewDirectory 'reference video.mp4'
[IO.File]::WriteAllBytes($audioPath, [Convert]::FromHexString('524946462C00000057415645666D74201000000001000100401F0000803E00000200100064617461080000000000000000000000'))
[IO.File]::WriteAllBytes($videoPath, [Convert]::FromHexString('00000018667479706D703432000000006D70343269736F6D'))
$inlineAudio = 'data:audio/wav;base64,' + [Convert]::ToBase64String([IO.File]::ReadAllBytes($audioPath))
$cases = @(
    @{ References = @(@{audioUrl=$inlineAudio}); Roles = @('reference_audio'); Uploads = 0 },
    @{ References = @(@{videoFile=$videoPath}); Roles = @('reference_video'); Uploads = 1 },
    @{ References = @(@{videoFile=$videoPath}, @{audioUrl=$inlineAudio}, @{audioUrl='https://example.com/voice.mp3'}); Roles = @('reference_video', 'reference_audio', 'reference_audio'); Uploads = 1 },
    @{ References = @(@{audioUrl='https://example.com/voice.wav'}, @{videoUrl='https://example.com/video.mp4'}); Roles = @('reference_audio', 'reference_video'); Uploads = 0 }
)
foreach ($case in $cases) {
    $referencesPath = Join-Path $previewDirectory 'references.json'
    [IO.File]::WriteAllText($referencesPath, (ConvertTo-Json -InputObject $case.References), [Text.UTF8Encoding]::new($false))
    $preview = & $engine audio create --model $dependency.model --prompt 'Use the references to create audio.' --references-file $referencesPath --output (Join-Path $previewDirectory 'preview.wav') --auth api-key --dry-run
    if ($LASTEXITCODE -ne 0) { throw 'Official reference dry-run failed.' }
    $result = $preview | ConvertFrom-Json
    $roles = @($result.payload.content | Where-Object { $_.type -ne 'text' } | ForEach-Object { $_.role })
    $uploads = @($result.local_uploads | Where-Object { $null -ne $_ })
    if ($result.network_called -ne $false -or $result.payload.model -ne $dependency.model -or $result.authentication -ne 'ark-api-key' -or
        ($roles -join ',') -cne ($case.Roles -join ',') -or $uploads.Count -ne $case.Uploads -or
        (Test-Path -LiteralPath (Join-Path $previewDirectory 'preview.wav'))) { throw 'Unexpected reference preview behavior.' }
}
Write-Output 'Official CLI local/HTTPS audio, video and combined reference dry-runs passed; no uploads or paid API calls.'
