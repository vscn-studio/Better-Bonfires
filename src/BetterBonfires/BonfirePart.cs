using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BetterBonfires;

// Stock multiblocks forward selection, breaking and interaction, but a torch
// and the body temperature scan query the block at the actual hit position.
public sealed class BonfirePart : BlockMultiblock, IIgnitable, IHeatSource
{
    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        PlacedPriorityInteract=true;
        CollisionBoxes ??= [];
    }

    internal BonfireBlock? Controller(IWorldAccessor world, BlockPos cell, out BlockPos centre)
    {
        centre=cell.AddCopy(OffsetInv);
        return world.BlockAccessor.GetBlock(centre) is BonfireBlock block &&
            Math.Abs(Offset.X)<=block.RadiusX && Math.Abs(Offset.Z)<=block.RadiusZ ? block : null;
    }

    public EnumIgniteState OnTryIgniteBlock(EntityAgent actor, BlockPos pos, float seconds)
        => BonfireBlock.CanIgniteAt(api.World,actor,pos) && Controller(api.World,pos,out var centre) is { } block
            ? block.OnTryIgniteBlock(actor,centre,seconds) : EnumIgniteState.NotIgnitablePreventDefault;

    public void OnTryIgniteBlockOver(EntityAgent actor, BlockPos pos, float seconds, ref EnumHandling handling)
    {
        handling=EnumHandling.PreventDefault;
        if (BonfireBlock.CanIgniteAt(api.World,actor,pos) && Controller(api.World,pos,out var centre) is { } block)
            block.OnTryIgniteBlockOver(actor,centre,seconds,ref handling);
    }

    public EnumIgniteState OnTryIgniteStack(EntityAgent actor, BlockPos pos, ItemSlot slot, float seconds)
        => BonfireBlock.CanIgniteAt(api.World,actor,pos) && Controller(api.World,pos,out var centre) is { } block
            ? block.OnTryIgniteStack(actor,centre,slot,seconds) : EnumIgniteState.NotIgnitable;

    public float GetHeatStrength(IWorldAccessor world, BlockPos pos, BlockPos receiver)
        => Controller(world,pos,out var centre)!=null && world.BlockAccessor.GetBlockEntity(centre) is BonfireEntity fire
            ? fire.GetHeatStrength(world,pos,receiver) : 0;

    public override void OnEntityInside(IWorldAccessor world, Entity entity, BlockPos pos)
    {
        if (Controller(world,pos,out var centre) is { } block) block.Burn(world,entity,pos,centre);
    }

    public override float GetTraversalCost(BlockPos pos, EnumAICreatureType creatureType)
        => Controller(api.World,pos,out var centre)?.GetTraversalCost(centre,creatureType)
            ?? base.GetTraversalCost(pos,creatureType);
}

public sealed partial class BonfireBlock
{
    public override void OnBlockPlaced(IWorldAccessor world, BlockPos pos, ItemStack? byItemStack=null)
    {
        base.OnBlockPlaced(world,pos,byItemStack);
        if (world.Side==EnumAppSide.Server) ConnectParts(world,pos);
    }

    // Keep the vanilla Multiblock behavior (including its offset hitboxes).
    // Only replace its own matching placeholders, including in existing saves.
    internal void ConnectParts(IWorldAccessor world, BlockPos pos)
    {
        var ba=world.BlockAccessor;
        GetBehavior<BlockBehaviorMultiblock>()?.IterateOverEach(pos,cell=>
        {
            if (cell!=pos && ba.GetBlock(cell) is BlockMultiblock part && part.Code.Domain=="game" &&
                part.Code.Path.StartsWith("multiblock-monolithic-",StringComparison.Ordinal) &&
                cell.AddCopy(part.OffsetInv)==pos &&
                world.GetBlock(new AssetLocation("betterbonfires",part.Code.Path)) is BonfirePart replacement)
                ba.ExchangeBlock(replacement.Id,cell);
            return true;
        });
    }

    public override float GetTraversalCost(BlockPos pos, EnumAICreatureType creatureType)
        => creatureType is EnumAICreatureType.LandCreature or EnumAICreatureType.Humanoid
            ? (Variant["phase"]=="lit" ? 10000 : 1) : base.GetTraversalCost(pos,creatureType);

    public override void OnEntityInside(IWorldAccessor world, Entity entity, BlockPos pos)
        => Burn(world,entity,pos,pos);

    internal void Burn(IWorldAccessor world, Entity entity, BlockPos cell, BlockPos centre)
    {
        if (world.Side!=EnumAppSide.Server || Variant["phase"]!="lit" || world.Rand.NextDouble()>=.05 ||
            Find(world,centre) is not { IsBurning:true } fire) return;
        // The physics engine may call us for several overlapping blocks.
        // Only the one nearest the entity's feet rolls damage for this bed.
        var feet=entity.Pos;
        if (cell.X!=Math.Clamp((int)Math.Floor(feet.X),centre.X-RadiusX,centre.X+RadiusX) ||
            cell.Z!=Math.Clamp((int)Math.Floor(feet.Z),centre.Z-RadiusZ,centre.Z+RadiusZ)) return;
        foreach (var bed in Layout.Cells)
        {
            var (x,z)=Design.Rotate(bed[0],bed[2],fire.Turns);
            double dx=feet.X-centre.X-.5-x/16, dz=feet.Z-centre.Z-.5-z/16;
            if (dx*dx+dz*dz>.65*.65) continue;
            entity.ReceiveDamage(new DamageSource { Source=EnumDamageSource.Block, SourceBlock=this,
                Type=EnumDamageType.Fire, SourcePos=cell.ToVec3d() },.5f);
            return;
        }
    }
}
