using System.Text.Json;
using System.Text.RegularExpressions;

namespace Cog;
public static class Extensions
{
    public static string[] LocalSkills(Settings s)
    {
        var roots=new[]{Path.Combine(s.CodexHome,"skills"),Path.Combine(s.CodexHome,"skills",".system"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".agents","skills"),
            Path.Combine(s.WorkingDirectory,".agents","skills")};
        var results=new HashSet<string>();
        foreach(var root in roots.Where(Directory.Exists))
        {
            foreach(var dir in Directory.EnumerateDirectories(root).Take(256))
            {
                string name=Path.GetFileName(dir);
                if(LaunchPlan.Identifier(name) && File.Exists(Path.Combine(dir,"SKILL.md")))results.Add(name);
            }
        }
        return results.Order().ToArray();
    }
    public static string[] Parse(string category,string text)
    {
        var names=new List<string>();
        if(category=="features")
        {
            foreach(var line in text.Split('\n').Take(512))
            {
                var m=Regex.Match(line.Trim(),@"^([a-z0-9_]{1,96})\s+(under development|experimental|stable|deprecated|removed)\s+(true|false)$");
                if(m.Success)names.Add($"{m.Groups[1].Value}   •   {m.Groups[2].Value}   •   {m.Groups[3].Value}");
            }
            return names.ToArray();
        }
        if(category is not ("mcp" or "plugin"))throw new ArgumentException();
        using var data=JsonDocument.Parse(text);
        void Visit(JsonElement row,int level)
        {
            if(level>4 || names.Count>512)return;
            if(row.ValueKind==JsonValueKind.Array){foreach(var item in row.EnumerateArray()) Visit(item,level+1);return;}
            if(row.ValueKind!=JsonValueKind.Object)return;
            foreach(string key in new[]{"plugins","marketplaces","data","items"})
                if(row.TryGetProperty(key,out var items) && items.ValueKind==JsonValueKind.Array){Visit(items,level+1);return;}
            if(row.TryGetProperty("name",out var field) && field.ValueKind==JsonValueKind.String &&
                field.GetString() is {} name && LaunchPlan.Identifier(name))
            {
                string suffix=row.TryGetProperty("enabled",out var state)?state.ValueKind switch
                    {JsonValueKind.True=>"   •   enabled",JsonValueKind.False=>"   •   disabled",_=>""}:"";
                names.Add(name+suffix);
            }
        }
        Visit(data.RootElement,0);
        return names.Distinct().Order().ToArray();
    }
}
