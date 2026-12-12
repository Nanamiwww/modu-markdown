# 墨读 Markdown

[![最新版本](https://img.shields.io/github/v/release/Nanamiwww/modu-markdown?color=148466&label=release)](https://github.com/Nanamiwww/modu-markdown/releases/latest)
[![Windows 构建与自检](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml)
[![发布附件下载量（含校验文件）](https://img.shields.io/github/downloads/Nanamiwww/modu-markdown/total?label=asset%20downloads&color=148466)](https://github.com/Nanamiwww/modu-markdown/releases)
· [English](README.en.md)

在 Windows 上离线读写 Markdown。墨读会记住阅读进度，还能分栏预览公式、化学式和单位。

**[下载 Windows 便携版 v2.3.1](https://github.com/Nanamiwww/modu-markdown/releases/download/v2.3.1/ModuMarkdown-2.3.1-win.zip)** · [发布说明](https://github.com/Nanamiwww/modu-markdown/releases/tag/v2.3.1) · [使用说明](使用说明.md) · [问题反馈](https://github.com/Nanamiwww/modu-markdown/issues/new/choose)

Windows 10 / 11 · .NET Framework 4.8 · 中文界面 · 免安装，完整解压后双击 `ModuMarkdown.exe`。

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshot-dark.png">
  <img src="docs/screenshot-light.png" alt="墨读分栏视图，左边是化学笔记的 Markdown 源码，右边排出了温度、水的自偶电离方程式和离子积公式" width="1080">
</picture>

## 第一次使用

- **分栏写公式**　拖入随包的 `科研公式示例.md`，按 `Ctrl+2`。改动左侧数值，右侧同步更新。[首图笔记源码](https://github.com/Nanamiwww/modu-markdown/blob/main/samples/化学笔记.md?plain=1)
- **接着读长文**　打开 `示例文档.md`，按 `Ctrl+3` 进入预览，从大纲跳到某一节。关闭后再打开，墨读会回到上次读到的位置。
- **配合其他编辑器**　在其他编辑器中保存同一文件时，只要墨读中没有未保存的修改，预览就会自动刷新。两边都改过时，墨读会提示你选择保留哪个版本。

<details>
<summary><b>看看阅读视图里的大纲、表格和任务清单</b></summary>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/reading-dark.png">
  <img src="docs/reading-light.png" alt="阅读视图中的周末读书会笔记，左侧大纲标出当前章节，正文显示阅读清单和会前任务" width="1080">
</picture>

[查看这份读书会笔记](samples/阅读笔记.md) · `Ctrl+Shift+O` 显示或收起侧栏，`Ctrl+Shift+L` 切换主题。

</details>

## 离线公式排版

把下面几行复制到墨读，按 `Ctrl+2` 对照写法和效果。

```markdown
温度 $\SI{25}{\celsius}$，离子 $\ce{Fe^3+}$，正文下标 H~2~O。

$$\ce{2H2O <=> H3O+ + OH-}$$

$$\int_0^1 x^2\,dx = \frac{1}{3}$$
```

内置排版器支持常见 LaTeX 写法，包括矩阵、多行公式、编号引用、部分自定义命令，以及 `\ce`、`\pu`、`\SI` 与 `\num` 等常用语法。[更多科研公式示例](https://github.com/Nanamiwww/modu-markdown/blob/main/samples/科研公式示例.md?plain=1)

墨读只支持 TeX 的一个子集。遇到无法排版的公式，预览会显示原文，鼠标悬停可查看原因。

## 常见问题

<details>
<summary><b>下载后找不到程序，或者双击文档仍然打开旧版？</b></summary>

请下载 [ModuMarkdown-2.3.1-win.zip](https://github.com/Nanamiwww/modu-markdown/releases/download/v2.3.1/ModuMarkdown-2.3.1-win.zip)，完整解压后运行 `ModuMarkdown.exe`。发布页中的 Source code 两项是源码归档。便携包未附带 .NET Framework 4.8，程序未做商业代码签名。

从 2.1 升级或移动文件夹后，可在“更多 → 设置 Markdown 默认应用…”中重新选择新版程序。

</details>

<details>
<summary><b>怎样导出 HTML 或 PDF？</b></summary>

按 `Ctrl+Shift+E` 导出 HTML。导出前可以预览并勾选本地图片，文档目录外的图片默认不勾选。支持的图片会去除隐含元数据，也可另存到资源文件夹。公式优先导出为 SVG，网络图片保留为链接。其他本地附件请按导出后的清单一起发送。分享前还需检查正文、图片内容、附件名和网址参数。

按 `Ctrl+P`，在 Windows 打印对话框中选择 Microsoft Print to PDF 即可保存为 PDF。

</details>

<details>
<summary><b>草稿和阅读记录存在哪里？</b></summary>

设置、最近文件、阅读位置和草稿保存在本机的 `%LOCALAPPDATA%\CodexMarkdownReader`。异常退出后可在下次启动时恢复草稿。保存时默认保留原文件编码和换行方式。

墨读不会自动加载网络图片，也不会执行文档中的脚本。更多细节见[使用说明](使用说明.md)。

</details>

## 版本与反馈

v2.3.1 修复了旧版程序移走后缺少默认应用提醒的问题，去掉了点击预览空白处时出现的绿色边框，并减少了窗口最大化和还原时的重复排版。[完整更新记录](CHANGELOG.md) · [浏览已有反馈](https://github.com/Nanamiwww/modu-markdown/issues)

[报告问题](https://github.com/Nanamiwww/modu-markdown/issues/new?template=01-bug.yml) · [反馈公式兼容性](https://github.com/Nanamiwww/modu-markdown/issues/new?template=02-formula.yml) · [提出功能建议](https://github.com/Nanamiwww/modu-markdown/issues/new?template=03-feature.yml)

反馈内容会公开显示。请先去除正文、文件路径和截图中的私人信息。遇到公式排版问题时，请保留原始写法、换行和必要的宏定义。

<details>
<summary><b>下载校验、源码构建与发布流程</b></summary>

下载同一版本的 [SHA256SUMS.txt](https://github.com/Nanamiwww/modu-markdown/releases/download/v2.3.1/SHA256SUMS.txt)，在压缩包所在目录运行以下 PowerShell 命令，将结果与文件中的值核对。

```powershell
Get-FileHash .\ModuMarkdown-2.3.1-win.zip -Algorithm SHA256
```

在满足运行环境的 Windows 上，下载源码并双击根目录中的 `build.cmd`。脚本会调用 .NET Framework 的 C# 编译器，然后运行内置自检。程序、构建日志和 `selftest-report.txt` 位于 `dist/`。

源码位于 `src/`，其中 `Core/` 处理文件和草稿，`Markdown/` 负责解析，`Rendering/` 负责排版与导出，`UI/` 包含窗口和交互，`Tests/` 包含内置自检。手动检查用的文档放在 `samples/`。

运行 `release-tools/package.ps1` 可生成便携包与校验文件。准备发布时更新版本号、更新记录、两份 README 的下载信息和使用说明末尾的版本号。将通过检查的改动以 `[release] ` 开头的提交标题合入 main。[发布工作流](.github/workflows/windows.yml) 会重新解压测试便携包并核对上传附件的摘要。

</details>

## 许可证

[MIT License](LICENSE) · Copyright © 2026 Nanamiwww
