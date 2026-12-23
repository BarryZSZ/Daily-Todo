using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using System.Collections.Generic;

public static class TaskStore
{
    static string Key(DateTime date) { return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); }
    public static string FileFor(string folder, DateTime date)
    {
        return Path.Combine(folder,Key(date)+".xml");
    }

    // Rules live with the day's tasks, so changing a rule and its first occurrence
    // is one atomic file replacement. Later days are projected only when requested.
    static readonly SortedDictionary<DateTime,XElement[]> rules = new SortedDictionary<DateTime,XElement[]>();
    static string indexedFolder;

    static void Index(string folder)
    {
        if (indexedFolder == folder) return;
        indexedFolder=null;
        rules.Clear();
        foreach (string file in Directory.EnumerateFiles(folder,"????-??-??.xml")) {
            DateTime d;
            if (!DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file),"yyyy-MM-dd",
                CultureInfo.InvariantCulture,DateTimeStyles.None,out d)) continue;
            var entries=XElement.Load(file).Elements("rule").ToArray();
            if (entries.Length>0) rules[d]=entries;
        }
        indexedFolder=folder;
    }

    static bool Matches(string pattern,DateTime date)
    {
        if (pattern=="D") return true;
        if (String.IsNullOrEmpty(pattern)) return false;
        int n=pattern.StartsWith("W:") ? ((int)date.DayOfWeek+6)%7+1 : date.Day;
        return pattern.Substring(2).Split(',').Contains(n.ToString(CultureInfo.InvariantCulture));
    }

    public static XElement Read(string folder, DateTime date)
    {
        // Old files mark the entire day as carried, without per-task links.
        // Resolve a legacy chain in memory only, oldest day first.
        var days=new Stack<XElement>();
        var cursor=date.Date;
        while (true) {
            var data=ReadDay(folder,cursor);
            days.Push(data);
            if (cursor==DateTime.MinValue || (string)data.Attribute("carriedFrom")!=Key(cursor.AddDays(-1)) ||
                !data.Elements("task").Any(t=>t.Attribute("occurrence")==null && t.Attribute("planned")==null)) break;
            cursor=cursor.AddDays(-1);
        }
        XElement previous=null;
        while (days.Count>0) {
            var data=days.Pop();
            Identify(data,cursor,previous);
            previous=data;
            if (days.Count>0) cursor=cursor.AddDays(1);
        }
        return previous;
    }

    static void Identify(XElement data,DateTime date,XElement previous)
    {
        var tasks=data.Elements("task").ToArray();
        var used=new HashSet<string>(tasks.Select(t=>(string)t.Attribute("occurrence")).Where(id=>id!=null));
        // Older versions appended carried records after preplanned ones. Match
        // one-to-one from the end, never merge unrelated tasks by title alone.
        var candidates=previous==null ? new List<XElement>() :
            previous.Elements("task").Where(t=>!(bool)t.Attribute("done") &&
                !used.Contains((string)t.Attribute("occurrence"))).Reverse().ToList();
        for (int i=tasks.Length-1;i>=0;i--) {
            var task=tasks[i];
            if (task.Attribute("occurrence")!=null) continue;
            string series=(string)task.Attribute("series");
            XElement prior=null;
            if (candidates.Count>0 && task.Attribute("planned")==null &&
                (series==null || !Matches((string)task.Attribute("repeat"),date))) {
                prior=candidates.FirstOrDefault(t=>(string)t.Attribute("series")==series &&
                    (series!=null || t.Value==task.Value));
            }
            string id;
            if (prior!=null) {
                id=(string)prior.Attribute("occurrence");
                candidates.Remove(prior);
            } else {
                id=series==null ? "legacy:"+Key(date)+":"+i : "plan:"+series+":"+Key(date);
            }
            task.SetAttributeValue("occurrence",id);
        }
    }

    static XElement ReadDay(string folder,DateTime date)
    {
        Index(folder);
        var file = FileFor(folder,date);
        var data = File.Exists(file) ? XElement.Load(file) : new XElement("tasks");
        if (data.Name != "tasks" || data.Elements().Any(x => x.Name!="rule" && x.Name!="skip" &&
            (x.Name!="task" || ((string)x.Attribute("done") != "true" && (string)x.Attribute("done") != "false"))))
            throw new InvalidDataException(Key(date)+" 清单格式错误");
        var active=new Dictionary<string,XElement>();
        foreach (var pair in rules) {
            if (pair.Key>date) break;
            foreach (var rule in pair.Value) active[(string)rule.Attribute("series")]=rule;
        }
        foreach (var item in data.Elements("task").ToArray()) {
            var id=(string)item.Attribute("series");
            if (id==null) continue;
            XElement rule;
            active.TryGetValue(id,out rule);
            string pattern=rule==null ? null : (string)rule.Attribute("repeat");
            item.SetAttributeValue("repeat",pattern);
            if ((string)item.Attribute("planned")=="1" && !(bool)item.Attribute("done")) {
                if (!Matches(pattern,date)) { item.Remove(); continue; }
                item.Value=rule.Value;
                item.SetAttributeValue("priority",Level(rule));
            }
        }
        foreach (var pair in active) {
            string pattern=(string)pair.Value.Attribute("repeat");
            if (!Matches(pattern,date) || HasOccurrence(data,pair.Key)) continue;
            data.Add(new XElement("task",new XAttribute("series",pair.Key),new XAttribute("planned",1),
                new XAttribute("repeat",pattern),new XAttribute("done",false),
                new XAttribute("priority",Level(pair.Value)),pair.Value.Value));
        }
        return data;
    }

    static bool HasOccurrence(XElement data,string id)
    {
        return data.Elements().Any(t=>t.Name!="rule" && (string)t.Attribute("series")==id);
    }

    public static void SetRule(XElement item,string pattern)
    {
        string id=(string)item.Attribute("series");
        if (id==null && String.IsNullOrEmpty(pattern)) return;
        if (id==null) id=Guid.NewGuid().ToString("N");
        item.SetAttributeValue("series",id);
        item.SetAttributeValue("planned",null);
        item.SetAttributeValue("repeat",String.IsNullOrEmpty(pattern)?null:pattern);
        var rule=new XElement("rule",new XAttribute("series",id),new XAttribute("priority",Level(item)),item.Value);
        if (!String.IsNullOrEmpty(pattern)) rule.SetAttributeValue("repeat",pattern);
        var prior=item.Parent.Elements("rule").FirstOrDefault(r=>(string)r.Attribute("series")==id);
        if (prior!=null) prior.ReplaceWith(rule); else item.Parent.Add(rule);
    }

    public static void Delete(XElement item,bool stop)
    {
        string id=(string)item.Attribute("series");
        if (stop) SetRule(item,null);
        if (id!=null) item.Parent.Add(new XElement("skip",new XAttribute("series",id)));
        item.Remove();
    }

    public static int Level(XElement item)
    {
        int value;
        return int.TryParse((string)item.Attribute("priority"),out value) && value >= 1 && value <= 4 ? value : 2;
    }

    public static void Write(string file, XElement data)
    {
        data.Save(file+".tmp");
        Commit(file);
        if (Path.GetDirectoryName(file)==indexedFolder) {
            var date=DateTime.ParseExact(Path.GetFileNameWithoutExtension(file),"yyyy-MM-dd",CultureInfo.InvariantCulture);
            var entries=data.Elements("rule").Select(t=>new XElement(t)).ToArray();
            if (entries.Length==0) rules.Remove(date); else rules[date]=entries;
        }
    }

    static void Commit(string file)
    {
        if (File.Exists(file)) File.Replace(file+".tmp",file,null);
        else File.Move(file+".tmp",file);
    }

    // A date is processed once. The marker and its copies are committed together,
    // so retrying after a failure cannot duplicate or resurrect deleted tasks.
    public static int Advance(string folder, DateTime now)
    {
        now = now.Date;
        string marker = Path.Combine(folder,"last-day.txt");
        DateTime previous;
        if (!File.Exists(marker) || !DateTime.TryParseExact(File.ReadAllText(marker).Trim(),
            "yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out previous))
            previous = now.AddDays(-1);
        if (previous >= now) return 0;
        int count = 0;
        while (previous < now) {
            var next = previous.AddDays(1);
            var data = Read(folder,next);
            count = 0;
            if ((string)data.Attribute("carriedFrom") != Key(previous)) {
                var source = Read(folder,previous);
                foreach (var item in source.Elements("task").Where(t => !(bool)t.Attribute("done"))) {
                    string id=(string)item.Attribute("series");
                    if (id!=null && HasOccurrence(data,id)) continue;
                    var copy=new XElement("task", new XAttribute("done",false),
                        new XAttribute("occurrence",(string)item.Attribute("occurrence")),
                        new XAttribute("priority",Level(item)), item.Value);
                    copy.SetAttributeValue("series",id);
                    copy.SetAttributeValue("repeat",(string)item.Attribute("repeat"));
                    data.Add(copy);
                    count++;
                }
                if (count > 0) {
                    data.SetAttributeValue("carriedFrom",Key(previous));
                    Write(FileFor(folder,next),data);
                }
            }
            previous = next;
        }
        File.WriteAllText(marker+".tmp",Key(now));
        Commit(marker);
        return count;
    }
}
