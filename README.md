# <img src="docs/assets/logo.png" width="40" alt=""> 墨读 Markdown

**简体中文** · [English](README.en.md)

[![最新正式版](https://img.shields.io/github/v/release/Nanamiwww/modu-markdown?color=343A40&label=release)](https://github.com/Nanamiwww/modu-markdown/releases/latest)
[![Windows 构建与自检](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml)
[![MIT 许可证](https://img.shields.io/badge/license-MIT-4B5966)](LICENSE)

在 Windows 上离线读写 Markdown。并排读两份笔记，标出要复核的段落，把公式和表格带到 Office。

**[下载 Windows 便携包 · v3.2.0](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/ModuMarkdown-3.2.0-win.zip)** · [发布说明](https://github.com/Nanamiwww/modu-markdown/releases/tag/v3.2.0) · [官网](https://nanamiwww.github.io/modu-markdown/) · [可搜索速查表](https://nanamiwww.github.io/modu-markdown/#reference) · [使用说明](使用说明.md)

Windows 10 / 11 · .NET Framework 4.8 · 中文界面 · 免安装

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/v3-reading-dark.png">
  <img src="release-tools/package/images/interface.png" alt="科研阅读工作台，左侧为章节大纲，正文依次显示均值公式、四行实验数据和复核流程图" width="1080">
</picture>

[浅色界面](release-tools/package/images/interface.png) · [深色界面](docs/v3-reading-dark.png) · [演示动图](docs/assets/demo.gif) · [图中示例](samples/科研阅读工作台.md)

## 从一份笔记开始

1. 下载 `ModuMarkdown-3.2.0-win.zip` 和 [SHA256SUMS.txt](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/SHA256SUMS.txt)。在下载目录用 PowerShell 运行 `Get-FileHash .\ModuMarkdown-3.2.0-win.zip -Algorithm SHA256`，与清单中同名文件的摘要核对。发布页的 **Source code** 是源码归档。
2. 完整解压到新的本地文件夹，双击 `墨读-3.2.0\ModuMarkdown.exe`。已有旧版时，先备份笔记和数据目录，参见[升级与回退](docs/更新与回退.md)。
3. 把随包的 [samples/科研阅读工作台.md](samples/科研阅读工作台.md) 拖入窗口。按 `Ctrl+Alt+I`，选中表格并点「展开查看」。筛选「复测」，应只剩 **B01 和 B02** 两行。点「导出 XLSX」保存结果。
4. 回到预览，右击均值公式，选择「放大与导出…」。可将这条公式另存为 Word 文档或 PowerPoint 幻灯片，继续编辑。

主程序没有 Authenticode 签名。若遇到 Windows SmartScreen 警告，请先停止运行，核实下载来源和摘要。无法确认时请勿运行。SHA-256 可帮助检查文件完整性，不能证明发布者身份。

<details>
<summary><b>观看操作演示</b></summary>

![墨读 Markdown 操作演示](docs/assets/demo.gif)

</details>

## 常用操作

以下为默认快捷键。按 `F10` 打开「更多」，在[个性化与快捷键](docs/个性化.md)中调整主题、阅读间距及常用组合键。

| 任务 | 在墨读中操作 |
| --- | --- |
| 阅读长文 | `Ctrl+3` 预览，`Ctrl+Shift+O` 打开大纲，`F11` 沉浸阅读。重新打开文档时恢复阅读位置。 |
| 编辑正文 | `Ctrl+1` 看源码，`Ctrl+2` 分栏预览，`Ctrl+J` 调出[本地补全](docs/源码编辑.md)。`Ctrl+4` [逐段可视编辑](docs/可视编辑与长文.md)，复杂结构保留源码和预览。 |
| 对照两篇文稿 | `Ctrl+T` 新建标签，`Ctrl+Tab` 切换。`Ctrl+Alt+D` [并排阅读](docs/并排阅读.md)两份只读快照，按 `F5` 刷新两侧，可按比例同步滚动。 |
| 检索笔记 | `Ctrl+Alt+O` 打开文件夹，`Ctrl+Shift+F` 搜索已保存的内容。在[资料库](docs/本地资料库.md)按标签、属性筛选，查看反链、关系图和失效链接。 |
| 核对外部改动 | `F7` 跳到下一处变更，`Ctrl+Shift+F7` 并排对比差异。两边都改过时先另存副本。 |
| 标记与汇总 | `Ctrl+Alt+M` 添加五色高亮、下划线或批注。`Ctrl+Shift+M` 在[审阅面板](docs/审阅与批注.md)筛选并汇总同一窗口多个标签的标记，导出为 Markdown。 |
| 找回旧稿 | `Ctrl+Alt+V` 打开[版本历史](docs/版本历史.md)，创建带备注的快照、比较两版或另存副本。恢复先进入编辑区，按 `Ctrl+S` 才写回文件。 |
| 查图和读表 | `Ctrl+Alt+I` 打开[图表与公式索引](docs/图表与分享.md)。可复制交叉引用、放大本地插图，或把筛选后的表格导出为 XLSX、CSV。 |
| 引用文献 | 从「科研」载入本地 BibTeX 或 Zotero 导出文件。可记住关联、检查引用键、复制引文。GB/T 7714、APA、ACS 是[近似预设](docs/科研排版.md)，投稿前请复核。 |
| 导出与合并 | `Ctrl+Shift+P` 预览并保存 PDF，`Ctrl+Shift+E` 导出 HTML，`Ctrl+P` 使用系统打印。`F10` → [批量导出与合并](docs/批量导出与合并.md)可逐篇输出或按顺序合并 Markdown。 |

## 离线公式与图表

将下面几行粘贴到分栏视图左侧。按 `Ctrl+F` 在预览中搜索 `H2O`，也能找到化学式中的水分子。

```markdown
温度 $\SI{25}{\celsius}$，离子 $\ce{Fe^3+}$，正文下标 H~2~O。

$$\ce{2H2O <=> H3O+ + OH-}$$

$$\int_0^1 x^2\,dx = \frac{1}{3}$$
```

- [公式排版](samples/科研公式示例.md)支持常用 LaTeX、矩阵、编号引用、化学式与单位。未支持的命令会显示原文，悬停可查看原因。[离线 Mermaid](docs/离线图表.md)支持部分流程图、时序图和甘特图语法。
- [Office 导出](docs/公式与Office.md)一次处理一条支持的公式，生成含可编辑公式的 DOCX 或 PPTX。复杂结构无法转换时，可将已排版的公式保存为 SVG 或透明 PNG。接收软件可能重新排版，请核对上下标和反应箭头。

## 数据、更新与分享

- **保存与恢复**　正式包默认使用 `%LOCALAPPDATA%\CodexMarkdownReader`。`F10` →「数据存储与临时会话…」可查看实际位置。普通会话默认备份保存及刷新时的版本，每个路径最多保留 30 版、正文合计 128 MiB。草稿、版本和批注未加密。请另行备份笔记、附件和数据目录。
- **升级与回退**　从 v2.3.1 升级时保留原目录。若旧版使用 `portable.flag`，在首次启动前将标记和 `data` 的副本一同放到新版程序旁。不同目录间不会自动迁移记录。**回退到 v2.3.1 时请用 `--data-dir` 指向升级前备份的副本。** 旧版无法读取新版的四行阅读位置记录，改动缩放等设置还可能覆盖新版偏好。回退程序不会撤销已保存的编辑。[迁移与回退步骤](docs/更新与回退.md)
- **检查更新**　手动检查或启用自动升级才会访问 GitHub 获取更新。自动升级默认关闭。应用内升级仅替换主程序，同目录保留旧程序。识别为 Scoop 或 WinGet 管理的副本只能手动查询版本，请通过原包管理器升级。自定义路径可能无法识别，请自行关闭自动升级。
- **分享前核对**　墨读不会自动加载远程图片或执行文档脚本。直接导出 PDF 的隐私模式会隐藏页眉、页脚和标题书签，并跳过目录外图片。正文、参考文献和目录内图片仍然保留。离线网页包中勾选的原始附件会连同元数据一起复制。请检查内容、图片、附件和网址。
- **启动选项**　`--private` 不读写个人设置、历史或自动草稿，请手动保存。`--no-update` 仅跳过本次启动的自动检查。`--portable` 使用程序旁的 `data`，`--data-dir` 指定数据目录。更多示例见[使用说明](使用说明.md)。

## 构建与反馈

在满足上述环境要求的 Windows 上运行 `build.cmd`。程序和自检报告位于 `dist/`。在 PowerShell 中运行 `.\release-tools\package.ps1` 可生成 ZIP、校验清单和发布说明，并对解压后的程序再次自检。[发行与安装渠道说明](release-tools/distribution/README.md) · [更新记录](CHANGELOG.md) · [构建工作流](.github/workflows/windows.yml)

[报告问题](https://github.com/Nanamiwww/modu-markdown/issues/new?template=01-bug.yml) · [反馈公式兼容性](https://github.com/Nanamiwww/modu-markdown/issues/new?template=02-formula.yml) · [提出建议](https://github.com/Nanamiwww/modu-markdown/issues/new?template=03-feature.yml)

反馈公开可见。请去除文本和截图中的个人信息。复现公式问题时请保留必要的宏定义、空格和换行。

相关工具 [OpenDraw](https://github.com/Nanamiwww/OpenDraw) · [MIT License](LICENSE) · Copyright © 2026 Nanamiwww
