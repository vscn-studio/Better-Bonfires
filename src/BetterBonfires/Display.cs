using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    // Build on the client main thread. Chunk workers see only the last complete snapshot.
    volatile MeshData[] display = [];
    string? displayKey;
    protected override float[][] genTransformationMatrices() => [];

    // Workshop sections may come from another design. Resolve their keys
    // against the bed's block atlas, including after the lit block is exchanged.
    internal sealed class BedAtlas(ITexPositionSource tiles,TextureAtlasPosition unknown,
        TextureAtlasPosition? ovenAsh) : ITexPositionSource
    {
        public Size2i? AtlasSize=>tiles.AtlasSize;
        TextureAtlasPosition? Valid(TextureAtlasPosition? p) =>
            p==null || p.x2<=p.x1 || p.y2<=p.y1 ||
            p.atlasTextureId==unknown.atlasTextureId && p.x1==unknown.x1 && p.y1==unknown.y1 &&
            p.x2==unknown.x2 && p.y2==unknown.y2 ? null : p;

        public TextureAtlasPosition? this[string code] => Valid(tiles[code]) ??
            Valid(ovenAsh) ?? Valid(tiles["ashes"]) ?? Valid(tiles["charcoal"]) ??
            Valid(tiles["charred"]) ?? Valid(tiles["granite1"]) ?? unknown;
    }

    BedAtlas BedTextures()
    {
        var atlas=capi.BlockTextureAtlas;
        return new BedAtlas(capi.Tesselator.GetTextureSource(Block,returnNullWhenMissing:true),
            atlas.UnknownTexturePosition,atlas[new AssetLocation("game:block/clay/oven/ashes")]);
    }

    internal static ShapeElement[] CompactAsh(ShapeElement[] pieces)
    {
        // Preserve scorch ground, crusts and larger coals. Keep a distributed
        // sample of the fine debris, which can otherwise exceed 800 pieces.
        if (pieces.Length<=52) return pieces;
        static bool Detail(ShapeElement e) => e.Name?.StartsWith("AshFleck")==true || e.Name?.StartsWith("CharScale")==true;
        int detail=pieces.Count(Detail);
        int stride=Math.Max(1,(detail+19)/20);
        int i=0;
        return pieces.Where(e=>!Detail(e) || i++%stride==0).ToArray();
    }

    Shape LoadShape(string domain, string path)
    {
        return ObjectCacheUtil.GetOrCreate(capi, $"betterbonfires:source/{domain}/{path}", () =>
            Shape.TryGet(capi, new AssetLocation(domain, "shapes/" + path + ".json"))
            ?? throw new InvalidDataException("Missing shape " + path));
    }

    // Render only the pieces the player has supplied. Some rack groups also
    // contain decorative stones. The paid ring is the sole source of rocks.
    public static bool VisiblePart(string name,bool hot,bool glowingOnly)
    {
        if (glowingOnly) return name.StartsWith("CoalGlow");
        return !name.StartsWith("Flame") && !name.StartsWith("Redmeat_") &&
            !name.StartsWith("Rock") && !name.StartsWith("Slate") && !name.StartsWith("Shard") &&
            !name.StartsWith("Wedge") && !name.StartsWith("Pebble") &&
            (hot || !name.StartsWith("CoalGlow"));
    }

    MeshData Section(string design, string group, bool hot = false, bool glowingOnly = false, int stones=0)
    {
        string key = $"betterbonfires:mesh/{design}/{group}/{hot}/{glowingOnly}/{stones}";
        return ObjectCacheUtil.GetOrCreate(capi, key, () =>
        {
            var shape = LoadShape("betterbonfires", "block/bonfire/" + design).Clone();
            shape.Elements = shape.Elements.Where(e => e.Name == group).ToArray();
            foreach (var e in shape.Elements)
            {
                if (e.Children == null) continue;
                e.Children = group=="Windbreak"
                    ? e.Children.OrderBy(c=>c.From![1]).Take(stones).ToArray()
                    : e.Children.Where(c=>c.Name!=null && VisiblePart(c.Name,hot,glowingOnly)).ToArray();
                if (glowingOnly) e.Children=DressFuel(e.Children,Fuel.Charcoal,3);
                if (group=="AshAndCoals") e.Children=CompactAsh(e.Children);
            }
            capi.Tesselator.TesselateShape("betterbonfires bed",shape,out var mesh,BedTextures());
            return mesh;
        }).Clone();
    }

    MeshData[] ConstructionDisplay(int pieces)
    {
        // Use the game's staged log meshes on small firepits and distribute
        // larger builds between the actual cooking positions.
        bool vanillaLogs=Reserve.Itemstack?.Collectible.Code is {Domain:"game",Path:"firewood"} && Layout.Capacity==1;
        int stage=vanillaLogs ? Math.Min(4,pieces+1) : 1;
        var block=capi.World.GetBlock(new AssetLocation($"game:firepit-construct{stage}"));
        var meshes=new List<MeshData>{ capi.TesselatorManager.GetDefaultBlockMesh(block).Clone() };
        if (!vanillaLogs) AddFuel(meshes,stackalloc float[MaxCells],pieces);
        return Oriented(meshes);
    }

    MeshData[] Oriented(List<MeshData> meshes)
    {
        if (Turns!=0)
            foreach(var mesh in meshes) mesh.Rotate(0,Turns*GameMath.PIHALF,0);
        return meshes.ToArray();
    }

    internal string DisplayItemKey(int i)
    {
        if (HasRack && Layout.Kinds[i]=="skewer")
        {
            static string Key(ItemSlot slot) => slot.Empty ? "-" : $"{slot.Itemstack.Class}/{slot.Itemstack.Id}/{slot.StackSize}";
            return $"spit/{Key(Input(i))}/{Key(Output(i))}";
        }
        var slot=Input(i).Empty ? Output(i) : Input(i);
        var stack=slot.Itemstack;
        if (stack?.Collectible is IInFirepitMeshSupplier and IContainedMeshSource source)
            return source.GetMeshCacheKey(slot);
        if (stack?.Block is BlockCookedContainer && stack.Attributes.HasAttribute("recipeCode"))
        {
            var cache=capi.ModLoader.GetModSystem<MealMeshCache>();
            return $"meal/{stack.Attributes.GetString("recipeCode")}/{cache.GetMealHashCode(stack)}";
        }
        return stack?.Collectible?.Code?.ToString() ?? "-";
    }

    void RefreshDisplay()
    {
        if (capi == null || Block is not BonfireBlock) return;
        var layout = Layout;
        UpdateLids();
        if (Building && VisibleFuel!=null)
        {
            int pieces = Math.Clamp(Reserve.StackSize,1,Math.Max(1,BuildGoal-1));
            string buildingKey = $"{layout.Id}/{Turns}/build/{Reserve.Itemstack!.Collectible.Code}/{pieces}";
            if (displayKey == buildingKey) return;
            display = ConstructionDisplay(pieces);
            displayKey = buildingKey;
            Api.World.BlockAccessor.MarkBlockDirty(Pos);
            return;
        }
        var fuel=VisibleFuel;
        var reserve=FuelCount>0 ? Reserve.Itemstack : null;
        string key = $"{layout.Id}/{Turns}/{StoneCount}/{fuel?.Id}/{chargeBlock}/{chargeCode}/{fire.Phase}/{PileStage}/"+
            $"{reserve?.Class}/{reserve?.Collectible.Code}/{VisualCount(FuelCount)}/{Residue}/{HasRack}/" +
            string.Join('/', Enumerable.Range(0, layout.Capacity).Select(DisplayItemKey));
        if (displayKey == key) return;
        var meshes = new List<MeshData>();
        if (StoneCount>0) meshes.Add(Section(layout.Id,"Windbreak",stones:StoneCount));
        Span<float> bedTops=stackalloc float[MaxCells];
        if (fuel != null)
        {
            var actual = layout.Ash == null ? layout : Design.All["twigs"];
            if (Residue!=null || fire.Hot)
            {
                var ash=Section(actual.Id,"AshAndCoals",fire.Hot);
                // Large residual coals would swallow the last stalks and pools.
                ash.Scale(new Vec3f(.5f,0,.5f),1,.21f,1);
                meshes.Add(ash);
            }
            AddFuel(meshes,bedTops,VisualCount(FuelCount));
        }
        else if (Residue is { } ash)
        {
            var bed = Design.AshShape(ash);
            // The original windbreak remains in place. Only the bed changes.
            foreach (var cell in layout.Cells)
            {
                if (fire.Hot)
                {
                    var coals = Section("roast", "Fuel1", glowingOnly:true);
                    coals.Scale(new Vec3f(.5f,0,.5f),.8f,.28f,.8f);
                    meshes.Add(Translated(coals, Design.All["roast"].Cells[0], cell));
                }
                foreach (string part in new[] { "AshAndCoals", "Fuel1" })
                {
                    var mesh = Section(bed, part);
                    if (layout.Capacity > 1) mesh.Scale(new Vec3f(.5f,0,.5f),.82f,.9f,.82f);
                    meshes.Add(Translated(mesh, Design.All[bed].Cells[0], cell));
                }
            }
        }
        if (HasRack)
        {
            meshes.Add(Section(layout.Id, "GreenwoodRails1"));
            if (layout.Id == "kiln") meshes.Add(Section(layout.Id, "GreenwoodRails2"));
            if (layout.Id == "mess") meshes.Add(Section(layout.Id, "Spit3"));
        }
        for (int i=0; i<layout.Capacity; i++)
        {
            var slot = Input(i).Empty ? Output(i) : Input(i);
            if (slot.Empty || slot.Itemstack.Collectible == null) continue;
            var position = layout.Seats[i];
            var container=HasRack && IsRackContainer(slot.Itemstack.Block) ? slot.Itemstack.Block : null;
            if (HasRack && layout.Kinds[i]=="skewer" && container==null)
            {
                var raw=Input(i);
                var cooked=Output(i);
                AddSkewer(meshes,position,StationMesh(raw.Itemstack),raw.StackSize,
                    StationMesh(cooked.Itemstack),cooked.StackSize);
            }
            else if (slot.Itemstack.Block is BlockCookedContainer pot && slot.Itemstack.Attributes.HasAttribute("recipeCode"))
            {
                // Finished pots use the game's actual meal (including contents and spoilage).
                var meal=capi.ModLoader.GetModSystem<MealMeshCache>().GenMealInContainerMesh(pot,
                    pot.GetCookingRecipe(Api.World,slot.Itemstack),pot.GetNonEmptyContents(Api.World,slot.Itemstack),
                    new Vec3f(0,5/32f,0));
                meshes.Add(PlacePot(meal,position));
            }
            else if (IsPot(slot.Itemstack))
            {
                var ceramic=CookedVariant(slot.Itemstack.Block);
                capi.Tesselator.TesselateShape(ceramic,LoadShape("game","block/clay/pot-opened-empty"),out var body);
                meshes.Add(PlacePot(body,position));
            }
            else if (StationMesh(slot.Itemstack) is { } mesh)
            {
                float y = fuel!=null ? bedTops[i] : Residue==null ? .12f : .76f;
                PlaceStationItem(mesh,layout,i,y,container);
                meshes.Add(mesh);
            }
        }
        if (meshes.Count==0)
        {
            var grass=capi.World.GetBlock(new AssetLocation("game:firepit-construct1"));
            meshes.Add(capi.TesselatorManager.GetDefaultBlockMesh(grass).Clone());
        }
        display = Oriented(meshes);
        UpdateFlames(bedTops);
        displayKey = key;
        Api.World.BlockAccessor.MarkBlockDirty(Pos);
    }

    MeshData PlacePot(MeshData mesh,float[] position)
    {
        if (PotScale!=1) mesh.Scale(new Vec3f(.5f,0,.5f),PotScale,PotScale,PotScale);
        return mesh.Translate(position[0]/16,position[1]/16,position[2]/16);
    }

    static MeshData Translated(MeshData mesh, float[] from, float[] to)
        => mesh.Translate((to[0]-from[0])/16,0,(to[2]-from[2])/16);

    MeshData? StationMesh(ItemStack? stack)
    {
        if (stack?.Collectible==null) return null;
        try
        {
            var model=EnumFirepitModel.Normal;
            var supplier=stack.Collectible.GetCollectibleInterface<IInFirepitMeshSupplier>();
            var mesh=supplier?.GetMeshWhenInFirepit(stack,Api.World,Pos,ref model)?.Clone() ?? getDefaultMesh(stack);
            return Usable(mesh,32768) ? mesh : null;
        }
        catch (Exception ex)
        {
            // Some modded items only provide a custom hand renderer.
            Api.Logger.Warning("[betterbonfires] No display mesh for {0}: {1}",stack.Collectible.Code,ex.Message);
            return null;
        }
    }

    // Display only. Buckets and barrels keep their normal hand interactions.
    internal static bool IsRackContainer(Block? block) => block is BlockBarrel or BlockBucket;

    internal static void PlaceStationItem(MeshData mesh,Design layout,int station,float bedTop,Block? rackContainer)
    {
        var seat=layout.Seats[station];
        var (centre,dim)=Extents(mesh);
        float width=16*Math.Max(.01f,Math.Max(dim.X,dim.Z));
        float scale=Math.Min(.91f,6.56f/width);
        float y=bedTop;
        if (rackContainer!=null)
        {
            // Pot seats give the top of the rails. Spit3 gives the axis of
            // the rod instead. Leave space between the two forked uprights.
            bool spit=layout.Kinds[station]=="skewer";
            y=seat[1]+(spit ? .3887f : 0);
            float span=spit ? 6.4f : rackContainer is BlockBarrel ? 8f : 7.4f;
            scale=Math.Min(1,span/width);
        }
        mesh.Scale(centre,scale,scale,scale);
        mesh.Translate(.5f+seat[0]/16-centre.X,y/16-centre.Y,.5f+seat[2]/16-centre.Z);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        foreach (var mesh in display) mesher.AddMeshData(mesh);
        return true;
    }
}
