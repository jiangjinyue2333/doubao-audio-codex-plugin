$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$dependency = Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $root 'dependencies\speech-cli.json') | ConvertFrom-Json
$cache = Join-Path $root 'artifacts\tools'
$runtime = Join-Path $root 'runtime\win-x64'
New-Item -ItemType Directory -Force -Path $cache | Out-Null
& dotnet publish (Join-Path $root 'src\DoubaoAudio\DoubaoAudio.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o $runtime --nologo
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
$packJson = & dotnet msbuild (Join-Path $root 'src\DoubaoAudio\DoubaoAudio.csproj') -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -t:ResolveFrameworkReferences -getItem:ResolvedRuntimePack
if ($LASTEXITCODE -ne 0) { throw 'Cannot resolve runtime license sources.' }
$packs = ($packJson | ConvertFrom-Json).Items.ResolvedRuntimePack
if (@($packs).Count -lt 2) { throw 'Missing .NET runtime packs.' }
foreach ($pack in $packs) {
    $notices = @(Get-ChildItem -LiteralPath $pack.PackageDirectory -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)(\..*)?$' })
    if ($notices.Count -eq 0) { throw 'Runtime license missing.' }
    $licenseDirectory = Join-Path $runtime ('licenses\' + $pack.NuGetPackageId)
    New-Item -ItemType Directory -Force -Path $licenseDirectory | Out-Null
    foreach ($notice in $notices) { Copy-Item -LiteralPath $notice.FullName -Destination $licenseDirectory -Force }
}
$archive = Join-Path $cache 'speech-cli-0.1.76-windows-x64.zip'
if (-not (Test-Path -LiteralPath $archive)) { Invoke-WebRequest -UseBasicParsing -Uri $dependency.archiveUrl -OutFile $archive }
if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ine $dependency.archiveSha256) { throw 'Archive checksum mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$tools = Join-Path $runtime 'tools'
New-Item -ItemType Directory -Force -Path $tools | Out-Null
$zip = [IO.Compression.ZipFile]::OpenRead($archive)
try {
    $entry = $zip.GetEntry('speech-cli.exe')
    if ($null -eq $entry) { throw 'Official executable missing in archive.' }
    [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $tools 'speech-cli.exe'), $true)
} finally { $zip.Dispose() }
if ((Get-FileHash -LiteralPath (Join-Path $tools 'speech-cli.exe') -Algorithm SHA256).Hash -ine $dependency.binarySha256) { throw 'Executable checksum mismatch.' }
$package = Join-Path $cache 'speech-cli-0.1.76.tgz'
if (-not (Test-Path -LiteralPath $package)) { Invoke-WebRequest -UseBasicParsing -Uri $dependency.packageUrl -OutFile $package }
$sha = [Security.Cryptography.SHA512]::Create()
try { $digest = [Convert]::ToBase64String($sha.ComputeHash([IO.File]::ReadAllBytes($package))) } finally { $sha.Dispose() }
if ($digest -cne $dependency.packageSha512) { throw 'Npm package integrity mismatch.' }
foreach ($license in @('LICENSE', 'Third-party software notice.md')) {
    $content = & tar -xOf $package "package/$license"
    if ($LASTEXITCODE -ne 0) { throw 'Cannot extract upstream license.' }
    [IO.File]::WriteAllLines((Join-Path $tools $license), [string[]]$content, [Text.UTF8Encoding]::new($false))
}
if (Get-ChildItem -LiteralPath $runtime -Recurse -File -Filter '*.pdb') { throw 'Runtime contains forbidden PDB files.' }
& (Join-Path $runtime 'doubao-audio.exe') --version
if ($LASTEXITCODE -ne 0) { throw 'Runtime version check failed.' }
