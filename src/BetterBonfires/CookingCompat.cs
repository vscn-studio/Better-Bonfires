using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BetterBonfires;

internal static class CookingCompat
{
    const string Braising="RusticCookery.BlockBehaviorBraising";
    static readonly AssetLocation Firepit=new("game:firepit-cold");

    internal static bool IsDish(ItemStack? stack) => stack?.Block is IInFirepitMeshSupplier &&
        stack.Collectible.Code.Domain=="rusticcookery";

    internal static BlockBehavior? BraisingBehavior(IWorldAccessor world) =>
        world.GetBlock(Firepit)?.BlockBehaviors.FirstOrDefault(b=>b.GetType().FullName==Braising);

    internal static void Install(ICoreAPI api,Harmony harmony)
    {
        if (api.ModLoader.IsModEnabled("stickroast"))
        {
            try
            {
                var find=AccessTools.Method("StickRoast.RoastingStickBehavior:GetBurningFirepit");
                harmony.Patch(find,postfix:new HarmonyMethod(typeof(CookingCompat),nameof(RoastingHeat)));
            }
            catch (Exception ex)
            {
                api.Logger.Warning("[betterbonfires] Stick Roast integration failed: {0}",ex.GetBaseException().Message);
            }
        }
        if (!api.ModLoader.IsModEnabled("rusticcookery")) return;
        try
        {
            var type=AccessTools.TypeByName(Braising) ?? throw new TypeLoadException(Braising);
            var adapt=new HarmonyMethod(typeof(CookingCompat),nameof(SelectStation));
            harmony.Patch(AccessTools.DeclaredMethod(type,nameof(BlockBehavior.OnBlockInteractStart)),transpiler:adapt);
            harmony.Patch(AccessTools.DeclaredMethod(type,nameof(BlockBehavior.GetPlacedBlockInteractionHelp)),transpiler:adapt);
        }
        catch (Exception ex)
        {
            api.Logger.Warning("[betterbonfires] Rustic Cookery integration failed: {0}",ex.GetBaseException().Message);
        }
    }

    internal static bool RoastingStick(ItemStack? stack) =>
        stack?.Item?.Code is { Domain:"stickroast",Path:"roastingstick" };

    static void RoastingHeat(EntityAgent byEntity,BlockSelection? blockSel,ref BlockEntityFirepit? __result)
    {
        if (__result!=null || blockSel==null) return;
        var world=byEntity.World;
        var pos=blockSel.Position;
        if (world.BlockAccessor.GetBlock(pos) is BonfirePart part)
        {
            if (part.Controller(world,pos,out var centre)==null) return;
            pos=centre;
        }
        if (world.BlockAccessor.GetBlockEntity(pos) is BonfireEntity { IsBurning:true } fire)
            __result=fire.StationFor(fire.Aim(blockSel.FullPosition.Sub(pos.X,pos.InternalY,pos.Z)));
    }

    // Resolve the hit before Rustic Cookery checks the entity type. Its own
    // tongs, ingredient validation and recipe steps then operate on this row.
    static IEnumerable<CodeInstruction> SelectStation(IEnumerable<CodeInstruction> instructions,MethodBase original)
    {
        var hit=Array.FindIndex(original.GetParameters(),p=>p.ParameterType==typeof(BlockSelection));
        if (hit<0) throw new MissingMemberException(original.Name);
        foreach (var code in instructions)
        {
            yield return code;
            if (code.operand is MethodInfo { Name:nameof(IBlockAccessor.GetBlockEntity) } method &&
                method.ReturnType==typeof(BlockEntity))
            {
                yield return new CodeInstruction(OpCodes.Ldarg,hit+1);
                yield return CodeInstruction.Call(typeof(CookingCompat),nameof(AtHit));
            }
        }
    }

    static BlockEntity? AtHit(BlockEntity? entity,BlockSelection selection) => entity is BonfireEntity fire
        ? fire.StationFor(fire.Aim(selection.HitPosition)) : entity;
}
