using BetterBonfires.Core;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

internal static class MeshChecks
{
    // One 32 px tile per lookup. Use the engine's CPU tessellator without starting
    // a renderer or a game client. A missing texture code must fail the test.
    sealed class Tile(Shape shape) : ITexPositionSource
    {
        public Size2i AtlasSize { get; } = new(32,32);
        public TextureAtlasPosition this[string code] => shape.Textures.ContainsKey(code)
            ? new TextureAtlasPosition { x2=1, y2=1, atlasTextureId=1 }
            : throw new InvalidDataException("Unknown texture "+code);
    }

    public static void Run(string root, string game, Action<bool,string> check)
    {
        var tess = new ShapeTesselator(null!,new(),new(),new());
        int faces=0;
        string[] vanillaShapes = ["block/clay/pot-opened-empty","block/clay/pot-part-lid",
            "block/wood/firepit/construct1-normal","block/wood/firepit/construct2-normal",
            "block/wood/firepit/construct3-normal","block/wood/firepit/construct4-normal",
            "item/stick","item/ore/ungraded/charcoal","block/peatbrick"];
        foreach (var id in Design.All.Keys.Concat(vanillaShapes))
        {
            bool vanilla = !Design.All.ContainsKey(id);
            var file = vanilla ? Path.Combine(game,"assets/survival/shapes",id+".json")
                : Path.Combine(root,"assets/betterbonfires/shapes/block/bonfire",id+".json");
            var source=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(file))!;
            var tile=new Tile(source);
            var copy=source.Clone();
            int TestMesh(string name,Shape sh)
            {
                tess.TesselateShape(name,sh,out var mesh,tile);
                int n=mesh.VerticesCount;
                check(n>0 && n%4==0 && mesh.IndicesCount==n/4*6, name+" indices");
                check(mesh.xyz.Take(3*n).All(float.IsFinite), name+" positions");
                check(mesh.Uv.Take(2*n).All(v=>v>=0 && v<=1), name+" UV outside tile");
                return n/4;
            }

            int count=TestMesh(id,copy);
            if (vanilla) continue;
            faces+=count;
            var design=Design.All[id];
            var rocks=source.Elements.Single(e=>e.Name=="Windbreak").Children!;
            check(rocks.Length==design.Stones && rocks.All(r=>r.From!=null),id+" stone count");
            for(int turns=0;turns<4;turns++)
            for(int j=0;j<design.Seats.Length;j++)
            {
                var seat=design.Seats[j];
                var mesh=new MeshData(1,0);
                mesh.AddVertex(.5f+seat[0]/16,0,.5f+seat[2]/16,0,0,-1);
                mesh.Rotate(0,turns*GameMath.PIHALF,0);
                float x=(mesh.xyz[0]-.5f)*16,z=(mesh.xyz[2]-.5f)*16;
                var expected=Design.Rotate(seat[0],seat[2],turns);
                check(Math.Abs(expected.X-x)<.001f && Math.Abs(expected.Z-z)<.001f &&
                    design.NearestSeat(x,z,turns)==j,id+" native mesh agrees with interaction target");
            }
            int byGroup=0;
            foreach(var group in source.Elements)
            {
                copy.Elements=[group];
                byGroup+=TestMesh(id+"/"+group.Name,copy);
            }
            check(count==byGroup,id+" group face sum");
        }
        foreach(var file in new[]{"stonefirepit","stonefirepit-ring"})
        {
            var shape=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(
                Path.Combine(root,"assets/betterbonfires/shapes/block",file+".json")))!;
            foreach(string path in shape.Textures.Values)
                check(path.StartsWith("game:") && File.Exists(Path.Combine(game,"assets/survival/textures",path[5..]+".png")),path);
            tess.TesselateShape(file,shape,out var mesh,new Tile(shape));
            check(mesh.VerticesCount>0 && mesh.xyz.Take(mesh.VerticesCount*3).All(float.IsFinite),file);
            Console.WriteLine($"{file}: {mesh.VerticesCount/4} faces");
        }
        check(faces==10074, "workshop face count "+faces);
        Console.WriteLine($"Vintage Story CPU meshes: {faces} bonfire faces plus vanilla building stages, fuel, pot and lid.");
    }
}
