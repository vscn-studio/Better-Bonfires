using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    static void CheckBedReload(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place,Builder player)
    {
        var world=api.World;
        var ba=world.BlockAccessor;
        var hand=new DummySlot();
        player.TestInventory=TestApi.For<IPlayerInventoryManager>((m,_)=>m.Name=="get_ActiveHotbarSlot" ? hand : throw new Exception(m.Name));
        player.Entity.Controls.ShiftKey=player.Entity.Controls.CtrlKey=false;
        ItemStack Item(string path,int count) => new(world.GetItem(new AssetLocation("game",path))!,count);
        ItemStack Block(string path) => new(world.GetBlock(new AssetLocation("game",path))!);
        Check(BonfireEntity.HasSculptedBed(Block("peatbrick")),"block peat uses the patchy brick model");
        foreach (var code in new[]{"leaves-placed-birch","bambooleaves-green-placed","fern-cinnamonfern"})
        {
            var plant=Block(code);
            var category=FuelPile.Kind(plant.Block.Code,plant.Block.BlockMaterial);
            Check(category==(code.Contains("leaves")?PileKind.Leaves:PileKind.Frond) &&
                BonfireEntity.ResolveFuel(world,new BlockPos(0,100,0,0),plant)!=null,"leafy fuel "+code);
        }
        int hits=0;
        foreach (var design in BetterBonfires.Core.Design.All.Values)
        {
            var bed=place(design.Id,20,15);
            var pos=bed.Pos;
            var inv=bed.Inventory;
            inv[0].Itemstack=Item("firewood",3);
            inv[26].Itemstack=Item("stone-granite",2);
            if (design.Rack>0) inv[1].Itemstack=Item("stick",design.Rack);
            for (int n=0;n<design.Capacity;n++)
            {
                int input=2+6*n;
                if (design.CanHang(n))
                {
                    inv[input].Itemstack=Block("claypot-red-fired");
                    inv[input+2].Itemstack=Item("redmeat-raw",2);
                }
                else inv[input].Itemstack=Item("redmeat-raw",3);
            }
            if (design.Id=="beacon")
            {
                inv[2].Itemstack=Block("crucible-red-fired");
                inv[4].Itemstack=Item("nugget-nativecopper",20);
                inv[0].Itemstack=Item("drygrass",1);
                bed.Light();
                Check(inv[0].Empty && bed.DisplayFuel(BetterBonfires.Core.Fuel.Brush)?.Item is ItemDryGrass,
                    "last bundle survives removal from the reserve");
                inv[0].Itemstack=Block("hay-normal-ud");
                inv[0].Itemstack!.StackSize=9;
                inv[0].MarkDirty();
            }
            var saved=new TreeAttribute();
            bed.ToTreeAttributes(saved);
            // Recreate ServerChunk.AfterDeserialization. Reusing a tree
            // directly or applying it to a placed BE skips the ID-only phase.
            var bytes=TreeAttribute.CreateFromBytes(saved.ToBytes());
            ba.RemoveBlockEntity(pos);
            var restored=(BonfireEntity)api.ClassRegistry.CreateBlockEntity("BetterBonfire");
            restored.CreateBehaviors(ba.GetBlock(pos),world);
            restored.FromTreeAttributes(bytes,world);
            Check(restored.Inventory[2].Itemstack is { Collectible:null },"expected unresolved save: "+design.Id);
            restored.Initialize(api);
            ba.SpawnBlockEntity(restored);
            Check(restored.IsBurning==(design.Id=="beacon") && restored.StoneCount==2,"saved heat and edging "+design.Id);
            for (int i=0;i<inv.Count;i++)
                Check(restored.Inventory[i].StackSize==inv[i].StackSize &&
                    restored.Inventory[i].Itemstack?.Collectible.Code==inv[i].Itemstack?.Collectible.Code,"reload slot "+design.Id+"/"+i);
            if (design.Id=="beacon")
            {
                Check(restored.Inventory[4].MaxSlotStackSize>=20,"crucible configuration after resolving IDs");
                Check(restored.DisplayFuel(BetterBonfires.Core.Fuel.Brush)?.Item is ItemDryGrass,
                    "current bundle preserved through binary reload despite a different reserve");
                var info=new System.Text.StringBuilder();
                restored.GetBlockInfo(player,info);
                Check(info.ToString().Contains(Item("drygrass",1).GetName()+" \u00d7 1  \u2192  "+
                    Block("hay-normal-ud").GetName()+" \u00d7 9"),"hover lists the burning piece and exact reserve");
                var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(restored);
                for (int t=0;t<5;t++) tick(1);
                var after=new TreeAttribute();
                restored.ToTreeAttributes(after);
                Check(after.GetBool("chargeBlock") && after.GetString("chargeCode")=="game:hay-normal-ud" &&
                    restored.DisplayFuel(null)?.Block?.Code.Path=="hay-normal-ud" && restored.Inventory[0].StackSize==8,
                    "one hay block moves from the nine-piece reserve to the burning layer");
                Check(after.GetInt("bedConsumed")==1 && restored.FuelFraction<=.9f,
                    "mixed bed tracks consumed grass across automatic refuel");
                float remaining=restored.FuelFraction;
                int stage=restored.PileStage;
                restored.FromTreeAttributes(TreeAttribute.CreateFromBytes(after.ToBytes()),world);
                Check(restored.FuelFraction==remaining && restored.PileStage==stage,
                    "bed stage and gauge survive binary synchronization");
            }
            for (int x=-design.RadiusX;x<=design.RadiusX;x++)
            for (int z=-design.RadiusZ;z<=design.RadiusZ;z++)
            {
                var hit=new BlockSelection{Position=pos.AddCopy(x,0,z),Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5)};
                Check(ba.GetBlock(hit.Position).OnBlockInteractStart(world,player,hit) && ba.GetBlockEntity(pos)==restored,
                    "open reloaded "+design.Id+" at "+x+","+z);
                hits++;
            }
            if (design.Id is "beacon" or "kiln")
            {
                ba.RemoveBlockEntity(pos);
                var hit=new BlockSelection{Position=pos.EastCopy(),Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5)};
                var part=ba.GetBlock(hit.Position);
                hand.Itemstack=Item("firewood",1);
                Check(!part.OnBlockInteractStart(world,player,hit) && ba.GetBlockEntity(pos)==null,"guard missing entity");
                hand.Itemstack=null;
                Check(part.OnBlockInteractStart(world,player,hit) && ba.GetBlockEntity(pos) is BonfireEntity { IsHot:false } repaired &&
                    repaired.Inventory.Empty && ba.GetBlock(pos).Variant["phase"]=="cold" && ba.GetBlock(hit.Position)==part,
                    "recover orphaned "+design.Id);
            }
            ba.SetBlock(0,pos);
        }
        api.Logger.Notification($"BONFIRE_RELOAD_PASSED {hits} centre and edge clicks after binary chunk load, orphan repair");
    }

    static void CheckInputs(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place,Builder player)
    {
        var world=api.World;
        ItemStack Item(string path,int count=1) => new(world.GetItem(new AssetLocation("game",path)) ?? throw new Exception(path),count);
        ItemStack Block(string path) => new(world.GetBlock(new AssetLocation("game",path))!);
        var bed=place("roast",20,15);
        var fuel=bed.Inventory[0];
        var cursor=new InventoryGeneric(1,"mouse","fuel-swap",api)[0];
        void ClickFuel(EnumMouseButton button)
        {
            var move=new ItemStackMoveOperation(world,button,0,EnumMergePriority.DirectMerge,cursor.StackSize);
            fuel.ActivateSlot(cursor,ref move);
        }
        fuel.Itemstack=Item("charcoal",9);
        cursor.Itemstack=Item("stick",50);
        ClickFuel(EnumMouseButton.Left);
        Check(fuel.Itemstack!.Collectible.Code.Path=="stick" && fuel.StackSize==50 &&
            cursor.Itemstack!.Collectible.Code.Path=="charcoal" && cursor.StackSize==9,"native 50 sticks for 9 charcoal");
        ClickFuel(EnumMouseButton.Right);
        Check(fuel.StackSize==9 && cursor.StackSize==50,"right click swaps whole stacks");
        cursor.Itemstack=Item("stone-granite",2);
        ClickFuel(EnumMouseButton.Left);
        Check(fuel.StackSize==2 && cursor.StackSize==9 && !bed.Ready,"manual storage does not turn stone into fuel");
        bed.Light();
        Check(!bed.IsBurning && fuel.StackSize==2,"stone is not consumed");
        ClickFuel(EnumMouseButton.Left);
        Check(fuel.StackSize==9 && cursor.StackSize==2,"return inert stack");
        cursor.Itemstack=Item("drygrass",64);
        Check(bed.Use(cursor,false,true)==null && fuel.StackSize==64 && cursor.StackSize==9,"Ctrl-click fuel swap");
        fuel.TakeOutWhole();
        var hand=new DummySlot(Item("powder-charcoal",4));
        player.TestInventory=TestApi.For<IPlayerInventoryManager>((m,_)=>m.Name=="get_ActiveHotbarSlot" ? hand : throw new Exception(m.Name));
        var hit=new BlockSelection { Position=bed.Pos,Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5) };
        player.Entity.Controls.ShiftKey=false;
        Check(bed.Block.OnBlockInteractStart(world,player,hit) && hand.StackSize==4 && fuel.Empty,"plain click opens with fuel");
        var help=bed.Block.GetPlacedBlockInteractionHelp(world,hit,player);
        Check(help.Any(h=>h.ActionLangCode=="blockhelp-firepit-open") &&
            help.Any(h=>h.ActionLangCode=="blockhelp-firepit-refuel" && h.HotKeyCode=="shift"),"native hover help");
        player.Entity.Controls.ShiftKey=true;
        Check(bed.Block.OnBlockInteractStart(world,player,hit) && hand.StackSize==3 && fuel.StackSize==1,"single quick refuel");
        player.Entity.Controls.ShiftKey=false;
        Check(hand.TryPutInto(world,fuel,3)==3 && fuel.StackSize==4,"powder drag");
        bed.Light();
        var saved=new TreeAttribute();
        bed.ToTreeAttributes(saved);
        bed.FromTreeAttributes(saved,world);
        Check(saved.GetString("fuel")=="powder" && saved.GetFloat("peak")==1100 && saved.GetFloat("duration")==24 &&
            bed.IsBurning && fuel.StackSize==3,"powder ignition and reload");
        cursor.Itemstack=Item("drygrass",50);
        ClickFuel(EnumMouseButton.Left);
        Check(cursor.StackSize==3 && fuel.StackSize==50 && bed.DisplayFuel(null)?.Collectible.Code.Path=="powder-charcoal",
            "hot swap preserves burning powder until it expires");
        fuel.TakeOutWhole();
        foreach (var code in new[]{"flaxfibers","flaxtwine","beeswax","cloth-plain","rope","pulp-linen","fat","cattailtops"})
            Check(fuel.CanTakeFrom(new DummySlot(Item(code))),"additional fuel "+code);
        foreach (var code in new[]{"powder-borax","powder-flint","powder-sulfur","stone-granite"})
        {
            var inert=new DummySlot(Item(code));
            Check(fuel.CanTakeFrom(inert) && BonfireEntity.ResolveFuel(world,bed.Pos,inert.Itemstack)==null &&
                bed.Inventory.GetBestSuitedSlot(inert).slot!=fuel,"manual storage only, nonfuel "+code);
        }
        int fuels=0;
        foreach(var obj in world.Collectibles)
        {
            if (obj?.Code==null || obj.CombustibleProps is not { BurnTemperature:>0,BurnDuration:>0 }) continue;
            var stack=new ItemStack(obj);
            if (obj.GetCombustibleProperties(world,stack,null) is not { BurnTemperature:>0,BurnDuration:>0 }) continue;
            Check(fuel.CanTakeFrom(new DummySlot(stack)),"registered fuel "+obj.Code);
            fuels++;
        }
        var bucket=new DummySlot(Block("woodbucket"));
        var container=(BlockLiquidContainerBase)bucket.Itemstack!.Block!;
        container.SetContent(bucket.Itemstack,Item("waterportion",500));
        void Transfer(BonfireEntity fire,EnumMouseButton button)
        {
            var op=new ItemStackMoveOperation(world,button,0,EnumMergePriority.DirectMerge,1);
            fire.Inventory[4].ActivateSlot(bucket,ref op);
        }
        Transfer(bed,EnumMouseButton.Left);
        Check(bed.Inventory[4].Empty,"no liquid without vessel");
        Check(bed.Use(new DummySlot(Block("crucible-red-fired")),false,false)==null,"place crucible");
        Transfer(bed,EnumMouseButton.Left);
        Check(bed.Inventory[4].Empty && !bed.Inventory[4].CanHold(new DummySlot(Item("redmeat-raw"))),"crucible storage rules");
        Check(bed.Use(new DummySlot(Item("nugget-nativecopper",20)),false,true)==null &&
            bed.Inventory[4].StackSize==20 && bed.RecipeHint(0).Length>0,"crucible charge and preview");
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
        Check(new DummySlot(Item("charcoal",8)).TryPutInto(world,fuel,8)>0,"hot fuel reserve");
        var control=place("roast",24,15);
        Check(control.Use(new DummySlot(Block("crucible-red-fired")),false,false)==null &&
            control.Use(new DummySlot(Item("nugget-nativecopper",20)),false,true)==null &&
            control.Use(new DummySlot(Item("powder-charcoal",1)),false,true)==null,"matched crucible control");
        control.Light();
        new DummySlot(Item("charcoal",8)).TryPutInto(world,control.Inventory[0],8);
        var controlTick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(control);
        Check(bed.Use(new DummySlot(Item("stone-granite",64)),false,true)==null &&
            bed.StoneCount==bed.Layout.Stones,"complete stone ring");
        float Charge(BonfireEntity fire)
        {
            var copper=fire.Inventory[4].Itemstack!;
            return copper.Collectible.GetTemperature(world,copper);
        }
        for (int i=0;i<100;i++) { tick(.1f); controlTick(.1f); }
        Check(bed.furnaceTemperature>control.furnaceTemperature && Charge(bed)>Charge(control),
            "faster furnace and copper charge");
        int melt=100,plain=100;
        while (bed.Inventory[3].Empty && melt<5000) { tick(.1f); melt++; }
        while (control.Inventory[3].Empty && plain<5000) { controlTick(.1f); plain++; }
        Check(melt<plain && control.Inventory[3].Itemstack?.Block is BlockSmeltedContainer,"earlier copper pour");
        api.Logger.Notification($"BONFIRE_HEATING_PASSED copper from cold, no stones {plain/10f}s, complete ring {melt/10f}s");
        world.BlockAccessor.SetBlock(0,control.Pos);
        Check(bed.Inventory[3].Itemstack?.Block is BlockSmeltedContainer && bed.Inventory[4].Empty,"smelt real copper");
        world.BlockAccessor.SetBlock(0,bed.Pos);
        var kitchen=place("tripod",20,15);
        kitchen.Use(new DummySlot(Item("stick",20)),true,true);
        CompareSlots(api,kitchen);
        Check(kitchen.Use(new DummySlot(Block("claypot-red-fired")),false,false)==null,"hang kitchen pot");
        var grass=new DummySlot(Item("drygrass",64));
        var reserve=kitchen.Inventory[0];
        Check(kitchen.Inventory.GetBestSuitedSlot(grass).slot==reserve &&
            kitchen.Inventory.GetBestSuitedSlot(grass,null,[reserve]).slot==null,"grass prefers fuel and respects skipped slots");
        reserve.Itemstack=Item("drygrass",64);
        Check(kitchen.Inventory.GetBestSuitedSlot(grass).slot==null,"grass overflow never fills a pot");
        reserve.Itemstack=Item("firewood");
        Check(kitchen.Inventory.GetBestSuitedSlot(grass).slot==null && kitchen.Inventory[4].CanHold(grass),
            "shifting grass never fills a pot, manual ingredient placement remains available");
        reserve.Itemstack=null;
        reserve.MarkDirty();
        Transfer(kitchen,EnumMouseButton.Left);
        Check(!kitchen.Inventory[4].Empty && !kitchen.Inventory[4].CanTake() && !kitchen.Inventory[2].CanTake(),"pot accepts liquid");
        Transfer(kitchen,EnumMouseButton.Right);
        Check(kitchen.Inventory[4].Empty && container.GetCurrentLitres(bucket.Itemstack)==5,"recover cooking water");
        Transfer(kitchen,EnumMouseButton.Left);
        Check(kitchen.Use(new DummySlot(Item("vegetable-carrot")),true,false)==null,"add soup vegetable");
        kitchen.Use(new DummySlot(Item("firewood",8)),false,true);
        kitchen.Light();
        tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(kitchen);
        for (int i=0;i<250 && kitchen.Inventory[3].Empty;i++) tick(1);
        Check(kitchen.Inventory[3].Itemstack?.Attributes.GetString("recipeCode")=="soup","soup from real bucket transfer");
        kitchen.Inventory[3].TakeOutWhole();
        kitchen.Inventory[3].MarkDirty();
        Check(kitchen.Use(new DummySlot(Block("claypot-red-fired")),false,false)==null,"second pot");
        for (int i=0;i<4;i++)
        {
            var part=new DummySlot(Item(i<2?"resin":"powder-charcoal"));
            Check(part.TryPutInto(world,kitchen.Inventory[4+i],1)==1,"non-food ingredient "+i);
        }
        for (int i=0;i<250 && kitchen.Inventory[2].Itemstack?.Block?.Code.Path=="claypot-red-fired";i++) tick(1);
        Check(kitchen.Inventory[2].Itemstack?.Block?.Code.Path=="dirtyclaypot-red-empty" &&
            kitchen.Inventory[4].Itemstack?.Collectible.Code.Path=="glueportion-pitch-hot","pitch glue in dirty pot");
        world.BlockAccessor.SetBlock(0,kitchen.Pos);
        var sheaf=place("tripod",20,15);
        Check(sheaf.Use(new DummySlot(Item("drygrass",4)),true,true)==null,"add dry grass");
        sheaf.Light();
        var stages=new HashSet<int>();
        tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(sheaf);
        for (int i=0;i<500 && sheaf.IsBurning;i++)
        {
            stages.Add(sheaf.PileStage);
            tick(.1f);
        }
        Check(stages.SetEquals([1,2,3,4,5]) && sheaf.IsHot && !sheaf.IsBurning,"actual grass burn through five stages to embers");
        world.BlockAccessor.SetBlock(0,sheaf.Pos);
        api.Logger.Notification($"BONFIRE_INPUTS_PASSED {fuels} registered burnable variants, powder, hover hints, hotkeys, soup, pitch and copper");
    }

    static void CheckServing(BonfireEntity bed,Builder user)
    {
        var world=bed.Api.World;
        var slot=bed.Inventory[3];
        var pot=(BlockCookedContainer)slot.Itemstack!.Block!;
        pot.SetQuantityServings(world,slot.Itemstack,2);
        var bowl=world.GetBlock(new AssetLocation("game:bowl-red-fired"))!;
        var hand=new DummySlot(new ItemStack(bowl,3));
        ItemStack? received=null;
        user.TestInventory=TestApi.For<IPlayerInventoryManager>((m,a)=>m.Name switch {
            "get_ActiveHotbarSlot"=>hand, "TryGiveItemstack"=>(received=(ItemStack)a![0]!)!=null, _=>throw new Exception(m.Name)
        });
        var pos=bed.Pos.WestCopy();
        var hit=new BlockSelection { Position=pos,Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5) };
        bool Serve()=>world.BlockAccessor.GetBlock(pos).OnBlockInteractStart(world,user,hit);
        Check(world.BlockAccessor.GetBlock(pos).GetPlacedBlockInteractionHelp(world,hit,user)
            .Any(h=>h.ActionLangCode=="betterbonfires:help-serve"),"serve help on edge");
        ((BlockLiquidContainerBase)bowl).SetContent(hand.Itemstack!,new ItemStack(world.GetItem(new AssetLocation("game:waterportion"))!,100));
        Check(bed.Use(hand,false,false,user)=="invalid" && hand.StackSize==3 &&
            pot.GetQuantityServings(world,slot.Itemstack)==2 && received==null,"filled bowls cannot take food");
        hand.Itemstack=new ItemStack(bowl,3);
        Check(Serve() && hand.StackSize==2 && received?.Block is BlockMeal &&
            pot.GetQuantityServings(world,slot.Itemstack)==1,"stacked bowl serves one portion on west pot");
        hand.Itemstack=new ItemStack(bowl);
        Check(Serve() && hand.Itemstack?.Block is BlockMeal && slot.Itemstack.Block is BlockCookingContainer &&
            bed.Inventory[9].Itemstack?.Block is BlockCookedContainer,"single bowl empties only the aimed pot");
        var filled=bed.Inventory[9].TakeOutWhole();
        filled.Collectible.SetTemperature(world,filled,20);
        Check(bed.Use(new DummySlot(filled),false,false,seat:1)==null,"place cooked pot for reheating");
        bed.Use(new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!)),false,false);
        bed.Light();
        typeof(BonfireEntity).GetMethod("TickFire",Private)!.Invoke(bed,[1f]);
        Check(filled.Collectible.GetTemperature(world,bed.Inventory[8].Itemstack!)>20,"reheat meal");
        bed.Inventory[9].Itemstack=bed.Inventory[8].TakeOutWhole();
        bed.CoolNow(1,null!);
    }
}
