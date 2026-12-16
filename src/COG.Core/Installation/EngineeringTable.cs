using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;

public sealed record EngineeringTable(string Title,string[] Columns,string[][] Rows,Dictionary<string,string> Summary)
{
    public Guid Id {get;init;}=Guid.NewGuid();
    public DateTimeOffset Generated {get;init;}=DateTimeOffset.UtcNow;
    public static string Version(string? value)=>value!=null && Regex.IsMatch(value,@"\A(?:v?\d+)(?:\.\d+){1,5}(?:[-+][\w.-]{1,28})?\z")?value:"";
    public static string Bytes(long bytes)=>bytes>=1L<<30?$"{bytes/1073741824d:N2} GiB":bytes>=1L<<20?
        $"{bytes/1048576d:N1} MiB":bytes>=1024?$"{bytes/1024d:N1} KiB":$"{bytes:N0} B";
    public static EngineeringTable Installation(IEnumerable<InstallHistory> history,IEnumerable<ToolStatus> tools)
    {
        string[] columns=["Operation","Time (UTC)","Component","Action","Previous","Requested","Installed","Source","Evidence","Seconds","Exit","Status","Recovery"];
        var rows=history.Select(h=>new[]{h.Operation.ToString("N"),h.Started.ToUniversalTime().ToString("O"),h.Id.Label(),
            h.Action.ToString(),Version(h.Previous),Version(h.Requested),Version(h.Installed),
            PublicSource(h.Source),
            Safe(h.Proof),h.Seconds.ToString(CultureInfo.InvariantCulture),h.ExitCode?.ToString()??"",h.Status.ToString(),Safe(h.Recovery)}).ToArray();
        return new("COG installation history",columns,rows,tools.ToDictionary(t=>t.Id.Label(),
            t=>string.Join(" • ",new[]{t.Status.ToString(),Version(t.Version),t.Owner.Label()}.Where(s=>s!=""))));
    }
    // Receipts restored from older profiles can contain an installation path
    // or an arbitrary description. Export only known provider names.
    static string PublicSource(string source)=>source switch
    {
        "npm registry" or "WinGet" or "OpenAI releases" or "Node.js Windows ZIP" or "GitHub releases" or
        "Flutter SDK" or "Gradle distributions" or "Python Software Foundation" or "Go releases" or
        "SQLite" or "Microsoft .NET" or "Microsoft Visual Studio Installer" or "Google Android CLI" or
        "Google Dart archive" or "Rust project • signed stable channel"=>source,
        "" or "Local"=>"Local",
        _=>"Withheld"
    };
    public static string Safe(string value)
    {
        if(value.Length>640 || Regex.IsMatch(value,@"(?i)sk-[\w-]{12,}|gh[pousr]_|github_pat_|eyJ[\w-]*\.|[a-z]:[\\/]|\\\\|@|https?://|password|token[ =:]|api.?key|-----BEGIN"))
            return "Withheld";
        return value;
    }
    public string Render(string extension)
    {
        static string Csv(string s)
        {
            if(s.TrimStart().FirstOrDefault() is '=' or '-' or '+' or '@' || s.StartsWith('\t'))s="'"+s;
            return "\""+s.Replace("\"","\"\"")+"\"";
        }
        static string Md(string s)=>WebUtility.HtmlEncode(s).Replace("|",@"\|").Replace("\n"," ").Replace("\r","");
        var text=new StringBuilder();
        var summary=new Dictionary<string,string> {["Report"]=Id.ToString(),["Generated (UTC)"]=Generated.ToString("O")};
        foreach(var item in Summary)summary[item.Key]=item.Value;
        switch(extension.ToLowerInvariant())
        {
            case ".json":return JsonSerializer.Serialize(new{Title,Id,Generated,Summary,Columns,Rows},new JsonSerializerOptions{WriteIndented=true});
            case ".csv":
                text.AppendLine(string.Join(',',new[]{"Report","Generated (UTC)"}.Concat(Columns).Select(Csv)));
                foreach(var row in Rows)text.AppendLine(string.Join(',',new[]{Id.ToString(),Generated.ToString("O")}.Concat(row).Select(Csv)));
                break;
            case ".md":
                text.AppendLine("# "+Md(Title)).AppendLine();
                foreach(var item in summary)text.AppendLine($"- **{Md(item.Key)}**  {Md(item.Value)}");
                text.AppendLine().AppendLine("| "+string.Join(" | ",Columns.Select(Md))+" |")
                    .AppendLine("| "+string.Join(" | ",Columns.Select(_=>"---"))+" |");
                foreach(var row in Rows)text.AppendLine("| "+string.Join(" | ",row.Select(Md))+" |");
                break;
            case ".txt":
                text.AppendLine(Title);
                foreach(var item in summary)text.AppendLine(item.Key+"    "+item.Value);
                foreach(var row in Rows)
                {
                    text.AppendLine();
                    for(int i=0;i<Columns.Length;i++)text.AppendLine(Columns[i].PadRight(24)+row[i]);
                }
                break;
            case ".html":
                text.Append("<!doctype html><html lang=\"en\"><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width\"><title>")
                    .Append(WebUtility.HtmlEncode(Title)).Append("</title><style>body{font:15px Segoe UI,sans-serif;color:#142942;margin:3vw}h1{color:#095859}dl{display:grid;grid-template-columns:max-content auto;gap:.45em}dt{font-weight:bold}table{border-collapse:collapse;font-size:13px;width:100%}td,th{padding:.75em;text-align:left;overflow-wrap:anywhere;vertical-align:top}th{background:#12304a;color:white}tr:nth-child(even){background:#edf5f6}@media print{body{font-size:9pt}table{font-size:7pt}tr{break-inside:avoid}}</style><h1>")
                    .Append(WebUtility.HtmlEncode(Title)).Append("</h1><dl>");
                foreach(var item in summary)text.Append("<dt>").Append(WebUtility.HtmlEncode(item.Key)).Append("</dt><dd>").Append(WebUtility.HtmlEncode(item.Value)).Append("</dd>");
                text.Append("</dl><table><thead><tr>");
                foreach(var col in Columns)text.Append("<th>").Append(WebUtility.HtmlEncode(col)).Append("</th>");
                text.Append("</tr></thead><tbody>");
                foreach(var row in Rows)
                {
                    text.Append("<tr>");
                    foreach(var cell in row)text.Append("<td>").Append(WebUtility.HtmlEncode(cell)).Append("</td>");
                    text.Append("</tr>");
                }
                text.Append("</tbody></table></html>");break;
            default:throw new InvalidOperationException("Choose a supported report format.");
        }
        return text.ToString();
    }
}
