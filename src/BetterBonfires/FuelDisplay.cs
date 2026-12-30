using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Util;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    // Small piles change piece by piece. Large reserves have a few stable
    // bands, so a stack of quick fuel no longer rebuilds the chunk per item.
    internal static int VisualCount(int n) => n<=12 ? n : n<=32 ? n/4*4 : Math.Min(64,n/8*8);

    internal static bool HasSculptedBed(ItemStack stack) => stack.Collectible.Code is {Domain:"game"} code &&
        code.Path is "stick" or "firewood" or "charcoal" or "peatbrick" or "ore-lignite" or
            "ore-bituminouscoal" or "ore-anthracite" or "coke" or "coal-contaminated" or "powder-charcoal";

    sealed record Source(CollectibleObject? Material,Fuel Profile,int Stage,FuelPiece Piece);
    Source? burningModel,reserveModel;

    internal static Shape SinglePortion(Shape shape,Fuel fuel,int stage,int pattern)
    {
        var group=shape.Elements.Single(e=>e.Name=="Fuel1").Clone();
        var parts=group.Children!;
        int count=fuel==Fuel.Twigs?4:fuel.Shape=="roast"?5:1;
        var portion=parts.Take(count).ToArray();
        if (count==1)
        {
            // Lay a log or brick flat before stacking it. Keep the texture,
            // end grain and dimensions of the sculpted workshop model.
            var piece=portion[0];
            piece.RotationY=piece.RotationX=piece.RotationZ=0;
        }
        group.Children=DressFuel(portion,fuel,stage,pattern);
        return new Shape { Elements=[group],TextureWidth=shape.TextureWidth,TextureHeight=shape.TextureHeight,
            TextureSizes=shape.TextureSizes,Textures=shape.Textures };
    }

    FuelPiece Model(ItemStack? stack,Fuel profile,int stage,ref Source? cache)
    {
        var material=stack?.Collectible;
        bool sculpted=stack==null || HasSculptedBed(stack);
        if (!sculpted) stage=0; // Native sources are never re-tessellated to change heat.
        if (cache!=null && cache.Material==material && cache.Profile==profile && cache.Stage==stage)
            return cache.Piece;
        var kind=material==null ? PileKind.Original : FuelPile.Kind(material.Code,stack?.Block?.BlockMaterial);
        FuelPiece piece;
        if (sculpted)
        {
            int pattern=(Pos.X*31+Pos.Y*7+Pos.Z*13)&1;
            piece=ObjectCacheUtil.GetOrCreate(capi,$"betterbonfires:fuel/{profile.Id}/{stage}/{pattern}",()=>
            {
                var shape=LoadShape("betterbonfires","block/bonfire/"+profile.Shape);
                capi.Tesselator.TesselateShape("betterbonfires fuel",SinglePortion(shape,profile,stage,pattern),out var mesh,BedTextures());
                if (profile==Fuel.Twigs) mesh.Rotate(0,19*GameMath.DEG2RAD,0);
                return FuelPiece.Prepare(mesh,material?.Code.Path ?? profile.Id,kind,true);
            });
        }
        else
        {
            MeshData? mesh=null;
            try { mesh=getDefaultMesh(stack!); }
            catch (Exception ex)
            {
                Api.Logger.Warning("[betterbonfires] Using the texture of {0}: {1}",material!.Code,ex.Message);
            }
            if (!Usable(mesh))
            {
                var atlas=capi.Tesselator.GetTextureSource(Block);
                TextureAtlasPosition? tile=null;
                if (stack!.Block is { Textures.Count:>0 } block)
                    tile=capi.Tesselator.GetTextureSource(block,returnNullWhenMissing:true)[block.Textures.Keys.First()];
                else if (stack.Item?.Textures?.Values.FirstOrDefault()?.Baked?.BakedName is { } texture)
                    tile=getOrCreateTexPos(texture);
                mesh=FuelPile.Fallback(tile ?? atlas[profile.Texture ?? (profile==Fuel.Peat?"peat":"oakbark")]
                    ?? capi.BlockTextureAtlas.UnknownTexturePosition);
            }
            piece=FuelPiece.Prepare(mesh!,material!.Code.Path,kind,atlas:kind==PileKind.Straw ? BedTextures() : null);
        }
        cache=new Source(material,profile,stage,piece);
        return piece;
    }

    internal static bool Usable(MeshData? mesh,int maxVertices=FuelPiece.VertexBudget)
    {
        if (mesh is not { VerticesCount:>0,IndicesCount:>0 } || mesh.VerticesCount>maxVertices ||
            mesh.xyz==null || mesh.xyz.Length<mesh.VerticesCount*3 ||
            mesh.Uv==null || mesh.Uv.Length<mesh.UvCount || mesh.Flags==null || mesh.Flags.Length<mesh.VerticesCount ||
            mesh.Rgba==null || mesh.Rgba.Length<mesh.RgbaCount) return false;
        foreach (float coord in mesh.xyz.AsSpan(0,mesh.VerticesCount*3))
            if (!float.IsFinite(coord) || Math.Abs(coord)>128) return false;
        var (_,size)=Extents(mesh);
        return Math.Max(size.X,Math.Max(size.Y,size.Z))>.0001f;
    }

    internal static (Vec3f Origin,Vec3f Size) Extents(MeshData mesh)
    {
        var lo=new Vec3f(float.MaxValue,float.MaxValue,float.MaxValue);
        var hi=new Vec3f(float.MinValue,float.MinValue,float.MinValue);
        for (int i=0;i<mesh.VerticesCount*3;i+=3)
        {
            lo.X=Math.Min(lo.X,mesh.xyz[i]); hi.X=Math.Max(hi.X,mesh.xyz[i]);
            lo.Y=Math.Min(lo.Y,mesh.xyz[i+1]); hi.Y=Math.Max(hi.Y,mesh.xyz[i+1]);
            lo.Z=Math.Min(lo.Z,mesh.xyz[i+2]); hi.Z=Math.Max(hi.Z,mesh.xyz[i+2]);
        }
        return (new Vec3f((hi.X+lo.X)/2,lo.Y,(hi.Z+lo.Z)/2),hi.Sub(lo));
    }

    // The large lean-to has twelve individually modelled logs. Fill its
    // supports first, then the sloping sides. Overflow is stacked underneath.
    internal static Shape LeanTo(Shape shape,int count)
    {
        var frame=shape.Elements.Single(e=>e.Name=="LeanTo").Clone();
        frame.Children=frame.Children!.Where(e=>e.Name?.StartsWith("Log")==true || e.Name?.StartsWith("Grain")==true)
            .Take(Math.Min(12,count)).ToArray();
        return new Shape { Elements=[frame],TextureWidth=shape.TextureWidth,TextureHeight=shape.TextureHeight,
            TextureSizes=shape.TextureSizes,Textures=shape.Textures };
    }

    void AddLeanTo(List<MeshData> meshes,Span<float> tops,int logs)
    {
        var frame=ObjectCacheUtil.GetOrCreate(capi,$"betterbonfires:lean/{logs}",()=>
        {
            var shape=LeanTo(LoadShape("betterbonfires","block/bonfire/beacon"),logs);
            capi.Tesselator.TesselateShape("betterbonfires lean-to",shape,out var result,BedTextures());
            return result;
        }).Clone();
        var (basePoint,span)=Extents(frame);
        float y=0;
        foreach (float top in tops[..Layout.Capacity]) y=Math.Max(y,top);
        float scale=Math.Min(1,(Layout.Seats[0][1]-y)/(16*span.Y));
        scale*=Settlement(PileStage,false,false);
        frame.Scale(basePoint,1,scale,1).Translate(0,y/16-basePoint.Y,0);
        tops[..Layout.Capacity].Fill(y+16*scale*span.Y);
        ShadePile(frame,Layout.Cells[0],PileStage,Pos.X+Pos.Z,false,false);
        meshes.Add(frame);
    }

    // The inventory still spends one portion at a time. For a homogeneous
    // load the charge and stock form ONE pile shared between all cells.
    void AddFuel(List<MeshData> meshes,Span<float> tops,int count)
    {
        int stage=PileStage;
        var charge=fire.Lit ? DisplayFuel(fire.Active) : null;
        var stock=FuelCount>0 ? Reserve.Itemstack : null;
        int seed=Pos.X*31+Pos.Y*7+Pos.Z*13;
        // Char and ash use only verified block atlas entries. Never fall
        // back to an item atlas or an empty plant shape as fuel runs out.
        if (stage==5 && (charge?.Collectible.Code ?? stock?.Collectible.Code)?.Path is not ("wax" or "beeswax"))
        {
            burningModel=reserveModel=null;
            for (int i=0;i<Layout.Capacity;i++)
            {
                AddCinders(meshes,i,stage,seed);
                tops[i]=Layout.Id=="beacon"?.38f:Layout.Capacity>1?.54f:.68f;
            }
            return;
        }
        bool combined=fire.Lit && charge!=null && charge.Collectible==stock?.Collectible;
        if (combined) count++;
        var active=fire.Lit && !combined ? Model(charge,fire.Active!,stage,ref burningModel) : null;
        var reserve=count>0 && FuelOf(stock) is { } profile ? Model(stock,profile,stage,ref reserveModel) : null;
        if (combined) burningModel=reserveModel;
        if (count==0) reserveModel=null;
        // Keep the last loose bundle on the same scatter pattern when it
        // moves out of the reserve. Do not turn it into a larger new piece.
        if (count==0 && active?.Straw!=null)
        {
            reserve=active;
            active=null;
            count=1;
        }
        int logs=Layout.Id=="beacon" && stock?.Collectible.Code is { Domain:"game",Path:"firewood" }
            ? Math.Min(12,count) : 0;
        for (int i=0;i<Layout.Capacity;i++)
        {
            bool covered=HasRack || IsVessel(Input(i).Itemstack) || IsVessel(Output(i).Itemstack);
            float ceiling=covered ? Layout.Seats[i][1]-.16f : Math.Max(Layout.Seats[i][1],7.2f);
            if (HasRack && Layout.Kinds[i]=="skewer") ceiling-=SliceHeight/2;
            if (logs>0) ceiling=4.8f;
            tops[i]=StackFuel(meshes,Layout,i,active,reserve,count-logs,seed+i*83,ceiling,stage);
            if (stage>=3 && (tops[i]>.13f || logs>0) && (active??reserve)?.Wax!=true)
                AddCinders(meshes,i,stage,seed);
        }
        if (logs>0) AddLeanTo(meshes,tops,logs);
    }

    internal static float StackFuel(List<MeshData> meshes,Design layout,int cell,FuelPiece? active,
        FuelPiece? reserve,int count,int seed,float ceiling,int stage)
    {
        int first=meshes.Count;
        float top=ArrangePile(meshes,layout,cell,active,reserve,count,seed,ceiling,stage);
        if (stage>0)
            for (int i=first;i<meshes.Count;i++)
            {
                var material=i==first && cell==0 && active!=null ? active : reserve!;
                int key=seed+137*(i-first);
                ShadePile(meshes[i],layout.Cells[cell],stage,key,material.Loose,material.Wax);
                material.Straw?.Scorch(meshes[i],layout.Cells[cell],stage,key);
            }
        return top;
    }

    static float ArrangePile(List<MeshData> meshes,Design layout,int cell,FuelPiece? active,
        FuelPiece? reserve,int count,int seed,float ceiling,int stage)
    {
        var centre=layout.Cells[cell];
        float width=layout.Id=="beacon"?5.6f:layout.Capacity>1?9.1f:11.3f;
        float y=.13f;
        float yaw=(float)(Noise(seed)*.30-.15);
        if (cell==0 && active!=null)
        {
            var size=active.Portion(width,true,1);
            float settle=Settlement(stage,active.Loose,active.Wax);
            float height=Math.Min(size.Height,(ceiling-y)*(count>0?.44f:1))*settle;
            float spread=active.Loose ? .88f+.12f*settle : 1;
            var hot=active.Place(centre,0,y,0,size.Length*spread,height,size.Depth*spread,yaw+1.38f,stage:stage);
            meshes.Add(hot);
            y+=count==0?height:height*active.Support;
        }
        if (reserve==null || count<=0) return y;
        int visible=reserve.VisibleCount(count);
        int n=visible/layout.Capacity+(cell<visible%layout.Capacity?1:0);
        if (n==0) return y;
        var piece=reserve.Portion(width,false,n);
        int perLayer=piece.Rows*piece.Columns;
        int layers=(n+perLayer-1)/perLayer;
        // When high detail forces grouping, make a larger bundle. A full
        // stack never needs more than the vertex budget for one hearth.
        float density=Math.Min(1.7f,MathF.Pow((float)count/visible,.32f));
        float total=Math.Min(reserve.StackHeight(width,n,density),ceiling-y)*
            Settlement(stage,reserve.Loose,reserve.Wax);
        if (reserve.Loose)
        {
            reserve.Scatter(meshes,centre,width,y,total,n,seed,stage);
            return y+total;
        }
        float h=total/(1+(layers-1)*reserve.Support);
        for (int layer=0;layer<layers;layer++)
        {
            int items=Math.Min(perLayer,n-layer*perLayer);
            int course=seed+layer*79;
            float turn=yaw+layer*GameMath.PIHALF+FuelPiece.Jitter(course+8)*(reserve.Brick?.125f:.41f);
            float cosine=MathF.Cos(turn),sine=MathF.Sin(turn);
            int rows=(items+piece.Columns-1)/piece.Columns;
            for (int j=0;j<items;j++)
            {
                int row=j/piece.Columns;
                int cols=Math.Min(piece.Columns,items-row*piece.Columns);
                float x=(j%piece.Columns-(cols-1)*.5f)*piece.StepX;
                float z=(row-(rows-1)*.5f)*piece.StepZ;
                int key=course+j*37;
                float shift=reserve.Brick?.032f:.072f;
                x+=width*shift*FuelPiece.Jitter(key+11);
                z+=width*shift*FuelPiece.Jitter(key+13);
                float twist=FuelPiece.Jitter(key)*piece.Jitter;
                if (Noise(key+1)>.5) twist+=GameMath.PI;
                float tilt=reserve.Brick?.045f:.23f;
                float length=piece.Length*(1+(reserve.Brick?.012f:.081f)*FuelPiece.Jitter(key+15));
                var mesh=reserve.Place(centre,x*cosine+z*sine,y,z*cosine-x*sine,
                    length,h,piece.Depth,turn+twist,tilt*FuelPiece.Jitter(key+17),tilt*FuelPiece.Jitter(key+18));
                meshes.Add(mesh);
            }
            y+=layer==layers-1?h:h*reserve.Support;
        }
        return y;
    }
}
