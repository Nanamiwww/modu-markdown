using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Tests
{
    internal static partial class SelfTest
    {
        private static void Upgrade320(string temp)
        {
            string profile=AppSettings.TestDataDirectory;
            bool ephemeral=AppSettings.PrivateSession;
            try
            {
                AppSettings.TestDataDirectory = Directory.CreateDirectory(Path.Combine(temp,"Release320")).FullName;
                AppSettings.PrivateSession=false;
                Check("应用版本和发布包版本一致", System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(ReaderApp).Assembly.Location).ProductVersion == ReaderApp.Version);
                Check("Scoop 的指针和实际版本目录由包管理器更新",
                    ReleaseUpdate.PackageManager(@"D:\Scoop\Apps\modu-markdown\current\ModuMarkdown.exe") == "Scoop" &&
                    ReleaseUpdate.PackageManager(@"C:\apps\modu-markdown\3.2.0\ModuMarkdown.exe") == "Scoop");
                Check("WinGet 的安装目录和别名禁止原地替换",
                    ReleaseUpdate.PackageManager(@"C:\WinGet\Packages\Nanamiwww.ModuMarkdown__DefaultSource\墨读-3.2.0\ModuMarkdown.exe") == "WinGet" &&
                    ReleaseUpdate.PackageManager(@"C:\WinGet\Links\ModuMarkdown.exe") == "WinGet");
                Check("普通 ZIP 安装允许独立管理更新",
                    ReleaseUpdate.PackageManager(@"D:\Apps\modu-markdown\墨读-3.2.0\ModuMarkdown.exe") == null &&
                    ReleaseUpdate.PackageManager(@"D:\Apps\modu-markdown\ModuMarkdown.exe") == null &&
                    ReleaseUpdate.PackageManager(@"D:\apps\modu-markdown-notes\墨读-3.2.0\ModuMarkdown.exe") == null &&
                    ReleaseUpdate.PackageManager(@"D:\Portable\墨读-3.2.0\ModuMarkdown.exe") == null);
                Check("更新默认不联网", !ReleaseChannel.Enabled);
                ReleaseChannel.SetEnabled(true);
                Check("主动选择自动升级后记住选择", ReleaseChannel.Enabled == (ReleaseChannel.Manager == null));
                AppSettings.PrivateSession=true;
                ReleaseChannel.SetEnabled(false);
                Check("临时会话不读写已有选择", !ReleaseChannel.Enabled);
                AppSettings.PrivateSession=false;
                Check("临时会话退出保留原设置", ReleaseChannel.Enabled == (ReleaseChannel.Manager == null));
                ReleaseChannel.SetEnabled(false);
                Check("关闭后不再自动联网", !ReleaseChannel.Enabled);
                var item=new ReleaseUpdate { Version="3.2.0" };
                bool managed=false;
                try { item.Install(@"D:\apps\modu-markdown\current\ModuMarkdown.exe","3.1.0",new byte[0],CancellationToken.None); }
                catch(InvalidOperationException ex) { managed=ex.Message.Contains("Scoop"); }
                Check("包管理目录在文件写入前阻止安装", managed);
                Check("同号正式版优于候选版", item.IsNewer("3.2.0-rc.1") && item.IsNewer("3.1.12"));
                Check("拒绝降级、相同版本和无法解析的已有版本", !item.IsNewer("3.2.0") && !item.IsNewer("3.10.0") && !item.IsNewer(null));
                Check("重定向仅接受已知的 GitHub HTTPS 下载源",
                    ReleaseUpdate.ValidRedirect(new Uri("https://release-assets.githubusercontent.com/file")) &&
                    !ReleaseUpdate.ValidRedirect(new Uri("https://github.com.example.invalid/file")) &&
                    !ReleaseUpdate.ValidRedirect(new Uri("http://release-assets.githubusercontent.com/file")) &&
                    !ReleaseUpdate.ValidRedirect(new Uri("https://user@objects.githubusercontent.com/file")));
                byte[] zip=UpdateSample(false,false);
                string hash=ReleaseUpdate.Hash(zip);
                byte[] list=Encoding.ASCII.GetBytes(hash+"  "+item.Archive+"\n");
                string json="{\"draft\":false,\"prerelease\":false,\"tag_name\":\"v3.2.0\",\"assets\":["+
                    "{\"name\":\""+item.Archive+"\",\"digest\":\"sha256:"+hash+"\",\"state\":\"uploaded\",\"size\":"+zip.Length+"},"+
                    "{\"name\":\"SHA256SUMS.txt\",\"digest\":\"sha256:"+ReleaseUpdate.Hash(list)+"\",\"state\":\"uploaded\",\"size\":"+list.Length+"}]}";
                item=ReleaseUpdate.Parse(Encoding.UTF8.GetBytes(json));
                Check("两个发布资源及清单双重核对，仅返回主程序",item.Complete && Encoding.ASCII.GetString(item.Verify(zip,list,CancellationToken.None))=="test payload");
                bool failed=false;
                try { ReleaseUpdate.Parse(Encoding.UTF8.GetBytes(json.Replace("false","true"))); } catch(InvalidDataException) {failed=true;}
                Check("忽略草稿与预发布",failed);
                Check("缺失摘要不能安装",!ReleaseUpdate.Parse(Encoding.UTF8.GetBytes(json.Replace("sha256:","none:"))).Complete);
                failed=false;
                byte[] modified=(byte[])zip.Clone();modified[10]^=1;
                try { item.Verify(modified,list,CancellationToken.None); } catch(InvalidDataException) {failed=true;}
                Check("损坏的 ZIP 不能进入替换阶段",failed);
                failed=false;
                try { item.Verify(zip,list,new CancellationToken(true)); } catch(OperationCanceledException) {failed=true;}
                Check("取消操作时中断校验",failed);
                foreach(bool duplicate in new[]{false,true})
                {
                    zip=UpdateSample(!duplicate,duplicate);
                    item.ZipSize=zip.Length; item.ZipDigest=ReleaseUpdate.Hash(zip);
                    list=Encoding.ASCII.GetBytes(item.ZipDigest+"  "+item.Archive+"\n");
                    item.SumsDigest=ReleaseUpdate.Hash(list);
                    failed=false;
                    try { item.Verify(zip,list,CancellationToken.None); } catch(InvalidDataException) {failed=true;}
                    Check(duplicate?"拒绝同名程序":"拒绝越界路径",failed);
                }
            }
            finally { AppSettings.PrivateSession=ephemeral; AppSettings.TestDataDirectory=profile; }
        }
        private static byte[] UpdateSample(bool invalid,bool duplicate)
        {
            using(var bytes=new MemoryStream())
            {
                using(var zip=new ZipArchive(bytes,ZipArchiveMode.Create,true))
                {
                    using(var part=zip.CreateEntry("墨读-3.2.0/ModuMarkdown.exe").Open())
                    {
                        byte[] data=Encoding.ASCII.GetBytes("test payload");part.Write(data,0,data.Length);
                    }
                    zip.CreateEntry(invalid?"墨读-3.2.0/../ignored":duplicate?"墨读-3.2.0/modumarkdown.exe":"墨读-3.2.0/文档.md");
                }
                return bytes.ToArray();
            }
        }
    }
}
