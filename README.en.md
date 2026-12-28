# <img src="docs/assets/logo.png" width="40" alt=""> Modu Markdown · 墨读

[简体中文](README.md) · **English**

[![Latest stable release](https://img.shields.io/github/v/release/Nanamiwww/modu-markdown?color=343A40&label=release)](https://github.com/Nanamiwww/modu-markdown/releases/latest)
[![Windows build and self-test](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml)
[![MIT license](https://img.shields.io/badge/license-MIT-4B5966)](LICENSE)

Read and edit Markdown offline on Windows. Compare two notes side by side, mark passages for review and take equations and tables into Office.

**[Download the Windows ZIP · v3.2.0](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/ModuMarkdown-3.2.0-win.zip)** · [Release notes](https://github.com/Nanamiwww/modu-markdown/releases/tag/v3.2.0) · [Website](https://nanamiwww.github.io/modu-markdown/) · [Searchable reference](https://nanamiwww.github.io/modu-markdown/#reference) · [User guide in Chinese](使用说明.md)

Windows 10 / 11 · .NET Framework 4.8 · Chinese interface · No installer

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/v3-reading-dark.png">
  <img src="release-tools/package/images/interface.png" alt="A research note with a chapter outline, a mean equation, four rows of sample data and a review flowchart" width="1080">
</picture>

[Light theme](release-tools/package/images/interface.png) · [Dark theme](docs/v3-reading-dark.png) · [Animated demo](docs/assets/demo.gif) · [Sample note](samples/科研阅读工作台.md)

## Start with a sample note

1. Download `ModuMarkdown-3.2.0-win.zip` and [SHA256SUMS.txt](https://github.com/Nanamiwww/modu-markdown/releases/download/v3.2.0/SHA256SUMS.txt). Run `Get-FileHash .\ModuMarkdown-3.2.0-win.zip -Algorithm SHA256` in PowerShell in your download folder. Compare the result with the entry for that ZIP. The **Source code** archives contain the source files.
2. Extract the entire ZIP to a new local folder and run `墨读-3.2.0\ModuMarkdown.exe`. If you already use Modu, back up your notes and data folder first. See [updating and rolling back](docs/更新与回退.md).
3. Drag the included [samples/科研阅读工作台.md](samples/科研阅读工作台.md) into the window. Press `Ctrl+Alt+I`, select the table and click **展开查看** (expand). Filter for `复测` (retest). Only **B01 and B02** should remain. Click **导出 XLSX** to save those rows.
4. Return to the preview, right-click the equation for the mean and select **放大与导出…** (zoom and export). Save the equation as an editable Word document or PowerPoint slide.

The executable has no Authenticode signature. If Windows SmartScreen warns you, stop and check the source and checksum. Do not run the file if you are unsure. A SHA-256 match helps verify file integrity but cannot establish the publisher’s identity.

<details>
<summary><b>Watch the demo</b></summary>

![Modu Markdown in use](docs/assets/demo.gif)

</details>

## Common tasks

These are the default shortcuts. Press `F10` for **更多** (More) and open [个性化与快捷键](docs/个性化.md) to adjust the theme, spacing and common shortcuts. The linked guides are in Chinese.

| Task | In Modu |
| --- | --- |
| Read a long document | `Ctrl+3` opens the preview, `Ctrl+Shift+O` toggles the outline and `F11` hides the controls. Reopening a document restores your reading position. |
| Edit text | `Ctrl+1` shows the source, `Ctrl+2` opens a split preview and `Ctrl+J` offers [local completions](docs/源码编辑.md). `Ctrl+4` opens the [visual paragraph editor](docs/可视编辑与长文.md). Complex blocks retain their source and preview. |
| Read two notes together | `Ctrl+T` creates a tab and `Ctrl+Tab` switches tabs. `Ctrl+Alt+D` opens [two read-only snapshots](docs/并排阅读.md). Press `F5` there to refresh both. Proportional scrolling is optional. |
| Find notes | `Ctrl+Alt+O` opens a folder and `Ctrl+Shift+F` searches saved files. Filter the [library](docs/本地资料库.md) by tag or property, follow backlinks and inspect the graph for broken links. |
| Review external edits | `F7` goes to the next change. `Ctrl+Shift+F7` opens a side-by-side diff. If both copies have changed, save a separate copy first. |
| Collect annotations | `Ctrl+Alt+M` adds highlights, underlines or notes in five colors. `Ctrl+Shift+M` opens the [review panel](docs/审阅与批注.md). Filter marks across tabs in one window and export them as Markdown. |
| Recover an earlier version | `Ctrl+Alt+V` opens [version history](docs/版本历史.md). Label a snapshot, compare two versions or save a copy. Restoring changes the editor first. Press `Ctrl+S` to write to disk. |
| Inspect figures and tables | `Ctrl+Alt+I` opens the [figure, table and equation index](docs/图表与分享.md). Copy cross-references, zoom into local images or export filtered rows to XLSX or CSV. |
| Cite sources | Load local BibTeX files or Zotero exports from **科研** (Research). Remember file associations, check citation keys and copy references. Review the [approximate GB/T 7714, APA and ACS presets](docs/科研排版.md) before submission. |
| Publish or merge | `Ctrl+Shift+P` previews and saves PDF, `Ctrl+Shift+E` exports HTML and `Ctrl+P` opens system printing. Use `F10` → [批量导出与合并](docs/批量导出与合并.md) to export separate files or merge Markdown in order. |

## Offline math and diagrams

Paste this into the left pane in split view. Use `Ctrl+F` in the preview to find `H2O` in the chemical equation.

```markdown
Temperature $\SI{25}{\celsius}$, ion $\ce{Fe^3+}$, inline subscript H~2~O.

$$\ce{2H2O <=> H3O+ + OH-}$$

$$\int_0^1 x^2\,dx = \frac{1}{3}$$
```

- The [math renderer](samples/科研公式示例.md) supports common LaTeX notation, matrices, equation references, chemistry and units. Hover over an unsupported expression to see why its source is shown. [Offline Mermaid](docs/离线图表.md) supports a subset of flowcharts, sequence diagrams and Gantt charts.
- [Office export](docs/公式与Office.md) creates a DOCX or PPTX with one supported, editable equation. If conversion is unavailable, save the rendered equation as SVG or transparent PNG. Check subscripts, superscripts and reaction arrows after the receiving app lays out the equation.

## Data, updates and sharing

- **Storage and recovery** — The release ZIP uses `%LOCALAPPDATA%\CodexMarkdownReader` by default. See `F10` → **数据存储与临时会话…** for the active location. By default, regular sessions keep revisions on save and refresh, up to 30 per path within a 128 MiB content budget. Drafts, revisions and annotations are unencrypted. Back up your notes, attachments and data folder separately.
- **Upgrades and rollback** — Keep the v2.3.1 folder. If you used `portable.flag`, copy both the flag and the `data` folder beside the new executable before first launch. Modu does not migrate records between folders. **To roll back to v2.3.1, use `--data-dir` with a copy of your pre-upgrade backup.** The old app cannot read four-line position records and may overwrite newer preferences when you change settings such as zoom. Rolling back leaves saved edits in place. [Migration and rollback guide](docs/更新与回退.md)
- **Updates** — Modu contacts GitHub for manual checks or opt-in automatic upgrades. An in-app upgrade replaces only the executable and keeps a rollback copy alongside it. When Modu detects a Scoop or WinGet installation, you can check manually but must upgrade through the package manager. If you chose a custom install path, disable automatic upgrades manually. Modu may be unable to identify the package manager.
- **Before sharing** — Modu does not automatically load remote images or run document scripts. Privacy mode for direct PDF export omits headers, footers, heading bookmarks and images outside the document folder. Body text, references and images inside the folder remain. Offline website packages copy selected original attachments with metadata intact. Review the content, images, attachments and URLs.
- **Session options** — `--private` skips saved preferences, history and automatic drafts. Save manually. `--no-update` skips the startup check for one launch. `--portable` uses `data` beside the executable. `--data-dir` selects a folder. More examples are in the [user guide](使用说明.md).

## Build and feedback

Run `build.cmd` on Windows with the requirements above. The program and self-test report appear in `dist/`. In PowerShell, `.\release-tools\package.ps1` builds the ZIP, tests the extracted program and writes the checksum file and release notes. [Distribution and installation](release-tools/distribution/README.md) · [Changelog](CHANGELOG.md) · [Build workflow](.github/workflows/windows.yml)

[Report a bug](https://github.com/Nanamiwww/modu-markdown/issues/new?template=01-bug.yml) · [Report a formula issue](https://github.com/Nanamiwww/modu-markdown/issues/new?template=02-formula.yml) · [Suggest a feature](https://github.com/Nanamiwww/modu-markdown/issues/new?template=03-feature.yml)

Issues are public. Remove personal information from text and screenshots. For math rendering issues, preserve the relevant macros, spaces and line breaks.

Related tool [OpenDraw](https://github.com/Nanamiwww/OpenDraw) · [MIT License](LICENSE) · Copyright © 2026 Nanamiwww
