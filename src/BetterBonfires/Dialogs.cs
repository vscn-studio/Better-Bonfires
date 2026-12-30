using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

// Same grid and item rendering as the game's tool modes. This picker belongs
// to the tinder, so it doesn't bind F or change the active hotbar item's mode.
internal sealed class PlanDialog : GuiDialogGeneric
{
    const int Columns=5;
    readonly BlockPos pos;
    public override bool PrefersUngrabbedMouse => false;
    static string L(string key,params object[] args) => Lang.Get("betterbonfires:"+key,args);

    public PlanDialog(ICoreClientAPI client,BlockPos position,string selected) : base(L("choose"),client)
    {
        pos=position;
        var modes=BonfirePlan.Choices.Select(id=>Mode(client,id)).ToList();
        int rows=(modes.Count+Columns-1)/Columns;
        var grid=ElementStdBounds.SlotGrid(EnumDialogArea.None,0,0,Columns,rows);
        var caption=ElementBounds.Fixed(0,grid.fixedHeight+5,grid.fixedWidth,24);
        var font=CairoFont.WhiteDetailText().WithFontSize(14).WithOrientation(EnumTextOrientation.Center);
        var gui=capi.Gui.CreateCompo("betterbonfires-plan",ElementStdBounds.AutosizedMainDialog)
            .AddShadedDialogBG(ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding/2),false)
            .BeginChildElements()
            .AddSkillItemGrid(modes,Columns,rows,Choose,grid,"modes")
            .AddDynamicText("",font,caption,"name")
            .EndChildElements();
        var icons=gui.GetSkillItemGrid("modes");
        icons.selectedIndex=Array.IndexOf(BonfirePlan.Choices,selected);
        int last=-1;
        icons.OnSlotOver=i=>
        {
            if(i==last || (uint)i>=modes.Count) return;
            last=i;
            var mode=modes[i];
            string line=$"{mode.Name}  ·  {mode.Description}";
            // A font pack may make a translated caption wider than the five slots.
            if(font.GetTextExtents(line).XAdvance>GuiElement.scaled(caption.fixedWidth-4)) line=mode.Name;
            gui.GetDynamicText("name").SetNewText(line);
        };
        SingleComposer=gui.Compose();
    }

    internal static SkillItem Mode(ICoreClientAPI client,string id)
    {
        var (code,name,detail)=id switch
        {
            "auto"=>("game:firepit-construct1",L("plan-auto"),L("auto-cost")),
            "vanilla"=>("game:firepit-cold",L("plan-vanilla"),L("vanilla-cost")),
            "ring"=>("betterbonfires:stonefirepit-cold",L("ring-name"),L("ring-cost")),
            _=>($"betterbonfires:bonfire-{id}-cold",L($"block-bonfire-{id}-cold"),
                L("cost",1+2*Design.All[id].RadiusX,1+2*Design.All[id].RadiusZ,Design.All[id].BuildCost))
        };
        var block=client.World.GetBlock(new AssetLocation(code)) ?? client.World.GetBlock(0);
        var slot=new DummySlot(new ItemStack(block));
        return new SkillItem
        {
            Code=block.Code,Name=name,Description=detail,
            RenderHandler=(_,_,x,y)=>
            {
                double centre=GuiElement.scaled((GuiElementPassiveItemSlot.unscaledSlotSize-2)/2);
                float size=(float)GuiElement.scaled(GuiElementPassiveItemSlot.unscaledItemSize);
                client.Render.RenderItemstackToGui(slot,x+centre,y+centre,100,size,-1);
            }
        };
    }

    void Choose(int index)
    {
        if(!IsOpened() || (uint)index>=BonfirePlan.Choices.Length ||
            !IsInRangeOfBlock(pos) || capi.World.BlockAccessor.GetBlock(pos) is not BonfireStarter) return;
        capi.Network.GetChannel("betterbonfires").SendPacket(new PlanChoice
            { X=pos.X,Y=pos.Y,Z=pos.Z,Design=BonfirePlan.Choices[index] });
        TryClose();
    }

    public override void OnFinalizeFrame(float dt)
    {
        base.OnFinalizeFrame(dt);
        if (!IsInRangeOfBlock(pos) || capi.World.BlockAccessor.GetBlock(pos) is not BonfireStarter)
            capi.Event.EnqueueMainThreadTask(()=>TryClose(),"closebonfireplan");
    }
}

internal sealed class CookingDialog : GuiDialogBlockEntity
{
    readonly BonfireEntity fire;
    readonly List<string> grids=[];
    EnumPosFlag screenPos;
    const string DialogGroup="smallblockgui";
    int lastStones=-1;
    protected override double FloatyDialogPosition => .6;
    protected override double FloatyDialogAlign => .8;
    public override double DrawOrder => .2;

    static string L(string key) => Lang.Get("betterbonfires:"+key);
    static CairoFont Caption() => CairoFont.WhiteDetailText().WithFontSize(14)
        .WithOrientation(EnumTextOrientation.Center);
    static double[] FireColour(string phase) => phase switch
    {
        "lit" => [1,.73,.39,1],
        "embers" => [1,.61,.45,1],
        _ => [.74,.84,.89,1]
    };

    public CookingDialog(ICoreClientAPI client,BonfireEntity entity)
        : base(L($"block-bonfire-{entity.Layout.Id}-cold"),entity.Inventory,entity.Pos.Copy(),client)
    {
        fire=entity;
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        var layout=fire.Layout;
        bool pots=layout.Rack>0;
        int width=(pots ? 368 : 274)+(fire.HasAshSlot?70:0), bottom=158+layout.Capacity*57;
        int outputX=width-51;
        // Participate in the same positions as the vanilla firepit so the
        // first window opens on the right and another can use the next space.
        screenPos=GetFreePos(DialogGroup);
        OccupyPos(DialogGroup,screenPos);
        var bounds=ElementStdBounds.AutosizedMainDialog
            .WithAlignment(IsRight(screenPos)?EnumDialogArea.RightMiddle:EnumDialogArea.LeftMiddle)
            .WithFixedAlignmentOffset(IsRight(screenPos)?-GuiStyle.DialogToScreenPadding:GuiStyle.DialogToScreenPadding,0);
        if(!capi.Settings.Bool["immersiveMouseMode"])
        {
            bounds.fixedOffsetY+=(bottom+65)*YOffsetMul(screenPos);
            bounds.fixedOffsetX+=(width+10)*XOffsetMul(screenPos);
        }
        var area=ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        area.BothSizing=ElementSizing.FitToChildren;
        area.WithChildren(ElementBounds.Fixed(0,0,width,bottom));
        var gui=capi.Gui.CreateCompo("betterbonfires-cook-"+BlockEntityPosition,bounds)
            .AddShadedDialogBG(area).AddDialogTitleBar(DialogTitle,CloseIconPressed).BeginChildElements(area);
        void Label(string key,int x,int y,int w) =>
            gui.AddStaticText(L(key),Caption(),ElementBounds.Fixed(x,y,w,23));
        void Grid(string key,int x,int y,params int[] slots)
        {
            grids.Add(key);
            gui.AddItemSlotGrid(Inventory,DoSendPacket,slots.Length,slots,
                ElementStdBounds.SlotGrid(EnumDialogArea.None,x,y,slots.Length,1),key);
        }

        gui.AddRichtext($"<font size=\"34\"><itemstack type=\"block\">betterbonfires:bonfire-{layout.Id}-cold</itemstack></font>",
                CairoFont.WhiteSmallText(),ElementBounds.Fixed(0,42,56,58))
            .AddDynamicText("",CairoFont.WhiteSmallText().WithFontSize(18),ElementBounds.Fixed(58,39,89,29),"heat")
            .AddDynamicText("",CairoFont.WhiteDetailText().WithFontSize(14),ElementBounds.Fixed(59,68,87,25),"phase");

        int fuelX=pots ? 153 : 148;
        Label("fuel-label",fuelX-5,28,60);
        Grid("fuel",fuelX,51,0);
        if(pots)
        {
            gui.AddDynamicText("",Caption(),ElementBounds.Fixed(215,28,87,23),"rackCount");
            Grid("rack",234,51,1);
        }
        int stoneX=fire.HasAshSlot ? outputX-70 : outputX;
        Label("stone-label",stoneX-8,28,64);
        Grid("stone",stoneX,51,BonfireEntity.StoneIndex);
        if (fire.HasAshSlot)
        {
            Label("ash-label",outputX-8,28,64);
            Grid("ash",outputX,51,BonfireEntity.AshIndex);
        }
        gui.AddDynamicText("",Caption().WithFontSize(13).WithColor([.85,.81,.66,1]),
            ElementBounds.Fixed(0,bottom-23,width,23),"bonus");

        Label(pots?"input-label":"roast-label",0,110,62);
        if(pots) Label("ingredients-label",58,110,204);
        Label("result-label",outputX-8,110,62);
        for(int i=0;i<layout.Capacity;i++)
        {
            int slot=2+6*i, y=134+i*57;
            Grid("input"+i,0,y,slot);
            if(layout.CanHang(i)) Grid("ingredients"+i,58,y,slot+2,slot+3,slot+4,slot+5);
            else if(layout.Kinds[i]=="skewer") Label("spit-label",58,y+14,204);
            int x=pots?263:54;
            gui.AddDynamicText("",Caption(),ElementBounds.Fixed(x,y+14,outputX-x-1,25),"progress"+i);
            Grid("result"+i,outputX,y,slot+1);
        }
        SingleComposer=gui.EndChildElements().Compose();
        RefreshStatus();
    }

    internal void RefreshStatus()
    {
        if(SingleComposer==null) return;
        var phase=SingleComposer.GetDynamicText("phase");
        phase.Font.WithColor(FireColour(fire.Phase));
        phase.SetNewText(L("phase-"+fire.Phase));
        var heat=SingleComposer.GetDynamicText("heat");
        heat.Font.WithColor(FireColour(fire.Phase));
        heat.SetNewText($"{(int)fire.furnaceTemperature} °C");
        var layout=fire.Layout;
        if (lastStones!=fire.StoneCount)
        {
            lastStones=fire.StoneCount;
            int duration=(int)Math.Round((fire.FuelDurationFactor-1)*100);
            string text=Lang.Get("betterbonfires:edging",lastStones,layout.Stones,duration);
            if (layout.WarmthPercent>0) text+=" · "+Lang.Get("betterbonfires:warmth",layout.WarmthPercent);
            SingleComposer.GetDynamicText("bonus").SetNewText(text);
        }
        if(layout.Rack>0)
            SingleComposer.GetDynamicText("rackCount").SetNewText($"{L("rack-label")} {Inventory[1].StackSize}/{layout.Rack}");
        for(int i=0;i<layout.Capacity;i++)
        {
            var label=SingleComposer.GetDynamicText("progress"+i);
            bool complete=Inventory[2+i*6].Empty && !Inventory[3+i*6].Empty;
            label.Font.WithColor(complete ? [.73,.91,.72,1] : [1,.81,.52,1]);
            label.SetNewText(fire.Progress(i));
        }
    }

    public override void OnGuiClosed()
    {
        foreach(string key in grids) SingleComposer?.GetSlotGrid(key)?.OnGuiClosed(capi);
        grids.Clear();
        FreePos(DialogGroup,screenPos);
        base.OnGuiClosed();
    }
}
