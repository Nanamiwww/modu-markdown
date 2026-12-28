# Assemble the static site in a new empty directory. Does not publish anything.
param([Parameter(Mandatory=$true)][string]$Destination)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'site'
$target = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Destination)
if (Test-Path -LiteralPath $target) { throw "Choose a new output directory: $target" }
$assets = [ordered]@{
    'logo.png' = 'docs/assets/logo.png'
    'social-preview.png' = 'docs/social-preview.png'
    'demo.gif' = 'docs/assets/demo.gif'
    'light.png' = 'release-tools/package/images/interface.png'
    'dark.png' = 'docs/v3-reading-dark.png'
}
$files = @(Get-ChildItem -LiteralPath $source -File | Where-Object { $_.Extension -in '.html','.css','.js','.md','.json','.txt','.xml' })
foreach ($name in @('index.html','reference.js','site.js','style.css')) {
    if ($name -notin $files.Name) { throw "Missing site file $name" }
}
foreach ($path in $assets.Values) {
    if (!(Test-Path -LiteralPath (Join-Path $root $path) -PathType Leaf)) { throw "Missing asset $path" }
}
[void][IO.Directory]::CreateDirectory((Join-Path $target 'assets'))
foreach ($file in $files) { [IO.File]::Copy($file.FullName, (Join-Path $target $file.Name)) }
foreach ($asset in $assets.GetEnumerator()) {
    [IO.File]::Copy((Join-Path $root $asset.Value), (Join-Path $target ('assets/' + $asset.Key)))
}
[IO.File]::WriteAllBytes((Join-Path $target '.nojekyll'), [byte[]]@())
Write-Output "Built site: $target"
