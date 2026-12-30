using System.Text;
using BetterBonfires.Application;
using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireEntity : BlockEntityDisplay, IFirePit, IHeatSource, ITemperatureSensitive
{
    // The slot indices never depend on the block variant so a state exchange
    // and inventory deserialisation before Initialize both use the same schema.
    const int MaxCells = 4;
    internal const int StoneIndex = 2 + MaxCells * 6;
    internal const int AshIndex = StoneIndex+1;
    readonly InventoryGeneric inventory;
    Item? slssAsh;
    internal bool HasAshSlot => slssAsh!=null || !inventory[AshIndex].Empty;
    public BonfireEntity()
    {
        inventory = new InventoryGeneric(AshIndex+1,"betterbonfires",null,null,
            (index,inv)=>index==AshIndex ? new ItemSlotOutput(inv){MaxSlotStackSize=64} : new HearthSlot(inv,this,index));
    }
    ItemSlot Stones => inventory[StoneIndex];
    public override InventoryBase Inventory => inventory;
    public override string InventoryClassName => "betterbonfires";
    public override int DisplayedItems => 0;
    internal Design Layout => ((BonfireBlock)Block).Layout;
    ItemSlot Reserve => inventory[0];
    ItemSlot Supports => inventory[1];
    ItemSlot Input(int n) => inventory[2 + 6*n];
    ItemSlot Output(int n) => inventory[3 + 6*n];
    sealed record Ingredients(ItemSlot[] Slots) : ISlotProvider;
    readonly Ingredients?[] stations=new Ingredients?[MaxCells];
    Ingredients IngredientsFor(int n) => stations[n] ??= new([inventory[4+6*n], inventory[5+6*n], inventory[6+6*n], inventory[7+6*n]]);
    readonly Fire fire = new();
    readonly float[] progress = new float[MaxCells];
    public int Turns { get; private set; }
    public int Aim(Vec3d? hit) => hit==null ? 0 :
        Layout.NearestSeat((float)(hit.X-.5)*16,(float)(hit.Z-.5)*16,Turns);
    public int StoneCount => Stones.StackSize;
    public int BuildGoal => Layout.BuildCost;
    internal float FuelDurationFactor => Layout.FuelDurationFactor(StoneCount);
    // Real Smoke uses the same named temperature getter as the vanilla firepit.
    public float furnaceTemperature => fire.Temperature;
    float sinceSync;
    bool checkParts;
    long? burnListener;
    int visualRevision;
    float wet;
    public bool IsBurning => fire.Lit;
    public bool IsHot => fire.Hot;
    public bool Building { get; private set; }
    public bool Ready => !Building && !fire.Lit && FuelOf(Reserve.Itemstack) != null;
    bool HasRack => Layout.Rack > 0 && Supports.StackSize >= Layout.Rack;
    Fuel? VisibleFuel => fire.Lit ? fire.Active : FuelOf(Reserve.Itemstack);
    string? Residue => fire.Residue ?? Layout.Ash;

    static Fuel? FuelOf(ItemStack? item) => Fuel.Find(item?.Collectible?.Code?.ToString());

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api.ModLoader.IsModEnabled("vsslssmod") &&
            api.World.GetItem(new AssetLocation("vsslssmod","ash")) is { IsMissing:false } ash) slssAsh=ash;
        SetLimits();
        inventory.SlotModified += ChangedSlot;
        if (api.Side == EnumAppSide.Server)
        {
            checkParts=Layout.RadiusX+Layout.RadiusZ>0;
            if (checkParts || fire.Hot || fire.Temperature>20) EnsureTicking();
            if (Block.Variant["phase"] != fire.Phase) Sync();
        }
        else
        {
            RefreshDisplay();
            UpdateSound();
        }
    }

    internal void Orient(int turns)
    {
        Turns=turns & 3;
        if(Api.Side==EnumAppSide.Client) RefreshDisplay();
        else Sync();
    }

    bool IsRoastable(ItemStack stack)
    {
        var c = stack.Collectible.GetCombustibleProperties(Api.World, stack, Pos);
        return c is { SmeltingType: EnumSmeltType.Cook, RequiresContainer: false, SmeltedRatio: 1 }
            && c.SmeltedStack?.ResolvedItemstack != null;
    }

    bool CanQueueRoast(int i,ItemStack raw)
    {
        if (!IsRoastable(raw)) return false;
        var current=Input(i).Itemstack;
        if (current!=null && !current.Equals(Api.World,raw,GlobalConstants.IgnoredStackAttributes)) return false;
        var cooked=Output(i).Itemstack;
        if (cooked==null) return true;
        var result=raw.Collectible.GetCombustibleProperties(Api.World,raw,Pos)!.SmeltedStack!.ResolvedItemstack!;
        return cooked.Equals(Api.World,result,GlobalConstants.IgnoredStackAttributes);
    }

    static bool IsPot(ItemStack? stack) => stack?.Block is BlockCookingContainer && stack.Collectible.Code.Path.StartsWith("claypot-")
        && stack.Collectible.Variant["type"] == "fired";

    bool IsIngredient(ItemStack stack) => IsRoastable(stack)
        || stack.Collectible.GetNutritionProperties(Api.World, stack, null) != null
        || stack.ItemAttributes?["nutritionPropsWhenInMeal"].Exists == true;

    static bool IsStone(ItemStack? stack) => stack?.Item?.Code is { Domain:"game" } code && code.Path.StartsWith("stone-",StringComparison.Ordinal);

    public bool Accepts(ItemStack? stack,int seat) => Building || stack == null || IsStone(stack) || FuelOf(stack) != null ||
        IsPot(stack) || IsRoastable(stack) || (IsPot(Input(seat).Itemstack) && IsIngredient(stack));

    internal string? StartBuilding(ItemSlot hand, IPlayer? player,int turns,bool bulk)
    {
        if (Api.Side != EnumAppSide.Server || !Inventory.Empty || IsHot) return "build-failed";
        Turns=turns & 3;
        Building = true;
        return AddPiece(hand,player,bulk);
    }

    string? AddPiece(ItemSlot hand, IPlayer? player,bool bulk)
    {
        if (hand.Empty || FuelOf(hand.Itemstack) == null) return "build-fuel";
        if (!Reserve.Empty && Reserve.Itemstack.Collectible.Code != hand.Itemstack.Collectible.Code)
            return "build-same";
        if (player != null && !Api.World.Claims.TryAccess(player,Pos,EnumBlockAccessFlags.BuildOrBreak))
            return "build-claimed";
        int count=bulk ? BuildGoal-Reserve.StackSize : 1;
        if (player?.WorldData.CurrentGameMode == EnumGameMode.Creative)
        {
            int next = Reserve.StackSize + count;
            if (Reserve.Empty) Reserve.Itemstack = hand.Itemstack.GetEmptyClone();
            Reserve.Itemstack.StackSize = next;
            Reserve.MarkDirty();
        }
        else
        {
            if (hand.TryPutInto(Api.World, Reserve, count) <= 0) return "no-space";
            hand.MarkDirty();
        }
        Building = Reserve.StackSize < BuildGoal;
        Sync();
        Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/planks"),Pos,-.5,null);
        return null;
    }

    // A workstation belongs to the current hit, never to a shared selection.
    public string? Use(ItemSlot hand, bool shift, bool ctrl, IPlayer? player = null, int seat = 0)
    {
        if (Api.Side != EnumAppSide.Server) return null;
        if (Building) return AddPiece(hand,player,ctrl);
        if ((uint)seat>=Layout.Capacity) return "invalid";
        if (hand.Empty)
        {
            if (!shift) return null; // Opening the dialog never takes anything.
            var from=!Reserve.Empty ? Reserve : Supports;
            if (from.Empty) return "nothing";
            if (from==Supports && !StationsEmpty) return "rack-busy";
            hand.Itemstack=from.TakeOutWhole();
            from.MarkDirty();
        }
        else if (IsStone(hand.Itemstack))
        {
            if (!Stones.Empty && Stones.Itemstack.Collectible.Code!=hand.Itemstack.Collectible.Code) return "stone-kind";
            int room=Layout.Stones-Stones.StackSize;
            if(room<=0 || hand.TryPutInto(Api.World,Stones,ctrl?room:1)<=0) return "stone-full";
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/loosestone1"),Pos,-.5,null);
        }
        else if (FuelOf(hand.Itemstack) is Fuel kind)
        {
            if (shift && kind == Fuel.Twigs && Layout.Rack > 0)
            {
                if (HasRack) return "rack-full";
                if (!StationsEmpty) return "rack-busy";
                if (hand.TryPutInto(Api.World, Supports, Layout.Rack - Supports.StackSize) <= 0) return "no-space";
            }
            else
            {
                int room = Layout.FuelLimit - Reserve.StackSize;
                if (room <= 0 || !Reserve.Empty && kind != FuelOf(Reserve.Itemstack)) return "fuel-full";
                if (hand.TryPutInto(Api.World, Reserve, ctrl ? room : 1) <= 0) return "no-space";
                if (!fire.Lit && fire.EmberUntil>Api.World.Calendar.TotalHours) BurnOne();
            }
        }
        else
        {
            if (IsPot(hand.Itemstack))
            {
                if (Layout.Rack==0) return "no-pot";
                if (!HasRack) return "needs-rack";
                bool Available(int i) => Layout.CanHang(i) && Input(i).Empty && Output(i).Empty;
                if (!Available(seat)) seat=Enumerable.Range(0,Layout.Capacity).FirstOrDefault(Available,-1);
                if (seat<0) return "occupied";
            }
            var food=Input(seat);
            var bowl=IngredientsFor(seat);
            ItemSlot target;
            if (IsPot(hand.Itemstack))
            {
                target = food;
            }
            else if (IsPot(food.Itemstack))
            {
                if (!IsIngredient(hand.Itemstack)) return "invalid";
                var slot = bowl.Slots.FirstOrDefault(s => s.Empty) ??
                    bowl.Slots.Where(s => s.StackSize < 6 && s.Itemstack!.Equals(Api.World, hand.Itemstack, GlobalConstants.IgnoredStackAttributes))
                        .OrderBy(s => s.StackSize).FirstOrDefault();
                if (slot == null) return "no-space";
                target = slot;
            }
            else
            {
                if (!CanQueueRoast(seat,hand.Itemstack)) return "occupied";
                target = food;
            }
            // A deliberate hand transfer may mix hot and cold pieces of the
            // same food. Leave temperature and freshness averaging to the game.
            int quantity = ctrl && target==food && !IsPot(hand.Itemstack) ? hand.StackSize : 1;
            var move = new ItemStackMoveOperation(Api.World,EnumMouseButton.Right,0,EnumMergePriority.DirectMerge,quantity);
            if (hand.TryPutInto(target, ref move) <= 0) return "no-space";
        }
        hand.MarkDirty();
        Sync();
        return null;
    }

    bool BurnOne()
    {
        if (!Ready) return false;
        var stack = Reserve.Itemstack!;
        var props = stack.Collectible.GetCombustibleProperties(Api.World, stack, Pos);
        if (props == null || !fire.Ignite(FuelOf(stack)!, props.BurnDuration, props.BurnTemperature)) return false;
        Reserve.TakeOut(1);
        Reserve.MarkDirty();
        return true;
    }

    public void Light()
    {
        if (Api.Side == EnumAppSide.Server && BurnOne()) Sync();
    }

    bool Idle
    {
        get
        {
            for (int i=0;i<Layout.Capacity;i++) if (!Input(i).Empty) return false;
            return true;
        }
    }

    // SLSS owns native and upgraded BlockEntityFirepit slots. Custom beds
    // collect exactly once on natural fuel exhaustion, before auto-refuelling.
    void CollectAsh()
    {
        if (slssAsh==null) return;
        var ash=inventory[AshIndex];
        if (ash.Empty) ash.Itemstack=new ItemStack(slssAsh);
        else if (ash.Itemstack.Collectible==slssAsh && ash.StackSize<Math.Min(64,slssAsh.MaxStackSize))
            ash.Itemstack.StackSize++;
        else return;
        ash.MarkDirty();
    }

    void EnsureTicking()
    {
        burnListener ??= RegisterGameTickListener(TickFire,100);
    }

    void TickFire(float dt)
    {
        if (checkParts)
        {
            ((BonfireBlock)Block).ConnectParts(Api.World,Pos);
            checkParts=false;
        }
        double hours=Api.World.Calendar.TotalHours;
        if (inventoryChanged)
        {
            if (!fire.Lit && fire.EmberUntil>hours) BurnOne();
            Sync();
        }
        if (!fire.Hot && fire.Temperature<=20)
        {
            if (burnListener is { } listener) UnregisterGameTickListener(listener);
            burnListener=null;
            return;
        }
        dt = Math.Clamp(dt, 0, 1);
        wet = Math.Max(0, wet - dt * .04f);
        bool burning = fire.Lit, hot=fire.Hot;
        float previous=fire.Temperature;
        bool idle=Idle;
        fire.Tick(dt,hours,idle,FuelDurationFactor);
        bool redraw = burning != fire.Lit || hot!=fire.Hot;
        if (!redraw && !burning && previous<=20 && idle) return;
        for (int i=0;i<Layout.Capacity;i++)
            if (!Input(i).Empty || !Output(i).Empty) redraw |= Cook(i,dt);
        if (burning && !fire.Lit)
        {
            CollectAsh();
            BurnOne();
        }
        fire.Cool(dt);
        sinceSync += dt;
        float interval=idle && inventory.openedByPlayerGUIds.Count==0 ? 2 : .5f;
        if (redraw) Sync();
        else if (sinceSync >= interval || previous!=fire.Temperature && fire.Temperature<=20)
        {
            MarkDirty();
            sinceSync = 0;
        }
    }

    void Sync()
    {
        inventoryChanged=false;
        if (fire.Hot) EnsureTicking();
        visualRevision++;
        ParticleFuel=fire.Hot?fire.Active:null;
        if (Block.Variant["phase"] != fire.Phase)
        {
            var next = Api.World.GetBlock(Block.CodeWithVariant("phase", fire.Phase)) ?? throw new InvalidOperationException("Missing phase " + fire.Phase);
            Api.World.BlockAccessor.ExchangeBlock(next.Id, Pos);
        }
        // The client compares visible parts before scheduling a chunk rebuild.
        MarkDirty();
        sinceSync = 0;
    }

    public float GetHeatStrength(IWorldAccessor world, BlockPos heatSourcePos, BlockPos heatReceiverPos)
    {
        // WalkBlocks queries all cells. Attribute the bed's full heat once,
        // at the closest cell, so distance falloff also works at the ends.
        var block=(BonfireBlock)Block;
        var receiver=heatReceiverPos ?? Pos;
        int x=Math.Clamp(receiver.X,Pos.X-block.RadiusX,Pos.X+block.RadiusX);
        int z=Math.Clamp(receiver.Z,Pos.Z-block.RadiusZ,Pos.Z+block.RadiusZ);
        if (heatSourcePos.X!=x || heatSourcePos.Z!=z) return 0;
        return fire.Lit ? fire.Heat * block.Layout.HeatFactor : fire.Heat;
    }

    public void CoolNow(float amountRel, OnStackToCool onStackToCoolCallback)
    {
        if (Api.Side != EnumAppSide.Server || !fire.Hot) return;
        wet += amountRel;
        if (wet < .5f) return;
        wet = 0;
        fire.Quench();
        Sync();
    }

    public override void ToTreeAttributes(ITreeAttribute tree)
    {
        base.ToTreeAttributes(tree);
        tree.SetInt("visualRevision",visualRevision);
        tree.SetBool("building",Building);
        tree.SetInt("turns", Turns);
        tree.SetString("fuel", fire.Active?.Id ?? "");
        tree.SetString("ash", fire.Residue ?? "");
        tree.SetFloat("remaining", fire.Remaining);
        tree.SetFloat("duration",fire.Duration);
        tree.SetDouble("emberUntil",fire.EmberUntil);
        tree.SetFloat("peak", fire.Peak);
        tree.SetFloat("temperature", fire.Temperature);
        for (int i=0; i<MaxCells; i++) tree.SetFloat("progress"+i, progress[i]);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        base.FromTreeAttributes(tree, world);
        Array.Clear(plans);
        hudSeat=-1;
        int previousRevision=visualRevision;
        visualRevision=tree.GetInt("visualRevision");
        Building = tree.GetBool("building",false);
        Turns = tree.GetInt("turns") & 3;
        fire.Restore(tree.GetString("fuel", ""), tree.GetString("ash", ""), tree.GetFloat("remaining"),
            tree.GetDouble("emberUntil",tree.GetFloat("embers")>0 ? world.Calendar.TotalHours+Fire.EmberHours : 0),
            tree.GetFloat("temperature", 20), tree.GetFloat("peak"),tree.GetFloat("duration"));
        for (int i=0; i<MaxCells; i++) progress[i] = Math.Clamp(tree.GetFloat("progress"+i), 0, 1);
        ParticleFuel=fire.Hot?fire.Active:null;
        if (Api?.Side==EnumAppSide.Server && (fire.Hot || fire.Temperature>20)) EnsureTicking();
        if (Api?.Side == EnumAppSide.Client)
        {
            if (displayKey==null || previousRevision!=visualRevision) RefreshDisplay();
            else lids?.UpdateTemperature();
            UpdateSound();
            dialog?.RefreshStatus();
        }
    }

    int hudSeat=-1;
    long hudUntil;
    string? hudText;

    string? ExtraHud(int seat)
    {
        long now=Api.World.ElapsedMilliseconds;
        if (seat==hudSeat && now<hudUntil) return hudText;
        hudSeat=seat;
        hudUntil=now+250;
        return hudText=Api.ModLoader.GetModSystem<BonfireSystem>().Hud?.Describe(this,seat);
    }

    public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
    {
        string L(string key, params object[] args) => Lang.Get("betterbonfires:"+key, args);
        if (Building)
        {
            dsc.AppendLine(L("build-progress",Reserve.Itemstack?.GetName() ?? "",Reserve.StackSize,BuildGoal));
            return;
        }
        if (fire.Hot) dsc.AppendLine(L("status",L("phase-"+fire.Phase),(int)fire.Temperature));
        else if (!Reserve.Empty) dsc.AppendLine($"{Reserve.Itemstack.GetName()} × {Reserve.StackSize}");
        var held=forPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
        if (IsStone(held)) dsc.AppendLine(L("stones",StoneCount,Layout.Stones));
        else if (Layout.Rack>0 && !HasRack && (IsPot(held) || FuelOf(held)==Fuel.Twigs))
            dsc.AppendLine(L("rack",Supports.StackSize,Layout.Rack));
        else if (forPlayer?.CurrentBlockSelection is { } hit)
        {
            var seat=Aim(hit.FullPosition.Sub(Pos.X,Pos.InternalY,Pos.Z));
            if (Api.Side==EnumAppSide.Client &&
                ExtraHud(seat) is { } hud)
            {
                dsc.Append(hud);
                return;
            }
            var item=Input(seat).Itemstack ?? Output(seat).Itemstack;
            if(item!=null) dsc.AppendLine(item.GetName()+(item.StackSize>1?$" × {item.StackSize}":"")+
                (progress[seat]>0?$"  {(int)(100*progress[seat])}%":""));
        }
    }
}
