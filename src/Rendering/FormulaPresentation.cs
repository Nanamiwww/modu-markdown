using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace CodexMarkdownReader.Rendering
{
    // One editable equation on one blank slide. The alternate representation is
    // the same transparent rendering offered by Save PNG, never the user's TeX.
    internal static class FormulaPresentation
    {
        private const string Drawing = "http://schemas.openxmlformats.org/drawingml/2006/main";
        private const string Presentation = "http://schemas.openxmlformats.org/presentationml/2006/main";
        private const string OfficeRelationships = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        private const string Namespaces = " xmlns:p='" + Presentation + "' xmlns:a='" + Drawing + "' xmlns:r='" + OfficeRelationships + "'";
        private const string Group = "<p:nvGrpSpPr><p:cNvPr id='1' name=''/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr>" +
            "<p:grpSpPr><a:xfrm><a:off x='0' y='0'/><a:ext cx='0' cy='0'/><a:chOff x='0' y='0'/><a:chExt cx='0' cy='0'/></a:xfrm></p:grpSpPr>";
        private const string PresentationType = "application/vnd.openxmlformats-officedocument.presentationml.";
        private const string Types =
            "<Types xmlns='http://schemas.openxmlformats.org/package/2006/content-types'>" +
            "<Default Extension='rels' ContentType='application/vnd.openxmlformats-package.relationships+xml'/>" +
            "<Default Extension='png' ContentType='image/png'/>" +
            "<Override PartName='/ppt/presentation.xml' ContentType='" + PresentationType + "presentation.main+xml'/>" +
            "<Override PartName='/ppt/slideMasters/slideMaster1.xml' ContentType='" + PresentationType + "slideMaster+xml'/>" +
            "<Override PartName='/ppt/slideLayouts/slideLayout1.xml' ContentType='" + PresentationType + "slideLayout+xml'/>" +
            "<Override PartName='/ppt/slides/slide1.xml' ContentType='" + PresentationType + "slide+xml'/>" +
            "<Override PartName='/ppt/theme/theme1.xml' ContentType='application/vnd.openxmlformats-officedocument.theme+xml'/></Types>";
        private const string Main = "<p:presentation" + Namespaces + ">" +
            "<p:sldMasterIdLst><p:sldMasterId id='2147483648' r:id='rId1'/></p:sldMasterIdLst>" +
            "<p:sldIdLst><p:sldId id='256' r:id='rId2'/></p:sldIdLst>" +
            "<p:sldSz cx='12192000' cy='6858000'/><p:notesSz cx='6858000' cy='9144000'/></p:presentation>";
        private const string Master = "<p:sldMaster" + Namespaces + "><p:cSld>" +
            "<p:bg><p:bgPr><a:solidFill><a:srgbClr val='FFFFFF'/></a:solidFill><a:effectLst/></p:bgPr></p:bg>" +
            "<p:spTree>" + Group + "</p:spTree></p:cSld>" +
            "<p:clrMap bg1='lt1' tx1='dk1' bg2='lt2' tx2='dk2' accent1='accent1' accent2='accent2' accent3='accent3' " +
            "accent4='accent4' accent5='accent5' accent6='accent6' hlink='hlink' folHlink='folHlink'/>" +
            "<p:sldLayoutIdLst><p:sldLayoutId id='2147483649' r:id='rId1'/></p:sldLayoutIdLst></p:sldMaster>";
        private const string Layout = "<p:sldLayout" + Namespaces + " type='blank' preserve='1'>" +
            "<p:cSld name='Blank'><p:spTree>" + Group + "</p:spTree></p:cSld>" +
            "<p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sldLayout>";

        private static string Theme()
        {
            var theme = new StringBuilder("<a:theme xmlns:a='" + Drawing + "' name='Ink'><a:themeElements><a:clrScheme name='Ink'>");
            string[] keys = { "dk1", "lt1", "dk2", "lt2", "accent1", "accent2", "accent3", "accent4", "accent5", "accent6", "hlink", "folHlink" };
            string[] colors = { "1F2328", "FFFFFF", "283258", "EEF0F6", "354685", "C06A39", "526D9C", "76629A", "A15364", "786143", "30448B", "70518B" };
            for (int i = 0; i < keys.Length; i++)
                theme.Append("<a:" + keys[i] + "><a:srgbClr val='" + colors[i] + "'/></a:" + keys[i] + ">");
            theme.Append("</a:clrScheme><a:fontScheme name='Math'>");
            foreach (string name in new[] { "majorFont", "minorFont" })
                theme.Append("<a:" + name + "><a:latin typeface='Cambria Math'/><a:ea typeface='Microsoft YaHei'/><a:cs typeface=''/></a:" + name + ">");
            const string fill = "<a:solidFill><a:schemeClr val='phClr'/></a:solidFill>";
            const string line = "<a:ln w='12700'>" + fill + "</a:ln>";
            const string effect = "<a:effectStyle><a:effectLst/></a:effectStyle>";
            return theme.Append("</a:fontScheme><a:fmtScheme name='Ink'><a:fillStyleLst>" + fill + fill + fill + "</a:fillStyleLst>" +
                "<a:lnStyleLst>" + line + line + line + "</a:lnStyleLst>" +
                "<a:effectStyleLst>" + effect + effect + effect + "</a:effectStyleLst>" +
                "<a:bgFillStyleLst>" + fill + fill + fill + "</a:bgFillStyleLst></a:fmtScheme></a:themeElements></a:theme>").ToString();
        }

        private static string Relationships(params string[] pairs)
        {
            var xml = new StringBuilder("<Relationships xmlns='http://schemas.openxmlformats.org/package/2006/relationships'>");
            for (int i = 0; i < pairs.Length; i += 2)
                xml.Append("<Relationship Id='rId" + (1 + i / 2).ToString(CultureInfo.InvariantCulture) +
                    "' Type='" + OfficeRelationships + "/" + pairs[i] + "' Target='" + pairs[i + 1] + "'/>");
            return xml.Append("</Relationships>").ToString();
        }

        private static string Transform(int width, int height)
        {
            // 16:9, 960 x 540 points. All positions are integral EMUs.
            return String.Format(CultureInfo.InvariantCulture,
                "<a:xfrm><a:off x='{0}' y='{1}'/><a:ext cx='{2}' cy='{3}'/></a:xfrm>",
                (12192000 - width) / 2, (6858000 - height) / 2, width, height);
        }

        private static string Slide(string equation, double width, double height)
        {
            double scale = Math.Min(2, Math.Min(840 / width, 440 / height));
            int size = (int)Math.Floor(Math.Min(32, scale * 16));
            if (size < 6) throw new NotSupportedException("公式过大，单页幻灯片无法清晰显示。请拆分公式或使用 SVG。");
            string font = (size * 100).ToString(CultureInfo.InvariantCulture);
            // The choice and fallback are complete shapes. An application that
            // understands a14:m must display only the editable shape, never both.
            return "<p:sld" + Namespaces + " xmlns:mc='http://schemas.openxmlformats.org/markup-compatibility/2006'" +
                " xmlns:a14='http://schemas.microsoft.com/office/drawing/2010/main'>" +
                "<p:cSld><p:spTree>" + Group + "<mc:AlternateContent><mc:Choice Requires='a14'>" +
                "<p:sp><p:nvSpPr><p:cNvPr id='2' name='Equation'/><p:cNvSpPr txBox='1'/><p:nvPr/></p:nvSpPr>" +
                "<p:spPr>" + Transform(11176000, 6096000) + "<a:prstGeom prst='rect'><a:avLst/></a:prstGeom><a:noFill/></p:spPr>" +
                "<p:txBody><a:bodyPr anchor='ctr' wrap='none' lIns='0' rIns='0' tIns='0' bIns='0'><a:normAutofit/></a:bodyPr>" +
                "<a:lstStyle/><a:p><a:pPr algn='ctr'><a:defRPr sz='" + font + "'><a:solidFill><a:srgbClr val='1F2328'/></a:solidFill>" +
                "<a:latin typeface='Cambria Math'/></a:defRPr></a:pPr><a14:m>" + equation + "</a14:m>" +
                "<a:endParaRPr sz='" + font + "'/></a:p></p:txBody></p:sp></mc:Choice>" +
                "<mc:Fallback><p:pic><p:nvPicPr><p:cNvPr id='2' name='Equation'/><p:cNvPicPr><a:picLocks noChangeAspect='1'/>" +
                "</p:cNvPicPr><p:nvPr/></p:nvPicPr><p:blipFill><a:blip r:embed='rId2'/><a:stretch><a:fillRect/></a:stretch></p:blipFill>" +
                "<p:spPr>" + Transform((int)Math.Ceiling(width * scale * 12700), (int)Math.Ceiling(height * scale * 12700)) +
                "<a:prstGeom prst='rect'><a:avLst/></a:prstGeom></p:spPr></p:pic></mc:Fallback></mc:AlternateContent>" +
                "</p:spTree></p:cSld><p:clrMapOvr><a:masterClrMapping/></p:clrMapOvr></p:sld>";
        }

        internal static byte[] Create(FormulaInfo info, FormulaExport export)
        {
            string equation = MathOffice.OfficeMath(info);
            var bounds = export.Artwork().Bounds;
            string slide = Slide(equation, bounds.Width, bounds.Height);
            byte[] png = export.Png();
            using (var target = new MemoryStream())
            {
                using (var zip = new ZipArchive(target, ZipArchiveMode.Create, true))
                {
                    MathOffice.AddPart(zip, "[Content_Types].xml", Types);
                    MathOffice.AddPart(zip, "_rels/.rels", Relationships("officeDocument", "ppt/presentation.xml"));
                    MathOffice.AddPart(zip, "ppt/presentation.xml", Main);
                    MathOffice.AddPart(zip, "ppt/_rels/presentation.xml.rels",
                        Relationships("slideMaster", "slideMasters/slideMaster1.xml", "slide", "slides/slide1.xml"));
                    MathOffice.AddPart(zip, "ppt/slideMasters/slideMaster1.xml", Master);
                    MathOffice.AddPart(zip, "ppt/slideMasters/_rels/slideMaster1.xml.rels",
                        Relationships("slideLayout", "../slideLayouts/slideLayout1.xml", "theme", "../theme/theme1.xml"));
                    MathOffice.AddPart(zip, "ppt/slideLayouts/slideLayout1.xml", Layout);
                    MathOffice.AddPart(zip, "ppt/slideLayouts/_rels/slideLayout1.xml.rels", Relationships("slideMaster", "../slideMasters/slideMaster1.xml"));
                    MathOffice.AddPart(zip, "ppt/theme/theme1.xml", Theme());
                    MathOffice.AddPart(zip, "ppt/slides/slide1.xml", slide);
                    MathOffice.AddPart(zip, "ppt/slides/_rels/slide1.xml.rels",
                        Relationships("slideLayout", "../slideLayouts/slideLayout1.xml", "image", "../media/equation.png"));
                    using (var image = zip.CreateEntry("ppt/media/equation.png", CompressionLevel.NoCompression).Open())
                        image.Write(png, 0, png.Length);
                }
                return target.ToArray();
            }
        }
    }
}
