using System.Text;
using BetterBonfires.Application;
using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireEntity : BlockEntityDisplay, IFirePit, IHeatSource, ITemperatureSensitive
{
    // The slot indices never depend on the block variant so a state exchange
    // and inventory deserialisation before Initialize both use the same schema.
    const int MaxCells = 4;
    internal const int StoneIndex = 2 + MaxCells * 6;
    internal const int AshIndex = StoneIndex+1;
    readonly HearthInventory inventory;
    Item? slssAsh;
    internal bool HasAshSlot => slssAsh!=null || !inventory[AshIndex].Empty;
    public BonfireEntity()
    {
        inventory = new HearthInventory(this,(index,inv)=>index switch
        {
            AshIndex => new ItemSlotOutput(inv){MaxSlotStackSize=64},
            >=2 and <StoneIndex when (index-2)%6==0 => new StationSlot(inv,this,index),
            >=2 and <StoneIndex when (index-2)%6==1 => new ItemSlotOutput(inv),
            >=2 and <StoneIndex => new IngredientSlot(inv,this,index),
            _ => new HearthSlot(inv,this,index)
        });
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
    // Inert stacks can sit in the reserve, but must not change the gauge,
    // combustion stage or height of the burning layer. Refresh on inventory
    // changes instead of querying modded burn properties on every frame.
    bool hasReserveFuel;
    int FuelCount => hasReserveFuel ? Reserve.StackSize : 0;
    public bool Ready => !Building && !fire.Lit && FuelOf(Reserve.Itemstack) != null;
    internal bool HasRack => Layout.Rack > 0 && Supports.StackSize >= Layout.Rack;
    Fuel? VisibleFuel => fire.Lit ? fire.Active : FuelOf(Reserve.Itemstack);
    // The reserve can already contain the *next* fuel. Persist the consumed
    // collectible separately from the thermal profile, without copying inventory.
    string chargeCode="";
    bool chargeBlock;

    internal ItemStack? DisplayFuel(Fuel? profile)
    {
        var reserve=Reserve.Itemstack;
        if (!fire.Lit) return reserve;
        if (chargeCode.Length==0) // Pre-1.0.1 saves have only a profile.
            return FuelOf(reserve)==profile ? reserve : null;
        if (reserve?.Collectible?.Code?.ToString()==chargeCode && (reserve.Block!=null)==chargeBlock)
            return reserve;
        var code=new AssetLocation(chargeCode);
        CollectibleObject? obj=chargeBlock ? Api.World.GetBlock(code) : Api.World.GetItem(code);
        return obj is { IsMissing:false } ? new ItemStack(obj) : null;
    }
    string? Residue => fire.Residue ?? Layout.Ash;

    static (Fuel Profile,int Temperature,float Seconds)? FuelData(IWorldAccessor world,BlockPos pos,ItemStack? item)
    {
        if (item?.Collectible?.Code is not { } code) return null;
        var props=item.Collectible.GetCombustibleProperties(world,item,pos);
        if (props is not { BurnTemperature:>0,BurnDuration:>0 })
            props=item.Collectible.GetCombustibleProperties(world,item,null);
        if (props is { BurnTemperature:>0,BurnDuration:>0 } && float.IsFinite(props.BurnDuration))
            return (Fuel.Profile(code.ToString(),props.BurnTemperature,props.BurnDuration),props.BurnTemperature,props.BurnDuration);
        return Fuel.Supplement(code.Path);
    }

    internal static Fuel? ResolveFuel(IWorldAccessor world,BlockPos pos,ItemStack? item) => FuelData(world,pos,item)?.Profile;
    Fuel? FuelOf(ItemStack? item) => ResolveFuel(Api.World,Pos,item);
    static bool IsStick(ItemStack? item) => item?.Item?.Code is { Domain:"game",Path:"stick" };
    bool SameReserve(ItemStack stack) => Reserve.Empty || Reserve.Itemstack.Collectible==stack.Collectible;

    public override void Initialize(ICoreAPI api)
    {
        base.Initialize(api);
        if (api.ModLoader.IsModEnabled("vsslssmod") &&
            api.World.GetItem(new AssetLocation("vsslssmod","ash")) is { IsMissing:false } ash) slssAsh=ash;
        SetLimits();
        hasReserveFuel=FuelOf(Reserve.Itemstack)!=null;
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
            if (api is ICoreClientAPI client) OnClientReady(client);
        }
    }

    internal void Orient(int turns)
    {
        Turns=turns & 3;
        if(Api.Side==EnumAppSide.Client) RefreshDisplay();
        else Sync();
    }

    bool IsDirectInput(ItemStack stack)
    {
        if (stack.ItemAttributes?["allowHeating"].AsBool()==true) return true;
        var c = stack.Collectible.GetCombustibleProperties(Api.World, stack, null);
        return c is { MeltingPoint:>0, RequiresContainer:false, SmeltedRatio:>0 }
            && (c.SmeltingType!=EnumSmeltType.Fire || Api.World.Config.GetString("allowOpenFireFiring").ToBool(false))
            && c.SmeltedStack?.ResolvedItemstack != null;
    }

    bool CanQueueRoast(int i,ItemSlot hand)
    {
        if (hand.Itemstack is not { } raw || !IsIngredient(raw)) return false;
        var current=Input(i).Itemstack;
        return (current==null || current.Equals(Api.World,raw,GlobalConstants.IgnoredStackAttributes)) &&
            ((ItemSlotInput)Input(i)).CanBeStackedWithOutputSlotItem(hand);
    }

    // Only vanilla clay pots use the split body/lid model.
    static bool IsPot(ItemStack? stack) => stack?.Block is BlockCookingContainer { Code.Domain:"game" } &&
        stack.Collectible.Code.Path.StartsWith("claypot-") && stack.Collectible.Variant["type"] == "fired";

    static bool CookingPot(ItemStack? stack) => stack?.Block is BlockCookingContainer or BlockCookedContainer;
    internal static bool IsCrucible(ItemStack? stack) => stack?.Block is BlockSmeltingContainer or BlockSmeltedContainer;
    internal static bool HasGrid(ItemStack? stack) => stack?.Block is BlockCookingContainer or BlockSmeltingContainer ||
        stack?.Collectible?.Attributes?.KeyExists("cookingContainerSlots")==true;
    internal static bool IsVessel(ItemStack? stack) => HasGrid(stack) || CookingPot(stack) || IsCrucible(stack) ||
        CookingCompat.IsDish(stack);
    bool MissingRack(ItemStack stack) => CookingPot(stack) && Layout.Rack>0 && !HasRack;
    bool FitsVessel(int i,ItemStack stack) => Layout.Kinds[i]!="skewer" && !MissingRack(stack);
    bool CanPlaceVessel(int i,ItemStack stack) => Input(i).Empty && Output(i).Empty && FitsVessel(i,stack);

    internal bool IsIngredient(ItemStack stack) => IsDirectInput(stack)
        || stack.Collectible.GetNutritionProperties(Api.World, stack, null) != null
        || stack.ItemAttributes?["nutritionPropsWhenInMeal"].Exists == true
        || stack.ItemAttributes?["foodTags"].Exists == true;

    internal bool IsPotIngredient(int seat,ItemStack stack)
    {
        if (Input(seat).Itemstack?.Block is not BlockCookingContainer pot || !GridOpen(seat)) return false;
        bool dirty=pot.Attributes?.IsTrue("isDirtyPot")==true;
        return Api.GetCookingRecipes()?.Any(recipe => (!dirty || recipe.CooksInto!=null && !recipe.IsFood) &&
            recipe.GetIngrendientFor(stack)!=null)==true;
    }

    internal bool UseAsFuel(int seat,ItemStack stack,bool shift)
    {
        if (IsVessel(stack) || FuelOf(stack)==null) return false;
        if (Fuel.IsStraw(stack.Collectible.Code.Path) || IsStick(stack)) return true;
        if (IsPotIngredient(seat,stack)) return false;
        return shift || !IsDirectInput(stack) && !(GridOpen(seat) && IsIngredient(stack));
    }

    ItemSlot? ServingPot(ItemStack container,int seat) =>
        container.Block?.Attributes?.IsTrue("mealContainer")==true && HasMeal(seat)
            ? Output(seat).Empty ? Input(seat) : Output(seat) : null;

    internal bool QuickUse(ItemStack? held,int seat) => held!=null &&
        (ServingPot(held,seat)!=null || IsVessel(held) || IsStone(held));

    internal bool HasMeal(int seat) => (Output(seat).Itemstack ?? Input(seat).Itemstack) is { Block:BlockCookedContainer pot } stack
        && pot.Attributes?.IsTrue("isDirtyPot")!=true && pot.GetQuantityServings(Api.World,stack)>0;

    bool Serve(ItemSlot hand,ItemSlot source,IPlayer? player)
    {
        var pot=(BlockCookedContainer)source.Itemstack!.Block!;
        if (hand.StackSize==1) return pot.ServeIntoStack(hand,source,Api.World);
        if (player==null) return false;
        // Do not split a stack unless the native compatibility checks succeed.
        var bowl=new DummySlot(hand.Itemstack!.Clone());
        bowl.Itemstack!.StackSize=1;
        if (!pot.ServeIntoStack(bowl,source,Api.World)) return false;
        hand.TakeOut(1);
        if (!player.InventoryManager.TryGiveItemstack(bowl.Itemstack,true))
            Api.World.SpawnItemEntity(bowl.Itemstack,player.Entity.Pos.XYZ);
        return true;
    }

    internal static bool IsStone(ItemStack? stack) => stack?.Item?.Code is { Domain:"game" } code && code.Path.StartsWith("stone-",StringComparison.Ordinal);

    public bool Accepts(ItemStack? stack,int seat) => Building || stack == null || IsStone(stack) || FuelOf(stack) != null ||
        IsVessel(stack) || ServingPot(stack,seat)!=null || IsIngredient(stack) ||
        (GridOpen(seat) && Allows(4+seat*6,stack) &&
            (Input(seat).Itemstack?.Block is not BlockCookingContainer || IsPotIngredient(seat,stack)));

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
        if (!SameReserve(hand.Itemstack)) return "build-same";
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
        else if (ServingPot(hand.Itemstack,seat) is { } source)
        {
            if (!Serve(hand,source,player)) return "invalid";
        }
        else if (IsStone(hand.Itemstack))
        {
            if (!Stones.Empty && Stones.Itemstack.Collectible.Code!=hand.Itemstack.Collectible.Code) return "stone-kind";
            int room=Layout.Stones-Stones.StackSize;
            if(room<=0 || hand.TryPutInto(Api.World,Stones,ctrl?room:1)<=0) return "stone-full";
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/loosestone1"),Pos,-.5,null);
        }
        else if (UseAsFuel(seat,hand.Itemstack,shift))
        {
            if (shift && ctrl && IsStick(hand.Itemstack) && Layout.Rack > 0)
            {
                if (HasRack) return "rack-full";
                if (!StationsEmpty) return "rack-busy";
                if (hand.TryPutInto(Api.World, Supports, Layout.Rack - Supports.StackSize) <= 0) return "no-space";
            }
            else if (!SameReserve(hand.Itemstack))
            {
                if (!ctrl || !Reserve.TryFlipWith(hand)) return "fuel-full";
            }
            else
            {
                int room = Reserve.GetRemainingSlotSpace(hand.Itemstack);
                if (room <= 0) return "fuel-full";
                if (hand.TryPutInto(Api.World, Reserve, ctrl ? room : 1) <= 0) return "no-space";
                if (!fire.Lit && fire.EmberUntil>Api.World.Calendar.TotalHours) BurnOne();
            }
        }
        else
        {
            if (IsVessel(hand.Itemstack))
            {
                if (MissingRack(hand.Itemstack)) return "needs-rack";
                bool Available(int i) => CanPlaceVessel(i,hand.Itemstack);
                if (!Available(seat)) seat=Enumerable.Range(0,Layout.Capacity).FirstOrDefault(Available,-1);
                if (seat<0) return "occupied";
            }
            var food=Input(seat);
            var bowl=IngredientsFor(seat);
            ItemSlot target;
            if (IsVessel(hand.Itemstack))
            {
                target = food;
            }
            else if (HasGrid(food.Itemstack))
            {
                var slot = bowl.Slots.Where(s=>s.CanTakeFrom(hand,EnumMergePriority.DirectMerge))
                    .OrderBy(s => food.Itemstack!.Block is BlockSmeltingContainer ? -s.StackSize : s.StackSize).FirstOrDefault();
                if (slot == null) return "no-space";
                target = slot;
            }
            else
            {
                if (!CanQueueRoast(seat,hand)) return "occupied";
                target = food;
            }
            // A deliberate hand transfer may mix hot and cold pieces of the
            // same food. Leave temperature and freshness averaging to the game.
            int quantity = ctrl && !IsVessel(hand.Itemstack) && (target==food || food.Itemstack?.Block is BlockSmeltingContainer)
                ? hand.StackSize : 1;
            var move = new ItemStackMoveOperation(Api.World,EnumMouseButton.Right,0,EnumMergePriority.DirectMerge,quantity);
            if (hand.TryPutInto(target, ref move) <= 0) return "no-space";
        }
        hand.MarkDirty();
        Sync();
        return null;
    }

    bool BurnOne(bool continuing=false)
    {
        if (Building || fire.Lit || FuelData(Api.World,Pos,Reserve.Itemstack) is not { } fuel ||
            !fire.Ignite(fuel.Profile,fuel.Seconds,fuel.Temperature,continuing)) return false;
        chargeCode=Reserve.Itemstack!.Collectible.Code.ToString();
        chargeBlock=Reserve.Itemstack.Block!=null;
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
        int previousPile=PileStage;
        float previous=fire.Temperature;
        bool idle=Idle;
        fire.Tick(dt,hours,idle,FuelDurationFactor,Layout.HeatingFactor(StoneCount));
        bool redraw = burning != fire.Lit || hot!=fire.Hot;
        if (!redraw && !burning && previous<=20 && idle) return;
        for (int i=0;i<Layout.Capacity;i++)
            if (!Input(i).Empty || !Output(i).Empty) redraw |= Cook(i,dt);
        if (burning && !fire.Lit)
        {
            CollectAsh();
            BurnOne(continuing:true);
        }
        fire.Cool(dt);
        sinceSync += dt;
        float interval=idle && inventory.openedByPlayerGUIds.Count==0 ? 2 : .5f;
        // A stage boundary is shared by the whole pile, even on multi-cell beds.
        if (fire.Lit && previousPile!=PileStage) interval=0;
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
        if (fire.Lit && chargeCode.Length>0)
        {
            tree.SetString("chargeCode",chargeCode);
            tree.SetBool("chargeBlock",chargeBlock);
        }
        tree.SetString("ash", fire.Residue ?? "");
        tree.SetFloat("remaining", fire.Remaining);
        tree.SetFloat("duration",fire.Duration);
        tree.SetInt("bedConsumed",fire.Consumed);
        tree.SetDouble("emberUntil",fire.EmberUntil);
        tree.SetFloat("peak", fire.Peak);
        tree.SetFloat("temperature", fire.Temperature);
        for (int i=0; i<MaxCells; i++) tree.SetFloat("progress"+i, progress[i]);
    }

    public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
    {
        int previousStage=PileStage;
        base.FromTreeAttributes(tree, world);
        // Chunk deserialization precedes Initialize. At that point saved
        // stacks only have IDs. SetLimits runs after Inventory.LateInitialize
        // resolves them. Only live updates need to refresh the slots here.
        if (inventory.Api!=null)
        {
            hasReserveFuel=FuelOf(Reserve.Itemstack)!=null;
            for (int i=0;i<MaxCells;i++) ConfigureIngredients(i);
        }
        Array.Clear(plans);
        hudSeat=-1;
        int previousRevision=visualRevision;
        chargeCode=tree.GetString("chargeCode","");
        chargeBlock=tree.GetBool("chargeBlock");
        visualRevision=tree.GetInt("visualRevision");
        Building = tree.GetBool("building",false);
        Turns = tree.GetInt("turns") & 3;
        fire.Restore(tree.GetString("fuel", ""), tree.GetString("ash", ""), tree.GetFloat("remaining"),
            tree.GetDouble("emberUntil",tree.GetFloat("embers")>0 ? world.Calendar.TotalHours+Fire.EmberHours : 0),
            tree.GetFloat("temperature", 20), tree.GetFloat("peak"),tree.GetFloat("duration"),tree.GetInt("bedConsumed"));
        for (int i=0; i<MaxCells; i++) progress[i] = Math.Clamp(tree.GetFloat("progress"+i), 0, 1);
        ParticleFuel=fire.Hot?fire.Active:null;
        if (Api?.Side==EnumAppSide.Server && (fire.Hot || fire.Temperature>20)) EnsureTicking();
        if (Api?.Side == EnumAppSide.Client)
        {
            if (displayKey==null || previousRevision!=visualRevision || previousStage!=PileStage) RefreshDisplay();
            else lids?.UpdateTemperature();
            UpdateSound();
            dialog?.MarkDirty(previousRevision!=visualRevision);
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
        if (fire.Lit && DisplayFuel(fire.Active) is { } active)
        {
            dsc.Append(active.GetName()).Append(" × 1");
            if (FuelCount>0 && !Reserve.Empty) dsc.Append("  →  ").Append(Reserve.Itemstack.GetName()).Append(" × ").Append(Reserve.StackSize);
            dsc.AppendLine();
        }
        else if (!Reserve.Empty) dsc.AppendLine($"{Reserve.Itemstack.GetName()} × {Reserve.StackSize}");
        GetBehavior<RockHeater>()?.GetBlockInfo(forPlayer,dsc);
        var held=forPlayer?.InventoryManager?.ActiveHotbarSlot?.Itemstack;
        if (IsStone(held)) dsc.AppendLine(L("stones",StoneCount,Layout.Stones));
        else if (Layout.Rack>0 && !HasRack && (CookingPot(held) || IsStick(held)))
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
            if (HasRack && Layout.Kinds[seat]=="skewer" && !Input(seat).Empty && !Output(seat).Empty)
                dsc.AppendLine($"{Output(seat).Itemstack!.GetName()} × {Output(seat).StackSize}");
            var item=Input(seat).Itemstack ?? Output(seat).Itemstack;
            if(item!=null) dsc.AppendLine(item.GetName()+(item.StackSize>1?$" × {item.StackSize}":"")+
                (progress[seat]>0?$"  {(int)(100*progress[seat])}%":""));
        }
    }
}
