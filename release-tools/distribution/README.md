# 墨读的 Windows 安装渠道

墨读提供 [Windows ZIP](https://github.com/Nanamiwww/modu-markdown/releases/latest)。同仓库的 [distribution 分支](https://github.com/Nanamiwww/modu-markdown/tree/distribution) 提供 Scoop 清单和 WinGet 本地清单，两者都下载正式版的同一份 ZIP。使用前请确认分支列出的版本和摘要与发布页一致。项目自行维护这些清单，社区源的收录和审核另行进行。

Windows 10 / 11，需 .NET Framework 4.8。请只选一种安装方式，避免多个 `ModuMarkdown` 命令冲突。保留默认安装位置。墨读通过安装路径识别包管理器，识别后仍能手动检查更新，升级交给原包管理器。自选路径可能无法识别。此时首次启动可加 `--no-update`，并关闭应用内自动升级。

**先保留旧程序，备份文稿和数据。** 正式版默认与同一用户的其他正式版共用 `%LOCALAPPDATA%\CodexMarkdownReader`。包管理器可能替换整个程序目录。将文稿和改过的示例放在目录外，避免在其内使用 `--portable` 或 `portable.flag`。候选版的 `data` 不会自动迁移。可将它复制到独立目录，并在每次启动时用 `--data-dir` 指向副本。详见[迁移与回退](../../docs/更新与回退.md)。

## Scoop

安装 [Scoop](https://scoop.sh/) 后，可直接使用分支上的清单。

```powershell
scoop install https://raw.githubusercontent.com/Nanamiwww/modu-markdown/distribution/bucket/modu-markdown.json
```

也可用 Git 跟踪这个 [bucket](https://github.com/ScoopInstaller/Scoop/wiki/Buckets)。以下命令和直装方式二选一。普通的 `scoop bucket add` 会克隆仓库默认分支，下面显式选择 `distribution`。先确认 `$root` 是实际的 Scoop 根目录。

```powershell
$root = if ($env:SCOOP) { $env:SCOOP } else { Join-Path $HOME 'scoop' }
$bucket = Join-Path $root 'buckets\modu'
if (Test-Path -LiteralPath $bucket) { throw '该 bucket 路径已有内容，请先核实' }
git clone --branch distribution --single-branch https://github.com/Nanamiwww/modu-markdown.git $bucket
if ($LASTEXITCODE -ne 0) { throw '未能获取分发分支' }
scoop install modu/modu-markdown
```

运行 `ModuMarkdown` 或在「Scoop Apps」中选择「墨读 Markdown」。关闭全部窗口后，用 `scoop update modu-markdown` 升级。只在确定要卸载程序时使用 `scoop uninstall modu-markdown`。清单的命令和快捷方式都传入 `--no-update`。清单不创建便携标记，不执行安装或卸载脚本。

## WinGet

下载并解压 [distribution 分支](https://github.com/Nanamiwww/modu-markdown/archive/refs/heads/distribution.zip)。在 `modu-markdown-distribution` 中执行下面的命令。请使用支持 1.28 清单的新版 WinGet。最后一行仅适用于管理员已允许[本地清单安装](https://learn.microsoft.com/windows/package-manager/winget/install#local-install)的电脑。若策略不允许，请使用正式 ZIP 或 Scoop。

```powershell
$dir = '.\manifests\n\Nanamiwww\ModuMarkdown\3.2.0'
winget validate --manifest $dir
if ($LASTEXITCODE -ne 0) { throw '清单验证失败' }
winget install --manifest $dir --scope user
```

在新终端运行 `ModuMarkdown`。更新时，退出全部窗口，下载最新分支，改用新版目录重跑上述命令。安装本地清单不会把仓库注册为 WinGet 软件源。社区收录前，请勿依赖 `winget install --id Nanamiwww.ModuMarkdown`。

## 维护与验证

从仓库根目录运行 [Generate.ps1](Generate.ps1)。脚本只生成或校验文件，不安装应用、不修改软件源、不提交或推送。正式版上线后，将 **从对应 Release 下载** 的 `ModuMarkdown-3.2.0-win.zip` 和 `SHA256SUMS.txt` 放入 `.\verified`。推荐 Windows、PowerShell 7.4+ 和 WinGet 1.28+。

```powershell
pwsh -NoProfile -File ./release-tools/distribution/Generate.ps1 -Version 3.2.0 -ReleaseDirectory ./verified -OutputDirectory ./dist/channels -VerifyPublished -Winget
```

- `-VerifyPublished` 核对 GitHub 正式标签、两份[发布附件](https://docs.github.com/rest/releases/assets#get-a-release-asset)的固定 URL、状态、大小和 SHA-256。离线 CI 可改用 `-ReleaseDirectory ./dist`，省去此开关。离线产物只用于演练，正式发布前重新下载验包。
- `-Winget` 要求本机 `winget validate` 通过。未提供时只检查生成内容。可额外传入 `-ScoopSchema <本地路径>`，用 `Test-Json` 检查 [Scoop 官方 schema](https://github.com/ScoopInstaller/Scoop/blob/fdd8f6a77e42e9650a53b0a6f033b92f263e6dc5/schema.json)。请将该版本的原始 JSON 另存为 UTF-8 文件。
- 生成目录必须为空或尚不存在。脚本核对正式版本号、校验文件唯一记录、ZIP 目录和程序版本资源，拒绝候选版、`portable.flag`、`data`、重复或越界路径。它不会执行 ZIP 内的程序。
- 将生成目录的 `README.md`、`bucket/modu-markdown.json`、`manifests/n/Nanamiwww/ModuMarkdown/3.2.0/` 放在独立 `distribution` 分支的根目录，保留以前版本的清单。仅将校验通过的文件加入该分支。分支发布后检出到新目录，将原命令的 `-OutputDirectory` 指向该目录并追加 `-ValidateOnly` 复核。不要把程序、密钥、CI 日志或测试文件放入该分支。

### 社区收录和签名

- **Scoop**　这是 GUI 工具，可在具备实际采用证据后考虑 Extras。[Extras 申请表](https://github.com/ScoopInstaller/Extras/blob/master/.github/ISSUE_TEMPLATE/package-request.yml)将 100 个星标或 50 个分支复刻作为知名度示例。提交前按[贡献指南](https://github.com/ScoopInstaller/.github/blob/main/.github/CONTRIBUTING.md)测试安装、更新、卸载和清单自动更新。
- **WinGet**　清单采用[多文件格式](https://learn.microsoft.com/windows/package-manager/package/manifest)，ZIP 内的 AnyCPU 主程序声明为 `neutral` 和 `portable`。请在隔离 Windows 中核对中文路径、启动、升级、卸载和数据保留。按[社区 PR 清单](https://github.com/microsoft/winget-pkgs/blob/master/.github/PULL_REQUEST_TEMPLATE.md)排查重名及重复提交，仅提交对应版本的四份 YAML。通过本地校验不代表通过[社区审核](https://learn.microsoft.com/windows/package-manager/package/winget-validation)。
- **签名**　3.2.0 的当前构建流程未配置 Authenticode。发布附件摘要便于核对内容，不能单独证明发布者身份。若后续启用代码签名，应在受保护的发布环境中于编译后、打包前签署 EXE，使用可信代码签名证书和 SHA-256 时间戳，按 [SignTool 文档](https://learn.microsoft.com/windows/win32/seccrypto/signtool)验证签名并核对签署人。然后重跑打包与解压自检，再发布新版本和生成清单。不要替换已公开版本的附件。签名也无法保证消除所有 [SmartScreen 提示](https://learn.microsoft.com/windows/apps/package-and-deploy/smartscreen-reputation)。
