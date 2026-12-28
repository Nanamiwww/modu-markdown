# 参与墨读 · Contributing

欢迎提交简短的复现样例、公式兼容性反馈、文档修订和代码改进。先在[已有反馈](https://github.com/Nanamiwww/modu-markdown/issues)中查找同类问题。涉及安全风险请按[安全反馈](SECURITY.md)私下沟通。

## 本地验证

在 Windows 10 或 11、.NET Framework 4.8 和 Windows PowerShell 5.1 下，从仓库根目录运行下列命令。编译器来自 .NET Framework，无需还原第三方包。

```powershell
.\build.ps1
.\release-tools\package.ps1
Get-Content .\dist\selftest-report.txt -TotalCount 1 -Encoding UTF8
Get-Content .\dist\portable-selftest.txt -TotalCount 1 -Encoding UTF8
.\dist\ModuMarkdown.exe --private ".\samples\科研阅读工作台.md"
```

- 在新分支实现一个主题，说明问题、改动和检查结果。提交标题可用 `fix:`、`feat:`、`docs:` 或 `test:`。维护者仅在发布时使用 `[release] ` 前缀。
- 修复缺陷时加入能复现该问题的测试。覆盖保存、外部改写、更新或回退时，请用临时文件夹和 `--data-dir`，不要改动真实笔记、系统关联或个人设置。
- 用人工编写的最小示例。截图裁掉用户名、路径、最近文件和其他窗口。请勿上传私人科研数据、测试目录、密钥或编译产物。
- 影响阅读或排版时同时核对浅色、深色、窄窗口和放大显示。界面或快捷键变动请更新两份 README、随附说明与对应示例。站点可用 `./release-tools/Build-Site.ps1 -Destination <新目录>` 生成。

## English

Search [open reports](https://github.com/Nanamiwww/modu-markdown/issues) first. For security issues use [private reporting](SECURITY.md). Keep one topic per pull request and include a synthetic regression example, the results of both test passes and any untested environments. Use the Windows commands above. Use a fresh data directory for persistence tests. Never commit personal notes, profiles, sensitive screenshots, credentials or binaries. Keep both READMEs and examples in sync. Reserve the release prefix for maintainers.
