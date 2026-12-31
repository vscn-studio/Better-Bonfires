// Adapted with permission from HansJack's Seraph Living Survival Simulation
// (94d974b, NativeStoneFirepit.cs). Model copyright KitamuraEri. See ASSET-CREDITS.md.
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires;

// Exchanging the block preserves the vanilla firepit, its inventory and
// temperature. This behavior follows it from the tinder stage through relights.
public sealed class StoneMaterial(BlockEntity entity) : BlockEntityBehavior(entity)
{
    public string? Code { get; set; }
    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if(Code!=null) tree.SetString("betterbonfiresStone",Code);
    }
    public override void FromTreeAttributes(ITreeAttribute tree,IWorldAccessor world)
        => Code=tree.GetString("betterbonfiresStone");
}

public sealed class UpgradeableFirepit : BlockFirepit
{
    public const int Required=12;
    static bool Loose(ItemStack? stack) => stack?.Item?.Code is {Domain:"game"} code &&
        (code.Path.StartsWith("stone-",StringComparison.Ordinal) || code.Path.StartsWith("rock-",StringComparison.Ordinal));

    public override bool OnBlockInteractStart(IWorldAccessor world,IPlayer player,BlockSelection selection)
    {
        var hand=player.InventoryManager.ActiveHotbarSlot;
        if(BonfireBlock.IsIgniter(hand.Itemstack)) return false;
        if(!player.Entity.Controls.ShiftKey || !Loose(hand.Itemstack))
            return base.OnBlockInteractStart(world,player,selection);
        if(!world.Claims.TryAccess(player,selection.Position,EnumBlockAccessFlags.BuildOrBreak) ||
           !world.Claims.TryAccess(player,selection.Position,EnumBlockAccessFlags.Use)) return false;
        if(world.Side==EnumAppSide.Client) return true;
        string? error=Install(world,selection.Position,hand,player.WorldData.CurrentGameMode==EnumGameMode.Creative);
        if(error!=null && player is IServerPlayer sp)
            sp.SendIngameError("betterbonfires-"+error,Lang.GetL(sp.LanguageCode,"betterbonfires:"+error));
        return true;
    }

    public string? Install(IWorldAccessor world,BlockPos pos,ItemSlot hand,bool creative)
    {
        var ba=world.BlockAccessor;
        if(world.Side!=EnumAppSide.Server || ba.GetBlock(pos)!=this ||
            ba.GetBlockEntity(pos) is not BlockEntityFirepit pit || pit.GetBehavior<StoneMaterial>() is not { } ring)
            return "build-failed";
        if(pit.IsBurning || Variant["burnstate"]=="lit") return "ring-hot";
        if(!Loose(hand.Itemstack) || hand.StackSize<Required) return "ring-count";
        if(world.GetBlock(new AssetLocation("betterbonfires","stonefirepit-"+Variant["burnstate"])) is not StoneFirepit target)
            return "build-failed";
        var material=hand.Itemstack!.Collectible.Code.ToString();
        ba.ExchangeBlock(target.Id,pos);
        if(ba.GetBlock(pos)!=target || ba.GetBlockEntity(pos)!=pit) return "build-failed";
        if(!creative)
        {
            hand.TakeOut(Required);
            hand.MarkDirty();
            ring.Code=material;
        }
        pit.MarkDirty(true);
        world.PlaySoundAt(new AssetLocation("game:sounds/block/loosestone1"),pos,-.5,null);
        return null;
    }

    public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world,BlockSelection hit,IPlayer player)
    {
        var help=base.GetPlacedBlockInteractionHelp(world,hit,player);
        var held=player.InventoryManager.ActiveHotbarSlot.Itemstack;
        if(!Loose(held) || Variant["burnstate"]=="lit") return help;
        return [..help,new WorldInteraction{ActionLangCode="betterbonfires:ring-help",HotKeyCode="shift",
            MouseButton=EnumMouseButton.Right,Itemstacks=[new ItemStack(held!.Item!,Required)]}];
    }
}

public sealed class StoneFirepit : BlockFirepit, IHandBookPageCodeProvider
{
    public string HandbookPageCodeForStack(IWorldAccessor world, ItemStack stack) => BonfireStarter.Guide;
    public override bool OnBlockInteractStart(IWorldAccessor world,IPlayer player,BlockSelection selection)
        => !BonfireBlock.IsIgniter(player.InventoryManager.ActiveHotbarSlot.Itemstack) &&
            base.OnBlockInteractStart(world,player,selection);

    readonly object meshLock=new();
    MeshData? ringMesh;
    internal MeshData? RingMesh(ICoreClientAPI api,ITesselatorAPI tesselator)
    {
        lock(meshLock)
        {
            if(ringMesh!=null) return ringMesh;
            var ring=Vintagestory.API.Common.Shape.TryGet(api,new AssetLocation("betterbonfires:shapes/block/stonefirepit-ring.json"));
            if(ring==null) return null;
            tesselator.TesselateShape(this,ring,out ringMesh);
            return ringMesh;
        }
    }
    public override void OnLoaded(ICoreAPI api)
    {
        // Use the installed game's firepit definitions, including particle
        // changes and emitter behaviors applied by Real Smoke.
        var native=api.World.GetBlock(new AssetLocation("game","firepit-"+Variant["burnstate"]))!;
        ParticleProperties=native.ParticleProperties?.Select(p=>p.Clone()).ToArray();
        BlockEntityBehaviors=native.BlockEntityBehaviors;
        base.OnLoaded(api);
        // Some packs already add the braising interaction via a JSON patch.
        if (CookingCompat.BraisingBehavior(api.World) is { } braising && GetBehavior(braising.GetType(),false)==null)
            BlockBehaviors=[braising,..BlockBehaviors];
    }

    public override ItemStack OnPickBlock(IWorldAccessor world,BlockPos pos)
        => new(world.GetBlock(new AssetLocation("betterbonfires:stonefirepit-cold"))!);

    public override ItemStack[] GetDrops(IWorldAccessor world,BlockPos pos,IPlayer player,float dropQuantityMultiplier=1)
    {
        var drops=base.GetDrops(world,pos,player,dropQuantityMultiplier) ?? [];
        var code=world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<StoneMaterial>()?.Code;
        if(code==null || world.GetItem(new AssetLocation(code)) is not { } item) return drops;
        return [..drops,new ItemStack(item,UpgradeableFirepit.Required)];
    }
}

// Only extend native rendering, heating and burn duration for the upgraded block.
// The original mesh, including the cooking pot and spit, stays untouched.
internal sealed class StoneFirepitHooks : IDisposable
{
    const string Id="betterbonfires.stonefirepit";
    static readonly object Gate=new();
    static int owners;
    static readonly Harmony Harmony=new(Id);
    bool installed;

    internal StoneFirepitHooks(ICoreAPI api)
    {
        lock(Gate)
        {
            if(owners==0)
            {
                try
                {
                    Harmony.Patch(AccessTools.PropertyGetter(typeof(BlockEntityFirepit),"BurnDurationModifier"),
                        postfix:new HarmonyMethod(typeof(StoneFirepitHooks),nameof(Duration)));
                    Harmony.Patch(AccessTools.Method(typeof(BlockEntityFirepit),nameof(BlockEntityFirepit.changeTemperature)),
                        prefix:new HarmonyMethod(typeof(StoneFirepitHooks),nameof(Heating)));
                    Harmony.Patch(AccessTools.Method(typeof(BlockEntityFirepit),nameof(BlockEntityFirepit.OnTesselation)),
                        postfix:new HarmonyMethod(typeof(StoneFirepitHooks),nameof(RenderRing)));
                    Harmony.Patch(AccessTools.Method(typeof(BlockLiquidContainerBase),"SpillContents"),
                        prefix:new HarmonyMethod(typeof(RockHeating),nameof(RockHeating.BeforeSpill)),
                        postfix:new HarmonyMethod(typeof(RockHeating),nameof(RockHeating.AfterSpill)));
                    Harmony.Patch(AccessTools.Method(typeof(BlockWateringCan),nameof(BlockWateringCan.OnHeldInteractStep)),
                        prefix:new HarmonyMethod(typeof(RockHeating),nameof(RockHeating.BeforeWatering)),
                        postfix:new HarmonyMethod(typeof(RockHeating),nameof(RockHeating.AfterWatering)));
                    CookingCompat.Install(api,Harmony);
                }
                catch { Harmony.UnpatchAll(Id); throw; }
            }
            owners++;
            installed=true;
        }
    }

    static void Duration(BlockEntityFirepit __instance,ref float __result)
    {
        if(__instance.Block is StoneFirepit) __result*=1+Core.Design.NativeRingPercent/100f;
    }

    // Scale only the thermal step. The native cooking timer still sees real seconds.
    static void Heating(BlockEntityFirepit __instance,float __0,float __1,ref float __2)
    {
        if (__instance.Block is not StoneFirepit || __0>=__1) return;
        bool vessel=__1==__instance.furnaceTemperature &&
            BonfireEntity.IsCrucible(__instance.inputSlot.Itemstack ?? __instance.outputSlot.Itemstack);
        __2*=1+Core.Design.HeatingBonus(vessel);
    }

    static void RenderRing(BlockEntityFirepit __instance,ITerrainMeshPool mesher,ITesselatorAPI tesselator)
    {
        if(__instance.Block is not StoneFirepit block || __instance.Api is not ICoreClientAPI api) return;
        if(block.RingMesh(api,tesselator) is { } ring) mesher.AddMeshData(ring);
    }

    public void Dispose()
    {
        lock(Gate)
        {
            if(!installed) return;
            installed=false;
            if(--owners==0) Harmony.UnpatchAll(Id);
        }
    }
}
