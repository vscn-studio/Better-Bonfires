using BetterBonfires.Core;
using System.Reflection;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace BetterBonfires;

// A packet or an input event can close a dialog while the GUI manager
// is still walking its composers. Retire them after that event returns.
internal static class BonfireDialogs
{
    // 1.22 caches even disposed composers, then revisits them on GUI
    // scale changes. The manager has no public getter on the client API.
    static readonly FieldInfo? Manager=typeof(GuiComposer).GetField("composerManager",
        BindingFlags.Instance|BindingFlags.NonPublic);

    static void Release(GuiDialog dialog)
    {
        foreach (var composer in dialog.Composers.Values)
        {
            // A new session may already have reused this name.
            if (Manager?.GetValue(composer) is IGuiComposerManager manager &&
                manager.Composers.TryGetValue(composer.DialogName,out var cached) && cached==composer)
                manager.Composers.Remove(composer.DialogName);
        }
        dialog.Composers.ClearComposers();
    }

    internal static bool OpenOnce(this GuiDialog dialog,ICoreClientAPI api)
    {
        dialog.OnClosed+=()=>api.Event.EnqueueMainThreadTask(
            ()=>Release(dialog),"betterbonfires-dispose");
        try
        {
            if (dialog.TryOpen() && dialog.IsOpened()) return true;
        }
        catch (Exception e)
        {
            api.Logger.Error("[betterbonfires] Could not open {0}: {1}",dialog.DebugName,e);
            if (dialog.IsOpened()) dialog.TryClose();
        }
        Release(dialog);
        return false;
    }
}

// Same grid and item rendering as the game's tool modes. This picker belongs
// to the tinder, so it doesn't bind F or change the active hotbar item's mode.
internal sealed class PlanDialog : GuiDialogGeneric
{
    const int Columns=5;
    readonly BlockPos pos;
    readonly string selected;
    bool closing;
    public override bool PrefersUngrabbedMouse => false;
    static string L(string key,params object[] args) => Lang.Get("betterbonfires:"+key,args);

    public PlanDialog(ICoreClientAPI client,BlockPos position,string selected) : base(L("choose"),client)
    {
        pos=position;
        this.selected=selected;
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        var modes=BonfirePlan.Choices.Select(id=>Mode(capi,id)).ToList();
        int rows=(modes.Count+Columns-1)/Columns;
        var grid=ElementStdBounds.SlotGrid(EnumDialogArea.None,0,0,Columns,rows);
        var caption=ElementBounds.Fixed(0,grid.fixedHeight+5,grid.fixedWidth,24);
        var font=CairoFont.WhiteDetailText().WithFontSize(14).WithOrientation(EnumTextOrientation.Center);
        SingleComposer=capi.Gui.CreateCompo("betterbonfires-plan",ElementStdBounds.AutosizedMainDialog);
        var gui=SingleComposer.AddShadedDialogBG(ElementStdBounds.DialogBackground().WithFixedPadding(GuiStyle.ElementToDialogPadding/2),false)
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
        gui.Compose(false);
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
        if(closing || !IsOpened() || (uint)index>=BonfirePlan.Choices.Length ||
            !IsInRangeOfBlock(pos) || capi.World.BlockAccessor.GetBlock(pos) is not BonfireStarter) return;
        capi.Network.GetChannel("betterbonfires").SendPacket(new PlanChoice
            { X=pos.X,Y=pos.Y,Z=pos.Z,Design=BonfirePlan.Choices[index] });
        CloseAfterClick();
    }

    // GuiManager requests focus after a handled mouse-down, even if
    // its callback just unregistered the dialog.
    internal void CloseAfterClick()
    {
        if (closing) return;
        closing=true;
        capi.Event.EnqueueMainThreadTask(()=>TryClose(),"closebonfireplan");
    }

    public override void OnFinalizeFrame(float dt)
    {
        base.OnFinalizeFrame(dt);
        if (!IsInRangeOfBlock(pos) || capi.World.BlockAccessor.GetBlock(pos) is not BonfireStarter)
            CloseAfterClick();
    }
}

internal sealed class CookingDialog : GuiDialogBlockEntity
{
    readonly BonfireEntity fire;
    readonly PotSelection selection=new();
    HearthGrid? grid;
    EnumPosFlag screenPos;
    const string DialogGroup="smallblockgui";
    int selectedSeat, potSeat;
    bool closing, occupied;
    volatile bool recipesDirty=true;
    volatile bool statusDirty=true;
    int previousHover=int.MinValue;
    string recipe="";
    int previousSeat=-1;
    int previousHeat=int.MinValue;
    protected override double FloatyDialogPosition => .6;
    protected override double FloatyDialogAlign => .8;
    public override double DrawOrder => .2;

    static string L(string key) => Lang.Get("betterbonfires:"+key);

    public CookingDialog(ICoreClientAPI client,BonfireEntity entity,int seat)
        : base(L($"block-bonfire-{entity.Layout.Id}-cold"),entity.Inventory,entity.Pos.Copy(),client)
    {
        fire=entity;
        selectedSeat=potSeat=Math.Clamp(seat,0,entity.Layout.Capacity-1);
    }

    internal object? CurrentPot(CookUiCompat station)
    {
        if (closing || !IsOpened() || grid==null) return null;
        return selection.Read(station,fire.PotContents(potSeat),capi.World.ElapsedMilliseconds);
    }

    public override void OnGuiOpened()
    {
        base.OnGuiOpened();
        screenPos=GetFreePos(DialogGroup);
        OccupyPos(DialogGroup,screenPos);
        occupied=true;
        var layout=fire.Layout;
        const int width=HearthGrid.Width;
        int captionY=HearthGrid.FirstRow+layout.Capacity*HearthGrid.RowHeight;
        int bottom=captionY+38;
        var bounds=ElementStdBounds.AutosizedMainDialog
            .WithAlignment(IsRight(screenPos)?EnumDialogArea.RightMiddle:EnumDialogArea.LeftMiddle)
            .WithFixedAlignmentOffset(IsRight(screenPos)?-GuiStyle.DialogToScreenPadding:GuiStyle.DialogToScreenPadding,0);
        if (!capi.Settings.Bool["immersiveMouseMode"])
        {
            bounds.fixedOffsetY+=(bottom+65)*YOffsetMul(screenPos);
            bounds.fixedOffsetX+=(width+10)*XOffsetMul(screenPos);
        }
        var area=ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        area.BothSizing=ElementSizing.FitToChildren;
        area.WithChildren(ElementBounds.Fixed(0,0,width,bottom));
        SingleComposer=capi.Gui.CreateCompo("betterbonfires-cook-"+BlockEntityPosition,bounds);
        var gui=SingleComposer.AddShadedDialogBG(area).AddDialogTitleBar(DialogTitle,CloseAfterClick,key:"titlebar")
            .BeginChildElements(area);
        grid=new HearthGrid(capi,fire,DoSendPacket);
        gui.AddInteractiveElement(grid,"slotgrid");
        GuiElementItemSlotGridBase.UpdateLastSlotGridFlag(gui);
        gui.AddRichtext($"<font size=\"34\"><itemstack type=\"block\">betterbonfires:bonfire-{layout.Id}-cold</itemstack></font>",
                CairoFont.WhiteSmallText(),ElementBounds.Fixed(0,35,56,58))
            .AddDynamicText("",CairoFont.WhiteSmallText().WithFontSize(18),
                ElementBounds.Fixed(58,49,85,29),"heat")
            .AddDynamicText("",CairoFont.WhiteDetailText().WithFontSize(14).WithOrientation(EnumTextOrientation.Center),
                ElementBounds.Fixed(0,captionY,width,38),"hint")
            .EndChildElements().Compose(false);
    }

    void CloseAfterClick()
    {
        if (closing) return;
        closing=true;
        capi.Event.EnqueueMainThreadTask(()=>TryClose(),"closebonfirewindow");
    }

    internal static void DrawFlame(Context ctx,IconUtil icons,float remaining,double top=0)
    {
        ctx.Save();
        ctx.Translate(GuiElement.scaled(5),GuiElement.scaled(53+top));
        ctx.Scale(GuiElement.scaled(.25),GuiElement.scaled(.25));
        icons.DrawFlame(ctx);
        double dy=210-210*remaining;
        ctx.Rectangle(0,dy,200,210-dy);
        ctx.Clip();
        using var gradient=new LinearGradient(0,GuiElement.scaled(250),0,0);
        gradient.AddColorStop(0,new Color(1,1,0,1));
        gradient.AddColorStop(1,new Color(1,0,0,1));
        ctx.SetSource(gradient);
        icons.DrawFlame(ctx,0,false,false);
        ctx.Restore();
    }

    internal static void DrawArrow(Context ctx,IconUtil icons,float fraction,double top=0)
    {
        ctx.Save();
        ctx.Translate(GuiElement.scaled(63),GuiElement.scaled(top+2));
        ctx.Scale(GuiElement.scaled(.6),GuiElement.scaled(.6));
        icons.DrawArrowRight(ctx,2);
        ctx.Rectangle(5,0,125*(double)fraction,100);
        ctx.Clip();
        using var gradient=new LinearGradient(0,0,200,0);
        gradient.AddColorStop(0,new Color(0,.4,0,1));
        gradient.AddColorStop(1,new Color(.2,.6,.2,1));
        ctx.SetSource(gradient);
        icons.DrawArrowRight(ctx,0,false,false);
        ctx.Restore();
    }

    internal void MarkDirty(bool inventoryChanged)
    {
        if (inventoryChanged) recipesDirty=true;
        statusDirty=true;
    }

    // Only touch Cairo and UI textures during a client render. World sync
    // and inventory callbacks simply invalidate the selected recipe.
    public override void OnRenderGUI(float deltaTime)
    {
        if (!IsOpened() || grid==null || closing) return;
        if (statusDirty || previousHover!=grid.hoverSlotId)
        {
            statusDirty=false;
            previousHover=grid.hoverSlotId;
            RefreshCaption(previousHover);
        }
        base.OnRenderGUI(deltaTime);
    }

    void RefreshCaption(int hover)
    {
        grid!.RefreshTemperatures();
        int heat=(int)Math.Round(fire.furnaceTemperature);
        if (previousHeat!=heat)
        {
            SingleComposer.GetDynamicText("heat").SetNewText($"{heat} °C");
            previousHeat=heat;
        }
        if (hover>=2 && hover<BonfireEntity.StoneIndex)
        {
            selectedSeat=(hover-2)/6;
            if (fire.Layout.CanHang(selectedSeat)) potSeat=selectedSeat;
        }
        int input=2+6*selectedSeat;
        if (recipesDirty || selectedSeat!=previousSeat)
        {
            recipesDirty=false;
            previousSeat=selectedSeat;
            recipe=fire.RecipeHint(selectedSeat);
        }
        var hint=SingleComposer.GetDynamicText("hint");
        string line=Hint(hover,input);
        if (line!=hint.GetText())
        {
            hint.Font.WithFontSize(14);
            hint.SetNewText(line);
            if (hint.GetMultilineTextHeight()>hint.Bounds.InnerHeight)
            {
                hint.Font.WithFontSize(12);
                hint.RecomposeText();
            }
        }
    }

    string Hint(int hover,int input)
    {
        switch (hover)
        {
            case 0: return L("fuel-label")+" · "+L("phase-"+fire.Phase);
            case 1: return $"{L("rack-label")} {Inventory[1].StackSize}/{fire.Layout.Rack}";
            case BonfireEntity.StoneIndex:
                int duration=(int)Math.Round((fire.FuelDurationFactor-1)*100);
                int rate=(int)Math.Round((fire.Layout.HeatingFactor(fire.StoneCount)-1)*100);
                int crucible=(int)Math.Round((fire.Layout.HeatingFactor(fire.StoneCount,true)-1)*100);
                string text=Lang.Get("betterbonfires:edging",fire.StoneCount,fire.Layout.Stones,duration,rate,crucible);
                if (fire.Layout.WarmthPercent>0) text+=" · "+Lang.Get("betterbonfires:warmth",fire.Layout.WarmthPercent);
                return text;
            case BonfireEntity.AshIndex: return L("ash-label");
        }
        if (Inventory[input].Empty)
        {
            if (hover==input+1) return L("result-label");
            if (hover>=input+2) return L(fire.Layout.CanHang(selectedSeat)?"needs-vessel":"needs-crucible");
            if (hover==input)
            {
                if (fire.Layout.Kinds[selectedSeat]=="skewer") return L("spit-label");
                if (!fire.Layout.CanHang(selectedSeat)) return L("roast-or-smelt");
                return L(fire.HasRack?"input-label":"needs-rack");
            }
            return "";
        }
        if (recipe==L("add-ingredients") && hover<0) return "";
        return recipe;
    }

    public override void OnGuiClosed()
    {
        closing=true;
        grid?.OnGuiClosed(capi);
        grid?.Detach();
        grid=null;
        if (occupied) FreePos(DialogGroup,screenPos);
        occupied=false;
        base.OnGuiClosed();
    }
}
