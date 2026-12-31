using System.Text;
using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireBlock : Block, IIgnitable, ISmokeEmitter, IMultiBlockInteract, IHandBookPageCodeProvider
{
    public string HandbookPageCodeForStack(IWorldAccessor world, ItemStack stack) => BonfireStarter.Guide;
    Design? layout;
    public bool NorthSouth => Variant["design"].EndsWith("ns",StringComparison.Ordinal);
    public Design Layout => layout ??= Design.All[NorthSouth ? Variant["design"][..^2] : Variant["design"]];
    public int RadiusX => NorthSouth ? Layout.RadiusZ : Layout.RadiusX;
    public int RadiusZ => NorthSouth ? Layout.RadiusX : Layout.RadiusZ;

    public override void OnLoaded(ICoreAPI api)
    {
        layout=null;
        base.OnLoaded(api);
        // Multiblock offsets both entity and particle boxes by cloning the array.
        // A passable block can arrive as null on either side of the network.
        // The default particle getter also falls back to CollisionBoxes.
        CollisionBoxes ??= [];
        // GroundStorable sticks must reach the rack before the ground pile handler.
        PlacedPriorityInteract = true;
        LoadFirepitEffects(api);
    }

    static BonfireEntity? Find(IWorldAccessor world, BlockPos pos)
        => world.BlockAccessor.GetBlockEntity(pos) as BonfireEntity;

    // Old saves may contain the bed and its outer cells but no block
    // entity. Only repair a genuinely empty centre on a normal use click.
    // The normal interaction packet gives the server the original hit.
    bool RecoverMissingBed(IWorldAccessor world,IPlayer player,BlockSelection hit)
    {
        var pos=hit.Position;
        var ba=world.BlockAccessor;
        if (ba.GetBlockEntity(pos)!=null || ba.GetBlock(pos)!=this ||
            player.Entity.Controls.ShiftKey || player.Entity.Controls.CtrlKey ||
            !player.InventoryManager.ActiveHotbarSlot.Empty) return false;
        if (world.Api is ICoreClientAPI client)
        {
            BonfireEntity.RememberOpen(client,pos,hit.HitPosition);
            return true;
        }
        if (world.Side!=EnumAppSide.Server || EntityClass!="BetterBonfire") return false;
        // There is no evidence of fuel, cooking progress or remaining heat.
        // Keep the existing footprint, including the north/south variant.
        if (Variant["phase"]!="cold")
        {
            if (world.GetBlock(CodeWithVariant("phase","cold")) is not BonfireBlock cold) return false;
            ba.ExchangeBlock(cold.Id,pos);
        }
        ba.SpawnBlockEntity(EntityClass,pos);
        if (Find(world,pos) is not { } recovered) return false;
        if (NorthSouth) recovered.Orient(1);
        world.Logger.Warning("[betterbonfires] Rebuilt missing hearth inventory at {0}. No saved contents were available.",pos);
        return true;
    }

    public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack stack, BlockSelection selection, ref string failureCode)
    {
        int turns=BonfirePlan.Facing(byPlayer);
        string id=Layout.VariantId(turns);
        if (Variant["design"]!=id)
            return world.GetBlock(CodeWithVariant("design",id))!.TryPlaceBlock(world,byPlayer,stack,selection,ref failureCode);
        if(!base.TryPlaceBlock(world,byPlayer,stack,selection,ref failureCode)) return false;
        Find(world,selection.Position)?.Orient(turns);
        return true;
    }

    public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection selection, ref string failureCode)
    {
        return base.CanPlaceBlock(world, byPlayer, selection, ref failureCode) &&
            CheckFootprint(world,byPlayer,selection.Position,ref failureCode);
    }

    // The starter itself occupies the centre. Validate every other cell before
    // replacing it or charging the player for the first piece of fuel.
    internal bool CheckFootprint(IWorldAccessor world, IPlayer? byPlayer, BlockPos centre, ref string failureCode)
    {
        for (int x = -RadiusX; x <= RadiusX; x++)
        for (int z = -RadiusZ; z <= RadiusZ; z++)
        {
            var pos = centre.AddCopy(x, 0, z);
            if ((x != 0 || z != 0) && !world.BlockAccessor.GetBlock(pos).IsReplacableBy(this))
            {
                failureCode = "notenoughspace";
                return false;
            }
            if (byPlayer != null && !world.Claims.TryAccess(byPlayer, pos, EnumBlockAccessFlags.BuildOrBreak))
            {
                failureCode = "claimed";
                return false;
            }
            var below = pos.DownCopy();
            if (!world.BlockAccessor.GetBlock(below).CanAttachBlockAt(world.BlockAccessor, this, below, BlockFacing.UP)
                || world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).IsLiquid())
            {
                failureCode = "requiresolidground";
                return false;
            }
        }
        return true;
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
        var fire = Find(world, blockSel.Position);
        if (fire == null) return RecoverMissingBed(world,byPlayer,blockSel);
        var held = byPlayer.InventoryManager.ActiveHotbarSlot;
        if (IsIgniter(held.Itemstack) || held.Itemstack?.Block is BlockWateringCan || CookingCompat.RoastingStick(held.Itemstack)) return false;
        var controls = byPlayer.Entity.Controls;
        int seat=fire.Aim(blockSel.HitPosition);
        if (!fire.Building && CookingCompat.IsDish(fire.Inventory[2+6*seat].Itemstack) &&
            CookingCompat.BraisingBehavior(world) is { } braising)
        {
            var handling=EnumHandling.PassThrough;
            bool result=braising.OnBlockInteractStart(world,byPlayer,blockSel,ref handling);
            if (handling!=EnumHandling.PassThrough) return result;
        }
        // Leave pouring to the held container. A normal right-click opens
        // the firepit even when holding wood, food or an unrelated tool.
        if (controls.CtrlKey && held.Itemstack?.Block is BlockLiquidContainerBase) return false;
        if (!fire.Building && !controls.ShiftKey && (!controls.CtrlKey || held.Empty) &&
            !fire.QuickUse(held.Itemstack,seat))
        {
            if (world.Side==EnumAppSide.Client) fire.ToggleDialog(byPlayer,seat);
            return true;
        }
        if (!fire.Accepts(held.Itemstack,seat)) return false;
        if (world.Side == EnumAppSide.Server)
        {
            string? why = fire.Use(held, controls.ShiftKey, controls.CtrlKey, byPlayer, seat);
            if (why != null && byPlayer is Vintagestory.API.Server.IServerPlayer serverPlayer)
                serverPlayer.SendIngameError("betterbonfires-" + why, Lang.GetL(serverPlayer.LanguageCode, "betterbonfires:" + why));
        }
        return true;
    }

    internal static WorldInteraction Help(string action,string? key=null,params ItemStack[] items) =>
        new() { ActionLangCode=action,MouseButton=EnumMouseButton.Right,HotKeyCode=key,
            Itemstacks=items.Length==0 ? null : items };

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world,BlockSelection hit,IPlayer player)
    {
        var inherited=base.GetPlacedBlockInteractionHelp(world,hit,player);
        if (Find(world,hit.Position) is not { } fire)
        {
            var repair=Help("blockhelp-firepit-open");
            repair.RequireFreeHand=true;
            return [repair,..inherited];
        }
        if (fire.Building)
        {
            var material=fire.Inventory[0].Itemstack;
            return material==null ? inherited : [Help("betterbonfires:help-build",null,material),
                Help("betterbonfires:help-bulk","ctrl",material),..inherited];
        }
        int seat=fire.Aim(hit.HitPosition);
        var hand=player.InventoryManager.ActiveHotbarSlot;
        var held=hand.Itemstack;
        bool quick=fire.QuickUse(held,seat);
        var help=new List<WorldInteraction>();
        if (CookingCompat.IsDish(fire.Inventory[2+6*seat].Itemstack) &&
            CookingCompat.BraisingBehavior(world) is { } braising)
        {
            var handling=EnumHandling.PassThrough;
            help.AddRange(braising.GetPlacedBlockInteractionHelp(world,hit,player,ref handling));
        }
        var open=Help("blockhelp-firepit-open");
        open.RequireFreeHand=quick || IsIgniter(held) || held?.Block is BlockWateringCan || CookingCompat.RoastingStick(held);
        help.Add(open);
        if (fire.Ready && world.Api is ICoreClientAPI client)
        {
            var igniters=ObjectCacheUtil.GetOrCreate(client,"betterbonfires:igniters",
                ()=>BlockBehaviorCanIgnite.CanIgniteStacks(client,true).ToArray());
            help.Add(Help("blockhelp-firepit-ignite",null,igniters));
        }
        bool meal=fire.HasMeal(seat);
        if (meal && world.GetBlock(new AssetLocation("game:bowl-red-fired")) is { } bowl)
            help.Add(Help("betterbonfires:help-serve",null,new ItemStack(bowl)));
        if (BonfireEntity.IsVessel(held) && !meal && held!=null)
            help.Add(Help("betterbonfires:help-vessel",null,held));
        if (BonfireEntity.IsStone(held) && fire.Inventory[BonfireEntity.StoneIndex].CanTakeFrom(hand))
        {
            help.Add(Help("betterbonfires:help-stone",null,held!));
            help.Add(Help("betterbonfires:help-bulk","ctrl",held!));
        }
        if (held==null && (!fire.Inventory[0].Empty || !fire.Inventory[1].Empty && fire.StationsEmpty))
        {
            var recover=Help("betterbonfires:help-recover","shift");
            recover.RequireFreeHand=true;
            help.Add(recover);
        }
        if (held==null && (fire.Inventory[0].Empty || fire.Inventory[0].GetRemainingSlotSpace(fire.Inventory[0].Itemstack)>0))
        {
            var fuel=fire.Inventory[0].Itemstack ?? new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!);
            help.Add(Help("blockhelp-firepit-refuel","shift",fuel));
        }
        if (held!=null && !quick && !IsIgniter(held) && fire.Accepts(held,seat))
        {
            bool fuel=fire.UseAsFuel(seat,held,true);
            if (!fuel || fire.Inventory[0].CanTakeFrom(hand))
            {
                help.Add(Help(fuel?"blockhelp-firepit-refuel":"betterbonfires:help-input","shift",held));
                if (fuel || fire.Inventory[2+6*seat].Itemstack?.Block is not BlockCookingContainer)
                    help.Add(Help("betterbonfires:help-bulk","ctrl",held));
            }
            else if (fire.Inventory[0].Itemstack?.Collectible!=held.Collectible && fire.Inventory[0].CanHold(hand))
                help.Add(Help("betterbonfires:help-swap","ctrl",held));
        }
        if (Layout.Rack>0 && !fire.HasRack && fire.StationsEmpty && world.GetItem(new AssetLocation("game:stick")) is { } stick)
        {
            var rack=Help("betterbonfires:help-rack",null,new ItemStack(stick));
            rack.HotKeyCodes=["ctrl","shift"];
            help.Add(rack);
        }
        if (fire.IsHot && held?.Block is BlockWateringCan) help.Add(Help("betterbonfires:help-water",null,held));
        return [..help,..inherited];
    }

    internal static bool IsIgniter(ItemStack? stack) => stack?.Collectible is BlockTorch or ItemFirestarter ||
        stack?.Block?.GetBehavior(typeof(BlockBehaviorCanIgnite),true)!=null;

    internal static bool CanIgniteAt(IWorldAccessor world,EntityAgent actor,BlockPos pos) =>
        actor is not EntityPlayer player || player.Player is { } user && world.Claims.TryAccess(user,pos,EnumBlockAccessFlags.Use);

    public EnumIgniteState OnTryIgniteBlock(EntityAgent byEntity, BlockPos pos, float secondsIgniting)
    {
        if (Find(api.World, pos)?.Ready != true || !CanIgniteAt(api.World,byEntity,pos))
            return EnumIgniteState.NotIgnitablePreventDefault;
        return secondsIgniting > 3 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
    }

    public void OnTryIgniteBlockOver(EntityAgent byEntity, BlockPos pos, float secondsIgniting, ref EnumHandling handling)
    {
        handling = EnumHandling.PreventDefault;
        if (api.Side != EnumAppSide.Server || secondsIgniting < 3) return;
        if (!CanIgniteAt(api.World,byEntity,pos)) return;
        Find(api.World, pos)?.Light();
    }

    public EnumIgniteState OnTryIgniteStack(EntityAgent byEntity, BlockPos pos, ItemSlot slot, float secondsIgniting)
        => Find(api.World, pos)?.IsBurning != true || !CanIgniteAt(api.World,byEntity,pos) ? EnumIgniteState.NotIgnitable :
            secondsIgniting > 2 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;

    public bool EmitsSmoke(BlockPos pos) => Find(api.World, pos)?.IsBurning == true;

    public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
    {
        // BlockEntityContainer already returns the actual fuel, supports and food.
        if (Find(world, pos)?.Building == true)
            return [new ItemStack(world.GetItem(new AssetLocation("game:drygrass"))!)];
        return [];
    }

    public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        => new(world.GetBlock(new AssetLocation($"betterbonfires:bonfire-{Layout.Id}-cold")));

    public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
    {
        base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
        dsc.AppendLine(Lang.Get("betterbonfires:footprint", Layout.RadiusX * 2 + 1, Layout.RadiusZ * 2 + 1, Layout.Capacity));
    }

    // Vanilla forwards only the block position. Keep the actual hit relative
    // to the centre as well, including hits on a long hearth's end cells.
    static BlockSelection Centre(BlockSelection source, Vec3i offset)
    {
        var target=source.AddPosCopy(offset);
        target.HitPosition?.Add(-offset.X,-offset.Y,-offset.Z);
        return target;
    }

    public bool MBOnBlockInteractStart(IWorldAccessor w,IPlayer p,BlockSelection hit,Vec3i off)
        => w.Claims.TryAccess(p,hit.Position,EnumBlockAccessFlags.Use) && OnBlockInteractStart(w,p,Centre(hit,off));
    public bool MBOnBlockInteractStep(float dt,IWorldAccessor w,IPlayer p,BlockSelection hit,Vec3i off)
        => OnBlockInteractStep(dt,w,p,Centre(hit,off));
    public void MBOnBlockInteractStop(float dt,IWorldAccessor w,IPlayer p,BlockSelection hit,Vec3i off)
        => OnBlockInteractStop(dt,w,p,Centre(hit,off));
    public bool MBOnBlockInteractCancel(float dt,IWorldAccessor w,IPlayer p,BlockSelection hit,EnumItemUseCancelReason reason,Vec3i off)
        => OnBlockInteractCancel(dt,w,p,Centre(hit,off),reason);
    public bool MBDoPartialSelection(IWorldAccessor w,BlockPos pos,Vec3i off) => false;
    public ItemStack MBOnPickBlock(IWorldAccessor w,BlockPos pos,Vec3i off) => OnPickBlock(w,pos.AddCopy(off));
    public BlockSounds MBGetSounds(IBlockAccessor ba,BlockSelection hit,ItemStack stack,Vec3i off)
        => GetSounds(ba,Centre(hit,off),stack);
    public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor w,BlockSelection hit,IPlayer p,Vec3i off)
        => GetPlacedBlockInteractionHelp(w,Centre(hit,off),p);
}
