using System.Reflection;
using BetterBonfires;
using BetterBonfires.Core;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using static HandbookLayoutChecks.Proxy;

// Use the game's real dialog, composer, inventory grid and Cairo code.
// Substitute the GL driver, input and network so we can count allocations
// and control the order in which close and reopen callbacks execute.
internal static class DialogChecks
{
    static void Require(bool ok,string message)
    {
        if (!ok) throw new InvalidDataException(message);
    }

    sealed class Tile : ITexPositionSource
    {
        public Size2i AtlasSize {get;}=new(32,32);
        public TextureAtlasPosition this[string code]=>new() {x2=1,y2=1,atlasTextureId=1};
    }

    static Dictionary<string,object> Models(string game)
    {
        var tess=new ShapeTesselator(null!,new(),new(),new());
        var cache=new Dictionary<string,object>();
        void Add(SlotIcon icon,string name,float x=-22.6f,float y=-45.3f,float z=0)
        {
            var path=System.IO.Path.Combine(game,"assets/survival/shapes",name+".json");
            var shape=Newtonsoft.Json.JsonConvert.DeserializeObject<Shape>(File.ReadAllText(path))!;
            tess.TesselateShape(name,shape,out var mesh,new Tile());
            var transform=new ModelTransform { Rotation=new FastVec3f(x,y,z),Scale=1 };
            cache.Add(SlotArt.Key(icon),SlotArt.Project(mesh,transform,name.StartsWith("block/")));
        }
        Add(SlotIcon.Fuel,"item/firewood",-22.5f,-44.6875f,90);
        Add(SlotIcon.Sticks,"item/stick",-53,91,-9);
        Add(SlotIcon.Stone,"item/stone",150,-38);
        Add(SlotIcon.Ash,"item/resource/crushed/normal",149,12);
        Add(SlotIcon.Meat,"item/food/meat/red",171,-122,33);
        Add(SlotIcon.Pot,"block/clay/pot-opened-empty");
        Add(SlotIcon.Crucible,"block/clay/crucible");
        Add(SlotIcon.Ingredient,"item/food/vegetable/bellpepper",-37,135,-155);
        Add(SlotIcon.Ore,"item/nugget",176,132,-21);
        Add(SlotIcon.Result,"block/clay/bowl-empty-ground");
        cache[SlotArt.Key(SlotIcon.Spit)]=SlotArt.Skewer((SlotArt.Model)cache[SlotArt.Key(SlotIcon.Meat)]);
        cache[SlotArt.Key(SlotIcon.Inactive)]=new SlotArt.Model([],[]);
        return cache;
    }

    internal static void Run(ILogger log,string game)
    {
        RuntimeEnv.GUIScale=1.125f;
        foreach (var design in Design.All.Values.Where(d=>d.Ash==null))
        foreach (bool ash in new[]{true,false})
        {
            var cells=HearthGrid.Arrange(design,ash);
            Require(cells.Select(c=>c.Id).Distinct().Count()==cells.Length,"Duplicated slot");
            Require(cells.Count(c=>c.Icon==SlotIcon.Result)==design.Capacity,"Missing station output");
            Require(cells.Count(c=>c.Icon==SlotIcon.Ingredient)==4*design.Kinds.Count(k=>k!="skewer"),"Missing material slots");
            Require(cells[0].X>=193 && cells.Any(c=>c.Icon==SlotIcon.Ash)==ash,"Header overlap");
            foreach (var cell in cells)
            {
                Require(cell.X>=0 && cell.X+48<=HearthGrid.Width,"Slot outside dialog");
                Require(!cells.Any(c=>c.Id!=cell.Id && Math.Abs(c.X-cell.X)<48 && Math.Abs(c.Y-cell.Y)<48),"Overlapping slots");
            }
        }
        var cache=Models(game);
        var marks=new HashSet<string>();
        foreach (float scale in new[]{.75f,1f,1.125f,2f})
        foreach (int value in new[]{-5,20,573,1200})
        {
            RuntimeEnv.GUIScale=scale;
            using var surface=new ImageSurface(Format.Argb32,(int)(80*scale),(int)(48*scale));
            using var ctx=new Context(surface);
            HearthGrid.DrawTemperature(ctx,value);
            surface.Flush();
            var data=surface.Data;
            int bright=0;
            for (int i=0;i<surface.Width*surface.Height;i++)
            {
                if (data[i*4+3]==0) continue;
                if (data[i*4+2]>120) bright++;
                int x=i%surface.Width,y=i/surface.Width;
                Require(x>=Math.Floor(5*scale) && x<=Math.Ceiling(56*scale) &&
                    y>=Math.Floor(15*scale) && y<=Math.Ceiling(32*scale),"Temperature outside arrow");
            }
            Require(bright>10,"Unreadable temperature");
        }
        RuntimeEnv.GUIScale=1.125f;
        foreach (int side in new[]{48,54,72})
        foreach (var icon in Enum.GetValues<SlotIcon>())
        {
            using var surface=new ImageSurface(Format.Argb32,side,side);
            using var ctx=new Context(surface);
            var model=(SlotArt.Model)cache[SlotArt.Key(icon)];
            SlotArt.Draw(ctx,icon,side,model);
            surface.Flush();
            var data=surface.Data;
            Require(data.Any(v=>v>0) && marks.Add(Convert.ToBase64String(data)),"Empty or repeated slot icon "+icon);
            if (icon==SlotIcon.Inactive) continue;
            int solid=0,partial=0;
            var pixels=model.Pixels;
            SlotArt.Draw(ctx,icon,side,model);
            Require(pixels!=null && ReferenceEquals(pixels,model.Pixels),"Reused slot mask "+icon);
            for (int i=0;i<side*side;i++)
            {
                byte alpha=data[i*4+3];
                Require(alpha<=56 && data[i*4]+data[i*4+1]+data[i*4+2]==0,"Hotbar icon opacity "+icon);
                if (alpha>=24) solid++;
                if (alpha is >8 and <54) partial++;
                if (i%side<4 || i%side>=side-4 || i/side<4 || i/side>=side-4) Require(data[i*4+3]==0,"Clipped icon "+icon);
            }
            Require(partial>15 && solid>24 && solid<side*side*.2,"Missing or excessively thick outline "+icon);
        }

        using var soil=new ImageSurface(Format.Argb32,16,16);
        using var pattern=new SurfacePattern(soil);
        var patterns=(Dictionary<AssetLocation,KeyValuePair<SurfacePattern,ImageSurface>>)typeof(GuiElement)
            .GetField("cachedPatterns",BindingFlags.NonPublic|BindingFlags.Static)!.GetValue(null)!;
        var dirt=GuiElement.dirtTextureName.Clone().WithPathPrefix(.125f+"-").WithPathPrefix("64@");
        patterns[dirt]=new(pattern,soil);
        try { Exercise(log,cache); }
        finally { patterns.Remove(dirt); }
    }

    sealed class Sample : Item
    {
        internal float Celsius;
        public override float GetTemperature(IWorldAccessor world,ItemStack stack) => Celsius;
    }

    static void Exercise(ILogger log,Dictionary<string,object> cache)
    {
        var queue=new Queue<Action>();
        var loaded=new List<GuiDialog>();
        var live=new HashSet<int>();
        int nextId=0,uploads=0,closes=0,opens=0,previews=0,slotIcons=0;
        var input=For<IInputAPI>((m,_)=>m switch
        {
            "get_MouseX" or "get_MouseY"=>-1,
            "TriggerOnMouseLeaveSlot" or "TriggerOnMouseEnterSlot"=>null,
            _=>throw new Exception(m)
        });
        var render=For<IRenderAPI>((m,args)=>
        {
            if (m=="RenderItemstackToGui" && args![0] is ItemSlot slot &&
                slot.Itemstack?.Collectible.Code.Path=="bonfire-kiln-cold") previews++;
            if (m=="Render2DTexturePremultipliedAlpha" && (args![1] is ElementBounds || Convert.ToDouble(args[3])==54 && Convert.ToDouble(args[4])==54)) slotIcons++;
            return m switch
            {
                "get_FrameWidth"=>1920,"get_FrameHeight"=>1080,
                "Render2DTexturePremultipliedAlpha" or "Render2DTexture" or "PushScissor" or "PopScissor" or "RenderItemstackToGui"=>null,
                _=>throw new Exception(m)
            };
        });
        var events=For<IClientEventAPI>((m,a)=>
        {
            if (m!="EnqueueMainThreadTask") throw new Exception(m);
            queue.Enqueue((Action)a![0]!);
            return null;
        });
        var network=For<IClientNetworkAPI>((m,a)=>{
            if (m=="SendPacketClient") return null;
            if (m!="SendBlockEntityPacket") throw new Exception(m);
            if (a![1] is 1000) opens++;
            else if (a[1] is 1001) closes++;
            else throw new Exception("Unexpected inventory packet");
            return null;
        });
        var util=For<IInventoryNetworkUtil>((m,_)=>m is "set_PauseInventoryUpdates" or "DidOpen" or "DidClose"?null:throw new Exception(m));
        var mouse=new InventoryGeneric(1,"mouse","test",null){ InvNetworkUtil=util };
        static T Bare<T>() where T:class => (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
        static void Field(object obj,string key,object value) =>
            obj.GetType().GetField(key,BindingFlags.Instance|BindingFlags.NonPublic)!.SetValue(obj,value);
        var player=Bare<ClientPlayer>();
        var data=Bare<ClientWorldPlayerData>();
        data.PlayerUID="test";
        Field(data,"entityplayer",new EntityPlayer());
        Field(player,"worlddata",data);
        var game=Bare<ClientMain>();
        game.player=player;
        Field(player,"game",game);
        var hotbar=new InventoryGeneric(12,"hotbar","test",null){InvNetworkUtil=util};
        Field(player,"inventoryMgr",new ClientPlayerInventoryManager(new(){["mouse-test"]=mouse,["hotbar-test"]=hotbar},player,null));
        var block=new BonfireBlock();
        block.VariantStrict["design"]="kiln";
        BonfireEntity? atPos=null;
        long elapsed=0;
        var accessor=For<IBlockAccessor>((m,_)=>m switch
        {
            "GetBlockEntity"=>atPos,"GetBlock"=>block,_=>throw new Exception(m)
        });
        var claims=For<ILandClaimAPI>((m,_)=>m=="TryAccess"?true:throw new Exception(m));
        ICoreClientAPI api=null!;
        var world=For<IClientWorldAccessor>((m,a)=>m switch
        {
            "get_Player"=>player,
            "get_BlockAccessor"=>accessor,"get_Claims"=>claims,"get_Api"=>api,
            "get_ElapsedMilliseconds"=>elapsed,"get_Side"=>EnumAppSide.Client,
            "GetBlock"=>new Block { Code=(AssetLocation)a![0]! },
            _=>throw new Exception(m)
        });
        var flags=For<ISettingsClass<bool>>((m,_)=>m=="get_Item"?false:throw new Exception(m));
        var settings=For<ISettings>((m,_)=>m=="get_Bool"?flags:throw new Exception(m));
        var draw=new TextDrawUtil();
        IconUtil icons=null!;
        GuiComposerManager composers=null!;
        var window=ElementBounds.Fixed(0,0,1600,900).WithEmptyParent();
        window.CalcWorldBounds();
        var gui=For<IGuiAPI>((m,a)=>{
            switch (m)
            {
                case "get_Text": return draw;
                case "get_Icons": return icons;
                case "get_WindowBounds": return window;
                case "get_LoadedGuis": return loaded;
                case "RegisterDialog": loaded.AddRange((GuiDialog[])a![0]!); return null;
                case "RequestFocus": Require(loaded.Contains((GuiDialog)a![0]!),"Focus after close"); return null;
                case "TriggerDialogClosed": loaded.Remove((GuiDialog)a![0]!); return null;
                case "TriggerDialogOpened": case "GetDialogPosition": case "PlaySound": return null;
                case "CreateCompo": return composers.Create((string)a![0]!,((ElementBounds)a[1]!).WithParent(window));
                case "LoadOrUpdateCairoTexture":
                    var surface=(ImageSurface)a![0]!;
                    var texture=(LoadedTexture)a[2]!;
                    Require(surface.Width>0 && surface.Height>0 && surface.Width<=600 && surface.Height<=550,"Unbounded GUI surface");
                    if (texture.TextureId==0) live.Add(texture.TextureId=++nextId);
                    texture.Width=surface.Width;
                    texture.Height=surface.Height;
                    uploads++;
                    return null;
                case "DeleteTexture": Require(live.Remove((int)a![0]!),"Texture released twice"); return null;
                default: throw new Exception(m);
            }
        });
        var registry=For<IClassRegistryAPI>((m,_)=>m=="CreateInvNetworkUtil"?util:throw new Exception(m));
        api=For<ICoreClientAPI>((m,_)=>m switch
        {
            "get_Gui"=>gui,"get_Render"=>render,"get_Input"=>input,"get_Event"=>events,"get_Logger"=>log,
            "get_ClassRegistry"=>registry,"get_World"=>world,"get_ObjectCache"=>cache,"get_Settings"=>settings,
            "get_Network"=>network,"get_IsShuttingDown"=>false,
            _=>throw new Exception(m)
        });
        composers=new GuiComposerManager(api);
        icons=new IconUtil(api);

        var fire=new BonfireEntity { Block=block,Pos=new BlockPos(5,50,7,0),Api=api };
        fire.Inventory.InvNetworkUtil=util;
        var subscribers=typeof(InventoryBase).GetField("SlotNotified",BindingFlags.NonPublic|BindingFlags.Instance)!;
        void Drain() { while (queue.TryDequeue(out var task)) task(); }
        const int cycles=32;
        for (int n=0;n<cycles;n++)
        {
            fire.ToggleDialog(player);
            var dialog=(CookingDialog)loaded.Single();
            var grid=(HearthGrid)dialog.SingleComposer.GetSlotGrid("slotgrid");
            Require(grid.Notification!=null && subscribers.GetValue(fire.Inventory)!=null,"Missing native grid notification");
            previews=slotIcons=0;
            dialog.OnRenderGUI(.016f);
            Require(previews==1 && slotIcons==grid.SlotBounds.Length*2,"Missing bonfire preview or empty-slot glyphs");
            int baseline=uploads;
            for (int i=0;i<5;i++)
            {
                dialog.MarkDirty(i%2==0);
                dialog.OnRenderGUI(.016f);
            }
            Require(uploads==baseline,"Unchanged GUI uploaded new textures");
            if (n==0)
            {
                var cells=HearthGrid.Arrange(fire.Layout,false);
                for (int i=0;i<cells.Length;i++)
                {
                    int x=(int)(grid.Bounds.absX+(cells[i].X+24)*RuntimeEnv.GUIScale);
                    int y=(int)(grid.Bounds.absY+(cells[i].Y+24)*RuntimeEnv.GUIScale);
                    grid.OnMouseMove(api,new MouseEvent(x,y,0,0));
                    Require(grid.hoverSlotId==cells[i].Id,"Slot hit test disagrees with icon");
                }
                grid.hoverSlotId=2;
                var vessel=fire.Inventory[2];
                foreach (var pot in new Block?[] { new Vintagestory.GameContent.BlockCookingContainer(),
                    new Vintagestory.GameContent.BlockSmeltingContainer(),null })
                {
                    if (pot!=null) pot.Code=new AssetLocation("game:testpot");
                    vessel.Itemstack=pot==null?null:new ItemStack(pot);
                    dialog.MarkDirty(true);
                    slotIcons=0;
                    dialog.OnRenderGUI(.016f);
                    Require(dialog.SingleComposer.GetSlotGrid("slotgrid")==grid,"Vessel change rebuilt grid");
                    Require(slotIcons==2*cells.Length-(pot==null?0:1),"Occupied slot still has an icon");
                    if (pot!=null)
                    {
                        var cold=new Sample { Code=new AssetLocation("game:sample"),Celsius=95 };
                        fire.Inventory[4].Itemstack=new ItemStack(cold);
                        fire.Inventory[5].Itemstack=new ItemStack(new Sample { Code=cold.Code,Celsius=230 });
                        Require(fire.StationTemperature(0)==95 && fire.StationTemperature(1)==null,"Coldest ingredient per station");
                        dialog.MarkDirty(false);
                        dialog.OnRenderGUI(.016f);
                        int before=uploads;
                        cold.Celsius=104;
                        dialog.MarkDirty(false);
                        dialog.OnRenderGUI(.016f);
                        Require(uploads==before+1,"Only the changed thermometer should upload");
                        fire.Inventory[4].Itemstack=fire.Inventory[5].Itemstack=null;
                    }
                }
                fire.Inventory[3].Itemstack=new ItemStack(new Sample { Code=new AssetLocation("game:output"),Celsius=351 });
                Require(fire.StationTemperature(0)==351,"Finished output temperature");
                fire.Inventory[3].Itemstack=null;
                dialog.Recompose();
                dialog.OnRenderGUI(.016f);
                Require(grid.Notification!=null,"Recomposition lost slot notifications");
            }
            switch (n%4)
            {
                case 0: fire.ToggleDialog(player); break;
                case 1: fire.OnReceivedServerPacket(1001,[]); break;
                case 2: dialog.TryClose(); break;
                case 3:
                    var title=dialog.SingleComposer.GetTitleBar("titlebar");
                    title.OnMouseUpOnElement(api,new MouseEvent((int)(title.Bounds.absX+title.Bounds.OuterWidth-21),
                        (int)title.Bounds.absY+14,0,0,EnumMouseButton.Left,0));
                    Require(dialog.IsOpened() && queue.Count>0,"Title bar closed during input");
                    Drain();
                    break;
            }
            Require(!dialog.IsOpened(),"Window still open after close");
            dialog.TryClose();
            Require(subscribers.GetValue(fire.Inventory)==null,"Inventory still retains the closed grid");
            if (n%2==0) continue; // reopen before the previous cleanup runs
            Drain();
            Require(live.Count==0 && composers.Composers.Count==0 && loaded.Count==0,"Closed dialog retained resources");
        }
        Require(opens==cycles && closes==cycles,"Unbalanced inventory packets");
        var aim=new BlockSelection { Position=fire.Pos,HitPosition=new Vec3d(.5,.5,.5),Face=BlockFacing.UP };
        game.BlockSelection=aim;
        Require(block.OnBlockInteractStart(world,player,aim) && loaded.Count==0,"Wait for missing inventory");
        elapsed+=4000;
        atPos=fire;
        fire.OnClientReady(api);
        Drain();
        Require(loaded.Count==0,"Delayed repair stole focus");
        atPos=null;
        Require(block.OnBlockInteractStart(world,player,aim),"Request missing inventory");
        fire.OnClientReady(api);
        atPos=fire;
        Drain();
        Require(loaded.Single() is CookingDialog && opens==cycles+1,"Single click opens recovered hearth after sync");
        Require(block.OnBlockInteractStart(world,player,aim),"Close repaired hearth");
        Drain();
        Require(loaded.Count==0 && live.Count==0 && closes==opens,"Unbalanced repair dialog");
        var plan=new PlanDialog(api,fire.Pos,"auto");
        Require(plan.OpenOnce(api),"Plan dialog did not open");
        plan.CloseAfterClick();
        plan.CloseAfterClick();
        Require(queue.Count==1 && loaded.Contains(plan),"Plan closed inside the mouse callback");
        Drain();
        Require(live.Count==0 && composers.Composers.Count==0 && loaded.Count==0,"Plan retained resources");
        Console.WriteLine($"Native dialogs: {cycles} rapid close/reopen cycles at 1.125x, {nextId} mock texture IDs released, no retained grids.");
    }
}
