using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.MathTools;
using ProtoBuf;

namespace BetterBonfires;

[ProtoContract]
public sealed class PlanChoice
{
    [ProtoMember(1)] public int X { get; set; }
    [ProtoMember(2)] public int Y { get; set; }
    [ProtoMember(3)] public int Z { get; set; }
    [ProtoMember(4)] public string Design { get; set; } = "";
}

public sealed class BonfireSystem : ModSystem
{
    StoneFirepitHooks? stoneHooks;
    internal RockHeating? Heating { get; private set; }
    internal readonly HashSet<RockHeater> HeatedSources=[];
    internal ExtraInfo? Hud { get; private set; }
    public override void StartClientSide(Vintagestory.API.Client.ICoreClientAPI api)
    {
        Hud=ExtraInfo.Connect(api);
        CookUiCompat.Connect(api);
    }

    public override void Dispose()
    {
        stoneHooks?.Dispose();
        Heating?.Dispose();
        HeatedSources.Clear();
        base.Dispose();
    }

    public override void Start(ICoreAPI api)
    {
        api.RegisterBlockClass("BetterUpgradeableFirepit",typeof(UpgradeableFirepit));
        api.RegisterBlockClass("BetterStoneFirepit",typeof(StoneFirepit));
        api.RegisterBlockEntityBehaviorClass("BetterStoneMaterial",typeof(StoneMaterial));
        api.RegisterBlockEntityBehaviorClass("BetterRockHeater",typeof(RockHeater));
        api.RegisterBlockBehaviorClass("BetterRockInfo",typeof(RockInfo));
        stoneHooks=new StoneFirepitHooks(api);
        api.Network.RegisterChannel("betterbonfires").RegisterMessageType<PlanChoice>();
        api.RegisterBlockClass("BetterBonfireStarter", typeof(BonfireStarter));
        api.RegisterBlockEntityBehaviorClass("BetterBonfirePlan", typeof(BonfirePlan));
        api.RegisterBlockClass("BetterBonfire", typeof(BonfireBlock));
        api.RegisterBlockClass("BetterBonfirePart", typeof(BonfirePart));
        api.RegisterBlockEntityClass("BetterBonfire", typeof(BonfireEntity));
    }

    internal static bool MayUse(IWorldAccessor world,BlockPos pos,IPlayer player,EnumBlockAccessFlags flags)
    {
        // 1.22.x exposes the engine's actual block reach test via this wrapper.
#pragma warning disable CS0618
        return new BlockEntity.CachedAccessPerms(world,pos,player).IsInteractingPlayerAllowedTo(flags,true,"betterbonfires");
#pragma warning restore CS0618
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        Heating=new RockHeating(api);
        api.Network.GetChannel("betterbonfires").SetMessageHandler<PlanChoice>((player, msg) =>
        {
            var pos=new BlockPos(msg.X,msg.Y,msg.Z,player.Entity.Pos.Dimension);
            var world=api.World;
            if (!MayUse(world,pos,player,EnumBlockAccessFlags.BuildOrBreak) ||
                world.BlockAccessor.GetBlock(pos) is not BonfireStarter) return;
            var plan=world.BlockAccessor.GetBlockEntity(pos)?.GetBehavior<BonfirePlan>();
            if(plan?.Choose(msg.Design) is string error)
                player.SendIngameError("betterbonfires-"+error,Vintagestory.API.Config.Lang.GetL(player.LanguageCode,"betterbonfires:"+error));
        });
    }

    public override void AssetsFinalize(ICoreAPI api)
    {
        if (api.Side != EnumAppSide.Server) return;
        foreach (var d in Design.All.Values)
        foreach (var id in new[]{d.Id,d.VariantId(1)}.Distinct())
        foreach (var phase in new[] { "cold", "lit", "embers" })
        {
            string code = $"betterbonfires:bonfire-{id}-{phase}";
            if (api.World.GetBlock(new AssetLocation(code)) is not BonfireBlock block ||
                block.EntityClass != "BetterBonfire" || block.Shape?.Base?.Path != $"block/bonfire/{d.Id}")
                throw new InvalidOperationException($"Missing bonfire registration {code}");
        }
        api.Logger.Notification("[betterbonfires] Loaded {0} designs with cold, burning and ember states.", Design.All.Count);
    }
}
