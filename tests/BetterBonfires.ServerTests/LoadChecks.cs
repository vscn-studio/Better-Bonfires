using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    // Isolate simulation work from worldgen, JIT, and placement tests. Use
    // the real four-pot inventory and fuel, no reflection in the timed loops.
    static void CheckLoad(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place)
    {
        var world=api.World;
        var bed=place("kiln",20,15);
        var run=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
        run(.1f);
        var listener=typeof(BonfireEntity).GetField("burnListener",Private);
        Check(listener?.GetValue(bed)==null,"cold idle fires sleep");
        ItemStack Raw()=>new(world.GetItem(new AssetLocation("game:redmeat-raw"))!,6);
        void Put(ItemStack stack,bool rack=false,int seat=0)
        {
            var hand=new DummySlot(stack);
            Check(bed.Use(hand,rack,true,seat:seat)==null,"load setup "+stack.Collectible.Code);
        }
        Put(new ItemStack(world.GetItem(new AssetLocation("game:stick"))!,14),true);
        Put(new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,12));
        for(int i=0;i<4;i++)
        {
            Put(new ItemStack(world.GetBlock(new AssetLocation("game:claypot-red-fired"))!),seat:i);
            bed.Inventory[4+6*i].Itemstack=Raw();
            bed.Inventory[5+6*i].Itemstack=Raw();
            bed.Inventory[4+6*i].MarkDirty();
            bed.Inventory[5+6*i].MarkDirty();
        }
        bed.Light();
        for(int i=0;i<20;i++) run(.1f);
        long start=GC.GetAllocatedBytesForCurrentThread();
        long then=Stopwatch.GetTimestamp();
        for(int i=0;i<380;i++) run(.1f);
        double ms=Stopwatch.GetElapsedTime(then).TotalMilliseconds;
        long bytes=GC.GetAllocatedBytesForCurrentThread()-start;
        Check(bed.IsBurning && bed.Inventory[2].Itemstack?.Block is BlockCookingContainer,"running load");
        api.Logger.Notification($"BONFIRE_LOAD measured 380 ticks x 4 pots: {ms:F2} ms, {bytes} bytes");
        var plans=typeof(BonfireEntity).GetField("plans",Private);
        if (plans!=null)
        {
            Check(listener?.GetValue(bed)!=null,"active timer");
            var entries=(Array)plans.GetValue(bed)!;
            Check(entries.Cast<object?>().All(p=>p!=null),"warm station plans");
            bed.Inventory[4].TakeOutWhole();
            bed.Inventory[4].MarkDirty();
            Check(entries.GetValue(0)==null && entries.GetValue(1)!=null,"only affected plan invalidated");
            run(.1f);
            bed.Inventory[4].Itemstack=Raw();
            bed.Inventory[4].MarkDirty();
            run(.1f);
            for(int i=0;i<1500 && bed.Inventory[3].Empty;i++) run(.1f);
            Check(bed.Inventory[3].Itemstack?.Block is BlockCookedContainer,"recipe restored");
            bed.CoolNow(1,null!);
            run(.1f);
            Check(listener?.GetValue(bed)==null,"cold timer detached");
            bed.Light();
            Check(listener?.GetValue(bed)!=null,"ignition wakes up timer");
            api.Logger.Notification("BONFIRE_LOAD_PASSED per-seat cache invalidation, cold sleep and relight");
        }
        world.BlockAccessor.SetBlock(0,bed.Pos);
    }
}
