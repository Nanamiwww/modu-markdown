# 安全反馈 · Security

## 报告风险

请在 [Security](https://github.com/Nanamiwww/modu-markdown/security) 中使用 **Report a vulnerability** 私下联系维护者。若此入口不可用，请[提交不含技术细节的联系请求](https://github.com/Nanamiwww/modu-markdown/issues/new?template=01-bug.yml)，仅注明希望私下沟通。不要把漏洞细节、未发表的原稿、日志、路径或截图贴到公开 Issue。

建议附上应用和 Windows 版本、所用数据模式、预期与实际行为、最小的虚构样例。请先从副本中移除私密文字、图像元数据、绝对路径、访问令牌和链接参数。优先在最新的[正式版](https://github.com/Nanamiwww/modu-markdown/releases/latest)复现，旧版本和候选版本不保证单独提供补丁。

## 验证下载与更新

1. 从本仓库的 Releases 选择同一版本的 Windows ZIP 与 `SHA256SUMS.txt`。核对文件名与 SHA-256。若来源不明、内容变动或系统警告无法解释，停止运行。
2. 3.2 发布流程还使用 GitHub Actions 生成可验证的构建来源证明。安装 [GitHub CLI](https://cli.github.com/) 后，可在下载目录执行下列命令。确认签发仓库为 `Nanamiwww/modu-markdown`，工作流为 `windows.yml`，并核对对应发布提交。
3. 来源证明和同源校验清单都不能代替 Windows Authenticode 发布者签名。当前 EXE 未配置此类证书。应用内仅校验 GitHub 发布摘要、清单、包内容与程序标识，不会运行 GitHub CLI。

```powershell
Get-FileHash .\ModuMarkdown-3.2.0-win.zip -Algorithm SHA256
gh attestation verify .\ModuMarkdown-3.2.0-win.zip --repo Nanamiwww/modu-markdown
```

阅读和编辑默认在本机完成。检查版本或主动开启自动更新后，应用会访问 GitHub。详见[升级与回退](docs/更新与回退.md)。笔记、草稿、历史版本和批注可能含明文数据。分享前请检查正文、可见图片、附件、路径及引用，勿转发用过的 `data` 目录。

## Reporting and verification

Use **Report a vulnerability** under [Security](https://github.com/Nanamiwww/modu-markdown/security). If unavailable, open a public request for a private contact channel without disclosing the issue. Include versions, data mode, impact and a minimal synthetic example in the private report. Remove personal documents, secrets and paths. Reproduce on the latest stable version when possible. Older versions and release candidates may not receive separate fixes.

Compare the ZIP against the same release's checksum and verify build provenance using the commands above. An attestation identifies the build workflow. The executable does not carry an Authenticode publisher signature. Stop if the source or verification result is unexpected. Local history and notes are unencrypted. Review exports before sharing.
