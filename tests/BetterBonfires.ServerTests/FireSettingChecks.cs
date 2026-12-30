using System.Collections;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace BetterBonfires.ServerTests;

public sealed partial class Integration
{
    // SLSS makes water drinkable. A blocked pour can start the drinking
    // animation, but the simulated player has no loaded character model.
    sealed class WaterTester : EntityPlayer
    {
        public override IAnimationManager AnimManager { get=>null!; set { } }
    }

    static void CheckFireSetting(ICoreServerAPI api,System.Func<string,int,int,BonfireEntity> place)
    {
        var world=api.World;
        var ba=world.BlockAccessor;
        var fire=place("roast",20,15);
        var centre=fire.Pos;
        var side=centre.EastCopy();
        var ceiling=centre.UpCopy();
        int Rock(string id)=>world.GetBlock(new AssetLocation("game",id))!.Id;
        int basalt=Rock("rock-basalt");
        ba.SetBlock(basalt,side);
        ba.SetBlock(Rock("rock-granite"),ceiling);
        ba.SetBlock(basalt,ceiling.UpCopy());
        ba.SetBlock(Rock("rockpolished-granite"),centre.WestCopy());
        var heating=api.ModLoader.GetModSystem<BonfireSystem>().Heating!;
        var surfaces=(IDictionary)heating.GetType().GetField("surfaces",Private)!.GetValue(heating)!;
        var tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(fire);
        ItemStack Item(string id,int size)=>new(world.GetItem(new AssetLocation("game",id))!,size);
        Check(fire.Use(new DummySlot(Item("ore-anthracite",4)),false,true)==null,"charge hard coal");
        Check(fire.Use(new DummySlot(Item("coke",1)),false,false)=="fuel-full","same bed cannot mix coal types");
        fire.Light();
        for(int i=0;i<120;i++) tick(1);
        var saved=new TreeAttribute();
        fire.ToTreeAttributes(saved);
        Check(saved.GetString("fuel")=="anthracite" && saved.GetFloat("duration")==196 &&
            saved.GetFloat("peak")==1200,"native coal properties");
        void Bake()
        {
            for(int i=0;i<150;i++) heating.Tick(2);
        }
        Bake();
        Check(surfaces.Contains(side) && surfaces.Contains(ceiling) && !surfaces.Contains(centre.DownCopy()) &&
            !surfaces.Contains(ceiling.UpCopy()) && !surfaces.Contains(centre.WestCopy()),"exposed rocks only");
        Check(ba.GetBlock(side).Id==basalt && ba.GetBlock(ceiling).Code.Path=="rock-granite","dry heat alone preserves rock");
        var tree=new TreeAttribute();
        fire.ToTreeAttributes(tree);
        Check(tree.GetInt("bbRockC")>900,"hot rock indicator");

        // Drive the real Ctrl + right-click code, including the native liquid
        // transfer and the success flag, using a disconnected player.
        var actor=new WaterTester { Api=api,SelectionBox=new Cuboidf(-.3f,0,-.3f,.3f,1.8f,.3f) };
        actor.Pos.SetPos(side.X+.5,side.Y,side.Z+1.5);
        actor.Controls.CtrlKey=true;
        var slot=new DummySlot();
        var data=new BuilderData { EntityPlayer=actor,GameMode=EnumGameMode.Survival };
        var player=new Builder((ServerMain)world,data)
        {
            TestInventory=TestApi.For<IPlayerInventoryManager>((m,_)=>m.Name switch
            {
                "get_InventoriesOrdered"=>Array.Empty<InventoryBase>(), "get_ActiveHotbarSlot"=>slot,
                _=>throw new Exception(m.Name)
            })
        };
        actor.World=TestApi.For<IServerWorldAccessor>((m,a)=>m.Name=="PlayerByUid" ? player : m.Invoke(world,a));
        var bucket=(BlockLiquidContainerBase)world.GetBlock(new AssetLocation("game:woodbucket"))!;
        void Pour(BlockFacing face,int quantity)
        {
            slot.Itemstack=new ItemStack(bucket);
            bucket.SetContent(slot.Itemstack,Item("waterportion",quantity));
            var target=new BlockSelection {Position=side,Face=face,HitPosition=new Vec3d(.5,.5,1)};
            EnumHandHandling handling=default;
            bucket.OnHeldInteractStart(slot,actor,target,null!,true,ref handling);
        }
        Pour(BlockFacing.DOWN,1000);
        Check(!bucket.IsEmpty(slot.Itemstack!) && surfaces.Contains(side),"blocked spill does not quench");
        var reinforcement=api.ModLoader.GetModSystem<ModSystemBlockReinforcement>();
        Check(reinforcement.StrengthenBlock(side,player,100),"reinforcement setup");
        Pour(BlockFacing.SOUTH,500);
        Check(bucket.IsEmpty(slot.Itemstack!) && surfaces.Contains(side) && ba.GetBlock(side).Id==basalt,"reinforced rock protected");
        reinforcement.ClearReinforcement(side);
        actor.Controls.CtrlKey=false;
        var can=api.ModLoader.IsModEnabled("bricklayers")
            ? (BlockWateringCan)world.GetBlock(new AssetLocation("bricklayers:wateringcancolored-burnt-malachite"))!
            : world.Blocks.OfType<BlockWateringCan>().First();
        slot.Itemstack=new ItemStack(can);
        void Water(BlockPos pos,float duration)
        {
            var target=new BlockSelection {Position=pos,Face=BlockFacing.UP,HitPosition=new Vec3d(.5,1,.5)};
            EnumHandHandling handling=default;
            can.OnHeldInteractStart(slot,actor,target,null!,true,ref handling);
            for(int i=1;i<=duration*10;i++)
                if(!can.OnHeldInteractStep(i/10f,slot,actor,target,null!)) break;
        }
        can.SetRemainingWateringSeconds(slot.Itemstack,.1f);
        Water(ceiling,2);
        Check(surfaces.Contains(ceiling),"empty can cannot quench");
        can.SetRemainingWateringSeconds(slot.Itemstack,10);
        Water(ceiling,.5f);
        Check(surfaces.Contains(ceiling),"short trickle retains heat");
        Water(ceiling,1.6f);
        Check(!surfaces.Contains(ceiling) && surfaces.Contains(side) &&
            Math.Abs(can.GetRemainingWateringSeconds(slot.Itemstack)-7.9f)<.01f,"can quenches only the watered rock, no extra debit");
        ba.SetBlock(Rock("rock-granite"),ceiling);
        Bake();
        actor.Controls.CtrlKey=true;
        Pour(BlockFacing.SOUTH,500);
        Check(bucket.IsEmpty(slot.Itemstack!) && !surfaces.Contains(side) && surfaces.Contains(ceiling),"successful water transfer cools one target");
        int first=ba.GetBlock(side).Id;
        Pour(BlockFacing.SOUTH,500);
        Check(ba.GetBlock(side).Id==first,"second splash without heating");
        for(int i=0;i<16 && ba.GetBlock(side).Id==basalt;i++)
        {
            Bake();
            Pour(BlockFacing.SOUTH,500);
        }
        Check(ba.GetBlock(side).Code.Path=="crackedrock-basalt","side basalt cracks but cannot shatter at this temperature");
        foreach (var mode in new[]{EnumGameMode.Survival,EnumGameMode.Creative})
        {
            data.GameMode=mode;
            ba.SetBlock(Rock("crackedrock-shale"),side);
            int stones=0;
            void Count(Entity entity)
            {
                if (entity is EntityItem drop && drop.Itemstack?.Collectible.Code.Path=="stone-shale")
                    stones+=drop.Itemstack.StackSize;
            }
            api.Event.OnEntitySpawn+=Count;
            try
            {
                for(int i=0;i<12 && ba.GetBlock(side).Id!=0;i++)
                {
                    Bake();
                    Pour(BlockFacing.SOUTH,500);
                }
            }
            finally { api.Event.OnEntitySpawn-=Count; }
            Check(ba.GetBlock(side).Id==0 && stones is 2 or 3,$"shattered shale drops once in {mode}: {stones}");
            api.Logger.Notification($"BONFIRE_DROPS_PASSED {mode} cracked shale dropped {stones} loose stones");
        }
        data.GameMode=EnumGameMode.Survival;
        ba.SetBlock(0,centre);
        Bake();
        Check(!surfaces.Contains(ceiling),"residual heat decays on removal");
        foreach(string code in new[]{"game:firepit-cold","betterbonfires:stonefirepit-cold"})
        {
            ba.SetBlock(world.GetBlock(new AssetLocation(code))!.Id,centre);
            var native=(BlockEntityFirepit)ba.GetBlockEntity(centre)!;
            native.fuelStack=Item("firewood",4);
            native.igniteFuel();
            native.furnaceTemperature=700;
            Bake();
            Check(surfaces.Contains(ceiling),"native heating "+code);
            ba.SetBlock(0,centre);
            Bake();
        }
        foreach(var pos in new[]{side,ceiling.UpCopy(),ceiling,centre.WestCopy()}) ba.SetBlock(0,pos);
        // A real charge and timer instead of holding the furnace at its peak.
        var charcoal=place("roast",20,15);
        tick=typeof(BonfireEntity).GetMethod("TickFire",Private)!.CreateDelegate<Action<float>>(charcoal);
        Check(charcoal.Use(new DummySlot(Item("charcoal",4)),false,true)==null,"load charcoal");
        charcoal.Light();
        int slate=Rock("rock-slate");
        ba.SetBlock(slate,side);
        ba.SetBlock(Rock("rock-granite"),ceiling);
        actor.Controls.CtrlKey=false;
        var reading=charcoal.GetBehavior<RockHeater>()!;
        var info=ba.GetBlock(side).BlockBehaviors.OfType<RockInfo>().Single();
        bool warming=false;
        for (int attempt=0;attempt<12 && ba.GetBlock(side).Id==slate;attempt++)
        {
            for (int t=0;t<50;t++)
            {
                tick(1);
                tick(1);
                heating.Tick(2);
                if (reading.ReadingAt(side)<0) warming=true;
            }
            Check(warming && reading.ReadingAt(side)>220 && reading.ReadingAt(centre.DownCopy())==0 &&
                info.GetPlacedBlockInfo(world,side,player).Length>0,"slate warming and ready HUD");
            var sync=new TreeAttribute();
            charcoal.ToTreeAttributes(sync);
            var replica=new RockHeater(charcoal);
            replica.FromTreeAttributes(TreeAttribute.CreateFromBytes(sync.ToBytes()),
                TestApi.For<IWorldAccessor>((m,_)=>m.Name=="get_Side" ? EnumAppSide.Client : throw new Exception(m.Name)));
            Check(replica.ReadingAt(side)==reading.ReadingAt(side) && replica.ReadingAt(ceiling)==reading.ReadingAt(ceiling),
                "per-face temperatures after client sync");
            slot.Itemstack=new ItemStack(can);
            can.SetRemainingWateringSeconds(slot.Itemstack,10);
            Water(side,1.6f);
            Check(reading.ReadingAt(side)==0 && reading.ReadingAt(ceiling)!=0 &&
                info.GetPlacedBlockInfo(world,side,player)=="","quench clears just the cooled slate");
            if (ba.GetBlock(side).Id==slate && charcoal.Inventory[0].Empty)
                charcoal.Use(new DummySlot(Item("charcoal",4)),false,true);
        }
        Check(ba.GetBlock(side).Code.Path=="crackedrock-slate" || ba.GetBlock(side).Id==0,
            "charcoal and watering can crack or break slate");
        api.Logger.Notification($"BONFIRE_SLATE_PASSED charcoal and {can.Code} -> {ba.GetBlock(side).Code}");
        ba.SetBlock(0,side);
        ba.SetBlock(0,ceiling);
        ba.SetBlock(0,centre);
        Bake();
        var large=place("mess",20,15);
        large.Use(new DummySlot(Item("firewood",1)),false,false);
        large.Light();
        actor.Controls.CtrlKey=false;
        slot.Itemstack=new ItemStack(can);
        can.SetRemainingWateringSeconds(slot.Itemstack,5);
        Water(large.Pos.WestCopy(),.6f);
        Check(!large.IsHot,"watering the multiblock edge extinguishes the hearth");
        ba.SetBlock(0,large.Pos);
        api.Logger.Notification("BONFIRE_SETTING_PASSED native, ring and custom sources, geometry, soak, blocked/successful spills, reinforcement, crack, break, cooldown");
    }
}
