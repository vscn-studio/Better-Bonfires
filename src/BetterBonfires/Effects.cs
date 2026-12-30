using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

public sealed partial class BonfireBlock
{
    // The game's async particle thread owns the working copies. Never write to
    // the firepit's properties or assume smoke is at a particular array index.
    readonly Dictionary<Fuel,AdvancedParticleProperties[]> effects=new();
    FirepitFlame? flame;

    void LoadFirepitEffects(ICoreAPI api)
    {
        var lit=api.World.GetBlock(new AssetLocation("game:firepit-lit"));
        if (lit==null) return;
        foreach(var behavior in lit.BlockEntityBehaviors)
        {
            if(behavior.Name is not ("BlockEntityBehaviorRealSmokeEmitter" or "BlockEntityBehaviorSmokeWisps")) continue;
            if(!BlockEntityBehaviors.Any(b=>b.Name==behavior.Name))
                BlockEntityBehaviors=[..BlockEntityBehaviors,behavior];
        }
        var source=Variant["phase"] switch
        {
            "lit" => lit,
            "embers" => api.World.GetBlock(new AssetLocation("game:firepit-extinct")),
            _ => null
        };
        if(source?.ParticleProperties is not {Length:>0} particles) return;
        ParticleProperties=particles.Select(p=>p.Clone()).ToArray();
        flame=Variant["phase"]=="lit" ? FirepitFlame.Find(ParticleProperties) : null;
        effects.Clear();
        foreach (var fuel in Fuel.All)
        {
            var list=particles.Select(p=>p.Clone()).ToArray();
            foreach(var p in list)
            {
                float rate=p.ParticleModel==EnumParticleModel.Cube ? fuel.Sparks :
                    p.VertexFlags==0 ? fuel.Smoke : fuel.Flames;
                if(Variant["phase"]=="embers") rate=1;
                // Multiple fire beds share one smoke column's particle budget.
                if(p.VertexFlags==0) rate/=Layout.Capacity;
                p.Quantity.avg*=rate;
                p.Quantity.var*=rate;
            }
            effects[fuel]=Variant["phase"]=="lit" ? [..list,FuelParticles(fuel,Layout.Capacity)] : list;
        }
    }

    // One small extra emitter per bed, independent of the installed smoke set.
    // Peat and soft coal shed soot, twigs throw high sparks, coke glows low.
    static AdvancedParticleProperties FuelParticles(Fuel fuel,int cells)
    {
        var (hue,saturation,value,rise,size,life,rate)=fuel.Id switch
        {
            "peat" => (19,60,78,.48f,.29f,1.45f,.09f),
            "lignite" or "coal" or "contaminated" => (14,24,53,.66f,.25f,1.2f,.075f),
            "brush" => (32,52,199,.92f,.16f,.86f,.13f),
            "stick" => (26,235,255,1.65f,.14f,.73f,.16f),
            "charcoal" => (6,255,250,.27f,.19f,.45f,.1f),
            "powder" => (9,231,248,.52f,.09f,.38f,.18f),
            "coke" or "anthracite" => (150,127,255,.32f,.13f,.34f,.07f),
            _ => (18,225,255,1.05f,.18f,.92f,.075f)
        };
        bool smoke=value<100;
        static NatFloat N(float avg,float spread=0) => NatFloat.createUniform(avg,spread);
        return new AdvancedParticleProperties
        {
            ParticleModel=smoke ? EnumParticleModel.Quad : EnumParticleModel.Cube,
            HsvaColor=[N(hue,4),N(saturation,12),N(value,12),N(smoke?115:236,17)],
            PosOffset=[N(0,.21f),N(-.34f,.05f),N(0,.21f)],
            Velocity=[N(0,.16f),N(rise,rise*.25f),N(0,.16f)],
            GravityEffect=N(0),Size=N(size,.035f),LifeLength=N(life,life*.2f),
            Quantity=N(rate/cells),WindAffectednes=smoke?.78f:.28f,
            VertexFlags=smoke || fuel==Fuel.Brush ? 0 : 190,
            OpacityEvolve=EvolvingNatFloat.create(EnumTransformFunction.LINEAR,-(smoke?110:210)/life),
            DieInLiquid=true
        };
    }

    public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world,IPlayer player,BlockPos pos,out bool isWindAffected)
    {
        isWindAffected=true;
        return effects.Count>0;
    }

    public override void OnAsyncClientParticleTick(IAsyncParticleManager manager,BlockPos pos,float wind,float secondsTicking)
    {
        if (manager.BlockAccess.GetBlockEntity(pos) is not BonfireEntity entity ||
            entity.Block!=this || entity.ParticleFuel is not { } fuel ||
            !effects.TryGetValue(fuel,out var particles)) return;
        var layout=Layout;
        var sources=entity.Emitters;
        for (int i=0;i<layout.Capacity;i++)
        {
            var cell=layout.Cells[i];
            var (x,z)=Design.Rotate(cell[0],cell[2],entity.Turns);
            double y=pos.InternalY+.5;
            if (layout.Id=="beacon" && fuel==Fuel.Logs && Variant["phase"]=="lit") y+=.28;
            for (int j=0;j<particles.Length;j++)
            {
                if (flame!=null && j==flame.Index && sources.Length==layout.Capacity)
                {
                    if (sources[i].Top>.13f)
                        manager.Spawn(flame.At(sources[i],pos,secondsTicking,wind,layout.Capacity));
                    continue;
                }
                var p=particles[j];
                p.WindAffectednesAtPos=wind;
                p.basePos.Set(pos.X+.5+x/16,y,pos.Z+.5+z/16);
                manager.Spawn(p);
            }
        }
    }
}

public sealed partial class BonfireEntity
{
    internal volatile Fuel? ParticleFuel;
    ILoadedSound? crackle;

    void UpdateSound()
    {
        if (!fire.Lit) { StopSound(); return; }
        if (crackle!=null || capi==null) return;
        crackle=capi.World.LoadSound(new SoundParams
        {
            Location=new AssetLocation("game","sounds/environment/fireplace.ogg"),
            Position=Pos.ToVec3f().Add(.5f,.25f,.5f),ShouldLoop=true,
            DisposeOnFinish=false,Volume=.66f
        });
        crackle?.Start();
    }

    void StopSound()
    {
        crackle?.Stop();
        crackle?.Dispose();
        crackle=null;
    }

    void CloseFire()
    {
        ParticleFuel=null;
        Emitters=[];
        StopLids();
        StopSound();
        inventory.SlotModified-=ChangedSlot;
        burnListener=null;
        dialog?.TryClose();
        dialog=null;
    }

    public override void OnBlockRemoved() { CloseFire(); base.OnBlockRemoved(); }
    public override void OnBlockUnloaded() { CloseFire(); base.OnBlockUnloaded(); }
}
