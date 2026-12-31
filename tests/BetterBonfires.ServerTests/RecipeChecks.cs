using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    sealed class CookPlayer : EntityPlayer
    {
        public override ItemSlot LeftHandItemSlot { get; set; } = new DummySlot();
    }

    static void CheckRecipes(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place)
    {
        var world=api.World;
        var bed=place("hearth",20,15);
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
        ItemStack Item(string path,int count=1) => new(world.GetItem(new AssetLocation("game",path))!,count);
        Check(bed.Use(new DummySlot(Item("stick",7)),true,true)==null,"recipe test rack");
        Check(bed.Use(new DummySlot(Item("firewood",12)),true,true)==null,"recipe test fuel");
        var left=bed.StationFor(0).Smelting;
        var right=bed.StationFor(1).Smelting;
        Check(left[0]==right[0] && right[1]==bed.Inventory[8] && right[2]==bed.Inventory[9] &&
            right.Pos==bed.Pos && right.pos==bed.Pos && right.Slots.SequenceEqual(bed.Inventory.Skip(10).Take(4)),
            "native row positions and offsets");
        Check(bed.Use(new DummySlot(new ItemStack(world.GetBlock(new AssetLocation("game:claypot-orange-fired"))!)),false,false)==null,
            "hang orange pot");
        foreach (var code in new[]{"resin","resin","powder-charcoal","powder-charcoal"})
        {
            var hand=new DummySlot(Item(code));
            Check(bed.Accepts(hand.Itemstack,0) && left.Slots.Contains(bed.Inventory.GetBestSuitedSlot(hand).slot) &&
                bed.Use(hand,true,false)==null && hand.Empty,"quick non-food pot input "+code);
        }
        bed.Light();
        for (int n=0;n<220 && left[1].Itemstack?.Block?.Variant["type"]=="fired";n++) tick(1);
        Check(left[1].Itemstack?.Collectible.Code.Path=="dirtyclaypot-orange-empty" &&
            left[3].Itemstack?.Collectible.Code.Path=="glueportion-pitch-hot" && left[3].StackSize==100,
            "pitch via quick input");

        if (api.ModLoader.IsModEnabled("rusticcookery"))
        {
            var ring=world.GetBlock(new AssetLocation("betterbonfires:stonefirepit-cold"))!;
            Check(ring.BlockBehaviors.Count(b=>b.GetType().FullName=="RusticCookery.BlockBehaviorBraising")==1,
                "one braising interaction on the stone firepit");
            var dish=world.GetBlock(new AssetLocation("rusticcookery:roastingdish-red-fired"))!;
            var actor=new CookPlayer { Api=api,World=world };
            var hand=new DummySlot(new ItemStack(dish,2));
            var player=new Builder((ServerMain)world,new BuilderData { EntityPlayer=actor,GameMode=EnumGameMode.Survival });
            ItemStack? taken=null;
            player.TestInventory=TestApi.For<IPlayerInventoryManager>((method,args)=>method.Name switch {
                "get_ActiveHotbarSlot"=>hand, "TryGiveItemstack"=>(taken=(ItemStack)args![0]!)!=null,
                _=>throw new Exception(method.Name)
            });
            var hit=new BlockSelection { Position=bed.Pos.EastCopy(),Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5) };
            bool Interact()=>world.BlockAccessor.GetBlock(hit.Position).OnBlockInteractStart(world,player,hit);
            Check(Interact() && right[1].StackSize==1 && hand.StackSize==1,"place single roasting dish on east station");
            actor.LeftHandItemSlot.Itemstack=Item("tongs");
            hand.Itemstack=Item("fat");
            Check(Interact() && hand.Empty && right[1].Itemstack?.Collectible.Code.Path=="braise","add fat with tongs");
            var braise=right[1].Itemstack!;
            for (int n=0;n<60 && braise.Attributes.GetFloat("fat")<1;n++)
            {
                braise.Attributes.SetLong("lastMs",world.ElapsedMilliseconds-1000);
                tick(1);
            }
            Check(braise.Attributes.GetFloat("fat")==1,"in-place fat rendering");
            hand.Itemstack=Item("redmeat-raw");
            Check(Interact() && hand.Empty,"add meat with tongs");
            Check(Interact() && right[1].Empty && taken?.Collectible.Code.Path=="braise" && left[3].StackSize==100,
                "take braise without changing neighbouring pot");
            api.Logger.Notification("BONFIRE_BRAISE_PASSED dish, tongs, fat, heat, meat and retrieval");
        }
        if (api.ModLoader.IsModEnabled("stickroast"))
        {
            var stick=world.GetItem(new AssetLocation("stickroast:roastingstick"))!;
            var behavior=stick.GetType().Assembly.GetType("StickRoast.RoastingStickBehavior",true)!;
            var find=behavior.GetMethod("GetBurningFirepit",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
            var hit=new BlockSelection { Position=bed.Pos.EastCopy(),Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.5,.5) };
            var heat=find.Invoke(null,[new EntityPlayer { Api=api,World=world },hit]) as BlockEntityFirepit;
            Check(heat?.IsBurning==true && heat.furnaceTemperature==bed.furnaceTemperature && heat.Inventory==right,
                "Stick Roast reads the active fire from the east cell");
        }
        if (api.ModLoader.IsModEnabled("vsslssmod"))
        {
            var bowl=new ItemStack(world.GetBlock(new AssetLocation("game:bowl-fire-fired"))!);
            var container=(BlockLiquidContainerBase)bowl.Collectible;
            container.SetContent(bowl,Item("waterportion",100));
            Check(new DummySlot(bowl).TryPutInto(world,right[1])==1,"water bowl in station");
            for (int n=0;n<15;n++) tick(1);
            Check(container.GetTemperature(world,right[1].Itemstack!)>20,"SLSS water heating");
            right[1].TakeOutWhole();
            api.Logger.Notification("BONFIRE_WATER_PASSED SLSS bowl heating");
        }
        if (api.ModLoader.IsModEnabled("candela"))
        {
            var hand=new DummySlot(new ItemStack(world.GetBlock(new AssetLocation("game:claypot-red-fired"))!));
            Check(bed.Use(hand,false,false,seat:1)==null && bed.Use(new DummySlot(Item("beeswax")),true,false,seat:1)==null,
                "quick beeswax input");
            for (int n=0;n<160 && right[3].Itemstack?.Collectible.Code.Domain!="candela";n++) tick(1);
            var wax=right[3].Itemstack!;
            Check(wax.Collectible.Code.Domain=="candela" && right[1].TryPutInto(world,hand)==1 && right[3].Empty &&
                hand.Itemstack!.Attributes.HasAttribute("candela:contents"),"take pot of molten wax");
            Check(bed.Use(hand,false,false,seat:1)==null && right[3].Itemstack?.Collectible==wax.Collectible &&
                right[3].StackSize==wax.StackSize && !right[1].Itemstack!.Attributes.HasAttribute("candela:contents"),
                "return pot of molten wax");
            api.Logger.Notification("BONFIRE_WAX_PASSED melt, lift and return");
        }
        CompareRecipes(api,bed,tick);
        world.BlockAccessor.SetBlock(0,bed.Pos);
        CheckOil(api,place("roast",20,15));
    }

    static void CheckOil(ICoreServerAPI api,BonfireEntity bed)
    {
        var world=api.World;
        var pot=new DummySlot(new ItemStack(world.GetBlock(new AssetLocation("game:claypot-cream-fired"))!));
        Check(bed.Inventory.GetBestSuitedSlot(pot).slot==bed.Inventory[2] && bed.Use(pot,false,false)==null,
            "place pot on rackless bed");
        var bucket=new DummySlot(new ItemStack(world.GetBlock(new AssetLocation("game:woodbucket"))!));
        var container=(BlockLiquidContainerBase)bucket.Itemstack!.Collectible;
        container.SetContent(bucket.Itemstack,new ItemStack(world.GetItem(new AssetLocation("game:waterportion"))!,100));
        var pour=new ItemStackMoveOperation(world,EnumMouseButton.Left,0,EnumMergePriority.DirectMerge,1);
        bed.Inventory[4].ActivateSlot(bucket,ref pour);
        var flour=new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:flour-flax"))!,3));
        for (int i=0;i<3;i++) Check(bed.Use(flour,true,false)==null,"add linseed ingredient");
        var fuel=new DummySlot(new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,6));
        Check(bed.Use(fuel,true,true)==null,"linseed fuel");
        bed.Light();
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(bed);
        for (int i=0;i<200 && !bed.Inventory[5].Empty;i++) tick(1);
        Check(bed.Inventory[4].Itemstack?.Collectible.Code.Path=="oilportion-flax" && !bed.Inventory[2].CanTake(),
            "linseed oil remains in pot");
        var collect=new ItemStackMoveOperation(world,EnumMouseButton.Right,0,EnumMergePriority.DirectMerge,1);
        bed.Inventory[4].ActivateSlot(bucket,ref collect);
        Check(bed.Inventory[4].Empty && bed.Inventory[2].CanTake() && container.GetContent(bucket.Itemstack)?.StackSize==10,
            "retrieve oil and release empty pot");
        world.BlockAccessor.SetBlock(0,bed.Pos);
    }

    // Exercise a one-serving batch from each registered recipe. The native
    // matcher decides priority when two mods register overlapping recipes.
    static void CompareRecipes(ICoreServerAPI api,BonfireEntity bed,Action<float> tick)
    {
        var world=api.World;
        var native=new InventorySmelting("smelting","recipe-test",api){pos=bed.Pos,Pos=bed.Pos};
        var actual=bed.StationFor(1).Smelting;
        var pot=(BlockCookingContainer)world.GetBlock(new AssetLocation("game:claypot-black-fired"))!;
        native[1].Itemstack=new ItemStack(pot);
        native[1].MarkDirty();
        var recipes=api.GetCookingRecipes();
        int tested=0;
        var unmatched=new List<string>();
        foreach (var recipe in recipes)
        {
            var sample=new List<ItemStack>();
            foreach (var ingredient in recipe.Ingredients!.Where(i=>i.MinQuantity>0))
            {
                var option=ingredient.ValidStacks.FirstOrDefault();
                if (option==null) continue;
                var stack=option.ResolvedItemstack?.Clone();
                if (stack==null && option.Code.Path.Contains('*'))
                {
                    var obj=world.Collectibles.FirstOrDefault(c=>c?.Code!=null && !c.IsMissing && c.WildCardMatch(option.Code));
                    if (obj!=null) stack=new ItemStack(obj);
                }
                if (stack==null) continue;
                stack.StackSize=option.StackSize;
                if (BlockLiquidContainerBase.GetContainableProps(stack) is { } liquid)
                    stack.StackSize=(int)Math.Ceiling(stack.StackSize*liquid.ItemsPerLitre*ingredient.PortionSizeLitres);
                for (int i=0;i<ingredient.MinQuantity;i++) sample.Add(stack.Clone());
            }
            if (sample.Count>4 || !recipe.Matches(sample.ToArray()))
            {
                unmatched.Add(recipe.Code!);
                continue;
            }
            actual[1].Itemstack=new ItemStack(pot);
            actual[1].MarkDirty();
            actual[2].Itemstack=null;
            actual[2].MarkDirty();
            for (int i=0;i<4;i++)
            {
                native[3+i].Itemstack=sample.ElementAtOrDefault(i);
                actual[3+i].Itemstack=native[3+i].Itemstack?.Clone();
                actual[3+i].MarkDirty();
            }
            if (!pot.CanSmelt(world,native,native[1].Itemstack!,null!))
            {
                unmatched.Add(recipe.Code!);
                continue;
            }
            var matched=pot.GetMatchingCookingRecipe(world,sample.ToArray(),out int servings)!;
            Check(bed.RecipeHint(1)==native.GetOutputText(),"recipe preview "+recipe.Code);
            bed.Inventory[0].Itemstack=new ItemStack(world.GetItem(new AssetLocation("game:charcoal"))!,16);
            bed.Inventory[0].MarkDirty();
            var before=actual[1].Itemstack;
            for (int n=0;n<600 && actual[1].Itemstack==before;n++) tick(1);
            if (matched.CooksInto?.ResolvedItemstack is { } expected)
                Check(actual[3].Itemstack?.Collectible==expected.Collectible && actual[3].StackSize==expected.StackSize*servings &&
                    actual[1].Itemstack?.Block is BlockCookingContainer,"in-pot result "+recipe.Code+" "+bed.RecipeHint(1));
            else Check(actual[2].Itemstack?.Attributes.GetString("recipeCode")==matched.Code && actual[1].Empty,
                "meal result "+recipe.Code+" "+bed.RecipeHint(1));
            tested++;
        }
        Check(tested>0 && unmatched.Count==0,"unmatched recipe samples: "+string.Join(',',unmatched));
        api.Logger.Notification($"BONFIRE_RECIPES_PASSED {tested}/{recipes.Count} batches");
    }
}
