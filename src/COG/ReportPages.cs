using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace Cog;

public static partial class ReportPages
{
    const double Width=595,Height=842,Left=34,Right=Width-Left,Bottom=786;
    const string Navy="112C49", Ink="143553", Subtle="455F76",Teal="00726B",Pale="EDF5F7",Rule="D8E6EA",White="FFFFFF";
    static readonly CultureInfo Culture=CultureInfo.InvariantCulture;
    static readonly Typeface Body=new("Arial"),Strong=new(new FontFamily("Arial"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
    sealed record Mark(double X,double Y,double Width,double Height,string Color,string? Text=null,bool Bold=false);
    sealed class Page:List<Mark>
    {
        public void Rect(double x,double y,double width,double height,string color)=>Add(new(x,y,width,height,color));
        public void Label(double x,double y,double size,string label,string color=Ink,bool bold=false)=>
            Add(new(x,y,0,size,color,label,bold));
    }
    static FormattedText Measure(string s,double size,bool bold,Brush? color=null)=>
        new(s,Culture,FlowDirection.LeftToRight,bold?Strong:Body,size,color??Brushes.Black,1);
    static string[] Lines(string value,double width,double size,bool bold=false)
    {
        if(string.IsNullOrEmpty(value))return [];
        var result=new List<string>();
        foreach(string original in value.ReplaceLineEndings("\n").Split('\n'))
        {
            string remaining=original.Trim().Replace('\t',' ');
            while(remaining.Length>0)
            {
                int n=remaining.Length;
                if(Measure(remaining,size,bold).WidthIncludingTrailingWhitespace>width-4)
                {
                    int low=1,high=n;
                    while(low<high)
                    {
                        int middle=(low+high+1)/2;
                        if(Measure(remaining[..middle],size,bold).WidthIncludingTrailingWhitespace<=width-4)low=middle;
                        else high=middle-1;
                    }
                    n=low;
                    int space=remaining.LastIndexOfAny([' ','\\','/'],n-1,n);
                    if(space>n/2)n=space+1;
                    if(n>1 && char.IsHighSurrogate(remaining[n-1]))n--;
                }
                result.Add(remaining[..n]);
                remaining=remaining[n..].TrimStart();
            }
        }
        return [..result];
    }
    static List<Page> Layout(EngineeringTable report,CancellationToken cancel)
    {
        var pages=new List<Page>();
        var page=new Page();
        double y=0;
        void Header()
        {
            page=new();pages.Add(page);
            page.Rect(0,0,Width,69,Navy);page.Rect(0,69,Width,3,"16C6BB");
            page.Label(Left,15,12,"COG    /    ENGINEERING",White,true);
            page.Label(Left,33,20,"Development capability matrix",White,true);
            page.Label(Right-93,22,9,report.Generated.UtcDateTime.ToString("yyyy-MM-dd",Culture)+"  UTC","BCE2E4",true);
            page.Label(Right-93,37,9,report.Summary["Scope"].Split(' ')[0]+" report",White);
            y=92;
        }
        void Fit(double height){if(y+height>Bottom)Header();}
        Header();
        foreach(var pair in report.Summary)
        {
            string[] lines=Lines(pair.Value,Right-160,10);
            Fit(11+lines.Length*13);
            page.Label(Left,y,10,pair.Key,Teal,true);
            foreach(string line in lines){page.Label(155,y,10,line);y+=13;}
            y+=7;
        }
        y+=7;
        string category="";
        foreach(string[] r in report.Rows)
        {
            cancel.ThrowIfCancellationRequested();
            string title=r[0]+(r[1]!=""?"   "+r[1]:"");
            string status=r[8]+"    /    "+r[7];
            string[] top=Lines(title,295,11.5,true);
            string[] statuses=Lines(status,195,9,true);
            string[] detail=Lines(string.Join("   /   ",new[]{r[3],r[4],r[5],r[6],r[10],r[9]}.Where(t=>t!="")),Right-Left-20,9);
            var technical=new List<string>();
            if(r[18]!="")technical.Add(string.Join("    ",new[]{r[18],r[19]==""?"":"Exit "+r[19],r[11]}.Where(t=>t!="")));
            if(r[12]!="")technical.Add("Available update    "+r[12]);
            if(r[17]!="[hidden]")technical.AddRange(new[]{r[16],r[17]}.Where(s=>s!="").Distinct());
            string[] lines=technical.SelectMany(t=>Lines(t,Right-Left-20,8.5)).ToArray();
            string[] help=Lines(r[13]+" "+r[14],Right-Left-20,8.7);
            double block=24+Math.Max(top.Length,statuses.Length)*14+detail.Length*12+Math.Min(5,lines.Length)*11+help.Length*11;
            bool next=y+block+(category==r[2]?0:29)>Bottom;
            if(next)Header();
            if(category!=r[2] || next)
            {
                category=r[2];page.Label(Left,y,12,category,Teal,true);y+=21;
            }
            double heading=y;
            page.Rect(Left,y,Right-Left,Math.Max(top.Length,statuses.Length)*14+9,Pale);
            int i=0;
            foreach(string line in top)page.Label(Left+8,heading+3+i++*14,11.5,line,Navy,true);
            i=0;
            foreach(string line in statuses)page.Label(Left+320,heading+5+i++*14,9,line,r[8].Contains("passed")?Teal:Subtle,true);
            y+=Math.Max(top.Length,statuses.Length)*14+13;
            foreach(var line in detail){Fit(12);page.Label(Left+8,y,9,line,Ink,true);y+=12;}
            foreach(var line in lines){Fit(11);page.Label(Left+8,y,8.5,line,Subtle);y+=11;}
            foreach(var line in help){Fit(11);page.Label(Left+8,y,8.7,line,Subtle);y+=11;}
            y+=9;
        }
        for(int p=0;p<pages.Count;p++)
        {
            page=pages[p];page.Rect(Left,799,Right-Left,.6,Rule);
            page.Label(Left,807,8,"COG    /    "+report.Id.ToString("D"),Subtle);
            page.Label(Right-66,807,8,$"Page  {p+1}  /  {pages.Count}",Teal,true);
        }
        return pages;
    }
    public static void Print(EngineeringTable report)
    {
        var dialog=new System.Windows.Controls.PrintDialog();
        if(dialog.ShowDialog()!=true)return;
        var pages=Layout(report,default);
        dialog.PrintDocument(new Pagination(pages,new Size(dialog.PrintableAreaWidth,dialog.PrintableAreaHeight)),"COG development capability matrix");
    }
    sealed class Pagination(List<Page> pages,Size size):DocumentPaginator
    {
        public override bool IsPageCountValid=>true;
        public override int PageCount=>pages.Count;
        public override Size PageSize {get;set;}=size;
        public override IDocumentPaginatorSource? Source=>null;
        public override DocumentPage GetPage(int pageNumber)
        {
            if(pageNumber<0 || pageNumber>=PageCount)return DocumentPage.Missing;
            var visual=new DrawingVisual();
            using(var g=visual.RenderOpen())
            {
                double scale=Math.Min(PageSize.Width/Width,PageSize.Height/Height);
                g.PushTransform(new ScaleTransform(scale,scale));
                foreach(var op in pages[pageNumber])
                {
                    var color=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+op.Color));
                    if(op.Text==null)g.DrawRectangle(color,null,new(op.X,op.Y,op.Width,op.Height));
                    else g.DrawText(Measure(op.Text,op.Height,op.Bold,color),new Point(op.X,op.Y));
                }
                g.Pop();
            }
            return new(visual,PageSize,new Rect(PageSize),new Rect(PageSize));
        }
    }
}
