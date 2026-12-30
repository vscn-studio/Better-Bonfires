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
    Check(design.HeatingFactor(0)==1 && design.HeatingFactor(-1,true)==1 &&
        design.HeatingFactor(design.Stones)==1.25f && design.HeatingFactor(design.Stones+1,true)==1.5f &&
        Enumerable.Range(1,design.Stones).All(n=>design.HeatingFactor(n)>design.HeatingFactor(n-1)
            && design.HeatingFactor(n,true)>design.HeatingFactor(n)),"progressive ring heating");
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
foreach(var profile in Fuel.All)
{
    var load=new Fire();
    load.Restore(profile.Id,profile.Ash,9,0,500,800,12);
    Check(load.Lit && load.Active==profile && Design.All.ContainsKey(profile.Shape),"fuel profile "+profile.Id);
    if (profile.Texture is not { } tex) continue;
    var path=textures.GetProperty(tex).GetProperty("base").GetString()!;
    Check(File.Exists(Path.Combine(game,"assets/survival/textures",path[5..]+".png")),"fuel texture "+tex);
}
Check(Fuel.Profile("mod:oakplanks",650,30)==Fuel.Logs && Fuel.Profile("mod:briquette",1250,40)==Fuel.Coal,"custom fuels");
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
foreach (int amount in new[]{1,4,12,64})
{
    var bed=new Fire();
    var phases=new HashSet<int>();
    float last=1;
    int lastPhase=1;
    int changes=0;
    (int Count,int Phase) key=default;
    for (int left=amount-1;left>=0;left--)
    {
        Check(bed.Ignite(Fuel.Brush,2,550,left!=amount-1),"continued ignition");
        for (int tick=0;tick<20;tick++)
        {
            int stage=bed.Stage(left);
            float fraction=bed.FractionLeft(left);
            Check(stage>=lastPhase && fraction<=last && fraction>0,"continuous bed across charges");
            if (tick==10)
            {
                var loaded=new Fire();
                loaded.Restore(bed.Active!.Id,bed.Residue,bed.Remaining,bed.EmberUntil,bed.Temperature,bed.Peak,bed.Duration,bed.Consumed);
                Check(loaded.Stage(left)==stage && loaded.FractionLeft(left)==fraction,"mid-burn bed reload");
            }
            phases.Add(stage);
            var snapshot=(BetterBonfires.BonfireEntity.VisualCount(left),stage);
            if (snapshot!=key) changes++;
            key=snapshot;
            last=fraction;
            lastPhase=stage;
            bed.Tick(.1f,1,false);
        }
    }
    Check(phases.SetEquals(new[]{1,2,3,4,5}) && bed.Stage(0)==0,"five shared phases");
    if (amount==64)
    {
        Check(changes<=27,"bounded pile changes for 64 portions");
        Console.WriteLine($"64 portions: {changes} distinct mesh states, {phases.Count} burn phases.");
    }
    bed.Quench();
    Check(bed.Ignite(Fuel.Peat,50,700) && bed.Consumed==0 && bed.Stage(9)==1,"new bed after quenching");
}
Check(Fire.Cook(0,30,149,150,30)==0 && Fire.Cook(0,30,150,150,30)==1,"cooking");
var halfRing=new Fire();
halfRing.Ignite(Fuel.Logs,24,700);
halfRing.Tick(1.1f,0,false,Design.All["beacon"].FuelDurationFactor(14));
Check(Math.Abs(halfRing.Remaining-23)<.0001f && Design.NativeRingPercent==30,"half edging and native upgrade");
var insulated=new Fire();
insulated.Ignite(Fuel.Logs,24,700);
insulated.Tick(1,0,false,1.2f,1.25f);
Check(insulated.Temperature==Fire.Approach(20,700,1.25f) && insulated.Remaining==24-1/1.2f,"separate fuel and furnace steps");
var heated=insulated.Temperature;
insulated.Tick(1,0,false);
Check(insulated.Temperature==Fire.Approach(heated,700,1),"remove ring while lit");
insulated.Restore("brush",null,3,0,1200,600,4);
insulated.Tick(1,0,false,1.2f,1.25f);
Check(insulated.Temperature==Fire.Approach(1200,600,1),"switching to cooler fuel retains cooling curve");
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
float overhead=RockHeat.Equilibrium(700,0,1,1);
float side=RockHeat.Equilibrium(700,1,0,1);
Check(overhead>side && side>RockHeat.Equilibrium(700,2,0,1) &&
    side<RockHeat.Equilibrium(700,1,0,1.5f) && overhead<700,"radiation attenuation");
Check(RockHeat.Equilibrium(1400,0,-1,1.5f)==20 && RockProfile.For("halite")==null,"floor and salt excluded");
var granite=new RockHeat(RockProfile.For("granite")!);
granite.Tick(overhead,5);
Check(granite.Quench(10,20,false,0)==Fracture.None,"no instant quench");
for(int i=0;i<100;i++) granite.Tick(overhead,2);
Check(granite.Ready && granite.Quench(5,20,false,.05)==Fracture.Crack &&
    granite.Quench(5,20,false,.99)==Fracture.None && granite.Quench(.1f,20,false,0)==Fracture.None,"shock and water volume");
Check(granite.Quench(5,20,false,.62)==Fracture.Crack &&
    granite.Quench(5,100,false,.62)==Fracture.None,"lower water temperature increases shock");
Check(granite.Quench(5,20,true,.01)==Fracture.Break,"existing fractures split more easily");
for(int i=0;i<100;i++) granite.Tick(20,2);
Check(!granite.Ready && granite.Quench(10,20,true,0)==Fracture.None,"residual heat lost");
var basalt=new RockHeat(RockProfile.For("basalt")!);
for(int i=0;i<150;i++) basalt.Tick(side,2);
Check(!basalt.Ready,"dense basalt resists a wood fire at the side");
for(int i=0;i<150;i++) basalt.Tick(RockHeat.Equilibrium(1300,0,1,1),2);
Check(basalt.Quench(10,20,false,.1)==Fracture.Break,"strong sustained overhead heating can break basalt");
HandbookChecks.Run(root,game,block,en,zh,Check);
MeshChecks.Run(root,game,Check);
FlameChecks.Run(game,Check);
Console.WriteLine($"Passed {checks} checks.");
