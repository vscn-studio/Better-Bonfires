using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    static void CompareSlots(ICoreServerAPI api,BonfireEntity bed)
    {
        var world=api.World;
        var native=new InventorySmelting("smelting","comparison",api){pos=bed.Pos};
        var target=bed.Inventory;
        var counts=new Dictionary<string,int>();
        var missing=new Dictionary<string,List<string>>();
        void Probe(string name,ItemSlot original,ItemSlot bonfire,DummySlot src)
        {
            // TryPutInto checks dimensions separately from CanTakeFrom.
            if (!original.CanTakeFrom(src) || !native.CanContain(original,src) || !original.CanHold(src)) return;
            counts[name]=counts.GetValueOrDefault(name)+1;
            if (bonfire.CanTakeFrom(src) && bonfire.CanHold(src) && target.CanContain(bonfire,src)) return;
            if (!missing.TryGetValue(name,out var list)) missing[name]=list=[];
            list.Add(src.Itemstack!.Collectible.Code.ToString());
        }
        var stacks=world.Collectibles.Where(obj=>obj?.Code!=null && !obj.IsMissing && obj.Id>0)
            .Select(obj=>new DummySlot(new ItemStack(obj))).ToArray();
        foreach (var src in stacks)
        {
            var stack=src.Itemstack!;
            var obj=stack.Collectible;
            var props=obj.GetCombustibleProperties(world,stack,null);
            Probe("fuel",native[0],target[0],src);
            Probe("input",native[1],target[2],src);
            if (props is { BurnTemperature:>0, BurnDuration:>0 })
            {
                Probe("burn",native[0],target[0],src);
                Check(BonfireEntity.ResolveFuel(world,bed.Pos,stack)!=null,"dynamic fuel "+obj.Code);
            }
            if (stack.ItemAttributes?["allowHeating"].AsBool()==true) Probe("heat",native[1],target[2],src);
            if (stack.ItemAttributes?.KeyExists("cookingContainerSlots")==true) Probe("vessel",native[1],target[2],src);
            if (props?.RequiresContainer!=true && obj.CanSmelt(world,native,stack,null)) Probe("smelt",native[1],target[2],src);
            if (obj.GetNutritionProperties(world,stack,null)!=null || stack.ItemAttributes?["nutritionPropsWhenInMeal"].Exists==true)
                Probe("food",native[1],target[2],src);
        }
        foreach (var code in new[]{"claypot-red-fired","dirtyclaypot-red-empty","crucible-red-fired"})
        {
            var vessel=new ItemStack(world.GetBlock(new AssetLocation("game",code))!);
            native[1].Itemstack=vessel;
            native[1].MarkDirty();
            target[2].Itemstack=vessel.Clone();
            target[2].MarkDirty();
            for (int i=0;i<4;i++)
            {
                var expected=(ItemSlotWatertight)native[3+i];
                var actual=(ItemSlotWatertight)target[4+i];
                Check(expected.MaxSlotStackSize==actual.MaxSlotStackSize && expected.StorageType==actual.StorageType &&
                    expected.capacityLitres==actual.capacityLitres,"vanilla vessel limits "+code+" #"+i);
            }
            foreach (var src in stacks) Probe(code,native[3],target[4],src);
        }
        target[2].Itemstack=null;
        target[2].MarkDirty();
        foreach (var (name,count) in counts)
        {
            var list=missing.GetValueOrDefault(name)??[];
            api.Logger.Notification($"BONFIRE_COMPARE {name} {count} missing {list.Count} {string.Join(',',list.Take(8))}");
        }
        Check(missing.Count==0 && counts["food"]>0 && counts["vessel"]>0 && counts["burn"]>0,"missing vanilla slot inputs");
        CheckManualPlacement(api,bed);
        if (api.ModLoader.IsModEnabled("herbalinfusions"))
        {
            var kettle=new ItemStack(world.GetBlock(new AssetLocation("herbalinfusions:clayteapot"))!);
            var water=new ItemStack(world.GetItem(new AssetLocation("game:waterportion"))!,100);
            var container=(BlockLiquidContainerBase)kettle.Block!;
            container.SetContent(kettle,water);
            Check(bed.Use(new DummySlot(kettle),false,false)==null && target[4].MaxSlotStackSize==3,"declarative teapot");
            var herb=new DummySlot(new ItemStack(world.GetBlock(new AssetLocation("game:flower-wilddaisy-free"))!));
            // Flowers are fuel too. Put one directly into the pot, as with resin and charcoal powder.
            Check(target.GetBestSuitedSlot(herb).slot==target[0],"shift-click flower as fuel");
            Check(herb.TryPutInto(world,target[4])==1 && herb.Empty && target[4].StackSize==1,"brew a daisy");
            Check(!string.IsNullOrEmpty(bed.RecipeHint(0)) && bed.RecipeHint(0)==bed.StationFor(0).Smelting.GetOutputText(),
                "Herbal Infusions recipe preview");
            Check(bed.Use(new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,6)),true,true)==null,"tea fuel");
            bed.Light();
            var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
            for(int n=0;n<400 && target[3].Empty;n++) tick(1);
            Check(!target[3].Empty && container.GetContent(target[3].Itemstack!)?.Collectible.Code.Path.StartsWith("teaportion")==true &&
                target[4].Empty && target[2].Empty,"brewed Herbal Infusions tea");
            target[3].TakeOutWhole();
            target[0].TakeOutWhole();
            bed.CoolNow(1,null!);
            api.Logger.Notification("BONFIRE_TEA_PASSED declared grid, 1 L and wild daisy");
        }
    }

    static void CheckManualPlacement(ICoreServerAPI api,BonfireEntity bed)
    {
        var world=api.World;
        var inv=bed.Inventory;
        var cursor=new InventoryGeneric(1,"mouse","input-swap",api)[0];
        ItemStack Item(string path,int amount=1) => new(world.GetItem(new AssetLocation("game",path))!,amount);
        void Click(int index,ItemStack? held)
        {
            cursor.Itemstack=held;
            var op=new ItemStackMoveOperation(world,EnumMouseButton.Left,0,EnumMergePriority.DirectMerge,cursor.StackSize);
            inv[index].ActivateSlot(cursor,ref op);
        }

        var shoots=Item("vegetable-bambooshoot",3);
        Check(inv.GetBestSuitedSlot(new DummySlot(shoots)).slot==inv[2],"food can shift-click onto bed");
        Click(2,shoots);
        Check(cursor.Empty && inv[2].StackSize==3 && bed.RecipeHint(0)=="","no fake recipe for bamboo shoots");
        Click(2,Item("redmeat-raw",5));
        Check(inv[2].StackSize==5 && cursor.StackSize==3,"swap different station inputs");
        Click(2,new ItemStack(world.GetBlock(new AssetLocation("game:claypot-red-fired"))!,2));
        Check(cursor.StackSize==2 && inv[2].StackSize==5,"cannot swap two vessels onto one hook");
        Click(2,null);
        inv[3].Itemstack=Item("redmeat-cooked");
        inv[3].MarkDirty();
        Click(2,Item("bushmeat-raw"));
        Check(!cursor.Empty && inv[2].Empty,"different output blocks new input");
        Click(2,Item("redmeat-raw"));
        Check(cursor.Empty && inv[2].StackSize==1,"matching output accepts more raw meat");
        Click(3,Item("redmeat-cooked"));
        Check(inv[3].Empty && cursor.StackSize==2,"output only moves toward cursor");
        Click(2,Item("nugget-nativecopper",20));
        Check(inv[2].StackSize==20 && bed.RecipeHint(0).Contains(
            Vintagestory.API.Config.Lang.Get("Can't smelt, requires smelting container (i.e. Crucible)")),"crucible hint");
        Click(2,null);
        var inert=new DummySlot(Item("powder-borax"));
        Check(inv.GetBestSuitedSlot(inert).slot==null && inv[2].CanHold(inert),"no automatic storage of unrelated items");

        Click(2,Item("redmeat-raw"));
        Click(0,Item("charcoal"));
        bed.Light();
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
        for(int n=0;n<800 && bed.CookingFraction(0)==0;n++) tick(.1f);
        Check(bed.CookingFraction(0)>0 && inv[3].Empty,"cooking before swap");
        float fraction=bed.FuelFraction;
        Click(0,Item("stone-granite",8));
        Check(bed.FuelFraction==fraction && inv[0].StackSize==8,"inert reserve does not extend the gauge");
        Click(2,Item("bushmeat-raw"));
        Check(bed.CookingFraction(0)==0 && inv[2].Itemstack!.Collectible.Code.Path=="bushmeat-raw","new roast starts fresh");
        bed.CoolNow(1,null!);
        Click(2,null);
        Click(0,null);
    }
}
