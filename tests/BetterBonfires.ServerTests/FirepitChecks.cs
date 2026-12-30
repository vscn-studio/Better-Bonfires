using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    const BindingFlags Private=BindingFlags.NonPublic | BindingFlags.Instance;

    sealed class FireTarget : EntityAgent
    {
        public int Received;
        public override bool ReceiveDamage(DamageSource source,float amount)
        {
            Check(source.Source==EnumDamageSource.Block && source.Type==EnumDamageType.Fire &&
                source.SourceBlock is BonfireBlock && amount==.5f,"fire damage attributes");
            Received++;
            return true;
        }
    }

    static void CheckHeat(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place,
        BonfireEntity hearth,BonfireEntity mess,IPlayer player)
    {
        var world=api.World;
        var ba=world.BlockAccessor;
        ItemStack Meat(int n=1) => new(world.GetItem(new AssetLocation("game:redmeat-raw"))!,n);
        var probe=new FireTarget {Api=api,World=world};
        void Stand(BlockPos cell)
        {
            probe.Pos.SetPos(cell.X+.5,cell.Y,cell.Z+.5);
            probe.Received=0;
            var block=ba.GetBlock(cell);
            for(int i=0;i<1000;i++) block.OnEntityInside(world,probe,cell);
        }
        Stand(hearth.Pos);
        Check(probe.Received>0,"centre burns");
        Stand(mess.Pos.WestCopy());
        Check(probe.Received>0,"end burns");
        Stand(hearth.Pos.EastCopy());
        Check(probe.Received==0,"outside bed");
        var side=mess.Pos.WestCopy();
        var aim=new BlockSelection {Position=side,Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.25,.5)};
        var slot=new DummySlot();
        var inv=TestApi.For<IPlayerInventoryManager>((m,a)=>m.Name=="get_ActiveHotbarSlot"?slot:throw new Exception(m.Name));
        ((Builder)player).TestInventory=inv;
        var user=player;
        foreach (var item in new ItemStack[]{
            new(world.GetBlock(new AssetLocation("game:torch-basic-lit-up"))!),
            new(world.GetBlock(new AssetLocation("game:torch-basic-extinct-up"))!),
            new(world.GetItem(new AssetLocation("game:firestarter"))!)})
        {
            slot.Itemstack=item;
            Check(!ba.GetBlock(side).OnBlockInteractStart(world,user,aim),"handheld priority "+item.Collectible.Code);
            foreach (string code in new[]{"game:firepit-construct1","game:firepit-cold","betterbonfires:stonefirepit-cold"})
                Check(!world.GetBlock(new AssetLocation(code))!.OnBlockInteractStart(world,user,aim),"handheld priority "+code);
        }
        slot.Itemstack=null;
        Check(ba.GetBlock(side).OnBlockInteractStart(world,user,aim) && !mess.Inventory[2].Empty,"empty hand");
        var compare=place("tripod",20,15);
        Stand(compare.Pos);
        Check(probe.Received==0,"cold bed does not burn");
        var pos=compare.Pos.EastCopy();
        ba.SetBlock(world.GetBlock(new AssetLocation("game:firepit-cold"))!.Id,pos);
        var native=(BlockEntityFirepit)ba.GetBlockEntity(pos)!;
        var wood=new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,4);
        native.fuelStack=wood.Clone();
        native.inputStack=Meat(3);
        native.canIgniteFuel=true;
        native.igniteFuel();
        Check(compare.Use(new DummySlot(wood),false,true)==null &&
              compare.Use(new DummySlot(Meat(3)),false,true)==null,"reference materials");
        compare.Light();
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!;
        var burn=typeof(BlockEntityFirepit).GetMethod("OnBurnTick",Private)!;
        var input=typeof(BonfireEntity).GetMethod("InputTemperature",Private)!;
        for(int n=1;n<=400;n++)
        {
            tick.Invoke(compare,[.1f]);
            burn.Invoke(native,[.1f]);
            float food=(float)input.Invoke(compare,[0])!;
            Check(Math.Abs(compare.furnaceTemperature-native.furnaceTemperature)<.001f &&
                  Math.Abs(food-native.InputStackTemp)<.001f,$"thermal {n} {compare.furnaceTemperature} {native.furnaceTemperature} {food} {native.InputStackTemp}");
        }
        Check(native.inputStackCookingTime>0,"heated enough");
        api.Logger.Notification($"BONFIRE_HEAT_PASSED 400 native ticks, {native.furnaceTemperature:F1} C bed, {native.InputStackTemp:F1} C meat, contact burns and handheld priority");
        ba.SetBlock(0,pos);
        ba.SetBlock(0,compare.Pos);

        compare=place("tripod",20,15);
        ba.SetBlock(world.GetBlock(new AssetLocation("game:firepit-cold"))!.Id,pos);
        native=(BlockEntityFirepit)ba.GetBlockEntity(pos)!;
        var pot=new ItemStack(world.GetBlock(new AssetLocation("game:claypot-red-fired"))!);
        native.inputStack=pot.Clone();
        native.otherCookingSlots[0].Itemstack=Meat();
        native.otherCookingSlots[1].Itemstack=Meat();
        native.fuelStack=new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,4);
        native.canIgniteFuel=true;
        native.igniteFuel();
        foreach(var item in new[]{new ItemStack(world.GetItem(new AssetLocation("game:stick"))!,6),
            pot,Meat(),Meat(),new ItemStack(world.GetItem(new AssetLocation("game:firewood"))!,4)})
            Check(compare.Use(new DummySlot(item),item.Item?.Code.Path=="stick",true)==null,"pot test inputs "+item.Collectible.Code);
        var lid=typeof(BonfireEntity).GetMethod("LidMaterial",Private)!;
        Check(lid.Invoke(compare,[0]) is BlockCookedContainer,"lid before heating");
        compare.Light();
        for(int n=1;n<=400;n++)
        {
            tick.Invoke(compare,[.1f]);
            burn.Invoke(native,[.1f]);
            float food=(float)input.Invoke(compare,[0])!;
            Check(Math.Abs(compare.furnaceTemperature-native.furnaceTemperature)<.001f &&
                Math.Abs(food-native.InputStackTemp)<.001f,$"pot temperature {n} {food} vs {native.InputStackTemp}");
        }
        Check(native.InputStackTemp>150 && lid.Invoke(compare,[0]) is BlockCookedContainer,"simmering with lid");
        for(int n=0;n<300 && compare.Inventory[3].Empty;n++) tick.Invoke(compare,[.1f]);
        Check(compare.Inventory[3].Itemstack?.Block is BlockCookedContainer && lid.Invoke(compare,[0])==null,"finished pot has no lid");
        api.Logger.Notification($"BONFIRE_POTS_PASSED 400 native pot ticks, {native.InputStackTemp:F1} C, lids before, during and after cooking");
        ba.SetBlock(0,pos);
        ba.SetBlock(0,compare.Pos);
    }

    // Run just the public formatting API of a locally supplied client mod in
    // the disposable test process. Never install or patch it on the server.
    static void CheckExtraInfo(ICoreServerAPI api,BonfireEntity roast,BonfireEntity mess)
    {
        var zip=Environment.GetEnvironmentVariable("BETTERBONFIRES_TEST_EXTRAINFO");
        if (string.IsNullOrEmpty(zip)) return;
        using var archive=System.IO.Compression.ZipFile.OpenRead(zip);
        using var stream=archive.GetEntry("ExtraInfo.dll")!.Open();
        using var data=new MemoryStream();
        stream.CopyTo(data);
        var assembly=Assembly.Load(data.ToArray());
        var core=assembly.GetType("ExtraInfo.Systems.Core",true)!;
        var config=core.GetProperty("Config")!;
        var options=Activator.CreateInstance(config.PropertyType)!;
        config.SetValue(null,options);
        void Set(string name,bool value)=>config.PropertyType.GetProperty(name)!.SetValue(options,value);
        var type=typeof(BonfireEntity).Assembly.GetType("BetterBonfires.ExtraInfo",true)!;
        var adapter=Activator.CreateInstance(type,Private,null,[core],null)!;
        string Text(BonfireEntity fire,int i) => (string?)type.GetMethod("Describe",Private)!.Invoke(adapter,[fire,i]) ?? "";
        var all=Text(roast,0);
        Check(all.Count(c=>c=='%')==3 && all.Contains("100%"),"Extra Info fuel and batch "+all);
        Set("ShowFuelProgress",false);
        Check(Text(mess,0).Count(c=>c=='%')==1 && Text(mess,2).Count(c=>c=='%')==2,"Extra Info target station");
        Set("ShowProgressBars",false);
        Check(!Text(roast,0).Contains('%') && Text(roast,0).Length>0,"Extra Info timers only");
        Set("ShowRealTimeInfo",false);
        Check(Text(roast,0)=="","Extra Info timers hidden");
        Set("ShowProgressBars",true);
        Set("ShowFirepitProgress",false);
        Check(Text(roast,0)=="","Extra Info disabled");
        api.Logger.Notification("BONFIRE_EXTRAINFO_PASSED formatter, individual and total, per station, display options");
    }
}
