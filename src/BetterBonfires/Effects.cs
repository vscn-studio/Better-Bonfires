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
        effects.Clear();
        foreach (var fuel in new[]{Fuel.Logs,Fuel.Twigs,Fuel.Peat,Fuel.Charcoal})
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
            effects[fuel]=list;
        }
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
        foreach (var cell in layout.Cells)
        {
            var (x,z)=Design.Rotate(cell[0],cell[2],entity.Turns);
            double y=pos.InternalY+.5;
            if (layout.Id=="beacon" && fuel==Fuel.Logs && Variant["phase"]=="lit") y+=.28;
            foreach (var p in particles)
            {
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
