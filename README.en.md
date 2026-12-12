# Modu Markdown · 墨读

[![Latest release](https://img.shields.io/github/v/release/Nanamiwww/modu-markdown?color=148466&label=release)](https://github.com/Nanamiwww/modu-markdown/releases/latest)
[![Windows build and self-test](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml/badge.svg?branch=main)](https://github.com/Nanamiwww/modu-markdown/actions/workflows/windows.yml)
[![Release asset downloads, including checksums](https://img.shields.io/github/downloads/Nanamiwww/modu-markdown/total?label=asset%20downloads&color=148466)](https://github.com/Nanamiwww/modu-markdown/releases)
· [简体中文](README.md)

Read and edit Markdown offline on Windows. Modu remembers where you stopped reading and previews math, chemical equations and units as you type.

**[Download the Windows portable ZIP · v2.3.1](https://github.com/Nanamiwww/modu-markdown/releases/download/v2.3.1/ModuMarkdown-2.3.1-win.zip)** · [Release notes](https://github.com/Nanamiwww/modu-markdown/releases/tag/v2.3.1) · [Report an issue](https://github.com/Nanamiwww/modu-markdown/issues/new/choose)

Windows 10 or 11 with .NET Framework 4.8 · **Chinese interface** · No installer

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/screenshot-dark.png">
  <img src="docs/screenshot-light.png" alt="Split view of a chemistry note with Markdown on the left and rendered equations on the right" width="1080">
</picture>

## Get started

1. Extract the entire ZIP and run `ModuMarkdown.exe`. The release's **Source code** archives contain the source files. Choose the Windows portable ZIP for the ready-to-run app.
2. Drag a Markdown file into the window. Try `科研公式示例.md` for scientific notation or `示例文档.md` for a tour of the reader. Both files come with the ZIP.
3. Press `Ctrl+2` for a live split preview, `Ctrl+3` to read, or `Ctrl+1` to see only the source. Use `Ctrl+F` to search and `Ctrl+Shift+O` to toggle the outline.

<details>
<summary><b>Reading view with a chapter outline, table and checklist</b></summary>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/reading-dark.png">
  <img src="docs/reading-light.png" alt="A reading club note with a chapter outline, a reading list and tasks" width="1080">
</picture>

Press `Ctrl+Shift+L` to switch themes. When you reopen a file, Modu restores your position within the chapter.

</details>

## Try the offline renderer

Paste this into split view, then edit a value on the left.

```markdown
Temperature $\SI{25}{\celsius}$, ion $\ce{Fe^3+}$, inline subscript H~2~O.

$$\ce{2H2O <=> H3O+ + OH-}$$

$$\int_0^1 x^2\,dx = \frac{1}{3}$$
```

Modu supports a subset of LaTeX, including matrices, aligned equations, references and common scientific notation. If the preview shows the source of an unsupported formula, hover over it to see why. [More examples](https://github.com/Nanamiwww/modu-markdown/blob/main/samples/科研公式示例.md?plain=1)

## What’s new in v2.3.1

The default-app prompt now appears when Windows points to a missing copy of Modu. Clicking blank space in the preview no longer draws a green border. Maximizing or restoring the window reuses the text layout when the reading width stays the same.

## Editing

Use `Ctrl+H` to replace text, with optional regular expressions and whole-word matching. You can undo a batch replacement with `Ctrl+Z`. Click a task box in the preview to update its source, or right-click an equation to copy the LaTeX or image.

## Files and sharing

- **Local storage.** Modu keeps drafts, recent files, reading positions and preferences in `%LOCALAPPDATA%\CodexMarkdownReader`. It preserves the original encoding and line endings by default. Use `--portable` to store data beside the executable, `--data-dir` to choose a folder, or `--private` to skip history, settings and automatic drafts. Save your work manually in private sessions.
- **Offline reading.** The reader does not load remote images automatically or run scripts from your document.
- **HTML and PDF.** Press `Ctrl+Shift+E` to export HTML. Review local images before exporting. Images outside the document folder are unchecked by default. Equations use SVG where possible. Send the image folder too if you chose separate files. Check the attachment list for other files to include. Review text, images, filenames and URLs before sharing. For PDF, press `Ctrl+P` and select **Microsoft Print to PDF**.

## Verification and feedback

Compare `Get-FileHash .\ModuMarkdown-2.3.1-win.zip -Algorithm SHA256` in PowerShell with [SHA256SUMS.txt](https://github.com/Nanamiwww/modu-markdown/releases/download/v2.3.1/SHA256SUMS.txt). To build from source on Windows, run `build.cmd`. The executable and self-test report appear in `dist/`.

[Report a bug](https://github.com/Nanamiwww/modu-markdown/issues/new?template=01-bug.yml) · [Report a formula issue](https://github.com/Nanamiwww/modu-markdown/issues/new?template=02-formula.yml) · [Suggest a feature](https://github.com/Nanamiwww/modu-markdown/issues/new?template=03-feature.yml) · [User guide in Chinese](使用说明.md)

Issues are public. Remove personal details from text and screenshots before posting.

## License

[MIT License](LICENSE) · Copyright © 2026 Nanamiwww
