using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    static void CheckAsh(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place)
    {
        var w=api.World;
        var ba=w.BlockAccessor;
        bool enabled=api.ModLoader.IsModEnabled("vsslssmod");
        var bed=place("beacon",20,15);
        var pos=bed.Pos.Copy();
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!;
        void Step(float dt=1) => tick.Invoke(bed,[dt]);
        ItemStack Stack(string path,int count)=>new(w.GetItem(new AssetLocation("game",path))!,count);
        void Add(string path,int count)=>Check(bed.Use(new DummySlot(Stack(path,count)),false,true)==null,"add "+path);
        ItemSlot Ash() => bed.Inventory[27];
        void Count(int n)
        {
            Check(Ash().StackSize==(enabled?n:0),"ash quantity "+n+" vs "+Ash().StackSize);
            if (n>0 && enabled) Check(Ash().Itemstack!.Collectible==w.GetItem(new AssetLocation("vsslssmod:ash")),"SLSS ash identity");
        }
        Check((bool)typeof(BonfireEntity).GetProperty("HasAshSlot",Private)!.GetValue(bed)! == enabled,"optional ash control");
        Check(Ash() is ItemSlotOutput && !Ash().CanHold(new DummySlot(Stack("stick",1))),"output only");
        Add("stone-granite",28);
        Add("stick",4);
        bed.Light();
        for(int i=0;i<9;i++) Step();
        Count(0);
        Check(bed.Inventory[0].StackSize==3,"full surround increases stick duration to 9.6 s");
        Step(.65f);
        Count(1);
        Check(bed.IsBurning && bed.Inventory[0].StackSize==2,"automatic next fuel");
        Check(bed.Inventory[26].TryPutInto(w,new DummySlot(),28)==28,"remove edging");
        for(int i=0;i<8;i++) Step();
        Count(2);
        Check(bed.Inventory[0].StackSize==1,"removing stones cancels bonus");
        var saved=new TreeAttribute();
        bed.ToTreeAttributes(saved);
        var id=bed.Block.Id;
        ba.SetBlock(0,pos);
        ba.SetBlock(id,pos);
        bed=(BonfireEntity)ba.GetBlockEntity(pos)!;
        bed.FromTreeAttributes(saved,w);
        Count(2);
        for(int i=0;i<8;i++) Step();
        Count(3);
        bed.CoolNow(1,null!);
        Step();
        Count(3);
        if (enabled)
        {
            var take=new DummySlot();
            Check(Ash().TryPutInto(w,take,64)==3 && take.Itemstack!.Collectible.Attributes!["fertilizerProps"]["k"].AsInt()>0,
                "recover three usable SLSS ashes");
            Check(!Ash().CanTakeFrom(take),"ash cannot be put back");
            Ash().Itemstack=new ItemStack(take.Itemstack!.Item!,64);
            Ash().MarkDirty();
            bed.Light();
            for(int i=0;i<9;i++) Step();
            Count(64);
        }
        ba.SetBlock(0,pos);
        // Native stone-ring uses SLSS's own 8th slot and burn patch exactly once.
        var ring=w.GetBlock(new AssetLocation("betterbonfires:stonefirepit-cold"))!;
        ba.SetBlock(ring.Id,pos);
        var pit=(BlockEntityFirepit)ba.GetBlockEntity(pos)!;
        Check(pit.Inventory.Count==(enabled?8:7),"native ring inventory");
        pit.fuelStack=Stack("stick",1);
        pit.canIgniteFuel=true;
        pit.igniteFuel();
        Check(Math.Abs(pit.fuelBurnTime-10.4f)<.001f,"ring 30 percent");
        var burn=typeof(BlockEntityFirepit).GetMethod("OnBurnTick",Private)!;
        for(int i=0;i<110;i++) burn.Invoke(pit,[.1f]);
        if (enabled) Check(pit.Inventory[7].StackSize==1 &&
            pit.Inventory[7].Itemstack!.Collectible.Code.ToString()=="vsslssmod:ash","no duplicate native ash");
        ba.SetBlock(0,pos);
        api.Logger.Notification($"BONFIRE_ASH_PASSED SLSS {enabled}, burn boundaries, save, quench, edging, ring");
    }
}
