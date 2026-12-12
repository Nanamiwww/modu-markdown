param([string]$BuildDirectory)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $BuildDirectory) { $BuildDirectory = Join-Path $root "dist" }
$dist = (Resolve-Path -LiteralPath $BuildDirectory).Path
$exe = Join-Path $dist "ModuMarkdown.exe"
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
if ($version -notmatch '^\d+\.\d+(\.\d+)?(-[0-9A-Za-z.-]+)?$') { throw "Unexpected product version." }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$name = "ModuMarkdown-$version-win.zip"
$zip = Join-Path $dist $name
$stage = Join-Path ([IO.Path]::GetTempPath()) ("md-release-" + [Guid]::NewGuid().ToString("N"))
$verified = Join-Path $stage "unpacked"
$package = Join-Path $PSScriptRoot "package"
$files = [ordered]@{
    "ModuMarkdown.exe" = $exe
    "LICENSE.txt" = (Join-Path $root "LICENSE")
    "使用说明.md" = (Join-Path $root "使用说明.md")
    "示例文档.md" = (Join-Path $package "示例文档.md")
    "科研公式示例.md" = (Join-Path $package "科研公式示例.md")
    "images/icon.png" = (Join-Path $package "images/icon.png")
    "images/interface.png" = (Join-Path $package "images/interface.png")
}
[void][IO.Directory]::CreateDirectory($stage)
try {
    $archivePath = Join-Path $stage $name
    $archive = [IO.Compression.ZipFile]::Open($archivePath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, $entry.Key)
        }
    } finally { $archive.Dispose() }
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $verified)
    if (@(Get-ChildItem -LiteralPath $verified -File -Recurse).Count -ne $files.Count) { throw "Unexpected ZIP contents." }
    foreach ($entry in $files.GetEnumerator()) {
        if ((Get-FileHash -LiteralPath $entry.Value).Hash -ne (Get-FileHash -LiteralPath (Join-Path $verified $entry.Key)).Hash) {
            throw ("Archive content mismatch: " + $entry.Key)
        }
    }
    $report = Join-Path $dist "portable-selftest.txt"
    $process = Start-Process -FilePath (Join-Path $verified "ModuMarkdown.exe") -ArgumentList @("--self-test", ('"' + $report + '"')) -Wait -PassThru -WindowStyle Hidden
    if ($process.ExitCode -ne 0) { throw "Portable self-test failed (exit $($process.ExitCode))." }
    Get-Content -LiteralPath $report -Encoding UTF8 -TotalCount 1
    [IO.File]::Copy($archivePath, $zip, $true)
    $digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $dist "SHA256SUMS.txt"), "$digest  $name" + [char]10, [Text.Encoding]::ASCII)
    $changes = [IO.File]::ReadAllText((Join-Path $root "CHANGELOG.md"))
    $heading = '(?ms)^## ' + [Regex]::Escape($version) + '[^\S\r\n]*(?:（[^\r\n]*）)?\r?\n(.*?)(?=^## |\z)'
    $notes = [Regex]::Match($changes, $heading).Groups[1].Value.Trim()
    $intro = "下载 Windows 便携包，完整解压后运行 ModuMarkdown.exe。SHA256SUMS.txt 可用于校验压缩包。"
    [IO.File]::WriteAllText((Join-Path $dist "release-notes.md"), $intro + [Environment]::NewLine + [Environment]::NewLine + $notes, [Text.UTF8Encoding]::new($false))
} finally {
    $scratch = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($scratch) -eq [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') -and
        [IO.Path]::GetFileName($scratch) -match '^md-release-[0-9a-f]{32}$') {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
