$ErrorActionPreference = 'Stop'
$repository = 'jiangjinyue2333/doubao-audio-codex-plugin'
if ($env:GITHUB_REPOSITORY -cne $repository -or $env:GITHUB_REF -cne 'refs/heads/main' -or
    $env:GITHUB_EVENT_NAME -notin @('push', 'workflow_dispatch')) { throw 'Publishing requires a main-branch workflow in the official repository.' }
$root = Split-Path -Parent $PSScriptRoot
$manifest = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root '.codex-plugin\plugin.json') | ConvertFrom-Json
$version = $manifest.version
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid release version.' }
$commit = & git -C $root rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $commit -cne $env:GITHUB_SHA) { throw 'Checkout does not match the workflow commit.' }
$head = & gh api "repos/$repository/commits/main" --jq '.sha'
if ($LASTEXITCODE -ne 0) { throw 'Cannot read the current main commit.' }
if ($head -cne $commit) { Write-Output 'A newer main commit exists; its workflow will publish.'; exit 0 }
$tag = 'v' + $version
$name = 'doubao-audio-' + $version + '-windows-x64.zip'
$archive = Join-Path $root ('artifacts\' + $name)
$checksumFile = $archive + '.sha256'
$checksum = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
if ((Get-Content -Raw -LiteralPath $checksumFile).Trim() -cne ($checksum + '  ' + $name)) { throw 'Download checksum mismatch.' }
$tags = @(& gh api "repos/$repository/releases?per_page=100" --paginate --jq '.[].tag_name')
if ($LASTEXITCODE -ne 0) { throw 'Cannot list existing releases.' }
if ($tags -contains $tag) {
    $releaseJson = & gh release view $tag --repo $repository --json isDraft,isPrerelease,targetCommitish,assets
    if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect the existing release.' }
    $release = $releaseJson | ConvertFrom-Json
    if (-not $release.isDraft) {
        & git -C $root diff --quiet $tag $commit -- .codex-plugin .agents skills src dependencies Directory.Build.props scripts/build.ps1 scripts/package.ps1 LICENSE THIRD_PARTY_NOTICES.md
        if ($LASTEXITCODE -ne 0) { throw 'Application or package contents changed under an already published version. Increment the version before publishing.' }
        if ($release.isPrerelease -or $release.assets.Count -ne 2 -or
            (Compare-Object @($name, ($name + '.sha256')) @($release.assets.name) -CaseSensitive) -or
            @($release.assets | Where-Object { $_.state -ne 'uploaded' -or $_.size -le 0 }).Count -gt 0) {
            throw 'Existing release does not contain the complete official download.'
        }
        Write-Output ('Already published: ' + $tag + '; existing assets remain unchanged.')
        exit 0
    }
    if ($release.targetCommitish -cne $commit) { throw 'An unfinished release belongs to another commit; do not replace it automatically.' }
    & gh release upload $tag $archive $checksumFile --repo $repository --clobber
    if ($LASTEXITCODE -ne 0) { throw 'Draft asset upload failed.' }
} else {
    foreach ($existingTag in $tags) {
        if ($existingTag -match '^v(\d+\.\d+\.\d+)$' -and [version]$Matches[1] -ge [version]$version) { throw 'The new version must be newer than existing releases.' }
    }
    $tagCommit = & git -C $root rev-parse --verify --quiet ('refs/tags/' + $tag + '^{commit}')
    if ($LASTEXITCODE -gt 1 -or ($LASTEXITCODE -eq 0 -and $tagCommit -cne $commit)) { throw 'Existing tag does not match the verified commit.' }
    $notes = Join-Path $root 'artifacts\release-notes.md'
    $text = "Windows x64 插件包，解压后即可安装为 Codex 插件。`n`n下载 $name 和同名 .sha256 文件，按[安装说明](https://github.com/$repository/blob/$commit/docs/INSTALL.md)安装或更新。保留已有本机配置。`n`n配音与音效默认使用豆包 Seed Audio 1.5，也可明确选择 1.0；支持参考音频、分段续做，1.5 还支持参考视频。两种接口分别配置密钥，也可在单次任务中明确共用已有密钥。音频生成需要相应服务权限与额度。`n"
    [IO.File]::WriteAllText($notes, $text, [Text.UTF8Encoding]::new($false))
    & gh release create $tag $archive $checksumFile --repo $repository --target $commit --title $tag --draft --notes-file $notes
    if ($LASTEXITCODE -ne 0) { throw 'Draft release creation or asset upload failed.' }
}
$uploadedJson = & gh release view $tag --repo $repository --json assets
if ($LASTEXITCODE -ne 0) { throw 'Cannot verify uploaded assets.' }
$assets = ($uploadedJson | ConvertFrom-Json).assets
if ($assets.Count -ne 2 -or (Compare-Object @($name, ($name + '.sha256')) @($assets.name) -CaseSensitive)) { throw 'Unexpected release assets.' }
foreach ($asset in $assets) {
    $localFile = Get-Item -LiteralPath (Join-Path $root ('artifacts\' + $asset.name))
    if ($asset.state -ne 'uploaded' -or $asset.size -ne $localFile.Length) { throw 'Incomplete release asset.' }
    if ($asset.digest -and $asset.digest -cne ('sha256:' + (Get-FileHash -LiteralPath $localFile.FullName -Algorithm SHA256).Hash.ToLowerInvariant())) { throw 'Uploaded asset checksum mismatch.' }
}
& gh release edit $tag --repo $repository --draft=false --latest
if ($LASTEXITCODE -ne 0) { throw 'Release publication failed.' }
Write-Output ('Published: https://github.com/' + $repository + '/releases/tag/' + $tag)
