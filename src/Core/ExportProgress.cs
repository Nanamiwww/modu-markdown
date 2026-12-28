using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace CodexMarkdownReader.Core
{
    // Capture before showing any export options. A file created while exporting is
    // never overwritten. Recheck the size and timestamps of an existing target.
    internal sealed class ExportTarget
    {
        private readonly string path;
        internal string Destination {get {return path;} }
        private readonly long revision;
        private readonly string fingerprint;
        private readonly bool existed;
        private readonly long size;
        private readonly DateTime modified, created;

        // A create-only operation must never acquire permission to replace a file,
        // including one created between the selection dialog and the first check.
        internal static ExportTarget NewFile(string destination)
        {
            return new ExportTarget(destination,null,null,true);
        }
        internal ExportTarget(string destination) : this(destination,null) { }
        internal ExportTarget(string destination,ExportProgress progress,Func<Func<ExportProgress,string>,string> background=null,bool createOnly=false)
        {
            path=Path.GetFullPath(destination);
            var file=new FileInfo(path);
            existed=file.Exists;
            if (createOnly && (existed || Directory.Exists(path))) throw new IOException("目标已存在，请另选新的文件名。");
            if (existed)
            {
                size=file.Length; modified=file.LastWriteTimeUtc; created=file.CreationTimeUtc;
                revision=FileRevision.ChangeTime(path);
                // Open immediately when the user confirms. Hold a read handle across
                // the worker hand-off so a writer cannot win during dialog startup.
                using (var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
                {
                    Func<ExportProgress,string> read=p=>FileRevision.Digest(input,size,delegate(long n)
                    {
                        if (p!=null) p.Report(n/(double)Math.Max(size,1),"正在核对目标文件内容");
                    },null);
                    fingerprint=background!=null && size>1048576?background(read):read(progress);
                }
                if (!SameMetadata()) throw new IOException("核对时文件已改变，请重新选择。");
            }
        }

        private string ReadHash(ExportProgress progress)
        {
            return FileRevision.FingerprintChecked(path,size,delegate(long n)
            {
                if (progress==null) return;
                double ratio=n/(double)Math.Max(size,1);
                progress.Report(.99+.01*ratio,"正在核对目标文件内容");
            });
        }

        private bool SameMetadata()
        {
            var file=new FileInfo(path);
            return file.Exists==existed && (!existed || (file.Length==size && file.LastWriteTimeUtc==modified &&
                file.CreationTimeUtc==created && FileRevision.ChangeTime(path)==revision));
        }

        internal bool Current() { return Verify(null); }
        private bool Verify(ExportProgress progress)
        {
            return SameMetadata() && (!existed || (ReadHash(progress)==fingerprint && SameMetadata()));
        }

        internal void Publish(string temp,string destination) { Commit(temp,destination,null); }
        internal void Commit(string temp,string destination,ExportProgress progress)
        {
            if (!String.Equals(Path.GetFullPath(destination),path,StringComparison.OrdinalIgnoreCase) || !Verify(progress))
                throw new IOException("导出期间目标文件发生了变化，已停止写入。请检查后另存。");
            if (progress!=null) progress.BeginCommit();
            if (existed) TextFileCodec.ReplaceFromSameDirectory(temp,path,delegate
            {
                if (!Verify(progress)) throw new IOException("重试期间目标文件已改变，保留外部版本。");
            });
            else File.Move(temp,path);
        }
    }

    internal sealed class ExportProgress
    {
        // A cancellation acknowledged before the atomic rename always leaves the old file in place.
        private int state; // 0 running, 1 cancelled, 2 committing
        private readonly Stopwatch updates = Stopwatch.StartNew();
        internal Action<double,string> Changed;
        internal ExportTarget Target;

        internal void Publish(string temp,string path)
        {
            Check();
            (Target??new ExportTarget(path,this)).Commit(temp,path,this);
        }
        private int lastPercent = -1;

        internal bool Cancel() { return Interlocked.CompareExchange(ref state, 1, 0) != 2; }

        internal void Check()
        {
            if (Thread.VolatileRead(ref state) == 1) throw new OperationCanceledException();
        }

        internal void Report(double portion, string message)
        {
            Check();
            int percent = Math.Min(100, Math.Max(0, (int)(portion * 100)));
            if (Changed != null && (percent != lastPercent || updates.ElapsedMilliseconds > 120))
            {
                lastPercent = percent;
                updates.Restart();
                Changed(percent, message);
            }
            Check();
        }

        internal void BeginCommit()
        {
            if (Interlocked.CompareExchange(ref state, 2, 0) == 1) throw new OperationCanceledException();
        }
    }
}
