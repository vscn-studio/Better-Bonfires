using System.Text;
using BetterBonfires.Application;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires;

// Restrict the extra HUD line to a face heated by a nearby hearth.
public sealed class RockInfo(Block block) : BlockBehavior(block)
{
    public override string GetPlacedBlockInfo(IWorldAccessor world,BlockPos pos,IPlayer forPlayer)
    {
        foreach (var source in world.Api.ModLoader.GetModSystem<BonfireSystem>().HeatedSources)
        {
            int c=source.ReadingAt(pos);
            if (c!=0)
                return Lang.Get(c>0 ? "betterbonfires:face-ready" : "betterbonfires:face-warming",Math.Abs(c))+"\n";
        }
        return "";
    }
}

// Native, stone-ring and custom fires all report to one server simulation.
// A multiblock registers its controller only.
public sealed class RockHeater(BlockEntity entity) : BlockEntityBehavior(entity)
{
    RockHeating? heating;
    HashSet<RockHeater>? active;
    internal readonly List<BlockPos> Faces=[];
    int[] readings=[];
    int summary;

    public override void Initialize(ICoreAPI api,JsonObject properties)
    {
        base.Initialize(api,properties);
        active=api.ModLoader.GetModSystem<BonfireSystem>().HeatedSources;
        if (readings.Length>0) active.Add(this);
        if (api.Side!=EnumAppSide.Server) return;
        heating=api.ModLoader.GetModSystem<BonfireSystem>().Heating;
        heating?.Sources.Add(this);
    }

    public override void OnBlockRemoved()
    {
        heating?.Sources.Remove(this);
        active?.Remove(this);
    }
    public override void OnBlockUnloaded() => OnBlockRemoved();

    // At most a 5 x 5 x 3 area even for a beacon. The low byte identifies
    // the face, the signed high bits are degrees (negative while warming).
    internal int Offset(BlockPos p) => (p.Y-Pos.Y)*25+(p.Z-Pos.Z+2)*5+(p.X-Pos.X+2);
    internal int ReadingAt(BlockPos p)
    {
        if (Pos.dimension!=p.dimension || Math.Abs(p.X-Pos.X)>2 || Math.Abs(p.Z-Pos.Z)>2 ||
            p.Y<Pos.Y || p.Y>Pos.Y+2) return 0;
        int offset=Offset(p);
        foreach (int value in readings)
            if ((value&255)==offset) return value>>8;
        return 0;
    }

    void Update(int[] values,int best)
    {
        readings=values;
        summary=best;
        if (readings.Length>0) active?.Add(this);
        else active?.Remove(this);
    }

    internal void SetReadings(List<int> values,int best)
    {
        if (summary==best && (readings.Length==0 && values.Count==0 || readings.SequenceEqual(values))) return;
        Update(values.ToArray(),best);
        Blockentity.MarkDirty();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        if (summary==0) return;
        tree.SetInt("bbRockC",summary);
        tree["bbFaces"]=new IntArrayAttribute(readings);
    }

    public override void FromTreeAttributes(ITreeAttribute tree,IWorldAccessor world)
    {
        if (world.Side!=EnumAppSide.Client) return;
        Update((tree["bbFaces"] as IntArrayAttribute)?.value ?? [],tree.GetInt("bbRockC"));
    }

    public override void GetBlockInfo(IPlayer forPlayer,StringBuilder dsc)
    {
        if (summary!=0) dsc.AppendLine(Lang.Get(summary>0 ? "betterbonfires:rock-ready" : "betterbonfires:rock-warming",Math.Abs(summary)));
    }
}

internal sealed class RockHeating : IDisposable
{
    readonly ICoreServerAPI api;
    readonly long listener;
    internal readonly HashSet<RockHeater> Sources=[];
    sealed class Surface(BlockPos pos,Block block,RockProfile profile)
    {
        internal readonly BlockPos Position=pos;
        internal readonly int BlockId=block.Id;
        internal readonly bool Cracked=block.Code.Path.StartsWith("crackedrock-",StringComparison.Ordinal);
        internal readonly RockHeat Heat=new(profile);
        internal float Target=20;
        internal ItemStack? Can;
        internal float LastStep, Watered;
    }
    readonly Dictionary<BlockPos,Surface> surfaces=[];
    readonly List<int> readings=[];

    internal RockHeating(ICoreServerAPI api)
    {
        this.api=api;
        listener=api.Event.RegisterGameTickListener(Tick,2000);
        api.Event.DidBreakBlock+=Broken;
        api.Event.DidPlaceBlock+=Placed;
    }

    void Broken(IServerPlayer player,int oldId,BlockSelection selection) => surfaces.Remove(selection.Position);
    void Placed(IServerPlayer player,int oldId,BlockSelection selection,ItemStack stack)
    {
        if (stack?.Block?.IsLiquid()!=true) surfaces.Remove(selection.Position);
    }

    public void Dispose()
    {
        api.Event.UnregisterGameTickListener(listener);
        api.Event.DidBreakBlock-=Broken;
        api.Event.DidPlaceBlock-=Placed;
        Sources.Clear();
        surfaces.Clear();
    }

    // Heat belongs to the exposed rock, so a second fire cannot give it two
    // ticks or a second roll. Residual heat dissipates even after fire removal.
    internal void Tick(float dt)
    {
        foreach (var source in Sources)
        {
            float temperature=source.Blockentity switch
            {
                BonfireEntity { IsBurning:true } bed => bed.furnaceTemperature,
                BlockEntityFirepit { IsBurning:true } pit => pit.furnaceTemperature,
                _ => 0
            };
            if (temperature>100)
            {
                source.Faces.Clear();
                Radiate(source,temperature);
            }
        }
        var ba=api.World.BlockAccessor;
        foreach (var (pos,surface) in surfaces)
        {
            surface.Heat.Tick(surface.Target,Math.Clamp(dt,0,5));
            if (ba.GetBlock(pos).Id!=surface.BlockId || surface.Heat.Temperature<25 && surface.Target<=20)
                surfaces.Remove(pos);
            surface.Target=20;
        }
        foreach (var source in Sources) Publish(source);
    }

    void Publish(RockHeater source)
    {
        readings.Clear();
        int best=0;
        for (int i=source.Faces.Count-1;i>=0;i--)
        {
            var pos=source.Faces[i];
            if (!surfaces.TryGetValue(pos,out var surface) || !ReferenceEquals(surface.Position,pos))
            {
                source.Faces.RemoveAt(i);
                continue;
            }
            if (surface.Heat.Temperature<100) continue;
            bool ready=surface.Cracked ? surface.Heat.CanSplit(true) : surface.Heat.Ready;
            int c=(int)surface.Heat.Temperature;
            // A cooler slate face can be ready before hotter granite.
            if (ready ? c>best : best<=0 && c>-best) best=ready ? c : -c;
            readings.Add(((ready ? c : -c)<<8)|source.Offset(pos));
        }
        source.SetReadings(readings,best);
    }

    static RockProfile? Profile(Block block)
    {
        if (block.Code is not { Domain:"game" } code || block.Variant?["rock"] is not { } rock ||
            code.Path!="rock-"+rock && code.Path!="crackedrock-"+rock) return null;
        return RockProfile.For(rock);
    }

    void Radiate(RockHeater source,float fire)
    {
        var ba=api.World.BlockAccessor;
        var bed=source.Block as BonfireBlock;
        int rx=bed?.RadiusX ?? 0,rz=bed?.RadiusZ ?? 0;
        var origin=source.Pos;
        var pos=origin.Copy();
        for(int x=-rx-1;x<=rx+1;x++)
        for(int z=-rz-1;z<=rz+1;z++)
        {
            int dx=x-Math.Clamp(x,-rx,rx), dz=z-Math.Clamp(z,-rz,rz);
            int horizontal=dx*dx+dz*dz;
            // No negative Y. Only the first surface intercepts the upward plume.
            for(int y=horizontal==0 ? 1 : 0;y<=(horizontal==0 ? 2 : 1);y++)
            {
                pos.Set(origin.X+x,origin.Y+y,origin.Z+z);
                if (ba.GetBlock(pos,BlockLayersAccess.Fluid).IsLiquid()) break;
                var block=ba.GetBlock(pos);
                if (block.Id==0) continue;
                if (Profile(block) is { } profile && Exposed(ba,pos,dx,y,dz))
                {
                    if (!surfaces.TryGetValue(pos,out var surface) || surface.BlockId!=block.Id)
                    {
                        var key=pos.Copy();
                        surfaces[key]=surface=new Surface(key,block,profile);
                    }
                    float target=RockHeat.Equilibrium(fire,horizontal,y,bed?.Layout.HeatFactor ?? 1);
                    surface.Target=Math.Max(surface.Target,target);
                    source.Faces.Add(surface.Position);
                }
                if (horizontal==0) break;
            }
        }
    }

    static bool Exposed(IBlockAccessor ba,BlockPos pos,int dx,int y,int dz)
    {
        if (dx==0 && dz==0) return true;
        // A side face one block up needs an open path above the fire or below
        // the target. A corner needs an open side as well.
        if (y==1 && ba.GetBlock(pos.DownCopy()).Id!=0 && ba.GetBlock(pos.AddCopy(-dx,0,-dz)).Id!=0) return false;
        return dx==0 || dz==0 || ba.GetBlock(pos.AddCopy(-dx,0,0)).Id==0 || ba.GetBlock(pos.AddCopy(0,0,-dz)).Id==0;
    }

    // Let the game perform the transfer, access checks, stack split, and water
    // placement. Remember the liquid before the container becomes empty.
    internal readonly record struct Pour(RockHeating? Heating,IPlayer Player,BlockPos Pos,BlockFacing Face,float Litres,float Celsius);
    internal static void BeforeSpill(BlockLiquidContainerBase __instance,ItemSlot containerSlot,
        EntityAgent byEntity,BlockSelection blockSel,out Pour __state)
    {
        __state=default;
        if (byEntity.Api is not ICoreServerAPI server || byEntity is not EntityPlayer { Player: { } player } ||
            server.ModLoader.GetModSystem<BonfireSystem>().Heating is not { } heating ||
            !heating.surfaces.ContainsKey(blockSel.Position) || containerSlot.Itemstack is not { } container) return;
        var content=__instance.GetContent(container);
        if (content?.Collectible.Code is not { Domain:"game",Path:"waterportion" or "saltwaterportion" or "boilingwaterportion" } code) return;
        float litres=__instance.GetCurrentLitres(container);
        float water=code.Path=="boilingwaterportion" ? 100 : Math.Clamp(content.Collectible.GetTemperature(server.World,content),0,100);
        __state=new Pour(heating,player,blockSel.Position.Copy(),blockSel.Face,litres,water);
    }

    internal static void AfterSpill(bool __result,Pour __state)
    {
        if (__result && __state.Litres>0) __state.Heating?.Quench(__state);
    }

    // Watering cans measure flow in seconds. Let the original interaction
    // consume water and handle refilling, particles and the centre firepit.
    internal static void BeforeWatering(BlockWateringCan __instance,ItemSlot slot,EntityAgent byEntity,
        out (float Water,float Step) __state)
    {
        __state=byEntity.Api?.Side==EnumAppSide.Server && slot.Itemstack is { } can &&
            can.TempAttributes.GetInt("refilled")==0
            ? (__instance.GetRemainingWateringSeconds(can),can.TempAttributes.GetFloat("secondsUsed")) : default;
    }

    internal static void AfterWatering(BlockWateringCan __instance,ItemSlot slot,EntityAgent byEntity,
        BlockSelection blockSel,float secondsUsed,(float Water,float Step) __state)
    {
        if (__state.Water<=0 || blockSel==null || slot.Itemstack is not { } can ||
            byEntity is not EntityPlayer { Player: { } player, Api: ICoreServerAPI server }) return;
        float dt=__state.Water-Math.Max(0,__instance.GetRemainingWateringSeconds(can));
        if (!(dt>0)) return;
        var world=server.World;
        var ba=world.BlockAccessor;
        var pos=blockSel.Position;
        if (ba.GetBlock(pos) is BonfirePart part && part.Controller(world,pos,out var centre)!=null)
        {
            if (world.Claims.TryAccess(player,pos,EnumBlockAccessFlags.Use) &&
                world.Claims.TryAccess(player,centre,EnumBlockAccessFlags.Use))
                ba.GetBlockEntity(centre)?.GetBehavior<BEBehaviorTemperatureSensitive>()?.OnWatered(dt);
            return;
        }
        var heating=server.ModLoader.GetModSystem<BonfireSystem>().Heating;
        if (heating==null || !heating.surfaces.TryGetValue(pos,out var surface) || surface.Heat.Temperature<100) return;
        // A new press or moving the stream to another block starts a fresh pour.
        if (surface.Can!=can || __state.Step==0 || surface.LastStep!=__state.Step) surface.Watered=0;
        surface.Can=can;
        surface.LastStep=secondsUsed;
        surface.Watered+=dt;
        if (surface.Watered<1.5f) return;
        surface.Watered=0;
        heating.Quench(new Pour(heating,player,pos,blockSel.Face,5,20));
    }

    void Quench(Pour pour)
    {
        var world=api.World;
        var pos=pour.Pos;
        var ba=world.BlockAccessor;
        var block=ba.GetBlock(pos);
        if (!surfaces.TryGetValue(pos,out var surface) || block.Id!=surface.BlockId ||
            !world.Claims.TryAccess(pour.Player,pos,EnumBlockAccessFlags.BuildOrBreak) ||
            api.ModLoader.GetModSystem<ModSystemBlockReinforcement>()?.IsReinforced(pos)==true) return;
        surfaces.Remove(pos);
        foreach (var source in Sources)
            if (source.ReadingAt(pos)!=0) Publish(source);
        if (surface.Heat.Temperature<100) return;
        world.PlaySoundAt(new AssetLocation("game:sounds/effect/extinguish"),pos,-.5,null);
        var steam=pos.ToVec3d().Add(.5,.5,.5).Add(pour.Face.Normald*.56);
        world.SpawnParticles(Math.Min(18,4*pour.Litres),ColorUtil.ToRgba(110,226,230,235),
            steam,steam,new Vec3f(-.23f,.35f,-.23f),new Vec3f(.23f,1.2f,.23f),.65f,0,.45f);
        var result=surface.Heat.Quench(pour.Litres,pour.Celsius,surface.Cracked,world.Rand.NextDouble());
        if (result==Fracture.Break)
        {
            // Fracture is environmental damage. Creative block removal normally
            // suppresses every drop. Keep the claim/reinforcement checks above,
            // then let the block run its own break and drop logic exactly once.
            ba.BreakBlock(pos,pour.Player.WorldData.CurrentGameMode==EnumGameMode.Creative ? null : pour.Player);
        }
        else if (result==Fracture.Crack &&
            world.GetBlock(new AssetLocation("game","crackedrock-"+block.Variant["rock"])) is { Id:>0 } replacement)
        {
            ba.SetBlock(replacement.Id,pos);
            ba.TriggerNeighbourBlockUpdate(pos);
            world.PlaySoundAt(new AssetLocation("game:sounds/block/rock-break-pickaxe"),pos,-.5,null);
        }
    }
}
