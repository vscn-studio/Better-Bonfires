using BetterBonfires;
using BetterBonfires.Core;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

internal static class FlameChecks
{
    internal static AdvancedParticleProperties[] Load(string game)
    {
        string path=Path.Combine(game,"assets/survival/blocktypes/wood/firepit.json");
        return JObject.Parse(File.ReadAllText(path))["particlePropertiesByType"]!["firepit-lit"]!
            .ToObject<AdvancedParticleProperties[]>()!;
    }

    public static void Run(string game,Action<bool,string> check)
    {
        var native=Load(game);
        var flame=FirepitFlame.Find(native) ?? throw new Exception("No stock fire quads");
        var original=native[flame.Index];
        var other=native.Where(p=>p!=original).ToArray();
        check(FirepitFlame.Find(other)==null && FirepitFlame.Find([original,..other])?.Index==0,
            "select only flame squares, even with reordered or removed smoke");
        var bed=new FlameSource(0,0,3,4,false,false,Fuel.Logs,2,97);
        var pos=new BlockPos(0,3,2,0);
        var first=flame.At(bed,pos,0,1,1);
        var start=first.PosOffset[1].avg+first.basePos.Y;
        var startSize=first.Size.avg;
        check(first!=original && first.Size!=original.Size && first.PosOffset!=original.PosOffset,
            "independent working copy");
        check(start>=pos.Y && start<pos.Y+bed.Top/16,"starts at burning surface");
        float min=float.MaxValue,max=0;
        int expanding=0,shrinking=0;
        foreach (var fuel in Fuel.All)
        for (int stage=1;stage<=5;stage++)
        for (int tick=0;tick<60;tick++)
        {
            var p=flame.At(bed with {Fuel=fuel,Stage=stage},pos,tick/30f,1,1);
            check(p==first && p.ParticleModel==EnumParticleModel.Quad && p.VertexFlags==original.VertexFlags &&
                p.LifeLength.avg==original.LifeLength.avg && p.OpacityEvolve.Factor==original.OpacityEvolve.Factor &&
                p.HsvaColor[0].avg==original.HsvaColor[0].avg && p.HsvaColor[0].var==original.HsvaColor[0].var &&
                !p.IgnoreUserConfig,"stock square, hue, lighting, lifetime, opacity and particle setting");
            float end=p.SizeEvolve.nextFloat(p.Size.avg,1);
            check(end>p.Size.var && p.Quantity.avg>0 && p.Quantity.avg<=original.Quantity.avg*fuel.Flames &&
                p.Velocity[1].avg>0 && p.Size.avg>p.Size.var,"positive size, bounded emission and rise");
            if (stage!=2 || fuel!=Fuel.Logs) continue;
            if (end>p.Size.avg) expanding++;
            if (end<p.Size.avg) shrinking++;
            min=Math.Min(min,p.Size.avg);
            max=Math.Max(max,p.Size.avg);
        }
        check(max>1.2f*min && expanding>0 && shrinking>0,"alternating base and smaller flecks");
        float Rise(FlameSource s) => flame.At(s,pos,.3f,1,1).Velocity[1].avg;
        check(Rise(bed)>Rise(bed with {Stage=5}) && Rise(bed)>Rise(bed with {Fuel=Fuel.Peat}) &&
            Rise(bed)>Rise(bed with {Fuel=Fuel.Charcoal}) && Rise(bed)>Rise(bed with {Top=1}),"fuel, phase and mass");
        var rate=flame.At(bed,pos,.2f,1,1).Quantity.avg;
        check(flame.At(bed,pos,.2f,1,4).Quantity.avg==rate/2 &&
            flame.At(bed with {Stage=0},pos,.2f,1,1).Quantity.avg==0,"multi-cell and cold emission");
        var pot=flame.At(bed with {Pot=true},pos,.4f,1,1);
        double dx=pot.basePos.X-.5,dz=pot.basePos.Z-2.5;
        check(Math.Abs(Math.Sqrt(dx*dx+dz*dz)-.95*4/16)<.0001,"vessel rim");
        var exposed=flame.At(bed,pos,0,1,1);
        exposed.BeginParticle();
        check(exposed.ParentVelocity==GlobalConstants.CurrentWindSpeedClient && exposed.ParentVelocityWeight>0 &&
            exposed.Size.avg==startSize,"live engine wind and stable replay");
        var covered=flame.At(bed,pos,0,0,1);
        covered.BeginParticle();
        check(covered.ParentVelocityWeight==0,"shelter suppresses drift");
        check(original.Size.avg==.35f && original.Quantity.avg==1 && original.Velocity[1].avg==.125f,
            "original firepit remains untouched");
        long before=GC.GetAllocatedBytesForCurrentThread();
        for (int i=0;i<300;i++) flame.At(bed,pos,i/30f,1,1);
        check(GC.GetAllocatedBytesForCurrentThread()==before,"reuse without per-tick allocations");
        Console.WriteLine("Firepit quads: native provider, shelter, pile stages, pot clearance and fuel variation.");
    }
}
