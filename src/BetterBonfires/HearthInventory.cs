using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires;

// 1.22 subscribes each grid in its constructor but doesn't remove that
// handler on close. Keep the actual delegate so we can detach just our
// grid without depending on private game methods or touching other mods.
internal sealed class HearthInventory(BonfireEntity owner,NewSlotDelegate slots)
    : InventoryGeneric(BonfireEntity.AshIndex+1,"betterbonfires",null,null,slots), IInventory
{
    // Manual placement follows the firepit slots. Shift-click and automation
    // must not fill a second station with tools, spare fuel or nested vessels.
    public override WeightedSlot GetBestSuitedSlot(ItemSlot sourceSlot,ItemStackMoveOperation? op=null,List<ItemSlot>? skipSlots=null)
    {
        if (PutLocked || sourceSlot.Inventory==this || sourceSlot.Itemstack is not { Collectible.Code: { } code } stack)
            return new WeightedSlot();
        bool fuel=BonfireEntity.ResolveFuel(Api.World,owner.Pos,stack)!=null;
        bool straw=Fuel.IsStraw(code.Path);
        bool vessel=BonfireEntity.IsVessel(stack);
        bool direct=vessel || owner.IsIngredient(stack);
        List<ItemSlot> excluded=skipSlots==null ? [] : [..skipSlots];
        for (int i=0;i<owner.Layout.Capacity;i++)
        {
            int input=2+i*6;
            if (!direct || straw) excluded.Add(this[input]);
            if (vessel || straw)
                for (int j=2;j<6;j++) excluded.Add(this[input+j]);
            else if (fuel && owner.IsPotIngredient(i,stack)) fuel=false;
        }
        if (!fuel || vessel) excluded.Add(this[0]);
        return base.GetBestSuitedSlot(sourceSlot,op,excluded);
    }

    event Action<int> IInventory.SlotNotified
    {
        add
        {
            if (value.Target is HearthGrid grid) grid.Notification=value;
            SlotNotified+=value;
        }
        remove => SlotNotified-=value;
    }
}

public sealed partial class BonfireEntity
{
    CookingDialog? dialog;
    bool inventoryChanged;
    internal bool StationsEmpty => Enumerable.Range(0,Layout.Capacity).All(i =>
        Input(i).Empty && Output(i).Empty && !IngredientsFor(i).Slots.Any(s=>!s.Empty));

    // Use the game's output compatibility and merge rules at each station.
    sealed class StationSlot(InventoryBase inv,BonfireEntity owner,int index) : ItemSlotInput(inv,index+1)
    {
        int Seat => (index-2)/6;
        public override int GetRemainingSlotSpace(ItemStack stack)
        {
            if (IsVessel(Itemstack)) return 0;
            int limit=IsVessel(stack) ? 1 : stack?.Collectible?.MaxStackSize ?? MaxSlotStackSize;
            return Math.Max(0,limit-StackSize);
        }
        public override bool TryFlipWith(ItemSlot other)
            => (!IsVessel(other.Itemstack) || other.StackSize<=1) && base.TryFlipWith(other);
        public override bool CanHold(ItemSlot source)
            => !Inventory.PutLocked && owner.Allows(index,source.Itemstack) && base.CanHold(source);
        public override bool CanTakeFrom(ItemSlot source,EnumMergePriority priority=EnumMergePriority.AutoMerge)
            => owner.Allows(index,source.Itemstack) && base.CanTakeFrom(source,priority);
        static bool MoltenWax(ItemSlot slot) => slot.Itemstack?.Collectible?.GetType().FullName=="candela.ItemMoltenWax";

        public override bool CanTake() => !owner.Building && owner.IngredientsFor(Seat).Slots.All(s=>s.Empty || MoltenWax(s));

        // Candela attaches its take/return handlers to InventorySmelting. Give
        // it the actual transferred pot, so it can pack the wax and dye once.
        public override void OnItemSlotModified(ItemStack moved)
        {
            if (owner.Api?.Side==EnumAppSide.Server)
            {
                bool taking=moved?.Block is BlockCookingContainer && moved!=Itemstack && owner.IngredientsFor(Seat).Slots.Any(MoltenWax);
                if (taking || Itemstack?.Attributes.HasAttribute("candela:contents")==true)
                    owner.IngredientsFor(Seat).DidModifyItemSlot(this,moved);
            }
            base.OnItemSlotModified(moved!);
        }
    }

    sealed class HearthSlot(InventoryBase inv,BonfireEntity owner,int index) : ItemSlotSurvival(inv)
    {
        public override int GetRemainingSlotSpace(ItemStack stack)
            => index==0 && stack?.Collectible is { } fuel ? Math.Max(0,fuel.MaxStackSize-StackSize)
                : base.GetRemainingSlotSpace(stack!);
        public override bool TryFlipWith(ItemSlot other)
        {
            if (index==0 && other.Itemstack is { } stack && stack.StackSize>stack.Collectible.MaxStackSize) return false;
            if (Empty && !other.Empty && other.StackSize>GetRemainingSlotSpace(other.Itemstack)) return false;
            return base.TryFlipWith(other);
        }
        public override bool CanTakeFrom(ItemSlot source,EnumMergePriority priority=EnumMergePriority.AutoMerge)
            => owner.Allows(index,source.Itemstack) && base.CanTakeFrom(source,priority);
        public override bool CanHold(ItemSlot source)
            => owner.Allows(index,source.Itemstack) && base.CanHold(source);
        public override bool CanTake()
        {
            if(!base.CanTake() || owner.Building) return false;
            if(index==1) return owner.StationsEmpty;
            return true;
        }
    }

    sealed class IngredientSlot(InventoryBase inv,BonfireEntity owner,int index) : ItemSlotWatertight(inv)
    {
        internal Size3f? Dimensions;
        public override bool CanTakeFrom(ItemSlot source,EnumMergePriority priority=EnumMergePriority.AutoMerge)
            => owner.Allows(index,source.Itemstack) && base.CanTakeFrom(source,priority);
        public override bool CanHold(ItemSlot source)
            => owner.Allows(index,source.Itemstack) && base.CanHold(source);

        public override void ActivateSlot(ItemSlot source,ref ItemStackMoveOperation op)
        {
            // ItemSlotWatertight transfers liquid before calling CanHold.
            int seat=(index-2)/6;
            if (owner.Building || seat>=owner.Layout.Capacity) return;
            if (source.Itemstack is { } held && (held.Block is BlockLiquidContainerBase ||
                held.ItemAttributes?["contentItemCode"].Exists==true || held.ItemAttributes?["contentItem2BlockCodes"].Exists==true))
            {
                if (!owner.GridOpen(seat) || IsCrucible(owner.Input(seat).Itemstack)) return;
            }
            base.ActivateSlot(source,ref op);
        }
    }

    readonly CollectibleObject?[] stationItems=new CollectibleObject?[MaxCells];

    bool GridOpen(int i) => Output(i).Empty && Input(i).Itemstack is { } vessel && HasGrid(vessel) && FitsVessel(i,vessel);

    void ConfigureIngredients(int i)
    {
        var container=Input(i).Itemstack;
        stationItems[i]=container?.Collectible;
        var attributes=HasGrid(container) ? container!.ItemAttributes : null;
        var dimensions=attributes?["maxContentDimensions"].AsObject<Size3f>();
        for (int j=0;j<4;j++)
        {
            var slot=(IngredientSlot)inventory[4+6*i+j];
            slot.MaxSlotStackSize=attributes?["maxContainerSlotStackSize"].AsInt(999) ?? 0;
            slot.StorageType=(EnumItemStorageFlags)(attributes?["storageType"].AsInt(189) ?? 189);
            slot.capacityLitres=attributes?["cookingSlotCapacityLitres"].AsFloat(6) ?? 6;
            slot.Dimensions=dimensions;
        }
    }

    void SetLimits()
    {
        // Mod fuels can use storage flags outside the vanilla survival mask.
        Reserve.StorageType=(EnumItemStorageFlags)int.MaxValue;
        Supports.MaxSlotStackSize=Layout.Rack;
        Stones.MaxSlotStackSize=Layout.Stones;
        for(int i=0;i<MaxCells;i++) ConfigureIngredients(i);
        inventory.OnGetSuitability=(source,target,merge)=>
        {
            int id=inventory.GetSlotId(target);
            if(id==AshIndex) return 0;
            if(id==1 || id==StoneIndex) return 0.1f;
            if(id==0 && source.Itemstack!=null) return IsIngredient(source.Itemstack) ? 2.25f : 5;
            if(id>=2 && (id-2)%6>=2) return merge?3:4;
            return merge ? 2.5f : 2;
        };
    }

    bool Allows(int index, ItemStack? item)
    {
        if (item?.Collectible==null || Api==null) return false;
        // CanHold also runs during a whole-stack swap. The native slot
        // checks merge compatibility separately in CanTakeFrom.
        if(index==0) return !Building || FuelOf(item)!=null && SameReserve(item);
        if(Building) return false;
        if(index==1) return Layout.Rack>0 && StationsEmpty && IsStick(item);
        if(index==StoneIndex) return IsStone(item) && (Stones.Empty || Stones.Itemstack.Collectible.Code==item.Collectible.Code);
        int i=(index-2)/6;
        if(i>=Layout.Capacity) return false;
        return ((index-2)%6) switch
        {
            0 => !IsVessel(item) || FitsVessel(i,item),
            1 => false,
            _ => GridOpen(i) &&
                (item.Collectible.GetStorageFlags(item) & inventory[index].StorageType)!=0 &&
                (((IngredientSlot)inventory[index]).Dimensions?.CanContain(item.Collectible.Dimensions) ?? true)
        };
    }

    void ChangedSlot(int index)
    {
        hudSeat=-1;
        if (index==0) hasReserveFuel=FuelOf(Reserve.Itemstack)!=null;
        if (index>=2 && index<StoneIndex && (index-2)%6==0)
        {
            int seat=(index-2)/6;
            if (stationItems[seat]!=Input(seat).Itemstack?.Collectible) progress[seat]=0;
            ConfigureIngredients(seat);
        }
        dialog?.MarkDirty(true);
        if(Api?.Side!=EnumAppSide.Server) return;
        if(index==1) Array.Clear(plans);
        if(index>=2 && index<StoneIndex)
        {
            int station=(index-2)/6, part=(index-2)%6;
            plans[station]=null;
            // Adding more of the same food or collecting a cooked piece must
            // not restart the piece on the fire. Ingredient changes do reset a pot.
            if(part>=2 || (part==0 && (Input(station).Empty || IsVessel(Input(station).Itemstack))))
                progress[station]=0;
        }
        inventoryChanged=true;
        EnsureTicking();
    }

    // When a saved entity was missing the server has to create and sync it
    // before we have an inventory to open. Remember only the latest click.
    const string PendingKey="betterbonfires:pending-open";
    sealed record PendingOpen(BlockPos Pos, Vec3d? Hit, long Until);

    internal static void RememberOpen(ICoreClientAPI client,BlockPos pos,Vec3d? hit)
        => client.ObjectCache[PendingKey]=new PendingOpen(pos.Copy(),hit?.Clone(),client.World.ElapsedMilliseconds+3000);

    internal void OnClientReady(ICoreClientAPI client)
    {
        if (!client.ObjectCache.TryGetValue(PendingKey,out var value) ||
            value is not PendingOpen pending || pending.Pos!=Pos) return;
        // ClientChunk inserts a newly received entity after Initialize.
        client.Event.EnqueueMainThreadTask(()=>
        {
            if (!client.ObjectCache.TryGetValue(PendingKey,out var current) || !ReferenceEquals(current,pending)) return;
            client.ObjectCache.Remove(PendingKey);
            if (client.World.ElapsedMilliseconds>pending.Until || dialog!=null || Building ||
                client.World.BlockAccessor.GetBlockEntity(Pos)!=this ||
                client.World.Player.CurrentBlockSelection is not { } hit) return;
            var aimed=hit.Position;
            if (client.World.BlockAccessor.GetBlock(aimed) is BonfirePart part)
                aimed=aimed.AddCopy(part.OffsetInv);
            if (aimed==Pos) ToggleDialog(client.World.Player,Aim(pending.Hit));
        },"betterbonfires-open-repaired");
    }

    public void ToggleDialog(IPlayer player,int seat=0)
    {
        if (Api is not ICoreClientAPI client || Building) return;
        client.ObjectCache.Remove(PendingKey);
        if (dialog!=null)
        {
            // GuiDialogBlockEntity closes the inventory and sends packet 1001.
            dialog.TryClose();
            return;
        }
        var view=new CookingDialog(client,this,seat);
        if (view.IsDuplicate) { view.Dispose(); return; }
        dialog=view;
        view.OnClosed+=()=>{ if (dialog==view) dialog=null; };
        if (!view.OpenOnce(client))
        {
            if (dialog==view) dialog=null;
            return;
        }
        client.Network.SendPacketClient(Inventory.Open(player));
        client.Network.SendBlockEntityPacket(Pos,1000);
    }

    public override void OnReceivedClientPacket(IPlayer player,int packetid,byte[] data)
    {
        if (packetid==1001)
        {
            player.InventoryManager.CloseInventory(Inventory);
            return;
        }
        if (packetid>1001) { base.OnReceivedClientPacket(player,packetid,data); return; }
        bool allowed=!Building && BonfireSystem.MayUse(Api.World,Pos,player,EnumBlockAccessFlags.Use);
        if (packetid==1000)
        {
            if (allowed) player.InventoryManager.OpenInventory(Inventory);
            else if (player is IServerPlayer sp) ((ICoreServerAPI)Api).Network.SendBlockEntityPacket(sp,Pos,1001);
            return;
        }
        if (!allowed || !inventory.HasOpened(player))
        {
            if(player is IServerPlayer sp) inventory.InvNetworkUtil.SendInventoryRollback(sp,packetid,data);
            return;
        }
        inventory.InvNetworkUtil.HandleClientPacket(player,packetid,data);
        Api.World.BlockAccessor.GetChunkAtBlockPos(Pos)?.MarkModified();
    }

    public override void OnReceivedServerPacket(int packetid,byte[] data)
    {
        if (packetid==1001) dialog?.TryClose();
        else base.OnReceivedServerPacket(packetid,data);
    }

    internal string Phase => fire.Phase;
    internal int? StationTemperature(int i)
    {
        var stack=Input(i).Itemstack ?? Output(i).Itemstack;
        if (stack?.Collectible==null) return null;
        // The slowest ingredient controls the progress of a pot or crucible.
        float temp=!Input(i).Empty && HasGrid(stack) && IngredientsFor(i).Slots.Any(s=>!s.Empty)
            ? InputTemperature(i) : stack.Collectible.GetTemperature(Api.World,stack);
        return float.IsFinite(temp) ? (int)Math.Round(temp) : null;
    }
}
