$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$version = (Get-Content -Raw -LiteralPath (Join-Path $root '.codex-plugin\plugin.json') | ConvertFrom-Json).version
$tag = 'v' + $version
$commit = 'a' * 40
$name = 'doubao-audio-' + $version + '-windows-x64.zip'
$assets = @($name, ($name + '.sha256')) | ForEach-Object {
    $file = Get-Item -LiteralPath (Join-Path $root ('artifacts\' + $_))
    @{ name = $_; size = $file.Length; state = 'uploaded'; digest = 'sha256:' + (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant() }
}
$savedEnvironment = @{}
$releaseTest = @{ CaseName = ''; Created = $false; Mutations = $null }
foreach ($key in @('GITHUB_REPOSITORY', 'GITHUB_REF', 'GITHUB_EVENT_NAME', 'GITHUB_SHA')) { $savedEnvironment[$key] = [Environment]::GetEnvironmentVariable($key) }

function git {
    $global:LASTEXITCODE = 0
    if ($args -contains 'diff') {
        if ($releaseTest.CaseName -eq 'changed') { $global:LASTEXITCODE = 1 }
    } elseif ($args -contains '--verify') {
        if ($releaseTest.CaseName -eq 'wrong-tag') { 'b' * 40 } else { $global:LASTEXITCODE = 1 }
    } elseif ($args -contains 'rev-parse') { $commit }
    else { throw 'Unexpected git call in release test.' }
}

function gh {
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'api' -and $args[1] -like '*/commits/main') {
        if ($releaseTest.CaseName -eq 'stale') { 'b' * 40 } else { $commit }
    } elseif ($args[0] -eq 'api' -and $args[1] -like '*/releases?*') {
        if ($releaseTest.CaseName -in @('unchanged', 'changed', 'draft', 'wrong-draft')) { $tag } else { 'v0.0.0' }
    } elseif ($args[0] -eq 'release' -and $args[1] -eq 'view') {
        $draftCommit = if ($releaseTest.CaseName -eq 'wrong-draft') { 'b' * 40 } else { $commit }
        $returnedAssets = if ($releaseTest.CaseName -eq 'missing-asset') { @($assets[0]) } else { $assets }
        @{ isDraft = $releaseTest.CaseName -in @('draft', 'wrong-draft') -or $releaseTest.Created; isPrerelease = $false; targetCommitish = $draftCommit; assets = $returnedAssets } | ConvertTo-Json -Depth 5
    } elseif ($args[0] -eq 'release' -and $args[1] -in @('create', 'upload', 'edit')) {
        if ($args[1] -eq 'create') {
            if ($args -notcontains '--draft' -or $args -notcontains $commit) { throw 'Release was not staged against the verified commit.' }
            $releaseTest.Created = $true
        }
        if ($args[1] -eq 'edit' -and ($args -notcontains '--draft=false' -or $args -notcontains '--latest')) { throw 'Release publication flags missing.' }
        $releaseTest.Mutations.Add($args[1])
    } else { throw 'Unexpected GitHub call in release test.' }
}

try {
    $env:GITHUB_REPOSITORY = 'jiangjinyue2333/doubao-audio-codex-plugin'
    $env:GITHUB_REF = 'refs/heads/main'
    $env:GITHUB_EVENT_NAME = 'push'
    $env:GITHUB_SHA = $commit
    $cases = @(
        @{ Name = 'stale'; Calls = '' },
        @{ Name = 'unchanged'; Calls = '' },
        @{ Name = 'changed'; Calls = ''; Error = 'Increment the version' },
        @{ Name = 'wrong-tag'; Calls = ''; Error = 'Existing tag does not match' },
        @{ Name = 'wrong-draft'; Calls = ''; Error = 'another commit' },
        @{ Name = 'missing-asset'; Calls = 'create'; Error = 'Unexpected release assets' },
        @{ Name = 'new'; Calls = 'create,edit' },
        @{ Name = 'draft'; Calls = 'upload,edit' }
    )
    foreach ($case in $cases) {
        $releaseTest.CaseName = $case.Name
        $releaseTest.Created = $false
        $releaseTest.Mutations = [Collections.Generic.List[string]]::new()
        $failure = ''
        try { & (Join-Path $root 'scripts\publish.ps1') | Out-Null } catch { $failure = $_.Exception.Message }
        if (($case.Error -and -not $failure.Contains($case.Error)) -or (-not $case.Error -and $failure) -or
            ($releaseTest.Mutations -join ',') -cne $case.Calls) { throw ('Release test failed: ' + $case.Name + ': ' + $failure) }
    }
    Write-Output ('Release tests passed: ' + $cases.Count + ' cases; no GitHub requests.')
} finally {
    foreach ($key in $savedEnvironment.Keys) { [Environment]::SetEnvironmentVariable($key, $savedEnvironment[$key]) }
}
