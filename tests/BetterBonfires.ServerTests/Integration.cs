using BetterBonfires.Core;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.Server;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace BetterBonfires.ServerTests;

// Only scripts/Smoke-Server.ps1 loads this test mod, in a disposable generated world.
public sealed partial class Integration : ModSystem
{
    // Reuse the real IPlayer implementation. No network client or persistent
    // account is needed for building in this isolated test world.
    sealed class BuilderData : ServerWorldPlayerData,IWorldPlayerData
    {
        // A disconnected ServerWorldPlayerData normally reports Spectator.
        EnumGameMode IWorldPlayerData.CurrentGameMode {get=>GameMode; set=>GameMode=value;}
    }
    sealed class Builder(ServerMain server,BuilderData data) : ServerPlayer(server,data),IPlayer
    {
        public IPlayerInventoryManager? TestInventory;
        IPlayerInventoryManager IPlayer.InventoryManager => TestInventory ?? InventoryManager;
        public override string PlayerUID => "bonfire-test";
        protected override void Init() => serverdata=new ServerPlayerData{PlayerUID=PlayerUID};
        public override bool HasPrivilege(string code) => code==Privilege.buildblocks || code==Privilege.useblock;
    }

    static void Check(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    public override void StartServerSide(ICoreServerAPI api)
    {
        if (Environment.GetEnvironmentVariable("BETTERBONFIRES_TEST_WORLD") != "1") return;
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
        {
            var wm = api.WorldManager;
            int x = wm.MapSizeX/2 / wm.ChunkSize, z = wm.MapSizeZ/2 / wm.ChunkSize;
            wm.LoadChunkColumnPriority(x,z,new ChunkLoadOptions {
                KeepLoaded = true,
                OnLoaded = () => api.Event.EnqueueMainThreadTask(() =>
                {
                    try { Test(api, new BlockPos(x*wm.ChunkSize+6,wm.MapSizeY-8,z*wm.ChunkSize+6,0)); }
                    catch(Exception ex) { api.Logger.Error("BONFIRE_TEST_FAILED " + ex); }
                }, "bonfiretests")
            });
        });
    }

    // The test server has no connected player. Use a test land claim on the
    // single tinder position for ItemDryGrass and the real server block accessor.
    public class TestApi : DispatchProxy
    {
        System.Func<MethodInfo,object?[]?,object?> call=null!;
        protected override object? Invoke(MethodInfo? m,object?[]? args) => call(m!,args);
        public static T For<T>(System.Func<MethodInfo,object?[]?,object?> invoke) where T:class
        {
            var proxy=Create<T,TestApi>();
            ((TestApi)(object)proxy).call=invoke;
            return proxy;
        }
    }

    static IEnumerable<VtmlTagToken> Tags(IEnumerable<VtmlToken> tokens)
    {
        foreach (var tag in tokens.OfType<VtmlTagToken>())
        {
            yield return tag;
            foreach (var child in Tags(tag.ChildElements)) yield return child;
        }
    }

    // Mirror the default Shift+H path, including multiblock forwarding.
    static string HandbookTarget(IWorldAccessor world, BlockPos pos)
    {
        var stack=world.BlockAccessor.GetBlock(pos).OnPickBlock(world,pos)!;
        return stack.Collectible.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(world,stack)
            ?? GuiHandbookItemStackPage.PageCodeForStack(stack);
    }

    static void CheckHandbook(ICoreServerAPI api)
    {
        var world=api.World;
        var pages=api.Assets.GetMany<GuiHandbookTextPage>(api.Logger,"config/handbook","betterbonfires").Values;
        var targets=pages.Select(p=>p.PageCode).ToHashSet();
        Check(pages.Count==1 && targets.Count==1 && pages.All(p=>p.CategoryCode=="guide"),"handbook pages");
        Check(targets.Contains("betterbonfires:start"),"tinder handbook link");
        var guideKeys=pages.Select(p=>p.Text).ToList();
        foreach(var b in world.Blocks.Where(b=>b is BonfireBlock or StoneFirepit))
        {
            Check(b.GetHandBookStacks(null!)==null,"duplicate handbook page "+b.Code);
            Check(b.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(world,new ItemStack(b))
                =="betterbonfires:start","single guide "+b.Code);
        }
        var links=new HashSet<string>();
        var icons=new HashSet<string>();
        foreach (var lang in new[]{"en","zh-cn"})
        {
            foreach(var key in guideKeys)
            {
                var text=Lang.GetL(lang,key);
                Check(text.Contains("<itemstack"),"missing illustrated text "+key+" in "+lang);
                foreach(var tag in Tags(VtmlParser.Tokenize(api.Logger,text)))
                {
                    if(tag.Name=="itemstack")
                    {
                        var code=new AssetLocation(tag.ContentText);
                        var type=tag.Attributes["type"];
                        CollectibleObject? obj=type=="item"?world.GetItem(code):world.GetBlock(code);
                        Check(obj!=null && obj.Code==code,"unresolved icon "+type+" "+code);
                        icons.Add(type+"-"+code.ToShortString());
                    }
                    if(tag.Name=="a") links.Add(tag.Attributes["href"]["handbook://".Length..]);
                }
            }
        }
        Check(api.Assets.Get(new AssetLocation("game:config/handbook/05-charcoalburning.json"))
            .ToObject<GuiHandbookTextPage>().PageCode=="craftinginfo-charcoalburning","vanilla charcoal guide");
        targets.Add("craftinginfo-charcoalburning");
        Check(api.GetCookingRecipes()!.Any(r=>r.Code=="meatystew" && r.CooksInto==null),"stew page");
        targets.Add("handbook-mealrecipe-meatystew");
        foreach (string target in links.Except(targets))
        {
            var code=new AssetLocation(target[(target.IndexOf('-')+1)..]);
            CollectibleObject? obj=target.StartsWith("item-")?world.GetItem(code):world.GetBlock(code);
            Check(obj!=null && GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(obj))==target,"missing link "+target);
        }
        api.Logger.Notification($"BONFIRE_HANDBOOK_PASSED {pages.Count} guide, no item tutorials, {icons.Count} distinct icons, {links.Count} link targets");
    }

    // Exercise the actual mode callbacks and mouse hit test with the server's
    // registered blocks. Capture render requests instead of opening an OpenGL window.
    static void CheckModeGrid(ICoreServerAPI api)
    {
        var picker=typeof(BonfirePlan).Assembly.GetType("BetterBonfires.PlanDialog")!;
        var create=picker.GetMethod("Mode",BindingFlags.Static|BindingFlags.NonPublic)!;
        var options=(string[])typeof(BonfirePlan).GetField("Choices",BindingFlags.Static|BindingFlags.NonPublic)!.GetValue(null)!;
        int columns=(int)picker.GetField("Columns",BindingFlags.Static|BindingFlags.NonPublic)!.GetRawConstantValue()!;
        Check(columns==5 && options.Length==10 && options.Distinct().Count()==10,"two rows of five choices");
        Check(typeof(PlanChoice).GetProperty("Turns")==null,"plan packet must not choose an angle");
        var world=TestApi.For<IClientWorldAccessor>((m,a)=>m.Name=="GetBlock"
            ? api.World.GetBlock((AssetLocation)a![0]!) : throw new Exception(m.Name));
        int x=0,y=0;
        var input=TestApi.For<IInputAPI>((m,a)=>m.Name=="get_MouseX"?x:y);
        ItemSlot? drawn=null;
        var renderer=TestApi.For<IRenderAPI>((m,a)=>
        {
            if(m.Name!="RenderItemstackToGui") throw new Exception(m.Name);
            drawn=(ItemSlot)a![0]!;
            return null;
        });
        var client=TestApi.For<ICoreClientAPI>((m,a)=>m.Name switch
        {
            "get_World"=>world, "get_Input"=>input, "get_Render"=>renderer, "get_Logger"=>api.Logger,
            _=>throw new Exception(m.Name)
        });
        var modes=options.Select(id=>(SkillItem)create.Invoke(null,[client,id])!).ToList();
        var bounds=ElementStdBounds.SlotGrid(EnumDialogArea.None,0,0,columns,2).WithEmptyParent();
        int clicked=-1;
        using var grid=new GuiElementSkillItemGrid(client,modes,columns,2,i=>clicked=i,bounds);
        bounds.CalcWorldBounds();
        for(int i=0;i<modes.Count;i++)
        {
            var mode=modes[i];
            var path=options[i] switch
            {
                "auto"=>"game:firepit-construct1", "vanilla"=>"game:firepit-cold",
                "ring"=>"betterbonfires:stonefirepit-cold", _=>$"betterbonfires:bonfire-{options[i]}-cold"
            };
            Check(mode.Code.ToString()==path && mode.Name.Length>0 && mode.Description.Length>0,"mode "+options[i]);
            drawn=null;
            mode.RenderHandler(mode.Code,0,0,0);
            Check(drawn?.Itemstack?.Block?.Code==mode.Code,"render actual block item "+path);
            x=(int)(bounds.absX+(i%columns+.5)*bounds.InnerWidth/columns);
            y=(int)(bounds.absY+(i/columns+.5)*bounds.InnerHeight/2);
            var mouse=new MouseEvent(x,y,0,0,EnumMouseButton.Left,0);
            grid.OnMouseDownOnElement(client,mouse);
            Check(mouse.Handled && clicked==i,"select icon "+i);
        }
        api.Logger.Notification("BONFIRE_MODES_PASSED 10 native item render calls and skill grid clicks, design-only packet");
    }

    static void CheckCollisions(ICoreServerAPI api, BlockPos centre, System.Func<string,int,int,BonfireEntity> place)
    {
        var world=api.World;
        var ba=world.BlockAccessor;
        var tester=new CachingCollisionTester();
        var walker=new EntityAgent { Api=api, World=world, CollisionBox=new Cuboidf(-.3f,0,-.3f,.3f,1.8f,.3f) };
        var result=new Vec3d();
        int cells=0;
        foreach (var design in Design.All.Values.OrderByDescending(d=>d.RadiusX))
        {
            place(design.Id,0,0);
            foreach(string phase in new[]{"cold","lit","embers"})
            {
                var core=world.GetBlock(new AssetLocation($"betterbonfires:bonfire-{design.Id}-{phase}"))!;
                if(ba.GetBlock(centre)!=core)ba.ExchangeBlock(core.Id,centre);
                var bounds=core.GetSelectionBoxes(ba,centre)!.Single();
                for(int x=-design.RadiusX;x<=design.RadiusX;x++)
                for(int z=-design.RadiusZ;z<=design.RadiusZ;z++)
                {
                    var pos=centre.AddCopy(x,0,z);
                    var part=ba.GetBlock(pos);
                    string label=$"{design.Id} {phase} ({x},{z})";
                    Check(x==0 && z==0 ? part==core : part is BlockMultiblock,"coverage "+label);
                    // Exercise the same WalkBlocks -> BlockMultiblock path as player movement.
                    var start=new Vintagestory.API.Common.Entities.EntityPos(pos.X+.5,pos.Y,pos.Z+.5);
                    start.Motion.X=.1;
                    tester.NewTick(start);
                    tester.ApplyTerrainCollision(walker,start,1,ref result);
                    Check(!walker.CollidedHorizontally && Math.Abs(result.X-start.X-.1)<1e-6,"walking "+label);
                    Check(part.GetCollisionBoxes(ba,pos) is {Length:0},"collision "+label);
                    Check(part.GetParticleCollisionBoxes(ba,pos) is {Length:0},"particle collision "+label);
                    var hit=part.GetSelectionBoxes(ba,pos)!.Single();
                    Check(hit.X1==bounds.X1-x && hit.X2==bounds.X2-x && hit.Z1==bounds.Z1-z &&
                        hit.Z2==bounds.Z2-z && hit.Y1==bounds.Y1 && hit.Y2==bounds.Y2,
                        $"selection {label} at {pos} core={bounds} part={hit}");
                    Check(HandbookTarget(world,pos)=="betterbonfires:start","Shift+H "+label);
                    cells++;
                }
            }
            ba.SetBlock(0,centre);
        }
        api.Logger.Notification($"BONFIRE_COLLISIONS_PASSED {Design.All.Count} designs, 3 phases, {cells} cells: walking, particles and selection");
    }

    static void Test(ICoreServerAPI api, BlockPos origin)
    {
        var world = api.World;
        var ba = world.BlockAccessor;
        var outputs=world.GridRecipes.Select(r=>r.Output?.Code).Where(c=>c?.Domain=="betterbonfires").Distinct().ToArray();
        Check(outputs.Length==0,"recipes: "+outputs.Length);
        ItemStack Item(string code, int qty=1) => new(world.GetItem(new AssetLocation("game",code))!,qty);
        ItemStack BlockStack(string code) => new(world.GetBlock(new AssetLocation("game",code))!);
        BonfireEntity Place(string id,int x,int z)
        {
            var pos=origin.AddCopy(x,0,z);
            var block = (BonfireBlock)world.GetBlock(new AssetLocation($"betterbonfires:bonfire-{id}-cold"))!;
            Check(block.PlacedPriorityInteract && block.LightAbsorption==0,"interaction and light "+id);
            var stone = BlockStack("rock-granite");
            for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)ba.SetBlock(stone.Id,pos.AddCopy(i,-1,j));
            var selection = new BlockSelection{Position=pos, Face=BlockFacing.UP,HitPosition=new Vec3d(.5,0,.5)};
            string failure="";
            Check(block.TryPlaceBlock(world,null!,new ItemStack(block),selection,ref failure), "Placement "+id+" "+failure);
            var fire=(BonfireEntity)ba.GetBlockEntity(pos)!;
            Check(fire!=null && fire.Inventory.Empty && !fire.IsHot,id+" not empty on placement");
            if(block.Layout.RadiusX>0)Check(ba.GetBlock(pos.EastCopy()) is BlockMultiblock,id+" multiblock coverage");
            var drops=block.GetDrops(world,pos,null!);
            Check(drops.Length==0,"portable drop for "+id);
            return fire!;
        }
        void Use(BonfireEntity be,ItemStack? stack=null,bool shift=false,bool ctrl=false)
        {
            var slot = stack==null ? new DummySlot() : new DummySlot(stack);
            string? why=be.Use(slot,shift,ctrl);
            Check(why==null,"use "+(stack?.Collectible.Code.ToString()??"empty")+" "+why);
        }
        // Start on the vanilla tinder block placed by ItemDryGrass.
        var starter=world.GetBlock(new AssetLocation("game:firepit-construct1"))!;
        Check(starter is BonfireStarter && starter.PlacedPriorityInteract, "missing tinder hook "+starter.GetType().Name);
        Check(Item("drygrass").Item is ItemDryGrass, "vanilla grass class");
        foreach(var stage in new[]{"construct2","construct3","construct4","cold","lit","extinct"})
            Check(world.GetBlock(new AssetLocation("game:firepit-"+stage)) is BlockFirepit,"vanilla stage "+stage);

        CheckLoad(api,Place);
        CheckCollisions(api,origin,Place);
        CheckHandbook(api);
        CheckModeGrid(api);
        var centre=origin.AddCopy(5,0,15);
        var rock=BlockStack("rock-granite").Id;
        for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)ba.SetBlock(rock,centre.AddCopy(i,-1,j));
        var testClaims=TestApi.For<ILandClaimAPI>((m,a) => m.Name=="TryAccess" && a![1] is BlockPos p &&
            p.Equals(centre) && a[2] is EnumBlockAccessFlags.BuildOrBreak);
        var grassWorld=TestApi.For<IWorldAccessor>((m,a) => m.Name=="get_Claims" ? testClaims : m.Invoke(world,a));
        var builder=new EntityAgent { Api=api, World=grassWorld };
        builder.Controls.ShiftKey=true;
        var grass=new DummySlot(Item("drygrass",2));
        var selectionGround=new BlockSelection { Position=centre.DownCopy(), Face=BlockFacing.UP, HitPosition=new Vec3d(.5,1,.5) };
        EnumHandHandling handledGrass=default;
        grass.Itemstack!.Collectible.OnHeldInteractStart(grass,builder,selectionGround,null!,true,ref handledGrass);
        Check(ba.GetBlock(centre)==starter && grass.StackSize==1 && handledGrass==EnumHandHandling.PreventDefaultAction,
            "vanilla grass placement");
        Check(HandbookTarget(world,centre)=="betterbonfires:start","tinder Shift+H");
        ba.SetBlock(0,centre);
        ba.SetBlock(rock,centre.DownCopy(2));
        ba.SetBlock(BlockStack("groundstorage").Id,centre.DownCopy());
        var pile=(BlockEntityGroundStorage)ba.GetBlockEntity(centre.DownCopy())!;
        pile.Inventory[0].Itemstack=Item("firewood",32);
        ba.SetBlock(starter.Id,centre);
        var charcoalPlan=ba.GetBlockEntity(centre)!.GetBehavior<BonfirePlan>()!;
        Check(!charcoalPlan.TryUse(new DummySlot(Item("firewood")),null,out _),"respect firewood pile");
        for (int step=0;step<4;step++)
            Check(((BlockFirepit)ba.GetBlock(centre)).TryConstruct(world,centre,Item("firewood").Collectible,null!),"charcoal pit stage");
        Check(ba.GetBlock(centre).Code.Path=="charcoalpit","original charcoal pit");
        ba.SetBlock(0,centre);
        ba.SetBlock(rock,centre.DownCopy());
        BonfirePlan Tinder(string choice)
        {
            ba.SetBlock(0,centre);
            ba.SetBlock(starter.Id,centre);
            var plan=ba.GetBlockEntity(centre)?.GetBehavior<BonfirePlan>() ?? throw new Exception("missing plan behavior");
            Check(plan.Choose(choice)==null,"choose design "+choice);
            Check(plan.Selected==choice,"choose "+choice);
            return plan;
        }
        var ringPlan=Tinder("ring");
        Check(ringPlan.Choose("unknown")=="build-failed" && ringPlan.Selected=="ring","invalid design");
        Check(!ringPlan.TryUse(new DummySlot(Item("firewood")),null,out _),"ring uses vanilla log construction");
        var vanilla=Tinder("vanilla");
        Check(!vanilla.TryUse(new DummySlot(Item("firewood")),null,out _),"vanilla opt-in");
        for (int step=0;step<4;step++)
            Check(((BlockFirepit)ba.GetBlock(centre)).TryConstruct(world,centre,Item("firewood").Collectible,null!),"vanilla stage");
        Check(ba.GetBlock(centre).Code.Path=="firepit-cold","original firepit");
        var native=(UpgradeableFirepit)ba.GetBlock(centre);
        var nativePit=(BlockEntityFirepit)ba.GetBlockEntity(centre)!;
        nativePit.furnaceTemperature=165;
        float baseline=nativePit.changeTemperature(20,165,1)-20;
        float cooling=nativePit.changeTemperature(165,20,1);
        nativePit.Inventory[1].Itemstack=BlockStack("claypot-red-fired");
        var shortStack=new DummySlot(Item("stone-granite",11));
        var ringStones=new DummySlot(Item("stone-andesite",15));
        Check(Math.Abs(nativePit.BurnDurationModifier-1)<.0001 && native.Install(world,centre,shortStack,false)=="ring-count" &&
            shortStack.StackSize==11 && ba.GetBlock(centre)==native,"insufficient stones");
        nativePit.setBlockState("lit");
        Check(((UpgradeableFirepit)ba.GetBlock(centre)).Install(world,centre,ringStones,false)=="ring-hot" &&
            ringStones.StackSize==15,"lit stone upgrade refused");
        nativePit.setBlockState("cold");
        Check(native.Install(world,centre,ringStones,false)==null && ringStones.StackSize==3,"upgrade consumes exactly twelve");
        Check(ba.GetBlockEntity(centre)==nativePit && nativePit.furnaceTemperature==165 &&
              nativePit.Inventory[0].StackSize==4 && nativePit.Inventory[1].Itemstack?.Block is BlockCookingContainer,"upgrade preserves stove");
        Check(Math.Abs(nativePit.changeTemperature(20,165,1)-20-baseline*1.25f)<.0001 &&
            nativePit.changeTemperature(165,20,1)==cooling,"ring speeds pot heating only");
        nativePit.inputSlot.Itemstack=BlockStack("crucible-red-fired");
        Check(Math.Abs(nativePit.changeTemperature(20,165,1)-20-baseline*1.5f)<.0001 &&
            Math.Abs(nativePit.changeTemperature(165,310,1)-165-baseline*1.25f)<.0001,"ring crucible and furnace rates");
        nativePit.inputSlot.Itemstack=BlockStack("claypot-red-fired");
        var ringData=new TreeAttribute();
        nativePit.ToTreeAttributes(ringData);
        var ringId=nativePit.Block.Id;
        ba.SetBlock(0,centre);
        ba.SetBlock(ringId,centre);
        var stove=(BlockEntityFirepit)ba.GetBlockEntity(centre)!;
        stove.FromTreeAttributes(ringData,world);
        foreach (var state in new[]{"lit","extinct","cold"})
        {
            stove.setBlockState(state);
            var upgraded=ba.GetBlock(centre);
            Check(upgraded is StoneFirepit && upgraded.Code.ToString()=="betterbonfires:stonefirepit-"+state &&
                Math.Abs(stove.BurnDurationModifier-1.3f)<.0001,"upgraded duration "+state);
            Check(HandbookTarget(world,centre)=="betterbonfires:start","ring handbook "+state);
            Check(upgraded.ParticleProperties?.Length==world.GetBlock(new AssetLocation("game:firepit-"+state))?.ParticleProperties?.Length,"ring particles");
            var drop=upgraded.GetDrops(world,centre,null!).Single();
            Check(drop.StackSize==12 && drop.Collectible.Code.Path=="stone-andesite","return paid materials "+state);
        }
        Check(ba.GetBlock(centre) is not UpgradeableFirepit,"upgrade not repeated");
        api.Logger.Notification("BONFIRE_RING_PASSED vanilla firepit, batch of 12, burn duration x1.3, preserves inventory, temperature, relighting and exact material refund");


        var large=Tinder("kiln");
        var planks=new DummySlot(Item("firewood",4));
        ba.SetBlock(rock,centre.EastCopy());
        Check(large.TryUse(planks,null,out var space) && space=="build-space" && planks.StackSize==4 &&
            ba.GetBlock(centre)==starter && ba.GetBlock(centre.EastCopy()).Id==rock,"no overwrite or fuel loss");
        ba.SetBlock(0,centre.EastCopy());
        ba.SetBlock(0,centre.EastCopy().DownCopy());
        Check(large.TryUse(planks,null,out var support) && support=="require-solid" && planks.StackSize==4,"level ground");
        ba.SetBlock(rock,centre.EastCopy().DownCopy());

        void Assemble(string choice,string id,ItemStack material)
        {
            var plan=Tinder(choice);
            var data=new TreeAttribute();
            ba.GetBlockEntity(centre)!.ToTreeAttributes(data);
            Check(data.GetString("betterbonfiresPlan","auto")==choice && !data.HasAttribute("betterbonfiresTurns"),"save design only "+choice);
            int cost=Design.All[id].BuildCost;
            material.StackSize=cost;
            var handSlot=new DummySlot(material);
            Check(plan.TryUse(handSlot,null,out var result) && result==null,"start "+choice+" "+result);
            var be=ba.GetBlockEntity(centre) as BonfireEntity ?? throw new Exception("no foundation "+id);
            Check(be.Block.Variant["design"]==id && handSlot.StackSize==cost-1 && be.BuildGoal==cost && be.Building && !be.Ready,"stage 1 "+id);
            if(Design.All[id].RadiusX>0)Check(ba.GetBlock(centre.EastCopy()) is BlockMultiblock,"assembly footprint");
            var wrong=new DummySlot(Item(material.Collectible.Code.Path=="stick"?"firewood":"stick"));
            Check(be.Use(wrong,false,false)=="build-same" && !wrong.Empty,"do not mix");
            Check(be.Use(new DummySlot(Item("redmeat-raw")),false,false)=="build-fuel","food before completion");
            for(int j=1;j<cost;j++)
            {
                Check(!be.Ready && be.Building && be.Inventory[0].StackSize==j,"progress "+j);
                be.Light();
                Check(!be.IsBurning,"early ignition");
                var drops=be.Block.GetDrops(world,centre,null!);
                Check(drops.Length==1 && drops[0].Collectible.Code.Path=="drygrass","unfinished refund");
                if(j==2)
                {
                    var partial=new TreeAttribute();
                    be.ToTreeAttributes(partial);
                    ba.SetBlock(0,centre);
                    ba.SetBlock(be.Block.Id,centre);
                    be=(BonfireEntity)ba.GetBlockEntity(centre)!;
                    be.FromTreeAttributes(partial,world);
                    Check(be.Building && !be.Ready && be.Inventory[0].StackSize==2,"resume after save");
                }
                Check(be.Use(handSlot,false,false)==null && handSlot.StackSize==cost-1-j,"one unit at a time");
            }
            Check(be.Ready && !be.Building && be.Inventory[0].StackSize==cost && handSlot.Empty,"complete "+id);
            Check(be.Block.GetDrops(world,centre,null!).Length==0,"no premade block");
            be.Light();
            Check(be.IsBurning && be.Inventory[0].StackSize==cost-1,"first charge "+id);
            ba.SetBlock(0,centre);
            Check(ba.GetBlock(centre.EastCopy()).Id==0,"no leftover footprint");
        }
        Assemble("auto","twigs",Item("stick"));
        Assemble("auto","tripod",Item("firewood"));
        Assemble("auto","roast",Item("charcoal"));
        Assemble("auto","roast",Item("powder-charcoal"));
        Assemble("auto","twigs",Item("flaxfibers"));
        Assemble("auto","kiln",BlockStack("peatbrick"));
        Assemble("auto","roast",Item("ore-lignite"));
        Assemble("auto","roast",Item("ore-anthracite"));
        Assemble("auto","roast",Item("ore-bituminouscoal"));
        Assemble("auto","roast",Item("coke"));
        Assemble("auto","roast",Item("coal-contaminated"));
        Assemble("auto","twigs",Item("drygrass"));
        Assemble("auto","tripod",BlockStack("log-placed-oak-ud"));
        Assemble("tripod","tripod",Item("plank-oak"));
        foreach(var layout in Design.All.Values.Where(d=>d.Ash==null)) Assemble(layout.Id,layout.Id,Item("firewood"));
        // Use the engine's actual player view vector at the first fuel interaction.
        var placerEntity=new EntityPlayer{Api=api,World=world};
        placerEntity.Pos.SetPos(centre.X+.5,centre.Y,centre.Z+1.5);
        IPlayer placer=new Builder((ServerMain)world,new BuilderData
            {EntityPlayer=placerEntity,GameMode=EnumGameMode.Survival});
        foreach(var access in new[]{EnumBlockAccessFlags.Use,EnumBlockAccessFlags.BuildOrBreak})
        {
            var result=world.Claims.TestAccess(placer,centre,access);
            Check(result==EnumWorldAccessResponse.Granted,$"survival test player {access}: {result}");
        }
        void Face(int turn)
        {
            placerEntity.Pos.Yaw=turn*GameMath.PIHALF;
            placerEntity.Pos.Pitch=-.85f;
        }
        var longBed=Tinder("hearth");
        var pieces=new DummySlot(Item("firewood",6));
        ba.SetBlock(rock,centre.EastCopy());
        Face(0);
        Check(longBed.TryUse(pieces,placer,out var blockedSide) && blockedSide=="build-space" && pieces.StackSize==6,"blocked looking north");
        Face(1);
        Check(longBed.TryUse(pieces,placer,out var nextSide) && nextSide==null && pieces.StackSize==5,"change facing after obstruction");
        var partialBed=(BonfireEntity)ba.GetBlockEntity(centre)!;
        Face(2);
        Check(partialBed.Use(pieces,false,true,placer)==null && partialBed.Turns==1 &&
              partialBed.Ready && ba.GetBlock(centre.NorthCopy()) is BlockMultiblock,"first piece locks facing");
        ba.SetBlock(0,centre);
        ba.SetBlock(0,centre.EastCopy());
        var automatic=Tinder("auto");
        Face(3);
        Check(automatic.TryUse(new DummySlot(Item("stick",4)),placer,out var autoProblem,true) && autoProblem==null &&
              ba.GetBlockEntity(centre) is BonfireEntity {Turns:3,Ready:true},"automatic mode follows player");
        ba.SetBlock(0,centre);
        var naturalLit=world.GetBlock(new AssetLocation("game:firepit-lit"))!;
        var smokeMod=api.ModLoader.IsModEnabled("realsmoke");
        int oriented=0, ignitionCells=0;
        foreach(var design in Design.All.Values.Where(d=>d.Ash==null))
        for(int turns=0;turns<4;turns++)
        {
            Face((turns+1)%4);
            var plan=Tinder(design.Id);
            Face(turns);
            var stack=new DummySlot(Item("firewood",20));
            if(design.RadiusX!=design.RadiusZ)
            {
                var blocked=turns%2==0?centre.EastCopy():centre.NorthCopy();
                ba.SetBlock(rock,blocked);
                Check(plan.TryUse(stack,placer,out var problem,true) && problem=="build-space" && stack.StackSize==20,"rotated obstruction");
                ba.SetBlock(0,blocked);
            }
            Check(plan.TryUse(stack,placer,out var error,true) && error==null,"bulk "+design.Id+" "+error);
            var be=(BonfireEntity)ba.GetBlockEntity(centre)!;
            Check(be.Ready && be.Turns==turns && stack.StackSize==20-design.BuildCost && be.StoneCount==0,"bulk cost");
            var block=(BonfireBlock)be.Block;
            var (rx,rz)=turns%2==0?(design.RadiusX,design.RadiusZ):(design.RadiusZ,design.RadiusX);
            Check(block.RadiusX==rx && block.RadiusZ==rz && block.Code.Path=="bonfire-"+design.VariantId(turns)+"-cold","orientation");
            for(int i=0;i<design.Capacity;i++)
            {
                var (x,z)=Design.Rotate(design.Seats[i][0],design.Seats[i][2],turns);
                Check(be.Aim(new Vec3d(.5+x/16,.5,.5+z/16))==i,"rotated seat");
            }
            var stones=new DummySlot(Item("stone-granite",40));
            Check(be.Use(stones,false,false)==null && stones.StackSize==39 && be.StoneCount==1,"one actual stone");
            Check(be.Use(stones,false,true)==null && stones.StackSize==40-design.Stones && be.StoneCount==design.Stones,"paid ring");
            Check(be.Use(stones,false,true)=="stone-full" && stones.StackSize==40-design.Stones,"ring full");
            var end=centre.AddCopy(rx,0,rz);
            for(int x=-rx;x<=rx;x++)
            for(int z=-rz;z<=rz;z++)
            {
                var cell=centre.AddCopy(x,0,z);
                var part=ba.GetBlock(cell);
                Check(part is BonfireBlock or BonfirePart,"missing bonfire part "+cell+" "+part.Code);
                var spark=part.GetInterface<IIgnitable>(world,cell)!;
                Check(spark.OnTryIgniteBlock(null!,cell,3)==EnumIgniteState.Ignitable &&
                    spark.OnTryIgniteBlock(null!,cell,3.1f)==EnumIgniteState.IgniteNow,"ignite side "+cell);
                Check(part.GetInterface<IHeatSource>(world,cell)!.GetHeatStrength(world,cell,cell)==0,"cold heat");
                EnumHandling early=default;
                spark.OnTryIgniteBlockOver(null!,cell,1,ref early);
                Check(!be.IsBurning && early==EnumHandling.PreventDefault,"early release");
                ignitionCells++;
            }
            var tool=new DummySlot(BlockStack("torch-basic-lit-up"));
            var actor=new EntityAgent{Api=api,World=TestApi.For<IWorldAccessor>((m,a)=>m.Name=="get_Claims" ?
                TestApi.For<ILandClaimAPI>((m,a)=>m.Name=="TryAccess") : m.Invoke(world,a))};
            var target=new BlockSelection{Position=end,Face=BlockFacing.UP,HitPosition=new Vec3d(.5,.25,.5)};
            tool.Itemstack!.Collectible.OnHeldInteractStop(3.2f,tool,actor,target,null!);
            Check(be.IsBurning && ba.GetBlock(end.UpCopy()).Id==0,"torch at "+end);
            float heat=0;
            float expectedHeat=design.Id switch { "beacon"=>15f,"kiln"=>13f,"hearth" or "mess"=>11.5f,_=>10f };
            for(int x=-rx;x<=rx;x++)
            for(int z=-rz;z<=rz;z++)
            {
                var cell=centre.AddCopy(x,0,z);
                var part=ba.GetBlock(cell);
                var spark=part.GetInterface<IIgnitable>(world,cell)!;
                Check(spark.OnTryIgniteBlock(null!,cell,4)==EnumIgniteState.NotIgnitablePreventDefault &&
                    spark.OnTryIgniteStack(null!,cell,tool,2.1f)==EnumIgniteState.IgniteNow,"torch relighting");
                var source=part.GetInterface<IHeatSource>(world,cell)!;
                Check(source.GetHeatStrength(world,cell,cell)==expectedHeat,"lit nearby");
                heat+=source.GetHeatStrength(world,cell,end);
                Check(part.GetTraversalCost(cell,EnumAICreatureType.LandCreature)==10000,"pathfinding");
            }
            Check(heat==expectedHeat,"one source for whole bed");
            var state=new TreeAttribute();
            be.ToTreeAttributes(state);
            var lit=be.Block;
            ba.SetBlock(0,centre);
            ba.SetBlock(lit.Id,centre);
            be=(BonfireEntity)ba.GetBlockEntity(centre)!;
            be.FromTreeAttributes(state,world);
            Check(be.Turns==turns && be.StoneCount==design.Stones && be.IsBurning,"orientation and ring persistence");
            Check(be.Inventory[26].TryPutInto(world,stones,design.Stones)==design.Stones && stones.StackSize==40 && be.StoneCount==0,"retrieve stones");
            for(int x=-1;x<=1;x++)
            for(int z=-1;z<=1;z++)
            {
                var cell=centre.AddCopy(x,0,z);
                var part=ba.GetBlock(cell);
                if(Math.Abs(x)>rx || Math.Abs(z)>rz) { Check(part.Id==0,"unused side"); continue; }
                Check(part.GetCollisionBoxes(ba,cell) is {Length:0} && part.GetParticleCollisionBoxes(ba,cell) is {Length:0},"safe rotated collisions");
                var box=part.GetSelectionBoxes(ba,cell)!.Single();
                Check((box.Width>1.01f)==(rx==1) && (box.Length>1.01f)==(rz==1),"rotated selection");
                Check(HandbookTarget(world,cell)=="betterbonfires:start","same handbook page after rotation");
            }
            Check(lit.ShouldReceiveClientParticleTicks(world,null!,centre,out var wind) && wind,"fire ticks");
            Check(lit.ParticleProperties?.Length==naturalLit.ParticleProperties?.Length,"use loaded vanilla particles");
            if(smokeMod) Check(be.Behaviors.Any(b=>b.GetType().Name=="BlockEntityBehaviorRealSmokeEmitter"),"real smoke emitter");
            var spawned=new List<AdvancedParticleProperties>();
            var manager=TestApi.For<Vintagestory.API.Client.IAsyncParticleManager>((method,arguments)=>
            {
                if(method.Name=="get_BlockAccess")return ba;
                if(method.Name=="Spawn") spawned.Add(((AdvancedParticleProperties)arguments![0]!).Clone());
                return 0;
            });
            lit.OnAsyncClientParticleTick(manager,centre,.75f,.025f);
            var originalFx=naturalLit.ParticleProperties!;
            int emitters=originalFx.Length+1;
            Check(spawned.Count==design.Capacity*emitters,"native particles plus fuel effect");
            for(int j=0;j<spawned.Count;j++)
            {
                var fx=spawned[j];
                if(j%emitters==originalFx.Length)
                {
                    Check(fx.Quantity.avg>0 && fx.VertexFlags==190,"wood sparks");
                    continue;
                }
                var source=originalFx[j%emitters];
                var cell=design.Cells[j/emitters];
                var (x,z)=Design.Rotate(cell[0],cell[2],turns);
                Check(fx.ParticleModel==source.ParticleModel && fx.VertexFlags==source.VertexFlags &&
                    fx.LifeLength.avg==source.LifeLength.avg && fx.WindAffectednes==source.WindAffectednes &&
                    Math.Abs(fx.basePos.X-centre.X-.5-x/16)<.05 && Math.Abs(fx.basePos.Z-centre.Z-.5-z/16)<.05,"native particle position and style");
            }
            // Simulate the client's published bed heights on the server probe.
            // Real Smoke removes the middle provider on the vanilla block.
            int flameIndex=FirepitFlame.Find(originalFx)?.Index ?? throw new Exception("missing native flame");
            be.Emitters=design.Cells.Select((cell,i)=>
            {
                var (x,z)=Design.Rotate(cell[0],cell[2],turns);
                return new FlameSource(x,z,3,3.6f,false,false,Fuel.Logs,4,i*917);
            }).ToArray();
            spawned.Clear();
            lit.OnAsyncClientParticleTick(manager,centre,.75f,.5f);
            Check(spawned.Count==emitters*design.Capacity,"no duplicate fire particles");
            for(int i=0;i<design.Capacity;i++)
            {
                var fx=spawned[i*emitters+flameIndex];
                var original=originalFx[flameIndex];
                Check(fx.ParticleModel==EnumParticleModel.Quad && fx.VertexFlags==original.VertexFlags &&
                    fx.Quantity.avg>0 && fx.Quantity.avg<original.Quantity.avg &&
                    fx.LifeLength.avg==original.LifeLength.avg,"native squares adapt to the burning bed");
            }
            be.Emitters=[];
            var hint=new System.Text.StringBuilder();
            be.GetBlockInfo(null!,hint);
            Check(hint.ToString().Split('\n',StringSplitOptions.RemoveEmptyEntries).Length<=2,"short HUD");
            ba.SetBlock(0,centre);
            Check(ba.GetBlock(centre.NorthCopy()).Id==0 && ba.GetBlock(centre.EastCopy()).Id==0,"rotated cleanup");
            oriented++;
        }
        api.Logger.Notification($"BONFIRE_IGNITION_PASSED {ignitionCells} cells, torch, warmth and pathfinding");
        api.Logger.Notification($"BONFIRE_ROTATION_PASSED {oriented} player-facing layouts, real smoke {smokeMod}, native particles, paid stones, bulk costs, storage and hits");
        CheckFireSetting(api,Place);
        CheckBedReload(api,Place,(Builder)placer);
        CheckRecipes(api,Place);
        CheckInputs(api,Place,(Builder)placer);
        int index=0;
        var beds=new Dictionary<string,BonfireEntity>();
        foreach(string id in Design.All.Keys)
        {
            beds[id]=Place(id,index%4*5,index/4*5);
            index++;
        }
        var hearth = beds["hearth"];
        var rejected = new DummySlot(BlockStack("claypot-red-fired"));
        Check(hearth.Use(rejected,false,false)=="needs-rack" && !rejected.Empty,"rack gate");
        var kiln=beds["kiln"];
        Use(kiln,Item("stick",12),true,true);
        Check(kiln.Use(rejected,false,false)=="needs-rack" && !rejected.Empty,"partial rack");
        Use(kiln,Item("stick",2),true,true);
        Use(hearth,Item("stick",7),true,true);
        void FillPots(BonfireEntity be,int count)
        {
            for(int i=0;i<count;i++)
            {
                Use(be,BlockStack(i%2==0?"claypot-red-fired":"claypot-black-fired"));
                Check(be.Inventory[2+6*i].Itemstack?.Block is BlockCookingContainer,"automatic pot placement "+i);
            }
            for(int i=0;i<count;i++)
            {
                var hand=new DummySlot(Item("redmeat-raw",2));
                Check(be.RecipeHint(i)==Lang.Get("betterbonfires:add-ingredients"),"empty pot hint "+i);
                Check(be.Use(hand,false,false,seat:i)==null && be.RecipeHint(i)==Lang.Get("mealcreation-norecipe"),"incomplete recipe "+i);
                Check(be.Use(hand,false,false,seat:i)==null && hand.Empty,"target pot "+i);
                Check(!be.Inventory[2+6*i].CanTake(),"retain loaded pot");
            }
        }
        var emptyPots=new DummySlot(BlockStack("claypot-red-fired"));
        emptyPots.Itemstack!.StackSize=4;
        var putPots=new ItemStackMoveOperation(world,EnumMouseButton.Left,0,EnumMergePriority.DirectMerge,4);
        hearth.Inventory[2].ActivateSlot(emptyPots,ref putPots);
        Check(hearth.Inventory[2].StackSize==1 && emptyPots.StackSize==3 && !hearth.Inventory[2].CanTakeFrom(emptyPots),"one pot per hook");
        Check(hearth.Inventory[2].TakeOutWhole().StackSize==1,"empty hook");
        FillPots(hearth,2);
        FillPots(kiln,4);
        for(int i=0;i<4;i++)
        {
            var row=kiln.PotContents(i);
            Check(row.HasValue && row.Value.Container==kiln.Inventory[2+6*i].Itemstack &&
                row.Value.Slots.Length==4 && row.Value.Slots[0]==kiln.Inventory[4+6*i],"Cook UI pot row "+i);
        }
        var lid=typeof(BonfireEntity).GetMethod("LidMaterial",Private)!;
        for(int i=0;i<4;i++)
            Check(lid.Invoke(kiln,[i]) is BlockCookedContainer ceramic &&
                ceramic.Variant["color"]==(i%2==0?"red":"black"),"closed coloured lid "+i);
        Check(kiln.Use(new DummySlot(),true,false)=="rack-busy","occupied rack");
        var mess=beds["mess"];
        Use(mess,Item("stick",10),true,true);
        FillPots(mess,2);
        Check(mess.Use(rejected,false,false,seat:2)=="occupied" && !rejected.Empty,"spit only accepts food");
        Check(mess.Use(new DummySlot(Item("redmeat-raw")),false,false,seat:2)==null,"one on spit");
        var single=mess.DisplayItemKey(2);
        Check(mess.Use(new DummySlot(Item("redmeat-raw",4)),false,true,seat:2)==null && mess.Inventory[14].StackSize==5,"bulk spit");
        var five=mess.DisplayItemKey(2);
        Check(single!=five,"spit redraws on stack size alone");
        Check(mess.RecipeHint(0)==mess.RecipeHint(1) && mess.RecipeHint(0).Length>0 &&
            mess.RecipeHint(0)!=Lang.Get("mealcreation-norecipe") &&
            mess.RecipeHint(2)==Lang.Get("firepit-gui-willcreate",5,Item("redmeat-cooked").GetName()),"independent recipe hints");
        Use(mess,Item("firewood",4),ctrl:true);
        var roast=beds["roast"];
        var rawMeat=Item("redmeat-raw");
        int meatLimit=rawMeat.Collectible.MaxStackSize;
        var batch=new DummySlot(Item("redmeat-raw",meatLimit));
        var drag=new ItemStackMoveOperation(world,EnumMouseButton.Left,0,EnumMergePriority.DirectMerge,meatLimit);
        roast.Inventory[2].ActivateSlot(batch,ref drag);
        Check(meatLimit>1 && batch.Empty && roast.Inventory[2].StackSize==meatLimit,"whole stack from dialog");
        var extra=new DummySlot(Item("redmeat-raw"));
        Check(roast.Use(extra,false,true)=="no-space" && extra.StackSize==1,"raw limit");
        Check(roast.Inventory[2].TakeOutWhole().StackSize==meatLimit,"remove stack");
        batch=new DummySlot(Item("redmeat-raw",meatLimit-2));
        Check(roast.Use(batch,false,false)==null && roast.Inventory[2].StackSize==1,"place one");
        Check(roast.Use(batch,false,false)==null && roast.Inventory[2].StackSize==2,"add another");
        Check(roast.Use(batch,false,true)==null && batch.Empty && roast.Inventory[2].StackSize==meatLimit-2,"bulk stack");
        var otherRaw=new DummySlot(Item("bushmeat-raw"));
        Check(roast.Use(otherRaw,false,true)!=null && !otherRaw.Empty,"no mixed roasts");
        Check(!roast.Inventory[3].CanHold(extra),"output is take only");
        Use(hearth,Item("firewood",4),ctrl:true);
        Use(roast,Item("charcoal",8),ctrl:true);
        Use(beds["twigs"],Item("stick"));
        for (int p=0;p<5;p++) Use(beds["kiln"],BlockStack("peatbrick"));
        foreach(var be in new[]{hearth,roast,beds["twigs"],kiln,mess})
        {
            Check(be.Ready,"not ready");
            var ignite=be.Block.GetInterface<IIgnitable>(world,be.Pos)!;
            Check(ignite.OnTryIgniteBlock(null!,be.Pos,0)==EnumIgniteState.Ignitable,"ignitable");
            Check(ignite.OnTryIgniteBlock(null!,be.Pos,3.1f)==EnumIgniteState.IgniteNow,"ignite now");
            EnumHandling handled=EnumHandling.PassThrough;
            ignite.OnTryIgniteBlockOver(null!,be.Pos,3,ref handled);
            Check(handled==EnumHandling.PreventDefault && ((ISmokeEmitter)be.Block).EmitsSmoke(be.Pos),"smoking");
            Check(be.IsBurning && ba.GetBlock(be.Pos).Variant["phase"]=="lit" && ba.GetBlockEntity(be.Pos)==be,"ignition "+be.Pos);
            Check(ba.GetBlock(be.Pos).LightHsv[2]>0, "missing light");
        }
        Check(ba.GetBlock(hearth.Pos.EastCopy()) is BlockMultiblock,"lost coverage when lit");
        CheckExtraInfo(api,roast,mess);
        CheckHeat(api,Place,hearth,mess,placer);
        CheckAsh(api,Place);
        Check(hearth.Inventory[0].StackSize==3 && hearth.Inventory[1].StackSize==7,"fuel and support cost");
        var otherFuel=new DummySlot(Item("stick"));
        Check(hearth.Use(otherFuel,false,false)=="fuel-full" && !otherFuel.Empty,"no mixed reserve");
        var saved=new TreeAttribute();
        hearth.ToTreeAttributes(saved);
        var restored=Place("hearth",15,10);
        saved.SetInt("posx",restored.Pos.X);
        saved.SetInt("posy",restored.Pos.Y);
        saved.SetInt("posz",restored.Pos.Z);
        ba.ExchangeBlock(hearth.Block.Id, restored.Pos);
        restored.FromTreeAttributes(saved,world);
        Check(restored.Inventory[0].StackSize==3 && restored.Inventory[8].Itemstack?.Block is BlockCookingContainer
            && restored.Inventory[10].StackSize==1 && restored.IsBurning, "save roundtrip");
        // Accelerate the same simulation callback that is registered on a 100 ms listener.
        var tick=typeof(BonfireEntity).GetMethod("TickFire",System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        for (int step=0;step<1200 && mess.Inventory[15].Empty;step++) tick.Invoke(mess,[.1f]);
        Check(mess.Inventory[15].StackSize==1 && mess.Inventory[14].StackSize==4 &&
            mess.DisplayItemKey(2)!=five,"mixed cooked and raw spit redraws");
        foreach(var be in new[]{hearth,roast,beds["twigs"],kiln,mess})
        {
            for(int step=0;step<1050;step++) tick.Invoke(be,[.1f]);
        }
        float RoastProgress()
        {
            var state=new TreeAttribute();
            roast.ToTreeAttributes(state);
            return state.GetFloat("progress0");
        }
        for(int step=0;step<2100 && (roast.Inventory[3].StackSize<2 || RoastProgress()<.1f);step++) tick.Invoke(roast,[.1f]);
        int cooked=roast.Inventory[3].StackSize;
        float underway=RoastProgress();
        Check(cooked>=2 && underway>0 && roast.Inventory[3].Itemstack?.Collectible.Code.Path=="redmeat-cooked"
            && roast.Inventory[2].StackSize+cooked==meatLimit-2,"continuous cooking");
        Check(roast.Inventory[3].TryPutInto(world,new DummySlot(),1)==1 && RoastProgress()==underway,"take without restarting");
        var refill=new DummySlot(Item("redmeat-raw",2));
        Check(roast.Use(refill,false,true)==null && refill.Empty && RoastProgress()==underway,"refill while hot");
        var previous=roast.Inventory[3].TakeOutWhole();
        roast.Inventory[3].Itemstack=Item("redmeat-cooked",meatLimit);
        roast.Inventory[3].MarkDirty();
        int waiting=roast.Inventory[2].StackSize;
        for(int step=0;step<60;step++)tick.Invoke(roast,[.25f]);
        Check(roast.Inventory[3].StackSize==meatLimit && roast.Inventory[2].StackSize==waiting,"pause at full output");
        Check(roast.RecipeHint(0)==Lang.Get("betterbonfires:collect-output"),"full output hint");
        roast.Inventory[3].Itemstack=previous;
        roast.Inventory[3].MarkDirty();
        for(int step=0;step<600 && roast.Inventory[2].StackSize==waiting;step++)tick.Invoke(roast,[.25f]);
        Check(roast.Inventory[2].StackSize==waiting-1 && roast.Inventory[3].StackSize==cooked,"resume cooking");
        Check(roast.Inventory[3].StackSize+roast.Inventory[2].StackSize+1==meatLimit,"no loss or duplication");
        api.Logger.Notification($"BONFIRE_STACKS_PASSED {meatLimit} raw per slot, add, refill, cook, collect, pause and resume");
        Check(hearth.Inventory[3].Itemstack?.Collectible.Code.Path=="claypot-red-cooked","first stew");
        Check(hearth.Inventory[9].Itemstack?.Collectible.Code.Path=="claypot-black-cooked","second stew");
        for (int step=0;step<1800 && !mess.Inventory[14].Empty;step++) tick.Invoke(mess,[.1f]);
        Check(mess.Inventory[15].Itemstack?.Collectible.Code.Path=="redmeat-cooked" && mess.Inventory[15].StackSize==5 && mess.Inventory[14].Empty,"spit roast");
        var finished=mess.DisplayItemKey(2);
        Check(mess.Inventory[15].TryPutInto(world,new DummySlot(),1)==1 && mess.DisplayItemKey(2)!=finished,"spit redraws on collection");
        foreach(var be in new[]{hearth,kiln,mess})
        {
            for (int i=0;i<(be==kiln?4:2);i++)
            {
                var meal=be.Inventory[3+6*i].Itemstack;
                Check(lid.Invoke(be,[i])==null,"open finished pot "+i);
                Check(meal?.Block is BlockCookedContainer && meal.Attributes.GetString("recipeCode")=="meatystew"
                    && meal.Attributes.GetFloat("quantityServings")==1,"stew at "+be.Block.Code+" station "+i);
                Check(be.Inventory[2+6*i].Empty && Enumerable.Range(4+6*i,4).All(k=>be.Inventory[k].Empty),"consumed input");
            }
        }
        var twigs=beds["twigs"];
        Check(twigs.Block.Variant["phase"]=="embers" && twigs.GetHeatStrength(world,twigs.Pos,twigs.Pos)==.25f,"cooldown");
        var expired=new TreeAttribute();
        twigs.ToTreeAttributes(expired);
        expired.SetDouble("emberUntil",world.Calendar.TotalHours-.01);
        twigs.FromTreeAttributes(expired,world);
        tick.Invoke(twigs,[.1f]);
        Check(!twigs.IsHot && twigs.GetHeatStrength(world,twigs.Pos,twigs.Pos)==0,"expired embers");
        foreach (var (be,ash) in new[]{(hearth,"mixed"),(roast,"char"),(beds["twigs"],"drift"),(kiln,"deep")})
        {
            for(int i=0;be.IsBurning && i<7500;i++)tick.Invoke(be,[.25f]);
            var state=new TreeAttribute();
            be.ToTreeAttributes(state);
            Check(!be.IsBurning && state.GetString("ash")==ash,"residue "+ash);
        }
        Use(kiln,Item("stick"));
        Check(kiln.IsBurning && kiln.Inventory[0].Empty,"ember relight");
        var hand=new DummySlot();
        Check(hearth.Use(hand,false,false)==null && hand.Empty && !hearth.Inventory[3].Empty,"opening must not remove pots");
        CheckServing(hearth,(Builder)placer);
        Check(hearth.Inventory[3].TryPutInto(world,hand,1)==1 && hearth.Inventory[3].Empty,"recover pot in dialog");
        Check(hearth.Inventory[9].TryPutInto(world,new DummySlot(),1)==1,"second pot in dialog");
        if (api.ModLoader.IsModEnabled("vsslssmod"))
        {
            foreach(var (bed,units) in new[]{(hearth,4),(roast,8),(twigs,1),(kiln,5)})
                Check(bed.Inventory[27].StackSize==units,"one ash per burned item "+bed.Block.Code);
            Check(hearth.Inventory[27].TryPutInto(world,new DummySlot(),64)==4,"collect ash");
        }
        var rack=new DummySlot();
        Check(hearth.Use(rack,true,false)==null && rack.StackSize==7 && hearth.Inventory.Empty,"return supports");
        Use(hearth,Item("firewood"));
        if(!hearth.IsHot)hearth.Light();
        hearth.CoolNow(1,null!);
        Check(!hearth.IsHot && hearth.Block.Variant["phase"]=="cold","quench");
        var old=hearth.Pos.Copy();
        ba.SetBlock(0,old);
        Check(ba.GetBlock(old.EastCopy()).Id==0,"multiblock removal");
        api.Logger.Notification("BONFIRE_TEST_PASSED 11 placements, 0 grid recipes, tinder/charcoal pit, construction, expanded fuels, 4 ashes, ignition, save, recipe hints, roast, 2 and 4 pots, spit, relight, retrieval and removal");
    }
}
