using BetterBonfires.Application;
using BetterBonfires.Core;
using System.Text.Json;

var root = args[0];
var game = args[1];
int checks = 0;
void Check(bool ok, string detail)
{
    if (!ok) throw new InvalidDataException(detail);
    checks++;
}
JsonElement Read(string relative) => JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "assets/betterbonfires", relative))).RootElement;
var block = Read("blocktypes/bonfire.json");
var textures = block.GetProperty("textures");
var en = Read("lang/en.json");
var zh = Read("lang/zh-cn.json");
Check(Design.All.Count == 11, "design count");
Check(en.EnumerateObject().Select(e=>e.Name).ToHashSet().SetEquals(zh.EnumerateObject().Select(e=>e.Name)), "language keys");
var sources = new HashSet<string>();
foreach (var design in Design.All.Values)
{
    Check(design.Capacity is >= 1 and <= 4 && design.Seats.Length == design.Capacity, "station count");
    Check(design.FuelDurationFactor(0)==1 && design.FuelDurationFactor(design.Stones)==1.2f &&
        design.FuelDurationFactor(design.Stones*2)==1.2f, "edging cap");
    Check(Enumerable.Range(1,design.Stones).All(n=>design.FuelDurationFactor(n)>design.FuelDurationFactor(n-1)), "each stone contributes");
    var shape = Read("shapes/block/bonfire/" + design.Id + ".json");
    foreach (var tex in shape.GetProperty("textures").EnumerateObject())
    {
        string path = tex.Value.GetString()!;
        Check(textures.GetProperty(tex.Name).GetProperty("base").GetString() == path, tex.Name);
        Check(path.StartsWith("game:") && File.Exists(Path.Combine(game,"assets/survival/textures",path[5..]+".png")), path);
        sources.Add(path);
    }
    var groups = shape.GetProperty("elements").EnumerateArray().Select(e=>e.GetProperty("name").GetString()).ToHashSet();
    Check(groups.Contains("Windbreak") && groups.Contains("AshAndCoals"), design.Id);
    Check(groups.Contains("GreenwoodRails1") == (design.Rack>0), "rack");
    Check(groups.Contains(design.Id=="beacon"?"LeanTo":"Fuel1"), "fuel");
    foreach (var p in new[] {"cold","lit","embers"})
        Check(en.TryGetProperty($"block-bonfire-{design.Id}-{p}",out _), "translation");
}
Check(sources.Count==27, "texture count");
Check(!Directory.Exists(Path.Combine(root,"assets/betterbonfires/recipes/grid")) ||
    !Directory.EnumerateFiles(Path.Combine(root,"assets/betterbonfires/recipes/grid"),"*.json",SearchOption.AllDirectories).Any(), "no grid recipe");
Check(block.GetProperty("drops").GetArrayLength()==0,"no portable bonfire drops");
var patch = Read("patches/firepit.json")[0];
Check(patch.GetProperty("file").GetString()=="game:blocktypes/wood/firepit.json","tinder patch");
Check(patch.GetProperty("value").GetProperty("firepit-construct1").GetString()=="BetterBonfireStarter","starter registration");
Check(patch.GetProperty("value").GetProperty("*").GetString()=="BlockFirepit","keep vanilla stages");
foreach(var code in new[]{"stick","firewood","charcoal","peatbrick"})
{
    var fire=new Fire();
    var fuel=Fuel.Find("game:"+code)!;
    Check(fire.Ignite(fuel,8,700) && fire.Lit,"light");
    Check(!fire.Ignite(fuel,15,700),"double ignition");
    for(int i=0;i<16;i++) fire.Tick(.25f,15,false);
    Check(fire.Temperature is >110 and <120 && fire.Remaining==4,"warming");
    var restored = new Fire();
    restored.Restore(fuel.Id,fire.Residue,fire.Remaining,fire.EmberUntil,fire.Temperature,fire.Peak,fire.Duration);
    for(int i=0;i<16;i++) restored.Tick(.25f,15,false);
    Check(restored.Phase=="embers" && restored.Residue==fuel.Ash,"embers");
    Check(restored.Ignite(fuel,1,700),"relight");
    restored.Tick(1,20,false);
    Check(restored.Heat==.25f && restored.EmberUntil==22,"ember heat");
    restored.Tick(1,21.999,false);
    Check(restored.Hot,"calendar deadline");
    for(int i=0;i<120;i++) { restored.Tick(1,22,false); restored.Cool(1); }
    Check(!restored.Hot && restored.Temperature==20 && Design.All.ContainsKey(Design.AshShape(restored.Residue!)),"ash");
    restored.Ignite(fuel,12,700);
    restored.Quench();
    Check(!restored.Hot && restored.Phase=="cold","quench");
}
Check(Fuel.Find("game:stone-granite")==null,"fuel rejection");
Check(Fire.Cook(0,30,149,150,30)==0 && Fire.Cook(0,30,150,150,30)==1,"cooking");
var halfRing=new Fire();
halfRing.Ignite(Fuel.Logs,24,700);
halfRing.Tick(1.1f,0,false,Design.All["beacon"].FuelDurationFactor(14));
Check(Math.Abs(halfRing.Remaining-23)<.0001f && Design.NativeRingPercent==30,"half edging and native upgrade");
var idle=new Fire();
idle.Ignite(Fuel.Logs,200,700);
for(int i=0;i<1000;i++) idle.Tick(.1f,12,false);
float timeLeft=idle.Remaining;
idle.Tick(1,12,true);
Check(idle.Remaining==timeLeft-.25f,"empty hot hearth fuel bonus");
Check(Fire.HeatInput(20,500,.1f,150,64,0)<Fire.HeatInput(20,500,.1f,150,1,0),"stack heat capacity");
Check(Fire.HeatInput(170,700,1,150,1,171)==171 && Fire.HeatInput(170,150,1,150,1,0)==170,"item cap, no forced cooling");
Check(Fire.Cook(0,1,299,150,30)==1f/30 && Fire.Cook(0,1,300,150,30)==2f/30,"whole cooking rate");
Check(Fire.Simmer(30)==0 && Fire.Simmer(50)==0 && Fire.Simmer(75)==.5f && Fire.Simmer(180)==1,"lid threshold");
HandbookChecks.Run(root,game,block,en,zh,Check);
MeshChecks.Run(root,game,Check);
Console.WriteLine($"Passed {checks} checks.");
