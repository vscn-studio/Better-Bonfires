using System.Text.Json;
using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.Util;

internal static class HandbookChecks
{
    sealed class StrictLog : LoggerBase
    {
        protected override void LogImpl(EnumLogType type, string format, params object[] args)
            => throw new InvalidDataException($"Handbook VTML {type} {format}");
    }

    static IEnumerable<VtmlTagToken> Tags(IEnumerable<VtmlToken> tokens)
    {
        foreach (var tag in tokens.OfType<VtmlTagToken>())
        {
            yield return tag;
            foreach (var child in Tags(tag.ChildElements)) yield return child;
        }
    }

    public static void Run(string root, string game, JsonElement block, JsonElement en, JsonElement zh, Action<bool,string> check)
    {
        JsonElement Read(string path) => JsonDocument.Parse(File.ReadAllBytes(path)).RootElement;
        var log=new StrictLog();
        var dir=Path.Combine(root,"assets","betterbonfires","config","handbook");
        var pages=Directory.GetFiles(dir,"*.json").Select(Read).ToArray();
        var pageCodes=pages.Select(p=>p.GetProperty("pageCode").GetString()!).ToHashSet();
        check(pages.Length==1 && pageCodes.SetEquals(["betterbonfires:start"]),"one guide");
        var bodies=new List<string>();
        void Add(JsonElement entry, string field)
        {
            var key=entry.GetProperty(field).GetString()!;
            check(key.StartsWith("betterbonfires:") && key.Length<255,key);
            key=key.Split(':')[1];
            check(!string.IsNullOrWhiteSpace(zh.GetProperty(key).GetString()) &&
                  !string.IsNullOrWhiteSpace(en.GetProperty(key).GetString()),key);
            if (field=="text") bodies.Add(key);
        }
        foreach(var page in pages)
        {
            check(page.GetProperty("categoryCode").GetString()=="guide","vanilla guide category");
            Add(page,"title");
            Add(page,"text");
        }
        var stone=Read(Path.Combine(root,"assets","betterbonfires","blocktypes","stonefirepit.json"));
        foreach(var definition in new[]{block,stone})
        {
            var handbook=definition.GetProperty("attributes").GetProperty("handbook");
            check(handbook.GetProperty("exclude").GetBoolean() && !handbook.TryGetProperty("extraSections",out _),
                "no duplicate item tutorials");
        }
        var expected=new Dictionary<string,string[]>();
        foreach(var (locale,lang) in new[]{("en",en),("zh-cn",zh)})
        {
            string title=lang.GetProperty(pages[0].GetProperty("title").GetString()!.Split(':')[1]).GetString()!;
            string name=locale=="zh-cn"?"更好的篝火":"Better Bonfires";
            check(title==name,locale+" plain mod title");
            check(GuiDialog.CountMatches(title.ToSearchFriendly(),GuiDialog.RegexFromSearchText(name,true))>0,
                locale+" title search");
            var english=GuiDialog.RegexFromSearchText("Better Bonfires");
            check(GuiDialog.CountMatches(title.ToSearchFriendly(),english)>0 ||
                  GuiDialog.CountMatches(lang.GetProperty(bodies.Single()).GetString()!,english)>0,
                  locale+" English mod name search");
            var icons=new HashSet<string>();
            var targets=new HashSet<string>();
            int count=0;
            foreach (var key in bodies)
            {
                var text=lang.GetProperty(key).GetString()!;
                var tags=Tags(VtmlParser.Tokenize(log,text)).ToList();
                var keys=tags.Where(t=>t.Name=="hk").Select(t=>t.ContentText).ToArray();
                check(keys.Length>=16 && keys.ToHashSet().SetEquals(["rightmouse","shift","ctrl"]),
                    "native mouse modifier bindings");
                var plain=System.Text.RegularExpressions.Regex.Replace(text,"<hk>.*?</hk>","");
                check(!System.Text.RegularExpressions.Regex.IsMatch(plain,"(?i)shift|ctrl|right.click|右键"),"no fixed bindings");
                check(plain.Contains("SLSS") && plain.Contains("64") && plain.Contains("50%") && plain.Contains("20%"),"bonuses and ash");
                var items=tags.Where(t=>t.Name=="itemstack").ToList();
                check(items.Count>0,key+" illustrations");
                var sequence=new List<string>();
                foreach(var item in items)
                {
                    check(item.Attributes["type"] is "item" or "block" &&
                        (item.ContentText.StartsWith("game:") || item.ContentText.StartsWith("betterbonfires:")),key+" icon");
                    icons.Add(item.ContentText);
                    sequence.Add(item.Attributes["type"]+"-"+item.ContentText);
                    count++;
                }
                foreach(var a in tags.Where(t=>t.Name=="a"))
                {
                    string href=a.Attributes["href"];
                    check(href.StartsWith("handbook://") && a.ContentText.Length>0,key+" link");
                    string dest=href["handbook://".Length..];
                    if(dest.StartsWith("betterbonfires:")) check(pageCodes.Contains(dest),dest);
                    targets.Add(dest);
                    sequence.Add(dest);
                }
                if(locale=="en") expected.Add(key,sequence.ToArray());
                else check(sequence.SequenceEqual(expected[key]),key+" matching visuals and links");
                check(tags.Any(t=>t.Name=="i") && tags.Any(t=>t.Name=="font" && t.Attributes.ContainsKey("color")),
                    "styled guide "+locale);
                check(targets.Contains("handbook-mealrecipe-meatystew") && !targets.Any(t=>t.Contains("betterbonfires:")),
                    "vanilla recipes, no duplicate pages");
            }
            foreach(var d in Design.All.Values.Where(d=>d.Ash==null))
                check(icons.Contains($"betterbonfires:bonfire-{d.Id}-cold"),d.Id+" gallery");
            check(icons.Contains("betterbonfires:stonefirepit-cold") && icons.Contains("game:redmeat-raw") &&
                  icons.Contains("game:redmeat-cooked"),"upgrade and roast illustrations");
            check(!lang.EnumerateObject().Any(p=>p.Name.StartsWith("guide-") ||
                p.Name.StartsWith("handbook-") && !p.Name.StartsWith("handbook-start-")),"obsolete translations");
            Console.WriteLine($"{locale} handbook: {pages.Length} guide, {icons.Count} unique stacks, {count} illustrations.");
        }
        HandbookLayoutChecks.Run(game,log,bodies,en,zh);
    }
}
