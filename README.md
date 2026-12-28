# 墨读 Markdown 3.2.0 · Windows 分发清单

[项目主页](https://github.com/Nanamiwww/modu-markdown/tree/main) · [正式版说明](https://github.com/Nanamiwww/modu-markdown/releases/tag/v3.2.0) · [Windows ZIP](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/ModuMarkdown-3.2.0-win.zip) · [校验文件](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/SHA256SUMS.txt)

Windows 10 / 11，需 .NET Framework 4.8。两组清单均下载上面的完整 ZIP。当前分支由项目维护，不代表 Scoop Extras 或 WinGet 社区源已收录。

ZIP 的 SHA-256 为 `b0259dbe7b4edd360c808889237ba44a691d555ad778a6ff0d7f804e2f0724f8`。

## 使用 Scoop

直接从本分支的 [JSON 清单](bucket/modu-markdown.json) 安装。运行 `ModuMarkdown` 或在「Scoop Apps」中打开「墨读 Markdown」。

```powershell
scoop install https://raw.githubusercontent.com/Nanamiwww/modu-markdown/distribution/bucket/modu-markdown.json
```

退出所有窗口后执行 `scoop update modu-markdown`。如需把本分支配置成独立 bucket，见[分支配置说明](https://github.com/Nanamiwww/modu-markdown/tree/main/release-tools/distribution#scoop)。

## 使用 WinGet 本地清单

先下载并解压[分支 ZIP](https://github.com/Nanamiwww/modu-markdown/archive/refs/heads/distribution.zip)。在解压后的 `modu-markdown-distribution` 目录中运行以下命令。仅当管理员已允许安装本地清单时执行最后一行。如果电脑不允许，可改用上方 Windows ZIP。

```powershell
$dir = '.\manifests\n\Nanamiwww\ModuMarkdown\3.2.0'
winget validate --manifest $dir
if ($LASTEXITCODE -ne 0) { throw '清单验证失败' }
winget install --manifest $dir --scope user
```

在新终端运行 `ModuMarkdown`。本地清单不会自动把项目注册成可搜索的 WinGet 软件源。需要更新时，请重新下载分支，验证新版目录，再用新版清单安装。

## 数据和升级

选择一个包管理器，使用默认安装位置。请勿将程序改名或自行覆盖主程序。请在退出全部窗口后通过所选包管理器升级或卸载。手工选择安装位置可能导致墨读无法识别包管理器。

正式版默认使用 `%LOCALAPPDATA%\CodexMarkdownReader`。文稿和数据请保存在安装目录外，避免使用 `--portable` 或自行放置 `portable.flag`。更新前请备份文稿、数据目录和改过的随包示例。原候选版的 `data` 需单独保留，不会自动迁移。
