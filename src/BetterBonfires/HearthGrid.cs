using BetterBonfires.Core;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BetterBonfires;

// Keep one native grid (one set of slot textures and one notification
// handler) so drag, distribution, shift-click and dirty-slot updates all
// operate on the same inventory. Only the positions differ from a chest.
internal sealed class HearthGrid : GuiElementItemSlotGrid
{
    internal const int Width=400, FirstRow=106, RowHeight=58, Header=38;
    internal readonly record struct Cell(int Id,int X,int Y,SlotIcon Icon);

    internal static Cell[] Arrange(Design design,bool ash)
    {
        int stone=ash ? 299 : 352;
        int spacing=ash ? 53 : 66;
        int fuel=design.Rack>0 ? stone-2*spacing : stone-98;
        List<Cell> cells=[new(0,fuel,Header,SlotIcon.Fuel)];
        if (design.Rack>0) cells.Add(new(1,stone-spacing,Header,SlotIcon.Sticks));
        cells.Add(new(BonfireEntity.StoneIndex,stone,Header,SlotIcon.Stone));
        if (ash) cells.Add(new(BonfireEntity.AshIndex,352,Header,SlotIcon.Ash));

        for (int i=0;i<design.Capacity;i++)
        {
            int slot=2+6*i, y=FirstRow+RowHeight*i;
            bool spit=design.Kinds[i]=="skewer";
            cells.Add(new(slot,0,y,spit ? SlotIcon.Spit : design.CanHang(i) ? SlotIcon.Pot : SlotIcon.Meat));
            if (!spit)
                for (int j=0;j<4;j++) cells.Add(new(slot+2+j,58+51*j,y,SlotIcon.Ingredient));
            cells.Add(new(slot+1,352,y,SlotIcon.Result));
        }
        return cells.ToArray();
    }

    readonly BonfireEntity fire;
    readonly Cell[] cells;
    readonly Dictionary<SlotIcon,LoadedTexture> glyphs=[];
    readonly LoadedTexture[] gauges;
    readonly int?[] temperatures;
    readonly (int Fill,int? Celsius)[] lastGauge;
    internal Action<int>? Notification;

    internal HearthGrid(ICoreClientAPI api,BonfireEntity fire,Action<object> send)
        : this(api,fire,send,Arrange(fire.Layout,fire.HasAshSlot)) {}

    HearthGrid(ICoreClientAPI api,BonfireEntity fire,Action<object> send,Cell[] cells)
        : base(api,fire.Inventory,send,6,cells.Select(c=>c.Id).ToArray(),
            ElementBounds.Fixed(0,0,Width,FirstRow+fire.Layout.Capacity*RowHeight))
    {
        this.fire=fire;
        this.cells=cells;
        gauges=new LoadedTexture[fire.Layout.Capacity+1];
        temperatures=new int?[gauges.Length];
        lastGauge=new (int,int?)[gauges.Length];
    }

    public override void ComposeElements(Context ctx,ImageSurface surface)
    {
        base.ComposeElements(ctx,surface);
        for (int i=0;i<cells.Length;i++)
        {
            var cell=cells[i];
            Move(SlotBounds[i],cell.X,cell.Y);
            Move(scissorBounds[i],cell.X+1.75,cell.Y+1.5);
        }
        static void Move(ElementBounds bounds,double x,double y)
        {
            bounds.fixedX=x;
            bounds.fixedY=y;
            bounds.CalcWorldBounds();
        }

        ctx.Save();
        ctx.Translate(Bounds.drawX,Bounds.drawY);
        ctx.Scale(scaled(1),scaled(1));
        ctx.SetSourceRGBA(0,0,0,.5);
        ctx.Rectangle(0,95,Width,1);
        ctx.Fill();
        ctx.SetSourceRGBA(1,.88,.68,.18);
        ctx.Rectangle(0,96,Width,1);
        ctx.Fill();
        foreach (var cell in cells)
            if (cell.Icon==SlotIcon.Spit) SlotArt.DrawSpit(ctx,cell.Y+24);
        ctx.Restore();
    }

    public override void RenderInteractiveElements(float dt)
    {
        base.RenderInteractiveElements(dt);
        bool draggingCrucible=api.World.Player.InventoryManager.MouseItemSlot?.Itemstack?.Block
            is BlockSmeltingContainer or BlockSmeltedContainer;
        for (int i=0;i<cells.Length;i++)
        {
            var cell=cells[i];
            if (!fire.Inventory[cell.Id].Empty) continue;
            var icon=cell.Icon;
            if (draggingCrucible && icon is SlotIcon.Pot or SlotIcon.Meat)
                icon=SlotIcon.Crucible;
            else if (icon==SlotIcon.Result && fire.Inventory[cell.Id-1].Itemstack?.Block is BlockSmeltingContainer)
                icon=SlotIcon.Crucible;
            else if (icon==SlotIcon.Ingredient)
            {
                var vessel=fire.Inventory[2+6*((cell.Id-2)/6)].Itemstack;
                icon=!BonfireEntity.HasGrid(vessel) ? SlotIcon.Inactive :
                    BonfireEntity.IsCrucible(vessel) ? SlotIcon.Ore : SlotIcon.Ingredient;
            }
            if (!glyphs.TryGetValue(icon,out var texture))
            {
                int size=(int)Math.Ceiling(scaled(48));
                using var surface=new ImageSurface(Format.Argb32,size,size);
                using var ctx=genContext(surface);
                SlotArt.Draw(ctx,icon,size,SlotArt.Get(api,icon));
                texture=new LoadedTexture(api);
                generateTexture(surface,ref texture);
                glyphs.Add(icon,texture);
            }
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId,
                Math.Round(SlotBounds[i].renderX),Math.Round(SlotBounds[i].renderY),texture.Width,texture.Height);
        }
        Gauge(0,fire.FuelFraction,cells[0].X-51,Header-3);
        for (int i=1;i<gauges.Length;i++)
            Gauge(i,fire.CookingFraction(i-1),265,FirstRow+(i-1)*RowHeight);
    }

    internal void RefreshTemperatures()
    {
        for (int i=1;i<temperatures.Length;i++)
            temperatures[i]=fire.StationTemperature(i-1);
    }

    internal static void DrawTemperature(Context ctx,int celsius)
    {
        // The vanilla arrow shaft spans x=5..56, y=15..32 at 1x.
        ctx.Save();
        ctx.Scale(scaled(1),scaled(1));
        ctx.SelectFontFace(GuiStyle.StandardFontName,FontSlant.Normal,FontWeight.Bold);
        ctx.SetFontSize(12.5);
        // Some CJK fonts reserve a full character for the degree sign.
        // Place the C after its visible edge, ignoring the trailing advance.
        string text=$"{celsius}°";
        var bounds=ctx.TextExtents(text);
        var unit=ctx.TextExtents("C");
        double width=bounds.Width+1+unit.Width;
        double fit=Math.Min(1,Math.Min(46/width,12/Math.Max(1,bounds.Height)));
        ctx.Translate(30.5,23.5);
        ctx.Scale(fit,fit);
        double baseline=-bounds.YBearing-bounds.Height/2;
        ctx.MoveTo(-bounds.XBearing-width/2,baseline);
        ctx.TextPath(text);
        ctx.MoveTo(width/2-unit.Width-unit.XBearing,baseline);
        ctx.TextPath("C");
        ctx.LineJoin=LineJoin.Round;
        ctx.LineWidth=2;
        ctx.SetSourceRGBA(.08,.05,.025,.94);
        ctx.StrokePreserve();
        ctx.SetSourceRGB(1,.97,.88);
        ctx.Fill();
        ctx.Restore();
    }

    // Only upload a gauge when a visible pixel of fill or a degree changes.
    // Never rebuild inventory widgets when a pot is added or removed.
    void Gauge(int index,float fraction,int x,int y)
    {
        bool flame=index==0;
        int fill=(int)Math.Round(scaled(flame?52.5:75)*fraction);
        int width=(int)Math.Ceiling(scaled(flame?48:80));
        int height=(int)Math.Ceiling(scaled(flame?55:48));
        var state=(fill,temperatures[index]);
        if (gauges[index]==null || lastGauge[index]!=state)
        {
            using var surface=new ImageSurface(Format.Argb32,width,height);
            using var ctx=genContext(surface);
            if (flame)
            {
                ctx.Translate(scaled(-1),scaled(-52));
                CookingDialog.DrawFlame(ctx,api.Gui.Icons,fraction);
            }
            else
            {
                ctx.Save();
                ctx.Translate(scaled(-63),0);
                CookingDialog.DrawArrow(ctx,api.Gui.Icons,fraction);
                ctx.Restore();
                if (temperatures[index] is int temp) DrawTemperature(ctx,temp);
            }
            gauges[index]??=new LoadedTexture(api);
            generateTexture(surface,ref gauges[index]);
            lastGauge[index]=state;
        }
        api.Render.Render2DTexturePremultipliedAlpha(gauges[index].TextureId,
            Bounds.renderX+scaled(x),Bounds.renderY+scaled(y),width,height);
    }

    internal void Detach()
    {
        if (Notification==null) return;
        inventory.SlotNotified-=Notification;
        Notification=null;
    }

    public override void Dispose()
    {
        // The base grid also calls Dispose during a GUI scale change.
        // Detach the inventory event only at the end of the session.
        foreach (var texture in glyphs.Values) texture.Dispose();
        glyphs.Clear();
        foreach (var texture in gauges) texture?.Dispose();
        Array.Clear(gauges);
        base.Dispose();
    }
}
