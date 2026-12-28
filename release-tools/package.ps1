param([string]$BuildDirectory)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
if (-not $BuildDirectory) { $BuildDirectory = Join-Path $root "dist" }
$dist = (Resolve-Path -LiteralPath $BuildDirectory).Path
$exe = Join-Path $dist "ModuMarkdown.exe"
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo($exe).ProductVersion
if ($version -notmatch '^\d+\.\d+\.\d+(-rc\.[1-9][0-9]*)?$') { throw "Unexpected product version." }

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$name = "ModuMarkdown-$version-win.zip"
$zip = Join-Path $dist $name
# Keep the verified copy in the build tree. A redirected profile's temporary
# path can be very long and may not allow launching a desktop executable.
$stage = Join-Path $dist (".package-" + [Guid]::NewGuid().ToString("N").Substring(0,16))
$unpacked = Join-Path $stage "unpacked"
$folder = "墨读-$version"
$verified = Join-Path $unpacked $folder
$package = Join-Path $PSScriptRoot "package"
$files = [ordered]@{
    "ModuMarkdown.exe" = $exe
    "LICENSE.txt" = (Join-Path $root "LICENSE")
    "使用说明.md" = (Join-Path $root "使用说明.md")
    "示例文档.md" = (Join-Path $package "示例文档.md")
    "docs/个性化.md" = (Join-Path $root "docs/个性化.md")
    "docs/可视编辑与长文.md" = (Join-Path $root "docs/可视编辑与长文.md")
    "docs/源码编辑.md" = (Join-Path $root "docs/源码编辑.md")
    "docs/批量导出与合并.md" = (Join-Path $root "docs/批量导出与合并.md")
    "docs/更新与回退.md" = (Join-Path $root "docs/更新与回退.md")
    "docs/版本历史.md" = (Join-Path $root "docs/版本历史.md")
    "docs/并排阅读.md" = (Join-Path $root "docs/并排阅读.md")
    "docs/公式与Office.md" = (Join-Path $root "docs/公式与Office.md")
    "docs/图表与分享.md" = (Join-Path $root "docs/图表与分享.md")
    "samples/科研阅读工作台.md" = (Join-Path $root "samples/科研阅读工作台.md")
    "samples/工作台示例.bib" = (Join-Path $root "samples/工作台示例.bib")
    "docs/本地资料库.md" = (Join-Path $root "docs/本地资料库.md")
    "docs/审阅与批注.md" = (Join-Path $root "docs/审阅与批注.md")
    "docs/科研排版.md" = (Join-Path $root "docs/科研排版.md")
    "docs/离线图表.md" = (Join-Path $root "docs/离线图表.md")
    "samples/从一份笔记开始.md" = (Join-Path $root "samples/从一份笔记开始.md")
    "samples/练习记录.md" = (Join-Path $root "samples/练习记录.md")
    "samples/示例文献.bib" = (Join-Path $root "samples/示例文献.bib")
    "samples/科研公式示例.md" = (Join-Path $root "samples/科研公式示例.md")
    "samples/images/pipeline.png" = (Join-Path $root "samples/images/pipeline.png")
    "samples/images/icon.png" = (Join-Path $root "samples/images/icon.png")
    "images/icon.png" = (Join-Path $package "images/icon.png")
    "images/interface.png" = (Join-Path $package "images/interface.png")
}
[void][IO.Directory]::CreateDirectory($stage)
try {
    if ($version -match '-rc\.') {
        $flag = Join-Path $stage "portable.flag"
        [IO.File]::WriteAllBytes($flag, [byte[]]@())
        $files["portable.flag"] = $flag
    }
    $archivePath = Join-Path $stage $name
    $archive = [IO.Compression.ZipFile]::Open($archivePath, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, "$folder/$($entry.Key)")
        }
    } finally { $archive.Dispose() }
    [IO.Compression.ZipFile]::ExtractToDirectory($archivePath, $unpacked)
    if (@(Get-ChildItem -LiteralPath $verified -File -Recurse).Count -ne $files.Count) { throw "Unexpected ZIP contents." }
    foreach ($entry in $files.GetEnumerator()) {
        if ((Get-FileHash -LiteralPath $entry.Value).Hash -ne (Get-FileHash -LiteralPath (Join-Path $verified $entry.Key)).Hash) {
            throw ("Archive content mismatch: " + $entry.Key)
        }
    }
    $report = Join-Path $dist "portable-selftest.txt"
    $process = Start-Process -FilePath (Join-Path $verified "ModuMarkdown.exe") -ArgumentList @("--self-test", ('"' + $report + '"')) -PassThru -WindowStyle Hidden
    if (-not $process.WaitForExit(240000)) {
        $process.Kill()
        $process.WaitForExit()
        throw "Portable self-test timed out after 240 seconds."
    }
    if ($process.ExitCode -ne 0) { throw "Portable self-test failed (exit $($process.ExitCode))." }
    Get-Content -LiteralPath $report -Encoding UTF8 -TotalCount 1
    [IO.File]::Copy($archivePath, $zip, $true)
    $digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText((Join-Path $dist "SHA256SUMS.txt"), "$digest  $name" + [char]10, [Text.Encoding]::ASCII)
    $changes = [IO.File]::ReadAllText((Join-Path $root "CHANGELOG.md"))
    $heading = '(?ms)^## ' + [Regex]::Escape($version) + '[^\S\r\n]*(?:（[^\r\n]*）)?\r?\n(.*?)(?=^## |\z)'
    $notes = [Regex]::Match($changes, $heading).Groups[1].Value.Trim()
    if ([string]::IsNullOrWhiteSpace($notes)) { throw "Missing release notes." }
    if (!$notes.Contains($name) -or !$notes.Contains("SHA256SUMS.txt")) { throw "Release notes must link to this version and its checksum." }
    [IO.File]::WriteAllText((Join-Path $dist "release-notes.md"), $notes + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
} finally {
    $scratch = [IO.Path]::GetFullPath($stage)
    if ([IO.Path]::GetDirectoryName($scratch) -eq [IO.Path]::GetFullPath($dist).TrimEnd('\') -and
        [IO.Path]::GetFileName($scratch) -match '^\.package-[0-9a-f]{16}$') {
        Remove-Item -LiteralPath $scratch -Recurse -Force
    }
}
