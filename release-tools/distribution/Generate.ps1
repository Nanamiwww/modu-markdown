# Generate the distribution branch from one pair of stable release assets.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A(?:0|[1-9][0-9]{0,4})(?:\.(?:0|[1-9][0-9]{0,4})){2}\z')][string]$Version,
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [switch]$VerifyPublished,
    [switch]$ValidateOnly,
    [switch]$Winget,
    [string]$ScoopSchema
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$id = 'Nanamiwww.ModuMarkdown'
$repo = 'Nanamiwww/modu-markdown'
$file = "ModuMarkdown-$Version-win.zip"
$url = "https://github.com/$repo/releases/download/v$Version"
$folder = "墨读-$Version"
$source = (Resolve-Path -LiteralPath $ReleaseDirectory).ProviderPath
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$zip = Get-Item -LiteralPath (Join-Path $source $file)
$sums = Get-Item -LiteralPath (Join-Path $source 'SHA256SUMS.txt')
if ($zip.Name -cne $file -or $sums.Name -cne 'SHA256SUMS.txt' -or $zip.Length -gt 48MB -or $sums.Length -gt 64KB) {
    throw 'Unexpected release asset name or size.'
}
# Hash and inspect the same bytes even if a new build arrives during the remote check.
$zipBytes = [IO.File]::ReadAllBytes($zip.FullName)
$sumBytes = [IO.File]::ReadAllBytes($sums.FullName)
$hash = (Get-FileHash -InputStream ([IO.MemoryStream]::new($zipBytes)) -Algorithm SHA256).Hash.ToLowerInvariant()
$checksum = [Text.Encoding]::ASCII.GetString($sumBytes)
if ($checksum -cnotmatch ('\A[a-fA-F0-9]{64}  ' + [Regex]::Escape($file) + '(?:\r?\n)?\z') -or
    $checksum.Substring(0, 64) -ne $hash) { throw 'Expected one matching release ZIP and SHA-256.' }

if ($VerifyPublished) {
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$repo/releases/tags/v$Version" -TimeoutSec 30
    if ($release.tag_name -cne "v$Version" -or $release.draft -ne $false -or $release.prerelease -ne $false) {
        throw 'Expected a published stable release.'
    }
    foreach ($item in $zip, $sums) {
        $assets = @($release.assets | Where-Object name -eq $item.Name)
        $digest = $hash
        if ($item.Name -ceq 'SHA256SUMS.txt') {
            $digest = (Get-FileHash -InputStream ([IO.MemoryStream]::new($sumBytes)) -Algorithm SHA256).Hash
        }
        if ($assets.Count -ne 1 -or $assets[0].state -cne 'uploaded' -or $assets[0].size -ne $item.Length -or
            $assets[0].browser_download_url -cne "$url/$($item.Name)" -or $assets[0].digest -ne "sha256:$digest") {
            throw "GitHub asset check failed for $($item.Name)."
        }
    }
    Write-Host "GitHub release v$Version and both asset digests verified."
} else {
    Write-Host 'Offline check only. Run again with -VerifyPublished before publishing.'
}

# Read version resources without running the executable or extracting paths from the ZIP.
$archive = [IO.Compression.ZipArchive]::new([IO.MemoryStream]::new($zipBytes))
try {
    $names = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $total = 0L
    foreach ($entry in $archive.Entries) {
        $name = $entry.FullName
        $total += $entry.Length
        if (!$name.StartsWith("$folder/", [StringComparison]::Ordinal) -or !$names.Add($name) -or
            $names.Count -gt 1024 -or $name.Length -gt 240 -or $entry.Length -gt 48MB -or $total -gt 128MB -or
            (($entry.ExternalAttributes -shr 16) -band 0xf000) -eq 0xa000 -or
            $name -match '[\\:<>"|?*\x00-\x1f]|//|[. ](/|$)|/(data(/|$)|portable\.flag$)' -or
            ($name -cne "$folder/ModuMarkdown.exe" -and $name -cne "$folder/LICENSE.txt" -and
             $name -cnotmatch '/[^/]+\.(md|bib|png)$')) {
            throw "Unexpected ZIP entry or size: $name"
        }
    }
    foreach ($required in 'ModuMarkdown.exe', 'LICENSE.txt', '使用说明.md') {
        if (!$archive.GetEntry("$folder/$required")) { throw "Missing $required." }
    }
    $temp = [IO.Path]::GetTempFileName()
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry("$folder/ModuMarkdown.exe"), $temp, $true)
        $info = [Diagnostics.FileVersionInfo]::GetVersionInfo($temp)
        if ($info.ProductVersion -cne $Version -or $info.ProductName -cne '墨读 Markdown') {
            throw 'Unexpected product or executable version.'
        }
    } finally { [IO.File]::Delete($temp) }
} finally { $archive.Dispose() }

$wingetDir = "manifests/n/Nanamiwww/ModuMarkdown/$Version"
$templates = [ordered]@{
    'scoop.json' = 'bucket/modu-markdown.json'
    'version.yaml' = "$wingetDir/$id.yaml"
    'installer.yaml' = "$wingetDir/$id.installer.yaml"
    'zh-CN.yaml' = "$wingetDir/$id.locale.zh-CN.yaml"
    'en-US.yaml' = "$wingetDir/$id.locale.en-US.yaml"
    'README.md' = 'README.md'
}
$utf8 = [Text.UTF8Encoding]::new($false, $true)
if (!$ValidateOnly -and (Test-Path -LiteralPath $output) -and @(Get-ChildItem -LiteralPath $output -Force).Count) {
    throw 'Use a new or empty staging directory, or -ValidateOnly to verify existing files.'
}
foreach ($template in $templates.GetEnumerator()) {
    $path = Join-Path $output $template.Value
    $text = [IO.File]::ReadAllText((Join-Path $PSScriptRoot "templates/$($template.Key).in"), $utf8)
    $text = $text.Replace('@version@', $Version).Replace('@url@', "$url/$file").Replace('@hash@', $hash).Replace('@upperhash@', $hash.ToUpperInvariant())
    $text = $text.Replace("`r`n", "`n")
    if ($text -match '@[a-z]+@') { throw "Unexpanded field in $($template.Key)." }
    if (!$ValidateOnly) {
        [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllText($path, $text, $utf8)
    }
    if ([IO.File]::ReadAllText($path, $utf8).Replace("`r`n", "`n") -cne $text) {
        throw "Unexpected manifest content: $path"
    }
}
$manifestDir = Join-Path $output $wingetDir
if (@(Get-ChildItem -LiteralPath $manifestDir -Force).Count -ne 4 -or
    @(Get-ChildItem -LiteralPath (Join-Path $output 'bucket') -Force).Count -ne 1) {
    throw 'Unexpected files in bucket or version directory.'
}
$json = [IO.File]::ReadAllText((Join-Path $output 'bucket/modu-markdown.json'), $utf8)
$scoop = $json | ConvertFrom-Json
if ($scoop.hash -cne $hash -or $scoop.url -cne "$url/$file" -or $scoop.extract_dir -cne $folder -or
    $scoop.bin[0][0] -cne 'ModuMarkdown.exe' -or $scoop.shortcuts[0][0] -cne 'ModuMarkdown.exe' -or
    $scoop.autoupdate.url.Replace('$version', $Version) -cne $scoop.url -or
    $scoop.autoupdate.extract_dir.Replace('$version', $Version) -cne $folder) {
    throw 'Scoop manifest does not match the release.'
}
if ($ScoopSchema) {
    if (!(Test-Json -Json $json -SchemaFile $ScoopSchema)) { throw 'Scoop schema validation failed.' }
    Write-Host 'Scoop JSON schema validation passed.'
}
if ($Winget) {
    & winget.exe validate --manifest $manifestDir --disable-interactivity
    if ($LASTEXITCODE -ne 0) { throw "winget validate exited with $LASTEXITCODE." }
}
Write-Host "$id $Version | SHA-256 $hash | $output"
