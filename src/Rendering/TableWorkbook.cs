using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml;
using CodexMarkdownReader.Core;

namespace CodexMarkdownReader.Rendering
{
    // Stream the visible rows to a same-directory staging file. Neither format
    // needs a second in-memory copy of a large table or an installed Office suite.
    internal static class TableWorkbook
    {
        private const string Sheet="http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        private const string Rel="http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string PackageRel="http://schemas.openxmlformats.org/package/2006/relationships";
        private const string Mime="application/vnd.openxmlformats-officedocument.spreadsheetml.";
        private static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;

        internal static void Save(string path,TableData table,IList<string[]> rows,ExportProgress progress,bool csv=false)
        {
            progress.Check();
            if (progress.Target==null) progress.Target=new ExportTarget(path,progress);
            if (!csv && (table.Header.Length<1 || table.Header.Length>16384 || rows.Count>1048575))
                throw new IOException("Excel 每张表最多 16,384 列、1,048,575 行数据及一行表头。请缩小筛选范围或导出 CSV。");
            string temp=TextFileCodec.TemporaryBeside(path);
            bool created=false;
            try
            {
                using (var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None,65536))
                {
                    created=true;
                    if (csv)
                    {
                        using (var writer=new StreamWriter(file,new UTF8Encoding(true),65536,true))
                            table.WriteDelimited(writer,rows,',',progress);
                    }
                    else
                    {
                        using (var zip=new ZipArchive(file,ZipArchiveMode.Create,true))
                        {
                            Metadata(zip);
                            using (var stream=zip.CreateEntry("xl/worksheets/sheet1.xml",CompressionLevel.Fastest).Open())
                            using (var xml=XmlWriter.Create(stream,new XmlWriterSettings {Encoding=new UTF8Encoding(false)}))
                                Worksheet(xml,table,rows,progress);
                        }
                    }
                    file.Flush(true);
                }
                progress.Report(.99,"正在完成表格导出");
                progress.Publish(temp,path);
            }
            finally { try { if (created && File.Exists(temp)) File.Delete(temp); } catch { } }
        }

        private static void Part(ZipArchive zip,string name,string xml)
        {
            using (var output=new StreamWriter(zip.CreateEntry(name).Open(),new UTF8Encoding(false))) output.Write(xml);
        }

        private static void Metadata(ZipArchive zip)
        {
            Part(zip,"[Content_Types].xml",
                "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>"+
                "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>"+
                "<Default Extension='xml' ContentType='application/xml'/>"+
                "<Override PartName='/xl/workbook.xml' ContentType='"+Mime+"sheet.main+xml'/>"+
                "<Override PartName='/xl/worksheets/sheet1.xml' ContentType='"+Mime+"worksheet+xml'/>"+
                "<Override PartName='/xl/styles.xml' ContentType='"+Mime+"styles+xml'/></Types>");
            Part(zip,"_rels/.rels","<Relationships xmlns='"+PackageRel+"'>"+
                "<Relationship Id='rId1' Type='"+Rel+"/officeDocument' Target='xl/workbook.xml'/></Relationships>");
            Part(zip,"xl/_rels/workbook.xml.rels","<Relationships xmlns='"+PackageRel+"'>"+
                "<Relationship Id='rId1' Type='"+Rel+"/worksheet' Target='worksheets/sheet1.xml'/>"+
                "<Relationship Id='rId2' Type='"+Rel+"/styles' Target='styles.xml'/></Relationships>");
            Part(zip,"xl/workbook.xml","<workbook xmlns='"+Sheet+"' xmlns:r='"+Rel+"'>"+
                "<bookViews><workbookView/></bookViews><sheets><sheet name='数据' sheetId='1' r:id='rId1'/></sheets></workbook>");
            // Styles 0, 1, 2 are general, header and literal text. 3..17 retain
            // fixed-point precision, 18..32 retain scientific display precision.
            var formats=new StringBuilder();
            var cells=new StringBuilder();
            for (int i=0;i<30;i++)
            {
                var id=(164+i).ToString(Invariant);
                int decimals=i<15?i+1:i-15;
                string format="0"+(decimals==0?"":"."+new string('0',decimals))+(i<15?"":"E+00");
                formats.Append("<numFmt numFmtId='"+id+"' formatCode='"+format+"'/>");
                cells.Append("<xf numFmtId='"+id+"' fontId='0' fillId='0' borderId='0' xfId='0' applyNumberFormat='1'/>");
            }
            Part(zip,"xl/styles.xml","<styleSheet xmlns='"+Sheet+"'><numFmts count='30'>"+formats+"</numFmts>"+
                "<fonts count='2'><font><sz val='11'/><name val='Calibri'/></font>"+
                "<font><b/><sz val='11'/><color rgb='FFFFFFFF'/><name val='Calibri'/></font></fonts>"+
                "<fills count='3'><fill><patternFill patternType='none'/></fill><fill><patternFill patternType='gray125'/></fill>"+
                "<fill><patternFill patternType='solid'><fgColor rgb='FF344371'/><bgColor indexed='64'/></patternFill></fill></fills>"+
                "<borders count='1'><border><left/><right/><top/><bottom/><diagonal/></border></borders>"+
                "<cellStyleXfs count='1'><xf numFmtId='0' fontId='0' fillId='0' borderId='0'/></cellStyleXfs>"+
                "<cellXfs count='33'><xf numFmtId='0' fontId='0' fillId='0' borderId='0' xfId='0'/>"+
                "<xf numFmtId='49' fontId='1' fillId='2' borderId='0' xfId='0' applyFont='1' applyFill='1' applyNumberFormat='1'/>"+
                "<xf numFmtId='49' fontId='0' fillId='0' borderId='0' xfId='0' applyNumberFormat='1'/>"+cells+"</cellXfs>"+
                "<cellStyles count='1'><cellStyle name='Normal' xfId='0' builtinId='0'/></cellStyles></styleSheet>");
        }

        internal static string ColumnName(int index)
        {
            string name="";
            for (int i=index;i>=0;i=i/26-1) name=(char)('A'+i%26)+name;
            return name;
        }

        private static void Worksheet(XmlWriter xml,TableData table,IList<string[]> rows,ExportProgress progress)
        {
            int width=table.Header.Length;
            var names=new string[width];
            string range="A1:"+ColumnName(width-1)+(rows.Count+1).ToString(Invariant);
            xml.WriteStartElement("worksheet",Sheet);
            xml.WriteRaw("<dimension ref='"+range+"'/><sheetViews><sheetView workbookViewId='0'>"+
                "<pane ySplit='1' topLeftCell='A2' activePane='bottomLeft' state='frozen'/>"+
                "<selection pane='bottomLeft' activeCell='A2' sqref='A2'/></sheetView></sheetViews>"+
                "<sheetFormatPr defaultRowHeight='16'/><cols>");
            for (int i=0;i<width;i++)
            {
                names[i]=ColumnName(i);
                string n=(i+1).ToString(Invariant);
                xml.WriteRaw("<col min='"+n+"' max='"+n+"' width='"+table.ColumnWidth(i).ToString(Invariant)+"' customWidth='1'/>");
            }
            xml.WriteRaw("</cols>");
            xml.WriteStartElement("sheetData",Sheet);
            for (int r=0;r<=rows.Count;r++)
            {
                if ((r&31)==0 || width>=256) progress.Report(.98*r/(rows.Count+1),"正在写入 Excel 工作表");
                string rowId=(r+1).ToString(Invariant);
                var row=r==0?table.Header:rows[r-1];
                xml.WriteStartElement("row",Sheet);
                xml.WriteAttributeString("r",rowId);
                if (r==0) { xml.WriteAttributeString("ht","23");xml.WriteAttributeString("customHeight","1"); }
                for (int c=0;c<width;c++)
                {
                    if ((c&255)==0) progress.Check();
                    string value=row[c]??"";
                    if (value.Length==0 && r!=0) continue;
                    string address=names[c]+rowId;
                    if (value.Length>32767)
                        throw new IOException("单元格 "+address+" 超过 Excel 的 32,767 字符限制。请改用 CSV 以保留全文。");
                    xml.WriteStartElement("c",Sheet);
                    xml.WriteAttributeString("r",address);
                    int style;
                    double number;
                    if (r>0 && Numeric(value,out number,out style))
                    {
                        if (style!=0) xml.WriteAttributeString("s",style.ToString(Invariant));
                        xml.WriteAttributeString("t","n");
                        xml.WriteElementString("v",Sheet,number.ToString("G15",Invariant));
                    }
                    else
                    {
                        xml.WriteAttributeString("s",r==0?"1":"2");
                        xml.WriteAttributeString("t","inlineStr");
                        xml.WriteStartElement("is",Sheet);
                        xml.WriteStartElement("t",Sheet);
                        xml.WriteAttributeString("xml","space",null,"preserve");
                        xml.WriteString(Literal(value));
                        xml.WriteEndElement();
                        xml.WriteEndElement();
                    }
                    xml.WriteEndElement();
                }
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
            xml.WriteRaw("<autoFilter ref='"+range+"'/>");
            xml.WriteEndElement();
        }

        private static bool Digit(char c) { return c>='0' && c<='9'; }

        // Accept only an unambiguous decimal token. Dates, identifiers, 16+ digit
        // values and expressions (even if preceded by spaces) remain literal text.
        internal static bool Numeric(string text,out double value,out int style)
        {
            value=0;style=0;
            int length=text.Length;
            if (length==0 || length>64) return false;
            int i=text[0]=='+' || text[0]=='-'?1:0;
            int start=i,significant=0;
            while (i<length && Digit(text[i]))
            {
                if (significant!=0 || text[i]!='0') significant++;
                i++;
            }
            int whole=i-start;
            if (whole>1 && text[start]=='0') return false;
            int fraction=0;
            if (i<length && text[i]=='.')
            {
                i++;
                while (i<length && Digit(text[i]))
                {
                    if (significant!=0 || text[i]!='0') significant++;
                    fraction++;i++;
                }
            }
            if (whole+fraction==0 || significant>15) return false;
            bool exponent=i<length && (text[i]=='e' || text[i]=='E');
            if (exponent)
            {
                i++;
                if (i<length && (text[i]=='+' || text[i]=='-')) i++;
                int first=i;
                while (i<length && Digit(text[i])) i++;
                if (first==i) return false;
            }
            if (i!=length || !Double.TryParse(text,NumberStyles.Float,Invariant,out value)) return false;
            if (value==0 ? significant!=0 : Math.Abs(value)<2.2250738585072014e-308 || Math.Abs(value)>9.99999999999999e307) return false;
            if (exponent) style=18+Math.Max(0,significant-1);
            else if (fraction>0 && fraction<=15) style=2+fraction;
            return true;
        }

        // Excel decodes _xHHHH_ in ST_Xstring even inside inline strings. Quote
        // literal escape prefixes and represent XML control characters explicitly.
        private static string Literal(string value)
        {
            StringBuilder escaped=null;
            int offset=0;
            for (int i=0;i<value.Length;i++)
            {
                char c=value[i];
                bool prefix=c=='_' && i+6<value.Length && (value[i+1]=='x' || value[i+1]=='X') && value[i+6]=='_' &&
                    Uri.IsHexDigit(value[i+2]) && Uri.IsHexDigit(value[i+3]) && Uri.IsHexDigit(value[i+4]) && Uri.IsHexDigit(value[i+5]);
                if (!prefix && (c>=' ' || c=='\t' || c=='\n') && c!='\ufffe' && c!='\uffff') continue;
                if (escaped==null) escaped=new StringBuilder(value.Length+8);
                escaped.Append(value,offset,i-offset).Append("_x").Append(((int)c).ToString("X4",Invariant)).Append('_');
                offset=i+1;
            }
            return escaped==null?value:escaped.Append(value,offset,value.Length-offset).ToString();
        }
    }
}
