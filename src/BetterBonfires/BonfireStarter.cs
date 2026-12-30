using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires;

// ItemDryGrass still creates game:firepit-construct1. Only this first stage
// offers a choice. Leave all later vanilla stages and pit kilns alone.
public sealed class BonfireStarter : BlockFirepit, IHandBookPageCodeProvider
{
    internal const string Guide = "betterbonfires:start";
    public string HandbookPageCodeForStack(IWorldAccessor world, ItemStack stack) => Guide;

    public override void OnLoaded(ICoreAPI api)
    {
        base.OnLoaded(api);
        PlacedPriorityInteract = true;
        if (!BlockEntityBehaviors.Any(b => b.Name == "BetterBonfirePlan"))
            BlockEntityBehaviors = [..BlockEntityBehaviors, new BlockEntityBehaviorType { Name = "BetterBonfirePlan" }];
    }

    public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
    {
        if (BonfireBlock.IsIgniter(byPlayer.InventoryManager.ActiveHotbarSlot.Itemstack)) return false;
        var pos = blockSel.Position;
        var plan = world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BonfirePlan>();
        if (plan == null || !plan.TryUse(byPlayer.InventoryManager.ActiveHotbarSlot, byPlayer, out var error,byPlayer.Entity.Controls.CtrlKey))
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        if (error != null && byPlayer is IServerPlayer player)
            player.SendIngameError("betterbonfires-"+error, Lang.GetL(player.LanguageCode, "betterbonfires:"+error));
        return true;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world,BlockSelection hit,IPlayer player)
    {
        if (IsFirewoodPile(world,hit.Position.DownCopy())) return base.GetPlacedBlockInteractionHelp(world,hit,player);
        var choose=BonfireBlock.Help("betterbonfires:choose");
        choose.RequireFreeHand=true;
        return [choose,BonfireBlock.Help("betterbonfires:help-build"),BonfireBlock.Help("betterbonfires:help-bulk","ctrl")];
    }

    public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
    {
        var plan = world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BonfirePlan>();
        if (plan == null || IsFirewoodPile(world,pos.DownCopy())) return base.GetPlacedBlockInfo(world,pos,forPlayer);
        if (plan.Selected=="ring") return Lang.Get("betterbonfires:ring-plan");
        if (plan.Selected=="vanilla") return Lang.Get("betterbonfires:plan-vanilla");
        if (plan.Selected=="auto") return Lang.Get("betterbonfires:plan-help");
        var d=Design.All[plan.Selected];
        return Lang.Get("betterbonfires:plan-choice",Lang.Get($"betterbonfires:block-bonfire-{d.Id}-cold"),d.BuildCost);
    }
}

public sealed class BonfirePlan(BlockEntity entity) : BlockEntityBehavior(entity)
{
    internal static readonly string[] Choices = ["twigs","roast","tripod","hearth","mess","kiln","beacon","vanilla","ring","auto"];
    public string Selected { get; private set; } = "auto";

    internal static int Facing(IPlayer? player)
    {
        if (player?.Entity?.Pos is not { } pos) return 0;
        var look=pos.GetViewVector();
        return Math.Abs(look.X)>Math.Abs(look.Z) ? (look.X>0 ? 3 : 1) : (look.Z>0 ? 2 : 0);
    }

    // Only persist the design. The builder can walk to the other side of
    // the tinder before committing the first piece of fuel.
    public string? Choose(string choice)
    {
        if (Api.Side!=EnumAppSide.Server || !Choices.Contains(choice) ||
            Blockentity is not BlockEntityFirepit pit || !pit.Inventory.Empty ||
            BlockFirepit.IsFirewoodPile(Api.World,Pos.DownCopy())) return "build-failed";
        Selected=choice;
        Blockentity.MarkDirty();
        return null;
    }

    BonfireBlock? Resolve(string design, int turns, IPlayer? player, out string? error)
    {
        error=null;
        string id=Design.All[design].VariantId(turns);
        if (Api.World.GetBlock(new AssetLocation($"betterbonfires:bonfire-{id}-cold")) is not BonfireBlock target)
        {
            error="build-failed";
            return null;
        }
        string failure="";
        if (target.CheckFootprint(Api.World,player,Pos,ref failure)) return target;
        error=failure switch { "claimed" => "build-claimed", "requiresolidground" => "require-solid", _ => "build-space" };
        return null;
    }

    public static string DefaultDesign(Fuel fuel) => fuel.Shape switch
    {
        "tripod" => "twigs", "roast" => "roast", "kiln" => "kiln", _ => "tripod"
    };

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        tree.SetString("betterbonfiresPlan",Selected);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        string value = tree.GetString("betterbonfiresPlan","auto");
        Selected = Choices.Contains(value) ? value : "auto";
    }

    // Returning false delegates to the original BlockFirepit, including the
    // charcoal pit on a firewood pile and construction materials from other mods.
    public bool TryUse(ItemSlot hand, IPlayer? player, out string? error,bool bulk=false)
    {
        error = null;
        var world = Api.World;
        var ba = world.BlockAccessor;
        if (ba.GetBlock(Pos) is not BonfireStarter || ba.GetBlockEntity(Pos) != Blockentity ||
            BlockFirepit.IsFirewoodPile(world,Pos.DownCopy()) ||
            Blockentity is not BlockEntityFirepit pit || !pit.Inventory.Empty) return false;
        if (player != null && !world.Claims.TryAccess(player,Pos,EnumBlockAccessFlags.Use)) return true;
        if (hand.Empty)
        {
            if (Api is ICoreClientAPI client)
                new PlanDialog(client,Pos.Copy(),Selected).OpenOnce(client);
            return true;
        }
        var fuel = BonfireEntity.ResolveFuel(world,Pos,hand.Itemstack);
        if (Selected is "vanilla" or "ring" || fuel == null) return false;
        if (Api.Side != EnumAppSide.Server) return true;
        var design = Selected == "auto" ? DefaultDesign(fuel) : Selected;
        if (hand.Itemstack.Collectible.MaxStackSize<Design.All[design].BuildCost)
        {
            error="build-small-stack";
            return true;
        }
        // Validate the actual footprint on the server before consuming fuel.
        int turns = Facing(player);
        var target=Resolve(design,turns,player,out error);
        if (target==null) return true;
        var pos = Pos.Copy();
        var original = Block.Id;
        ba.SetBlock(target.Id,pos);
        if (ba.GetBlockEntity(pos) is BonfireEntity be)
        {
            error = be.StartBuilding(hand,player,turns,bulk);
            if (error == null) return true;
        }
        else error = "build-failed";
        // Keep the tinder and the choice if the transfer could not start.
        ba.SetBlock(original,pos);
        var restored = ba.GetBlockEntity(pos)?.GetBehavior<BonfirePlan>();
        if (restored != null)
        {
            restored.Selected = Selected;
            restored.Blockentity.MarkDirty();
        }
        return true;
    }
}
