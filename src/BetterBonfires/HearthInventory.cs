using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    CookingDialog? dialog;
    bool inventoryChanged;
    bool StationsEmpty => Enumerable.Range(0,Layout.Capacity).All(i =>
        Input(i).Empty && Output(i).Empty && !IngredientsFor(i).Slots.Any(s=>!s.Empty));

    sealed class HearthSlot(InventoryBase inv,BonfireEntity owner,int index) : ItemSlotSurvival(inv)
    {
        // The same input accepts a single hanging pot or a vanilla stack for roasting.
        public override int GetRemainingSlotSpace(ItemStack forItemstack)
        {
            if (index<2 || index>=StoneIndex || (index-2)%6!=0 || forItemstack?.Collectible==null)
                return base.GetRemainingSlotSpace(forItemstack!);
            int limit=IsPot(forItemstack) ? 1 : forItemstack.Collectible.MaxStackSize;
            return Math.Max(0,limit-StackSize);
        }
        public override bool TryFlipWith(ItemSlot other)
        {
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
            if(index>=2 && index<StoneIndex && (index-2)%6==0)
                return owner.IngredientsFor((index-2)/6).Slots.All(s=>s.Empty);
            return true;
        }
    }

    void SetLimits()
    {
        Reserve.MaxSlotStackSize=Layout.FuelLimit;
        Supports.MaxSlotStackSize=Layout.Rack;
        Stones.MaxSlotStackSize=Layout.Stones;
        for(int i=0;i<MaxCells;i++)
        {
            foreach (var slot in IngredientsFor(i).Slots) slot.MaxSlotStackSize=6;
        }
        inventory.OnGetSuitability=(source,target,merge)=>
        {
            int id=inventory.GetSlotId(target);
            if(id==AshIndex) return 0;
            if(id==1 || id==StoneIndex) return 0.1f;
            if(id>=2 && (id-2)%6>=2) return merge?3:4;
            return merge ? 2.5f : 2;
        };
    }

    bool Allows(int index, ItemStack? item)
    {
        if (item?.Collectible==null || Api==null) return false;
        if(index==0) return FuelOf(item)!=null && (Reserve.Empty || FuelOf(Reserve.Itemstack)==FuelOf(item));
        if(Building) return false;
        if(index==1) return Layout.Rack>0 && StationsEmpty && FuelOf(item)==Fuel.Twigs;
        if(index==StoneIndex) return IsStone(item) && (Stones.Empty || Stones.Itemstack.Collectible.Code==item.Collectible.Code);
        int i=(index-2)/6;
        if(i>=Layout.Capacity) return false;
        return ((index-2)%6) switch
        {
            0 => IsPot(item) ? Input(i).Empty && Output(i).Empty && HasRack && Layout.CanHang(i)
                : CanQueueRoast(i,item),
            1 => false,
            _ => Output(i).Empty && IsPot(Input(i).Itemstack) && IsIngredient(item)
        };
    }

    void ChangedSlot(int index)
    {
        hudSeat=-1;
        if(Api?.Side!=EnumAppSide.Server) return;
        if(index==1) Array.Clear(plans);
        if(index>=2 && index<StoneIndex)
        {
            int station=(index-2)/6, part=(index-2)%6;
            plans[station]=null;
            // Adding more of the same food or collecting a cooked piece must
            // not restart the piece on the fire. Ingredient changes do reset a pot.
            if(part>=2 || (part==0 && (Input(station).Empty || IsPot(Input(station).Itemstack))))
                progress[station]=0;
        }
        inventoryChanged=true;
        EnsureTicking();
    }

    public void ToggleDialog(IPlayer player)
    {
        if (Api is not ICoreClientAPI client || Building) return;
        if (dialog!=null)
        {
            // GuiDialogBlockEntity closes the inventory and sends packet 1001.
            dialog.TryClose();
            return;
        }
        var view=new CookingDialog(client,this);
        if (view.IsDuplicate || !view.TryOpen()) { view.Dispose(); return; }
        dialog=view;
        view.OnClosed+=()=>dialog=null;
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
    internal string Progress(int i)
    {
        if (progress[i]>0) return $"{(int)(100*progress[i])}%";
        if (Input(i).Empty && !Output(i).Empty) return Vintagestory.API.Config.Lang.Get("betterbonfires:done");
        float temp=InputTemperature(i);
        return temp>0 ? $"{(int)temp}°C" : "→";
    }
}
