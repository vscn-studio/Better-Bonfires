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
            }
            capi.Tesselator.TesselateShape(Block, shape, out var mesh);
            return mesh;
        }).Clone();
    }

    MeshData[] ConstructionDisplay(Fuel fuel, int pieces)
    {
        // Use the game's staged log meshes on small firepits and distribute
        // larger builds between the actual cooking positions.
        bool vanillaLogs=fuel==Fuel.Logs && Layout.Capacity==1;
        int stage=vanillaLogs ? Math.Min(4,pieces+1) : 1;
        var block=capi.World.GetBlock(new AssetLocation($"game:firepit-construct{stage}"));
        var meshes=new List<MeshData>{ capi.TesselatorManager.GetDefaultBlockMesh(block).Clone() };
        if (!vanillaLogs)
        {
            var piece=getDefaultMesh(Reserve.Itemstack!);
            for(int i=0;i<pieces;i++)
            {
                var cell=Layout.Cells[i%Layout.Capacity];
                int layer=i/Layout.Capacity;
                var mesh=piece.Clone();
                mesh.Rotate(0,layer%2==0?.27f:-1.13f,0);
                MoveItem(mesh,cell[0]+(layer%2==0?-.55f:.55f),.15f+layer*(fuel==Fuel.Twigs?.52f:1.25f),
                    cell[2],false,fuel==Fuel.Twigs?.63f:.5f);
                meshes.Add(mesh);
            }
        }
        return Oriented(meshes);
    }

    MeshData[] Oriented(List<MeshData> meshes)
    {
        if (Turns!=0)
            foreach(var mesh in meshes) mesh.Rotate(0,Turns*GameMath.PIHALF,0);
        return meshes.ToArray();
    }

    string DisplayItemKey(int i)
    {
        var stack=Input(i).Itemstack ?? Output(i).Itemstack;
        if (stack?.Block is BlockCookedContainer)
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
        if (Building && VisibleFuel is { } material)
        {
            int pieces = Math.Clamp(Reserve.StackSize,1,Math.Max(1,BuildGoal-1));
            string buildingKey = $"{layout.Id}/{Turns}/build/{material.Id}/{pieces}";
            if (displayKey == buildingKey) return;
            display = ConstructionDisplay(material,pieces);
            displayKey = buildingKey;
            Api.World.BlockAccessor.MarkBlockDirty(Pos);
            return;
        }
        string key = $"{layout.Id}/{Turns}/{StoneCount}/{VisibleFuel?.Id}/{fire.Phase}/{Residue}/{HasRack}/" +
            string.Join('/', Enumerable.Range(0, layout.Capacity).Select(DisplayItemKey));
        if (displayKey == key) return;
        var meshes = new List<MeshData>();
        if (StoneCount>0) meshes.Add(Section(layout.Id,"Windbreak",stones:StoneCount));
        var fuel = VisibleFuel;
        if (fuel != null)
        {
            var actual = layout.Ash == null ? layout : Design.All["twigs"];
            if (Residue!=null || fire.Hot) meshes.Add(Section(actual.Id, "AshAndCoals", fire.Hot));
            if (layout.Id == "beacon" && fuel == Fuel.Logs)
                meshes.Add(Section(layout.Id, "LeanTo"));
            else if (layout.Fuel == fuel.Id && layout.Ash == null)
            {
                for (int i=0; i<layout.Capacity; i++) meshes.Add(Section(layout.Id, "Fuel"+(i+1), fire.Lit));
            }
            else
            {
                var source = Design.All[fuel.Shape];
                for (int i=0; i<layout.Capacity; i++)
                    meshes.Add(Translated(Section(source.Id, "Fuel1", fire.Lit), source.Cells[0], layout.Cells[i]));
            }
            if (actual.Id is "twigs" or "tripod" or "hearth" or "mess" or "beacon")
                meshes.Add(Section(actual.Id, "Kindling"));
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
            if (slot.Itemstack.Block is BlockCookedContainer pot)
            {
                // Finished pots use the game's actual meal (including contents and spoilage).
                var meal=capi.ModLoader.GetModSystem<MealMeshCache>().GenMealInContainerMesh(pot,
                    pot.GetCookingRecipe(Api.World,slot.Itemstack),pot.GetNonEmptyContents(Api.World,slot.Itemstack),
                    new Vec3f(0,5/32f,0));
                meshes.Add(meal.Translate(position[0]/16,position[1]/16,position[2]/16));
            }
            else if (IsPot(slot.Itemstack))
            {
                var ceramic=CookedVariant(slot.Itemstack.Block);
                capi.Tesselator.TesselateShape(ceramic,LoadShape("game","block/clay/pot-opened-empty"),out var body);
                meshes.Add(body.Translate(position[0]/16,position[1]/16,position[2]/16));
            }
            else
            {
                var mesh = getDefaultMesh(slot.Itemstack);
                bool spit = HasRack && layout.Kinds[i] == "skewer";
                if (spit) mesh.Rotate(0,-.51f,GameMath.PIHALF);
                float y = spit ? position[1] : BedHeight(i);
                MoveItem(mesh, position[0], y, position[2], spit);
                meshes.Add(mesh);
            }
        }
        if (meshes.Count==0)
        {
            var grass=capi.World.GetBlock(new AssetLocation("game:firepit-construct1"));
            meshes.Add(capi.TesselatorManager.GetDefaultBlockMesh(grass).Clone());
        }
        display = Oriented(meshes);
        displayKey = key;
        Api.World.BlockAccessor.MarkBlockDirty(Pos);
    }

    float BedHeight(int i)
    {
        if (VisibleFuel is not { } fuel) return Residue == null ? .12f : .76f;
        if (Layout.Fuel != fuel.Id || Layout.Ash != null) return Design.All[fuel.Shape].Cells[0][1];
        return Layout.Id == "twigs" ? 9f : Layout.Cells[i][1];
    }

    static MeshData Translated(MeshData mesh, float[] from, float[] to)
        => mesh.Translate((to[0]-from[0])/16,0,(to[2]-from[2])/16);

    static void MoveItem(MeshData mesh, float x, float y, float z, bool centreY, float maxWidth=.41f)
    {
        if (mesh.VerticesCount == 0) return;
        var lo = new float[] { 100,100,100 };
        var hi = new float[] { -100,-100,-100 };
        for (int j=0; j<3*mesh.VerticesCount; j++)
        {
            lo[j%3] = Math.Min(lo[j%3], mesh.xyz[j]);
            hi[j%3] = Math.Max(hi[j%3], mesh.xyz[j]);
        }
        var centre = new Vec3f((lo[0]+hi[0])/2,centreY ? (lo[1]+hi[1])/2 : lo[1],(lo[2]+hi[2])/2);
        float scale = Math.Min(.91f,maxWidth / Math.Max(.01f, Math.Max(hi[0]-lo[0],hi[2]-lo[2])));
        mesh.Scale(centre, scale,scale,scale);
        mesh.Translate(.5f+x/16-centre.X, y/16-centre.Y, .5f+z/16-centre.Z);
    }

    public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
    {
        foreach (var mesh in display) mesher.AddMeshData(mesh);
        return true;
    }
}
