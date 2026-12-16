using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace Cog;

public static partial class ReportPages
{
    static string N(double value)=>value.ToString("0.###",Culture);
    static string ColorCommand(string hex)=>string.Join(" ",new[]{0,2,4}.Select(i=>N(Convert.ToInt32(hex.Substring(i,2),16)/255d)))+" rg\n";
    static string Literal(string text)=>text.Replace(@"\",@"\\").Replace("(",@"\(").Replace(")",@"\)");
    static void Label(StringBuilder page,Mark mark)
    {
        string text=mark.Text!;
        double size=mark.Height;
        var measured=Measure(text,size,mark.Bold);
        string start="BT /"+(mark.Bold?"B":"R")+" "+N(size)+" Tf "+N(mark.X)+" "+N(Height-mark.Y-measured.Baseline)+" Td ";
        if(text.All(c=>c is >= ' ' and <= '~' or '•'))
        {
            page.Append(start).Append('(').Append(Literal(text).Replace("•",@"\225")).Append(") Tj ET\n");return;
        }
        // Keep Unicode fallback shaping from WPF, including fonts that may not be
        // embeddable. Add a UTF-16 replacement string for assistive readers and search.
        page.Append("/Span << /ActualText <FEFF").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)))
            .Append("> >> BDC\nq ").Append(start).Append("3 Tr (").Append(new string(' ',Math.Max(1,(int)(measured.Width/(.278*size)))))
            .Append(") Tj ET Q\n");
        var shape=measured.BuildGeometry(new Point(mark.X,mark.Y)).GetFlattenedPathGeometry(.12,ToleranceType.Absolute);
        void PointCommand(Point p,string op)
        {
            var a=shape.Transform?.Transform(p)??p;
            page.Append(N(a.X)).Append(' ').Append(N(Height-a.Y)).Append(' ').Append(op).Append('\n');
        }
        foreach(var figure in shape.Figures)
        {
            PointCommand(figure.StartPoint,"m");
            foreach(var segment in figure.Segments)
                if(segment is PolyLineSegment poly)
                {
                    foreach(var pt in poly.Points)PointCommand(pt,"l");
                }
                else if(segment is LineSegment line)PointCommand(line.Point,"l");
            if(figure.IsClosed)page.Append("h\n");
        }
        page.Append(shape.FillRule==FillRule.EvenOdd?"f*\n":"f\n").Append("EMC\n");
    }
    // A compact PDF with vector text and a Unicode geometry fallback. There is no
    // Info dictionary, path, host ID, link, JavaScript, form or attached local file.
    public static void Pdf(EngineeringTable report,string file,CancellationToken cancel)
    {
        var pages=Layout(report,cancel);
        string path=Path.GetFullPath(file);
        string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                List<long> offsets=[0];
                void Write(string s)=>output.Write(Encoding.ASCII.GetBytes(s));
                void BeginObject(){offsets.Add(output.Position);Write((offsets.Count-1).ToString(Culture)+" 0 obj\n");}
                void Object(string body){BeginObject();Write(body+"\nendobj\n");}
                Write("%PDF-1.6\n%");
                output.Write(new byte[]{226,227,207,211,10});
                Object("<< /Type /Catalog /Pages 2 0 R /Lang (en-US) >>");
                Object("<< /Type /Pages /Count "+pages.Count+" /Kids ["+
                    string.Join(" ",Enumerable.Range(0,pages.Count).Select(i=>(5+i*2)+" 0 R"))+"] >>");
                Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
                Object("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
                foreach(var sheet in pages)
                {
                    cancel.ThrowIfCancellationRequested();
                    Object("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /R 3 0 R /B 4 0 R >> >> "+
                        "/Contents "+(offsets.Count+1)+" 0 R >>");
                    var content=new StringBuilder();
                    foreach(var op in sheet)
                    {
                        content.Append(ColorCommand(op.Color));
                        if(op.Text==null)content.Append(N(op.X)).Append(' ').Append(N(Height-op.Y-op.Height)).Append(' ')
                            .Append(N(op.Width)).Append(' ').Append(N(op.Height)).Append(" re f\n");
                        else Label(content,op);
                    }
                    using var data=new MemoryStream();
                    using(var z=new ZLibStream(data,CompressionLevel.Optimal,true))
                        z.Write(Encoding.ASCII.GetBytes(content.ToString()));
                    BeginObject();Write("<< /Length "+data.Length+" /Filter /FlateDecode >>\nstream\n");
                    data.Position=0;data.CopyTo(output);Write("\nendstream\nendobj\n");
                }
                long xref=output.Position;
                Write("xref\n0 "+offsets.Count+"\n0000000000 65535 f \n");
                foreach(long offset in offsets.Skip(1))Write(offset.ToString("D10",Culture)+" 00000 n \n");
                Write("trailer\n<< /Size "+offsets.Count+" /Root 1 0 R >>\nstartxref\n"+xref+"\n%%EOF\n");
                output.Flush(true);
            }
            cancel.ThrowIfCancellationRequested();
            File.Move(temp,path,true);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
