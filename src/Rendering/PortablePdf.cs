using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CodexMarkdownReader.Core;
using CodexMarkdownReader.UI;

namespace CodexMarkdownReader.Rendering
{
    // The preview and the file use the exact same paginated WPF document. No printer, browser,
    // network, shell command, or temporary copy of the source document is involved.
    internal sealed class PaperLayout
    {
        internal readonly Size Paper;
        internal readonly int Count, Oversize, Unrendered, MissingReferences, OmittedImages;
        internal readonly List<KeyValuePair<string,int>> Headings = new List<KeyValuePair<string,int>>();
        private readonly DynamicDocumentPaginator paginator;
        private readonly string header, footer;
        private readonly bool numbers;
        private readonly double margin;

        internal PaperLayout(RenderResult print, Size paper, double margin, string header, string footer, bool numbers)
        {
            Paper=paper; this.margin=margin; this.header=header; this.footer=footer; this.numbers=numbers;
            OmittedImages=print.OmittedPrintImages;
            MissingReferences=print.Citations==null?0:print.Citations.Missing.Count;
            Oversize=print.OversizeEquations; Unrendered=print.FormulaFallbackCount;
            var doc=print.Document;
            doc.PageHeight=paper.Height; doc.PageWidth=paper.Width;
            doc.ColumnWidth=paper.Width; doc.ColumnGap=0;
            doc.PagePadding=new Thickness(margin,Math.Max(56,margin),margin,Math.Max(56,margin));
            paginator=(DynamicDocumentPaginator)((IDocumentPaginatorSource)doc).DocumentPaginator;
            paginator.IsBackgroundPaginationEnabled=false;
            paginator.PageSize=paper;
            paginator.ComputePageCount();
            Count=paginator.PageCount;
            if (Count==0) throw new InvalidOperationException("当前文档没有可导出的页面。");
            foreach (var h in print.Headings)
            {
                int page=paginator.GetPageNumber(h.Value.ContentStart);
                if (page>=0 && page<Count) Headings.Add(new KeyValuePair<string,int>(h.Key.Text,page));
            }
        }

        private void Label(DrawingContext dc, string title, double y, bool right)
        {
            if (String.IsNullOrWhiteSpace(title)) return;
            var text=new FormattedText(title,CultureInfo.CurrentCulture,FlowDirection.LeftToRight,
                new Typeface(ReaderTypography.Body,FontStyles.Normal,FontWeights.Normal,FontStretches.Normal),11,Brushes.DimGray,1.0);
            text.MaxTextWidth=Paper.Width-margin*2-95;
            text.MaxLineCount=1;
            text.Trimming=TextTrimming.CharacterEllipsis;
            if (right) text.TextAlignment=TextAlignment.Right;
            dc.DrawText(text,new Point(margin+(right?95:0),y));
        }

        internal DrawingVisual Furniture(int page)
        {
            var v=new DrawingVisual();
            using (var dc=v.RenderOpen())
            {
                Label(dc,header,24,false);
                Label(dc,footer,Paper.Height-39,false);
                if (numbers) Label(dc,(page+1)+" / "+Count,Paper.Height-39,true);
            }
            return v;
        }

        internal Visual GetPage(int index)
        {
            var page=paginator.GetPage(index);
            if (page==DocumentPage.Missing || page.Visual==null) throw new InvalidOperationException("无法排版第 "+(index+1)+" 页。");
            return page.Visual;
        }

        internal BitmapSource Raster(int index, double scale)
        {
            var bounds=new Rect(Paper);
            var layer=new DrawingVisual();
            var brush=new VisualBrush(GetPage(index)) { ViewboxUnits=BrushMappingMode.Absolute, Viewbox=bounds,
                ViewportUnits=BrushMappingMode.Absolute,Viewport=bounds,Stretch=Stretch.None,AlignmentX=AlignmentX.Left,AlignmentY=AlignmentY.Top };
            using (var dc=layer.RenderOpen())
            {
                dc.DrawRectangle(Brushes.White,null,bounds);
                dc.DrawRectangle(brush,null,bounds);
                dc.DrawDrawing(Furniture(index).Drawing);
            }
            var b=new RenderTargetBitmap((int)Math.Ceiling(Paper.Width*scale),(int)Math.Ceiling(Paper.Height*scale),
                scale*96,scale*96,PixelFormats.Pbgra32);
            b.Render(layer); b.Freeze(); return b;
        }
    }

    // A small write-only PDF 1.7 backend. WPF provides positioned glyphs, shapes and decoded
    // pixels. Embed only used outlines as Type 3 fonts with ToUnicode maps, never whole font files.
    internal sealed class PortablePdf
    {
        private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        private readonly Stream stream;
        private readonly List<long> offsets=new List<long>{0};
        private readonly List<FontSet> fonts=new List<FontSet>();
        private readonly Dictionary<GlyphTypeface,List<FontSet>> families=new Dictionary<GlyphTypeface,List<FontSet>>();
        private readonly Dictionary<BitmapSource,int> pictures=new Dictionary<BitmapSource,int>();
        private readonly HashSet<int> pageImages=new HashSet<int>();
        private readonly HashSet<int> pageFonts=new HashSet<int>();
        private StringBuilder page;
        private readonly Dictionary<FontSet,int> changed = new Dictionary<FontSet,int>();
        private ExportProgress progress;
        private static string Num(double x)
        {
            if (Double.IsInfinity(x) || Double.IsNaN(x)) throw new NotSupportedException();
            return x.ToString("0.#####",Inv);
        }
        private static string Pt(Point p) { return Num(p.X)+" "+Num(p.Y); }
        private static string Ref(int id) { return id.ToString(Inv)+" 0 R"; }
        private static byte[] Ascii(string s) { return Encoding.ASCII.GetBytes(s); }
        private static string Hex(string s) { return BitConverter.ToString(Encoding.BigEndianUnicode.GetBytes(s)).Replace("-",""); }
        private void Put(string s) { byte[] bytes=Ascii(s); stream.Write(bytes,0,bytes.Length); }
        private int Reserve() { offsets.Add(0); return offsets.Count-1; }
        private void Begin(int id) { offsets[id]=stream.Position;Put(id.ToString(Inv)+" 0 obj\n"); }
        private void Write(int id,string body) { Begin(id);Put(body+"\nendobj\n"); }
        private int Blob(string dict,byte[] bytes)
        {
            int id=Reserve();
            Begin(id);
            // Framework DeflateStream writes RFC 1951; PDF FlateDecode expects the RFC 1950 wrapper.
            byte[] data;
            using (var z=new MemoryStream())
            {
                z.WriteByte(120); z.WriteByte(156);
                using (var d=new DeflateStream(z,CompressionMode.Compress,true)) d.Write(bytes,0,bytes.Length);
                uint a=1,b=0;
                foreach (byte v in bytes) { a=(a+v)%65521; b=(b+a)%65521; }
                z.WriteByte((byte)(b>>8)); z.WriteByte((byte)b); z.WriteByte((byte)(a>>8)); z.WriteByte((byte)a);
                data=z.ToArray();
            }
            Put("<< "+dict+" /Filter /FlateDecode /Length "+data.Length+" >>\nstream\n");
            stream.Write(data,0,data.Length);Put("\nendstream\nendobj\n");
            return id;
        }
        private PortablePdf(Stream s) {stream=s;}

        internal static int Save(string path, PaperLayout layout)
        {
            return SaveWithProgress(path,layout,new ExportProgress());
        }
        internal static int SaveWithProgress(string path, PaperLayout layout, ExportProgress progress)
        {
            string full=Path.GetFullPath(path),temp=TextFileCodec.TemporaryBeside(full);
            bool created=false;
            try
            {
                int raster;
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    created=true;
                    raster=new PortablePdf(file){progress=progress}.Build(layout);
                    file.Flush(true);
                }
                progress.Publish(temp,full);
                return raster;
            }
            finally { try { if (created && File.Exists(temp)) File.Delete(temp); } catch { } }
        }

        // Drop every byte and glyph added by an abandoned vector page, including cached resources.
        private void RollBackPage(long start, int objects, int fontCount)
        {
            stream.SetLength(start);
            stream.Position=start;
            offsets.RemoveRange(objects,offsets.Count-objects);
            foreach (var pair in changed)
            {
                FontSet f=pair.Key;
                for (int i=f.Glyphs.Count-1;i>=pair.Value;i--)
                    f.Encoded.Remove(f.Glyphs[i]+"-"+f.Unicode[i]);
                f.Glyphs.RemoveRange(pair.Value,f.Glyphs.Count-pair.Value);
                f.Unicode.RemoveRange(pair.Value,f.Unicode.Count-pair.Value);
            }
            for (int i=fonts.Count-1;i>=fontCount;i--)
            {
                var sets=families[fonts[i].Face];
                sets.RemoveAt(sets.Count-1);
                if (sets.Count==0) families.Remove(fonts[i].Face);
            }
            fonts.RemoveRange(fontCount,fonts.Count-fontCount);
            foreach (var key in new List<BitmapSource>(pictures.Keys))
                if (pictures[key]>=objects) pictures.Remove(key);
            changed.Clear();
            page.Clear();pageImages.Clear();pageFonts.Clear();
        }
        private int Build(PaperLayout layout)
        {
            Put("%PDF-1.7\n%Modu\n");
            int catalog=Reserve(), pages=Reserve(), fallbacks=0;
            var ids=new List<int>();
            var kids=new StringBuilder();
            double w=layout.Paper.Width,h=layout.Paper.Height;
            for (int i=0;i<layout.Count;i++)
            {
                progress.Report(.8*i/layout.Count,"正在导出第 "+(i+1)+" / "+layout.Count+" 页");
                long start=stream.Position;
                int objects=offsets.Count, fontCount=fonts.Count;
                changed.Clear();pageImages.Clear();pageFonts.Clear();
                page=new StringBuilder();
                try { Walk(layout.GetPage(i)); Walk(layout.Furniture(i)); }
                catch (NotSupportedException)
                {
                    RollBackPage(start,objects,fontCount);
                    Picture(layout.Raster(i,2),new Rect(0,0,w,h));fallbacks++;
                }
                var resources=new StringBuilder("<< /Font << ");
                foreach (int f in pageFonts) resources.Append("/F"+f+" "+Ref(f)+" ");
                resources.Append(">> /XObject << ");
                foreach (int image in pageImages) resources.Append("/I"+image+" "+Ref(image)+" ");
                resources.Append(">> >>");
                int body=Blob("",Ascii("q .75 0 0 -.75 0 "+Num(h*.75)+" cm\n"+page.ToString()+"Q\n"));
                int id=Reserve();
                Write(id,"<< /Type /Page /Parent "+Ref(pages)+" /MediaBox [0 0 "+Num(w*.75)+" "+Num(h*.75)+"] /Resources "+resources+" /Contents "+Ref(body)+" >>");
                ids.Add(id);kids.Append(Ref(id)).Append(' ');
            }
            for (int i=0;i<fonts.Count;i++)
            {
                progress.Report(.8+.19*i/fonts.Count,"正在写入字体");
                WriteFont(fonts[i]);
            }
            progress.Report(.99,"正在写入书签");
            Write(pages,"<< /Type /Pages /Count "+ids.Count+" /Kids ["+kids+"] >>");
            string outline="";
            if (layout.Headings.Count>0)
            {
                int root=Reserve(),first=root+1,last=root+layout.Headings.Count;
                Write(root,"<< /Type /Outlines /Count "+layout.Headings.Count+" /First "+Ref(first)+" /Last "+Ref(last)+" >>");
                foreach (var entry in layout.Headings)
                {
                    int id=Reserve();
                    Write(id,"<< /Title <FEFF"+Hex(entry.Key)+"> /Parent "+Ref(root)+" /Dest ["+Ref(ids[entry.Value])+" /Fit]"+
                        (id==first?"":" /Prev "+Ref(id-1))+(id==last?"":" /Next "+Ref(id+1))+" >>");
                }
                outline=" /Outlines "+Ref(root)+" /PageMode /UseOutlines";
            }
            Write(catalog,"<< /Type /Catalog /Pages "+Ref(pages)+outline+" >>");
            long xref=stream.Position;
            Put("xref\n0 "+offsets.Count+"\n0000000000 65535 f \n");
            for (int i=1;i<offsets.Count;i++) Put(offsets[i].ToString("D10",Inv)+" 00000 n \n");
            Put("trailer\n<< /Size "+offsets.Count+" /Root "+Ref(catalog)+" >>\nstartxref\n"+xref.ToString(Inv)+"\n%%EOF\n");
            return fallbacks;
        }

        private sealed class FontSet
        {
            public int Id;
            public GlyphTypeface Face;
            public List<ushort> Glyphs=new List<ushort>();
            public List<string> Unicode=new List<string>();
            public Dictionary<string,int> Encoded=new Dictionary<string,int>();
        }
        private void WriteFont(FontSet font)
        {
            var charProcs=new StringBuilder(); var widths=new StringBuilder(); var names=new StringBuilder();
            var map=new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Modu def\n/CMapType 2 def\n1 begincodespacerange\n<00> <FF>\nendcodespacerange\n");
            int count=font.Glyphs.Count;
            for (int i=0;i<count;i++)
            {
                if ((i&15)==0) progress.Check();
                ushort g=font.Glyphs[i];
                string name="/g"+(i+1);
                string width=Num(1000*font.Face.AdvanceWidths[g]);
                string geometry=PathText(font.Face.GetGlyphOutline(g,1000,1000),.6);
                int shape=Blob("",Ascii(width+" 0 d0\n"+geometry+"f*\n"));
                charProcs.Append(name+" "+Ref(shape)+" ");
                names.Append(name+" ");widths.Append(width+" ");
                if (i%100==0) map.Append(Math.Min(100,count-i)+" beginbfchar\n");
                map.Append("<"+(i+1).ToString("X2",Inv)+"> <"+Hex(font.Unicode[i])+">\n");
                if (i%100==99 || i+1==count) map.Append("endbfchar\n");
            }
            map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
            int cmap=Blob("",Ascii(map.ToString()));
            Write(font.Id,"<< /Type /Font /Subtype /Type3 /FontBBox [-2000 -2000 3000 3000] /FontMatrix [0.001 0 0 -0.001 0 0] /CharProcs << "+
                charProcs+">> /Encoding << /Type /Encoding /Differences [1 "+names+"] >> /FirstChar 1 /LastChar "+count+
                " /Widths ["+widths+"] /ToUnicode "+Ref(cmap)+" /Resources << >> >>");
        }

        private void Glyphs(GlyphRun run)
        {
            if (run.IsSideways || run.BidiLevel%2!=0) { Shape(run.BuildGeometry());return; }
            List<FontSet> sets;
            if (!families.TryGetValue(run.GlyphTypeface,out sets)) families.Add(run.GlyphTypeface,sets=new List<FontSet>());
            double x=run.BaselineOrigin.X,y=run.BaselineOrigin.Y;
            var chars=new string[run.GlyphIndices.Count];
            if (run.Characters!=null)
                for (int j=0;j<run.Characters.Count;j++)
                {
                    int g=(run.ClusterMap==null || run.ClusterMap.Count<=j)?j:run.ClusterMap[j];
                    if (g<chars.Length) chars[g]+=run.Characters[j];
                }
            if (run.Characters==null || run.Characters.Count==0) { Shape(run.BuildGeometry());return; }
            page.Append("BT\n");
            for (int i=0;i<chars.Length;i++)
            {
                ushort glyph=run.GlyphIndices[i];
                string unicode=chars[i]??"\u200b", key=glyph+"-"+unicode;
                FontSet font=null;
                int code=0;
                foreach (var set in sets) if (set.Encoded.TryGetValue(key,out code)) {font=set;break;}
                if (font==null)
                {
                    if (sets.Count==0 || sets[sets.Count-1].Glyphs.Count>=250)
                    {
                        var f=new FontSet {Id=Reserve(),Face=run.GlyphTypeface};
                        sets.Add(f);fonts.Add(f);
                    }
                    font=sets[sets.Count-1];
                    if (!changed.ContainsKey(font)) changed.Add(font,font.Glyphs.Count);
                    font.Glyphs.Add(glyph);font.Unicode.Add(unicode);
                    code=font.Glyphs.Count;font.Encoded.Add(key,code);
                }
                pageFonts.Add(font.Id);
                Point off=run.GlyphOffsets==null || i>=run.GlyphOffsets.Count?new Point():run.GlyphOffsets[i];
                page.Append("/F"+font.Id+" "+Num(run.FontRenderingEmSize)+" Tf 1 0 0 -1 "+Num(x+off.X)+" "+Num(y-off.Y)+" Tm <"+code.ToString("X2",Inv)+"> Tj\n");
                x+=run.AdvanceWidths[i];
            }
            page.Append("ET\n");
        }

        private void Picture(BitmapSource image,Rect box)
        {
            if (image==null) throw new NotSupportedException();
            int id;
            if (!pictures.TryGetValue(image,out id))
            {
                int w=image.PixelWidth,h=image.PixelHeight;
                if ((long)w*h>24000000) throw new NotSupportedException();
                var bitmap=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
                var data=new byte[w*h*4];bitmap.CopyPixels(data,4*w,0);
                var rgb=new byte[w*h*3];var mask=new byte[w*h];bool alpha=false;
                for (int i=0;i<mask.Length;i++)
                {
                    mask[i]=data[i*4+3];if(mask[i]!=255)alpha=true;
                    if (mask[i]==0) continue;
                    rgb[i*3]=data[i*4+2];rgb[i*3+1]=data[i*4+1];rgb[i*3+2]=data[i*4];
                }
                string dict="/Type /XObject /Subtype /Image /Width "+w+" /Height "+h+" /BitsPerComponent 8 /ColorSpace ";
                string soft=alpha?" /SMask "+Ref(Blob(dict+"/DeviceGray",mask)):"";
                id=Blob(dict+"/DeviceRGB"+soft,rgb);
                if (pictures.Count<20 && mask.Length<1500000) pictures.Add(image,id);
            }
            pageImages.Add(id);
            page.Append("q "+Num(box.Width)+" 0 0 "+Num(-box.Height)+" "+Num(box.X)+" "+Num(box.Bottom)+" cm /I"+id+" Do Q\n");
        }

        private static string PathText(Geometry geom, double tolerance)
        {
            if (geom==null || geom.IsEmpty()) return "";
            var flat=geom.GetFlattenedPathGeometry(tolerance,ToleranceType.Absolute);
            Matrix m=flat.Transform==null?Matrix.Identity:flat.Transform.Value;
            var s=new StringBuilder();
            foreach (PathFigure f in flat.Figures)
            {
                s.Append(Pt(m.Transform(f.StartPoint))+" m ");
                foreach (var seg in f.Segments)
                {
                    var line=seg as LineSegment;
                    if (line!=null) s.Append(Pt(m.Transform(line.Point))+" l ");
                    else if (seg is PolyLineSegment) foreach (var p in ((PolyLineSegment)seg).Points) s.Append(Pt(m.Transform(p))+" l ");
                    else throw new NotSupportedException();
                }
                if (f.IsClosed) s.Append("h ");
            }
            return s.ToString();
        }
        private void Shape(Geometry g)
        {
            if (g==null || g.IsEmpty()) return;
            var p=g as PathGeometry;
            page.Append(PathText(g,.035)).Append(p!=null && p.FillRule==FillRule.Nonzero?"f\n":"f*\n");
        }
        private bool Ink(Brush b)
        {
            if (b==null) return false;
            var ink=b as SolidColorBrush;
            if (ink==null) throw new NotSupportedException();
            var c=ink.Color;
            if (c.A==0 || b.Opacity==0) return false;
            if (c.A!=255 || b.Opacity!=1) throw new NotSupportedException();
            page.Append(Num(c.R/255.0)+" "+Num(c.G/255.0)+" "+Num(c.B/255.0)+" rg\n");
            return true;
        }
        private void Push(Vector offset,Transform transform,Geometry clip)
        {
            Matrix m=transform==null?Matrix.Identity:transform.Value;
            m.Translate(offset.X,offset.Y);
            page.Append("q\n");
            if (!m.IsIdentity) page.Append(Num(m.M11)+" "+Num(m.M12)+" "+Num(m.M21)+" "+Num(m.M22)+" "+Num(m.OffsetX)+" "+Num(m.OffsetY)+" cm\n");
            if (clip!=null)
            {
                string path=PathText(clip,.035);
                page.Append(path.Length==0?"0 0 0 0 re ":path)
                    .Append(clip.GetFlattenedPathGeometry().FillRule==FillRule.Nonzero?"W n\n":"W* n\n");
            }
        }
        internal static bool InvisibleClip(Geometry clip)
        {
            return clip!=null && (clip.IsEmpty() || clip.Bounds.IsEmpty || clip.Bounds.Width<=0 || clip.Bounds.Height<=0);
        }
        // Use only the successfully laid out expression. Never put TeX source,
        // definitions, private comments, or invisible phantom runs in /ActualText.
        internal static string FormulaText(Visual v)
        {
            var host=v as System.Windows.Controls.Border;
            if (host==null || !(host.Tag is FormulaInfo)) return null;
            var box=host.Child as MathBox;
            if (box==null || !VisibleMath(box)) return null;
            var buffer=new StringBuilder();
            LinearFormula(box,buffer);
            string text=buffer.ToString();
            return String.IsNullOrWhiteSpace(text) || text.Length>8192 ? null : text;
        }

        private static void LinearFormula(MathBox box,StringBuilder text)
        {
            var glyph=box as MathGlyph;
            if (glyph!=null)
            {
                text.Append(glyph.Variant==MathVariant.Default || glyph.Variant==MathVariant.Italic ||
                    glyph.Variant==MathVariant.Roman ? glyph.Original??glyph.Text : glyph.Text);
                return;
            }
            var space=box as MathSpace;
            if (space!=null) {if (space.EmWidth>.3) text.Append(' ');return;}
            var delimiter=box as MathDelimiter;
            if (delimiter!=null) {if (delimiter.Kind!=".") text.Append(delimiter.Kind);return;}
            if (box is MathRow || box is MathCentered || box is MathDelimited || box is MathEnclosure)
            {
                foreach (MathBox child in box.Children) LinearFormula(child,text);
                return;
            }
            var frac=box as MathFraction;
            if (frac!=null && frac.HasBar)
            {
                text.Append('(');LinearFormula((MathBox)box.Children[0],text);
                text.Append(")/(");LinearFormula((MathBox)box.Children[1],text);text.Append(')');
                return;
            }
            var scripts=box as MathScripts;
            var limits=box as MathUnderOver;
            if (scripts!=null || limits!=null)
            {
                LinearFormula((MathBox)box.Children[0],text);
                var lower=limits==null?scripts.Lower:limits.Lower;
                var upper=limits==null?scripts.Upper:limits.Upper;
                if (lower!=null) { text.Append("_("); LinearFormula(lower,text);text.Append(')'); }
                if (upper!=null) { text.Append("^("); LinearFormula(upper,text);text.Append(')'); }
                return;
            }
            if (box is MathRadical)
            {
                if (box.Children.Count>1) { text.Append("root(");LinearFormula((MathBox)box.Children[1],text);text.Append(','); }
                else text.Append("sqrt(");
                LinearFormula((MathBox)box.Children[0],text);text.Append(')');
                return;
            }
            var table=box as MathTable;
            if (table!=null)
            {
                text.Append('[');
                for (int row=0;row<table.RowCount;row++)
                {
                    if (row!=0) text.Append("; ");
                    var cells=table.Cells(row);
                    for (int c=0;c<cells.Count;c++)
                    {
                        if (c!=0) text.Append(", ");
                        LinearFormula(cells[c],text);
                    }
                    if (table.RowTags!=null && table.RowTags.Count>row && table.RowTags[row]!=null)
                    { text.Append(' ');LinearFormula(table.RowTags[row],text); }
                }
                text.Append(']');
            }
        }

        private static bool VisibleMath(Visual node)
        {
            // If a linear representation would change the meaning, leave the
            // original PDF glyphs selectable rather than substituting text.
            if (node is MathAccent || node is MathArrow || node is MathRule ||
                node is MathFraction && !((MathFraction)node).HasBar) return false;
            var enclosure=node as MathEnclosure;
            if (enclosure!=null && enclosure.Kind!="boxed" && enclosure.Kind!="colorbox" && enclosure.Kind!="fbox") return false;
            var glyph=node as MathGlyph;
            if (glyph!=null && (glyph.Ink==null || glyph.Ink.Opacity==0 ||
                glyph.Ink is SolidColorBrush && ((SolidColorBrush)glyph.Ink).Color.A==0)) return false;
            if (VisualTreeHelper.GetOpacity(node)!=1 || VisualTreeHelper.GetOpacityMask(node)!=null ||
                InvisibleClip(VisualTreeHelper.GetClip(node))) return false;
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(node);i++)
                if (!VisibleMath((Visual)VisualTreeHelper.GetChild(node,i))) return false;
            return true;
        }

        private void Walk(Visual v)
        {
            if (progress!=null) progress.Check();
            var clip=VisualTreeHelper.GetClip(v);
            if (VisualTreeHelper.GetOpacity(v)==0 || InvisibleClip(clip)) return;
            if (VisualTreeHelper.GetOpacity(v)!=1 || VisualTreeHelper.GetOpacityMask(v)!=null) throw new NotSupportedException();
            Push(VisualTreeHelper.GetOffset(v),VisualTreeHelper.GetTransform(v),VisualTreeHelper.GetClip(v));
            string formula=FormulaText(v);
            if (formula!=null) page.Append("/Span << /ActualText <FEFF").Append(Hex(formula)).Append("> >> BDC\n");
            Draw(VisualTreeHelper.GetDrawing(v));
            for (int i=0;i<VisualTreeHelper.GetChildrenCount(v);i++) Walk((Visual)VisualTreeHelper.GetChild(v,i));
            if (formula!=null) page.Append("EMC\n");
            page.Append("Q\n");
        }
        private void Draw(Drawing d)
        {
            if (d==null)return;
            var group=d as DrawingGroup;
            if (group!=null)
            {
                if (group.Opacity==0 || InvisibleClip(group.ClipGeometry)) return;
                if (group.Opacity!=1 || group.OpacityMask!=null) throw new NotSupportedException();
                Push(new Vector(),group.Transform,group.ClipGeometry);
                foreach(var child in group.Children)Draw(child);
                page.Append("Q\n");return;
            }
            var glyph=d as GlyphRunDrawing;
            if (glyph!=null) {if(Ink(glyph.ForegroundBrush))Glyphs(glyph.GlyphRun);return;}
            var shape=d as GeometryDrawing;
            if(shape!=null)
            {
                if(Ink(shape.Brush)) Shape(shape.Geometry);
                if(shape.Pen!=null && Ink(shape.Pen.Brush)) Shape(shape.Geometry.GetWidenedPathGeometry(shape.Pen));
                return;
            }
            var image=d as ImageDrawing;
            if (image!=null)
            {
                var diagram=image.ImageSource as DrawingImage;
                if (diagram!=null && !diagram.Drawing.Bounds.IsEmpty && diagram.Drawing.Bounds.Width>0 && diagram.Drawing.Bounds.Height>0)
                {
                    var box=diagram.Drawing.Bounds;
                    var transform=new Matrix();
                    transform.Translate(-box.Left,-box.Top);
                    transform.Scale(image.Rect.Width/box.Width,image.Rect.Height/box.Height);
                    transform.Translate(image.Rect.Left,image.Rect.Top);
                    Push(new Vector(),new MatrixTransform(transform),null);
                    Draw(diagram.Drawing);
                    page.Append("Q\n");
                }
                else Picture(image.ImageSource as BitmapSource,image.Rect);
                return;
            }
            throw new NotSupportedException();
        }
    }
}
