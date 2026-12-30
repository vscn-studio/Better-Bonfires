using BetterBonfires.Core;
using BetterBonfires;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Client;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

internal static class MeshChecks
{
    // One 32 px tile per lookup. Use the engine's CPU tessellator without starting
    // a renderer or a game client. A missing texture code must fail the test.
    sealed class Tile(Shape shape) : ITexPositionSource
    {
        public Size2i AtlasSize { get; } = new(32,32);
        public TextureAtlasPosition this[string code] => shape.Textures.ContainsKey(code)
            ? new TextureAtlasPosition { x2=1, y2=1, atlasTextureId=Array.IndexOf(shape.Textures.Keys.ToArray(),code)+1 }
            : throw new InvalidDataException("Unknown texture "+code);
    }

    sealed class MissingAsh(TextureAtlasPosition unknown) : ITexPositionSource
    {
        public Size2i AtlasSize { get; }=new(64,64);
        public TextureAtlasPosition? this[string code] => code switch
        {
            "ashes"=>unknown.Clone(),
            "charcoal"=>new TextureAtlasPosition {x1=.5f,x2=1,y2=.5f,atlasTextureId=7},
            _=>null
        };
    }

    static void CheckSpit(string root,string game,ShapeTesselator tess,Action<bool,string> check)
    {
        var shape=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(root,
            "assets/betterbonfires/shapes/block/bonfire/mess.json")))!;
        var frame=shape.Elements.Single(e=>e.Name=="Spit3");
        shape.Elements=[frame];
        frame.Children=frame.Children!.Where(e=>BonfireEntity.VisiblePart(e.Name!,false,false)).ToArray();
        var rod=frame.Children.Single(e=>e.Name=="Spit_134_228");
        var seat=Design.All["mess"].Seats[2];
        check(frame.Children.All(e=>!e.Name!.StartsWith("Redmeat_")) &&
            Math.Abs(frame.From![0]-seat[0]-8)<.001 && Math.Abs(frame.From[1]-seat[1])<.001 &&
            Math.Abs(frame.From[2]-seat[2]-8)<.001,"spit centre matches layout and excludes baked-in meat");
        var meat=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(game,
            "assets/survival/shapes/item/food/meat/red.json")))!;
        tess.TesselateShape("redmeat-raw",meat,out var raw,new Tile(meat));
        var cooked=raw.Clone();
        cooked.TextureIds[0]=2;
        var original=raw.xyz[..(3*raw.VerticesCount)];
        foreach (var (waiting,ready,visibleCooked) in new[]
        {
            (0,0,0),(1,0,0),(5,0,0),(3,2,2),(0,5,5),(0,4,4),(6,0,0),(7,3,2),
            (20,0,0),(19,1,1),(12,8,2),(8,12,3),(1,19,4),(0,20,5),(64,1,1),(1,64,4)
        })
        {
            List<MeshData> cuts=[];
            BonfireEntity.AddSkewer(cuts,seat,waiting>0?raw:null,waiting,ready>0?cooked:null,ready);
            int count=Math.Min(5,waiting+ready);
            check(cuts.Count==count && cuts.Sum(m=>m.VerticesCount)<=4096,"spit count and vertex budget");
            int done=cuts.Count(m=>m.TextureIds[0]==2);
            check(done==visibleCooked,$"cooked cuts on spit for {waiting} raw and {ready} cooked");
            float end=-4.1f;
            foreach (var cut in cuts)
            {
                cut.Translate(-seat[0]/16,.5f-seat[1]/16,-seat[2]/16)
                    .Rotate(0,-(float)rod.RotationY*GameMath.DEG2RAD,0);
                var (origin,size)=BonfireEntity.Extents(cut);
                float x=16*(origin.X-.5f);
                check(Math.Abs(origin.Y+size.Y/2-.5f)<.001f && Math.Abs(origin.Z-.5f)<.001f &&
                    x-size.X*8>end && x+size.X*8<4.1f,"threaded, non-overlapping cuts between the forks");
                end=x+size.X*8;
            }
        }
        check(raw.xyz.AsSpan(0,original.Length).SequenceEqual(original) && raw.TextureIds[0]==1,
            "reused meat mesh and atlas unchanged");
    }

    static void CheckRackContainers(string root,string game,ShapeTesselator tess,Action<bool,string> check)
    {
        var frames=new Dictionary<string,MeshData>();
        foreach (var layout in Design.All.Values.Where(d=>d.Rack>0))
        {
            var shape=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(root,
                "assets/betterbonfires/shapes/block/bonfire",layout.Id+".json")))!;
            shape.Elements=shape.Elements.Where(e=>e.Name is "GreenwoodRails1" or "GreenwoodRails2" or "Spit3").ToArray();
            foreach (var group in shape.Elements)
                group.Children=group.Children!.Where(e=>BonfireEntity.VisiblePart(e.Name!,false,false)).ToArray();
            tess.TesselateShape(layout.Id,shape,out var frame,new Tile(shape));
            frames.Add(layout.Id,frame);
        }

        // The narrowest base must actually bridge both rails. Sample the long
        // top edges in the game mesh, including the three sticks of the tripod.
        static int Supports(MeshData frame,Vec3f bottom,Vec3f size)
        {
            int contacts=0;
            for (int face=0;face<frame.XyzCount;face+=12)
            {
                var start=frame.xyz;
                bool flat=true;
                for (int v=0;v<4;v++)
                    flat &= Math.Abs(start[face+3*v+1]-bottom.Y)<.05f/16;
                if (!flat) continue;
                bool touches=false;
                for (int edge=0;edge<4 && !touches;edge++)
                {
                    int a=face+3*edge,b=face+3*((edge+1)%4);
                    float dx=start[b]-start[a],dz=start[b+2]-start[a+2];
                    if (dx*dx+dz*dz<.09f) continue;
                    for (int j=0;j<=32;j++)
                        touches |= Math.Abs(start[a]+dx*j/32-bottom.X)<size.X/2 &&
                            Math.Abs(start[a+2]+dz*j/32-bottom.Z)<size.Z/2;
                }
                if (touches) contacts++;
            }
            return contacts;
        }

        check(!BonfireEntity.IsRackContainer(new BlockMeal { Code=new AssetLocation("game:bowl-red-meal") }) &&
            !BonfireEntity.IsRackContainer(new Block { Code=new AssetLocation("game:bowl-red-raw") }) &&
            !BonfireEntity.IsRackContainer(new BlockLiquidContainerTopOpened { Code=new AssetLocation("game:bowl-red-fired") }) &&
            !BonfireEntity.IsRackContainer(new BlockLiquidContainerTopOpened { Code=new AssetLocation("bricklayers:glazedbowl-burnt-clear") }) &&
            !BonfireEntity.IsRackContainer(new Block { Code=new AssetLocation("game:barrelcactus") }) &&
            !BonfireEntity.IsRackContainer(new BlockCookingContainer()) && !BonfireEntity.IsRackContainer(null),
            "bowls, cooking pots and ordinary items keep their original placement");
        foreach (var (block,path) in new (Block,string)[]
        {
            (new BlockBarrel { Code=new AssetLocation("game:barrel") },"wood/barrel/empty"),
            (new BlockBucket { Code=new AssetLocation("game:woodbucket") },"wood/bucket/empty")
        })
        {
            var shape=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(game,
                "assets/survival/shapes/block",path+".json")))!;
            tess.TesselateShape(path,shape,out var source,new Tile(shape));
            check(BonfireEntity.IsRackContainer(block) && BonfireEntity.Usable(source,32768),path+" on supports");
            foreach (var layout in Design.All.Values.Where(d=>d.Rack>0))
            for (int i=0;i<layout.Capacity;i++)
            {
                var seat=layout.Seats[i];
                var mesh=source.Clone();
                BonfireEntity.PlaceStationItem(mesh,layout,i,.12f,block);
                var full=source.Clone();
                BonfireEntity.PlaceStationItem(full,layout,i,seat[1]-.16f,block);
                check(mesh.xyz.AsSpan(0,mesh.XyzCount).SequenceEqual(full.xyz.AsSpan(0,full.XyzCount)),
                    "rack height independent of fuel "+path);
                var loose=source.Clone();
                BonfireEntity.PlaceStationItem(loose,layout,i,1.7f,null);
                check(Math.Abs(BonfireEntity.Extents(loose).Origin.Y*16-1.7f)<.001f,"no rack follows fuel");
                var (bottom,span)=BonfireEntity.Extents(mesh);
                bool spit=layout.Kinds[i]=="skewer";
                check(Supports(frames[layout.Id],bottom,span)>=(spit ? 1 : 2),
                    $"{path} meets physical supports on {layout.Id} seat {i}");
                float height=spit ? seat[1]+.3887f : seat[1];
                for (int turns=0;turns<4;turns++)
                {
                    var (origin,size)=BonfireEntity.Extents(mesh.Clone().Rotate(0,turns*GameMath.PIHALF,0));
                    var (x,z)=Design.Rotate(seat[0],seat[2],turns);
                    check(Math.Abs(origin.X*16-8-x)<.001f && Math.Abs(origin.Z*16-8-z)<.001f &&
                        Math.Abs(origin.Y*16-height)<.001f && Math.Max(size.X,size.Z)*16<=8.001f,
                        $"upright {path} centred on {layout.Id} seat {i} facing {turns}");
                }
            }
        }
    }

    public static void Run(string root, string game, Action<bool,string> check)
    {
        var tess = new ShapeTesselator(null!,new(),new(),new());
        using var definition=System.Text.Json.JsonDocument.Parse(File.ReadAllText(
            Path.Combine(root,"assets/betterbonfires/blocktypes/bonfire.json")));
        var blockTextures=definition.RootElement.GetProperty("textures");
        var unknown=new TextureAtlasPosition {x2=.5f,y2=.5f,atlasTextureId=7};
        var directAsh=new TextureAtlasPosition {x2=.5f,y1=.5f,y2=1,atlasTextureId=8};
        var recovered=new BonfireEntity.BedAtlas(new MissingAsh(unknown),unknown,directAsh);
        var secondary=new BonfireEntity.BedAtlas(new MissingAsh(unknown),unknown,null);
        check(recovered["ashes"]==directAsh && secondary["ashes"]!.x1==.5f,"unknown ash tile falls back by UV and atlas");
        check(FuelPile.Kind(new AssetLocation("other:autumn"),EnumBlockMaterial.Leaves)==PileKind.Leaves &&
            FuelPile.Kind(new AssetLocation("other:herb"),EnumBlockMaterial.Plant)==PileKind.Frond &&
            FuelPile.Kind(new AssetLocation("other:widget"))==PileKind.Original,"modded plant materials, native mod items");
        CheckSpit(root,game,tess,check);
        CheckRackContainers(root,game,tess,check);
        var native=new Dictionary<string,string>
        {
            ["drygrass"]="item/resource/haybundle",["thatch"]="item/resource/thatch",
            ["cattailtops"]="item/resource/cattails-bundle",["papyrustops"]="item/resource/papyrus-bundle",
            ["flaxfibers"]="item/resource/flaxfibers",["oakbark"]="item/oakbark",
            ["plank-ebony"]="item/plank",["beeswax"]="item/resource/beeswax",
            ["plantdebris-leafy"]="item/resource/plantdebris-leafy",["fern-cinnamonfern"]="block/plant/fern/cinnamonfern/var1",
            ["leaves-placed-birch"]="block/plant/leaves/normal",["bambooleaves-green-placed"]="block/plant/leaves/normal"
        };
        var display=new Dictionary<(string,int),FuelPiece>();
        check(FuelPile.Kind(new AssetLocation("game:hay-normal-ud"),EnumBlockMaterial.Plant)==PileKind.Straw &&
            FuelPile.Kind(new AssetLocation("grasstoropes:grassbundle"))==PileKind.Straw,"bundles and hay blocks");
        var fallback=FuelPile.Fallback(new TextureAtlasPosition {x2=1,y2=1,atlasTextureId=3});
        check(BonfireEntity.Usable(fallback) && fallback.Clone().TextureIndices.Length==6,"renderer-only fallback");
        var duplicate=fallback.Clone();
        Array.Copy(duplicate.xyz,0,duplicate.xyz,12,12);
        FuelPile.FlattenLeaves(duplicate);
        check(duplicate.VerticesCount==20 && duplicate.IndicesCount==30 && duplicate.TextureIndicesCount==5 &&
            duplicate.Indices.Take(30).All(x=>x>=0 && x<20),"remove coincident faces and remap indices");
        for (int stage=3;stage<=5;stage++)
        {
            var cinders=BonfireEntity.CinderBed(stage);
            foreach (var tex in cinders.Elements.SelectMany(e=>e.FacesResolved!).Where(f=>f!=null).Select(f=>f.Texture).Distinct())
                cinders.Textures[tex]=blockTextures.GetProperty(tex).GetProperty("base").GetString()!;
            tess.TesselateShape("bed",cinders,out var bed,new Tile(cinders));
            check(bed.VerticesCount<=560 && bed.Flags.Any(f=>(f&255)>0) &&
                (stage!=5 || cinders.Textures["ashes"].Path=="block/clay/oven/ashes"),"bounded shared embers and ash");
            if (stage==5)
            {
                check(cinders.Elements.All(e=>e.FacesResolved!.All(f=>f!=null &&
                    f.Texture is "ashes" or "charcoal" or "ember")),"all faces of the spent bed have native textures");
                tess.TesselateShape("spent",cinders,out var spent,recovered);
                for (int f=0;f<spent.TextureIndicesCount;f++)
                {
                    int atlas=spent.TextureIds[spent.TextureIndices[f]];
                    check(atlas is 7 or 8 && Enumerable.Range(0,4).All(v=>
                        spent.Uv[8*f+v*2+(atlas==8?1:0)]>=.5f),"no final face samples the missing tile");
                }
            }
        }
        foreach (var path in native.Keys.Concat(new[]{"peatbrick","charcoal","stick","firewood","powder-charcoal"}))
        {
            EnumBlockMaterial? blockMaterial=path.Contains("leaves")?EnumBlockMaterial.Leaves:
                path.StartsWith("fern")?EnumBlockMaterial.Plant:null;
            PileKind kind=FuelPile.Kind(new AssetLocation("game",path),blockMaterial);
            bool sculpted=!native.ContainsKey(path);
            for (int stage=0;stage<=5;stage++)
            {
                Shape pile;
                if (sculpted)
                {
                    var profile=Fuel.Find("game:"+path)!;
                    var shape=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(root,
                        "assets/betterbonfires/shapes/block/bonfire",profile.Shape+".json")))!;
                    pile=BonfireEntity.SinglePortion(shape,profile,stage,1);
                    foreach (var f in pile.Elements[0].Children!.SelectMany(e=>e.FacesResolved!).Where(f=>f!=null))
                        pile.Textures[f.Texture]=blockTextures.GetProperty(f.Texture).GetProperty("base").GetString()!;
                }
                else pile=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(Path.Combine(game,
                    "assets/survival/shapes",native[path]+".json")))!;
                // Supply resolved map indices directly without a live ClientMain.
                static void ResolveMaps(ShapeElement part)
                {
                    part.ClimateColorMap=part.SeasonColorMap=null;
                    if (part.Children!=null) foreach (var child in part.Children) ResolveMaps(child);
                }
                if (blockMaterial!=null) foreach (var part in pile.Elements) ResolveMaps(part);
                tess.TesselateShape(path,pile,out var mesh,new Tile(pile),
                    climateColorMapId:(byte)(blockMaterial==null?0:1),seasonColorMapId:(byte)(blockMaterial==null?0:2));
                check(BonfireEntity.Usable(mesh),path+" source mesh budget");
                if (path=="stick") mesh.Rotate(0,19*GameMath.DEG2RAD,0);
                int original=mesh.VerticesCount;
                if (kind==PileKind.Straw)
                    foreach (string key in new[]{"strawscorched","strawblack","strawhot","ashes"})
                    {
                        var location=new AssetLocation(blockTextures.GetProperty(key).GetProperty("base").GetString()!);
                        pile.Textures[key]=location;
                        if (location.Domain=="betterbonfires")
                            check(File.Exists(Path.Combine(root,"assets/betterbonfires/textures",location.Path+".png")),
                                "packaged straw surface "+location);
                    }
                var piece=display[(path,stage)]=FuelPiece.Prepare(mesh,path,kind,sculpted,new Tile(pile));
                var originalUv=mesh.Uv[..mesh.UvCount];
                var originalTextures=mesh.TextureIndices[..mesh.TextureIndicesCount];
                if (piece.Loose) check(mesh.VerticesCount<=original &&
                    mesh.RenderPassesAndExtraBits.Take(mesh.RenderPassCount).All(x=>x==(short)EnumChunkRenderPass.OpaqueNoCull),
                    "native plant with double sided pass "+path);
                List<MeshData> whole=[];
                BonfireEntity.StackFuel(whole,Design.All["tripod"],0,null,piece,9,17,7.2f,stage);
                check(whole.All(m=>m.VerticesCount==mesh.VerticesCount) &&
                    mesh.Uv.AsSpan(0,mesh.UvCount).SequenceEqual(originalUv) &&
                    mesh.TextureIndices.AsSpan(0,mesh.TextureIndicesCount).SequenceEqual(originalTextures),
                    "native geometry and cached UVs throughout the pile "+path);
                if (kind==PileKind.Straw && stage is >=1 and <=4)
                {
                    var names=pile.Textures.Keys.ToArray();
                    var tiles=whole.SelectMany(m=>m.TextureIndices.Take(m.TextureIndicesCount)
                        .Select(t=>names[m.TextureIds[t]-1])).ToList();
                    check(tiles.Contains(stage<3?"strawscorched":"strawblack") &&
                        (stage<3 || tiles.Contains("strawhot")) && (stage<4 || tiles.Contains("ashes")) &&
                        whole.All(m=>m.Uv.Take(m.UvCount).All(v=>v>=0 && v<=1)),
                        "straw changes atlas surfaces through stage "+stage+" "+path);
                    if (stage>=3) check(tiles.All(t=>t is "strawscorched" or "strawblack" or "strawhot" or "ashes"),
                        "no unburned straw or twine on char");
                }
                else check(whole.All(m=>m.Uv.Take(m.UvCount).SequenceEqual(originalUv)),"unmodified native UVs "+path);
                if (stage>=2)
                    check(whole.All(m=>m.ClimateColorMapIds.All(x=>x==0) && m.SeasonColorMapIds.All(x=>x==0)),
                        "no seasonal tint on char "+path);
                if (stage>0 && kind is not (PileKind.Wax or PileKind.Straw))
                    check(whole.All(m=>!m.Rgba.SequenceEqual(mesh.Rgba) || m.Flags.Any(f=>(f&255)>0)),
                        "heat reaches all layers "+path);
                if (stage==4 && kind!=PileKind.Wax)
                    check(whole.All(m=>m.Flags.Any(f=>(f&255)>0)),"distributed glow "+path);
                if (stage==0)
                {
                    if (piece.Loose)
                    {
                        List<MeshData> Arrange(int seed)
                        {
                            List<MeshData> pile=[];
                            BonfireEntity.StackFuel(pile,Design.All["tripod"],0,null,piece,9,seed,7.2f,0);
                            return pile;
                        }
                        var one=Arrange(7);
                        check(one.Zip(Arrange(7)).All(pair=>pair.First.xyz.SequenceEqual(pair.Second.xyz)) &&
                            !one[0].xyz.SequenceEqual(Arrange(43)[0].xyz),"stable scattered pile "+path);
                        check(one.Select(m=>BonfireEntity.Extents(m).Origin.Y).Distinct().Count()>=Math.Min(6,one.Count),
                            "organic piles settle individually "+path);
                    }
                    float previousHeight=0;
                    for (int amount=1;amount<=64;amount++)
                    {
                        List<MeshData> row=[];
                        var top=BonfireEntity.StackFuel(row,Design.All["tripod"],0,null,piece,amount,17,7.2f,0);
                        check(top+.001f>=previousHeight,path+" nondecreasing pile "+amount);
                        previousHeight=top;
                    }
                }
                foreach (var layout in new[]{Design.All["tripod"],Design.All["kiln"],Design.All["beacon"]})
                {
                    int previous=0;
                    foreach (int units in new[]{0,1,2,3,4,5,8,9,16,32,64,2048})
                    {
                        List<MeshData> placed=[];
                        var cold=display[(path,stage)];
                        for (int cell=0;cell<layout.Capacity;cell++)
                        {
                            float limit=layout.Seats[cell][1]-.16f;
                            int first=placed.Count;
                            float top=BonfireEntity.StackFuel(placed,layout,cell,stage>0?piece:null,cold,units,
                                17+cell*83,limit,stage);
                            check(top<=limit+.0001f && placed.Skip(first).All(m=>
                            {
                                var (bottom,size)=BonfireEntity.Extents(m);
                                return bottom.Y>=0 && 16*(bottom.Y+size.Y)<=limit+.001f &&
                                    Math.Abs(16*bottom.X-8-layout.Cells[cell][0])+size.X*8<7.1f &&
                                    Math.Abs(16*bottom.Z-8-layout.Cells[cell][2])+size.Z*8<7.1f;
                            }),path+" centred and below station "+layout.Id+"/"+units);
                        }
                        int hot=stage>0?1:0;
                        check(placed.Count==cold.VisibleCount(units)+hot &&
                            placed.Skip(hot).Sum(m=>m.VerticesCount)<=FuelPiece.VertexBudget,"shared display budget "+path+"/"+units);
                        if (units<=9 && cold.VisibleCount(units)==units)
                            check(placed.Count==units+hot && (units==0 || placed.Count>previous),"individual units "+path);
                        if (hot>0 && placed.Count>1)
                        {
                            var (bottom,height)=BonfireEntity.Extents(placed[0]);
                            check(Math.Abs(BonfireEntity.Extents(placed[1]).Origin.Y-bottom.Y-height.Y*piece.Support)<.0001f,
                                "cold layer sits on burning portion "+path);
                        }
                        previous=placed.Count;
                    }
                }
            }
        }
        List<MeshData> mixed=[];
        BonfireEntity.StackFuel(mixed,Design.All["tripod"],0,display[("peatbrick",3)],display[("drygrass",0)],9,17,4,4);
        check(mixed.Count==1+display[("drygrass",0)].VisibleCount(9) &&
            mixed.All(m=>m.Flags.Any(v=>(v&255)>0)) && mixed.Skip(1).All(m=>m.VerticesCount==mixed[1].VerticesCount),
            "mixed fuel types share a burning bed");
        Dictionary<string,string> fuels=new()
        {
            ["item/resource/haybundle"]="drygrass", ["item/resource/thatch"]="thatch",
            ["item/resource/cattails-bundle"]="cattailtops", ["item/resource/papyrus-bundle"]="papyrustops",
            ["item/resource/plantdebris-leafy"]="plantdebris-leafy", ["item/resource/flaxfibers"]="flaxfibers",
            ["item/resource/beeswax"]="beeswax", ["item/resource/rope"]="rope",
            ["item/oakbark"]="oakbark", ["item/plank"]="plank-oak", ["item/firewood"]="agedfirewood",
            ["block/wood/crate/label-paper"]="paper", ["block/peatbrick"]="modded-peat"
        };
        int faces=0;
        string[] vanillaShapes = ["block/clay/pot-opened-empty","block/clay/pot-part-lid",
            "block/wood/firepit/construct1-normal","block/wood/firepit/construct2-normal",
            "block/wood/firepit/construct3-normal","block/wood/firepit/construct4-normal",
            "item/stick","item/ore/ungraded/charcoal",..fuels.Keys];
        foreach (var id in Design.All.Keys.Concat(vanillaShapes))
        {
            bool vanilla = !Design.All.ContainsKey(id);
            var file = vanilla ? Path.Combine(game,"assets/survival/shapes",id+".json")
                : Path.Combine(root,"assets/betterbonfires/shapes/block/bonfire",id+".json");
            var source=JsonConvert.DeserializeObject<Shape>(File.ReadAllText(file))!;
            var tile=new Tile(source);
            var copy=source.Clone();
            int TestMesh(string name,Shape sh,Tile? textures=null)
            {
                tess.TesselateShape(name,sh,out var mesh,textures??tile);
                int n=mesh.VerticesCount;
                check(n>0 && n%4==0 && mesh.IndicesCount==n/4*6, name+" indices");
                check(mesh.xyz.Take(3*n).All(float.IsFinite), name+" positions");
                check(mesh.Uv.Take(2*n).All(v=>v>=0 && v<=1), name+" UV outside tile");
                return n/4;
            }

            int count=TestMesh(id,copy);
            if (fuels.TryGetValue(id,out string? code))
            {
                tess.TesselateShape(id,source,out var model,tile);
                var originalColor=model.Rgba.ToArray();
                var invalid=model.Clone();
                invalid.xyz[0]=float.NaN;
                check(!BonfireEntity.Usable(invalid),"invalid modded mesh rejected");
                invalid.VerticesCount=16385;
                check(!BonfireEntity.Usable(invalid),"oversized modded mesh rejected");
                foreach (string layout in new[]{"tripod","beacon","kiln"})
                {
                    var plan=Design.All[layout];
                    List<MeshData> cold=[],hot=[];
                    var piece=FuelPiece.Prepare(model.Clone(),code,PileKind.Original);
                    float start=BonfireEntity.StackFuel(cold,plan,0,piece,null,0,17,plan.Seats[0][1],0);
                    float top=BonfireEntity.StackFuel(hot,plan,0,piece,null,0,17,plan.Seats[0][1],5);
                    List<MeshData> reserve=[];
                    BonfireEntity.StackFuel(reserve,plan,0,null,piece,9,17,plan.Seats[0][1],0);
                    check(reserve.Count==(piece.VisibleCount(9)+plan.Capacity-1)/plan.Capacity && reserve.All(m=>
                        m.Rgba.Take(m.RgbaCount).SequenceEqual(originalColor.Take(m.RgbaCount))),code+" native reserve shape and colour");
                    check(start>0 && top<=plan.Seats[0][1] && top>0,code+" bed and vessel height");
                    check(cold.Count==hot.Count && cold.All(m=>m.VerticesCount==model.VerticesCount &&
                        m.Uv.Take(m.VerticesCount*2).SequenceEqual(model.Uv.Take(m.VerticesCount*2))),code+" source geometry and texture");
                    check(hot.Any(m=>!m.Rgba.Take(m.RgbaCount).SequenceEqual(originalColor.Take(m.RgbaCount))) &&
                        originalColor.SequenceEqual(model.Rgba),code+" scorch on copies only");
                    check(hot.Concat(cold).All(m=>Enumerable.Range(0,m.VerticesCount).All(v=>
                        m.xyz[3*v+1]>=0 && m.xyz[3*v+1]*16<=plan.Seats[0][1] &&
                        Math.Abs(m.xyz[3*v]*16-8-plan.Cells[0][0])<7 && Math.Abs(m.xyz[3*v+2]*16-8-plan.Cells[0][2])<7)),
                        code+" finite and centred under station "+layout);
                    check(hot.Count==1 && top<start,"single settling mod fuel "+code);
                }
            }
            if (vanilla) continue;
            if (id.StartsWith("ash"))
            {
                var debris=source.Elements.Single(e=>e.Name=="AshAndCoals").Children!;
                var reduced=BonfireEntity.CompactAsh(debris);
                check(reduced.Length<=55 && reduced.Length<debris.Length &&
                    reduced.Any(p=>p.Name!.StartsWith("OldScorch")),"spent bed geometry "+id);
                foreach (var group in source.Elements.Where(g=>g.Name is "AshAndCoals" or "Fuel1"))
                {
                    var part=group.Clone();
                    if (part.Name=="AshAndCoals") part.Children=reduced;
                    var bedShape=source.Clone();
                    bedShape.Elements=[part];
                    tess.TesselateShape(id,bedShape,out var restored,recovered);
                    check(restored.TextureIds.All(t=>t==8) && restored.TextureIndicesCount==restored.VerticesCount/4,
                        "cold and ember residue atlas fallback "+id);
                }
            }
            if (id=="beacon")
            {
                for (int logs=1;logs<=12;logs++)
                {
                    var lean=BonfireEntity.LeanTo(source,logs);
                    check(lean.Elements[0].Children!.Length==logs,"add one sloped log "+logs);
                    TestMesh("lean-to "+logs,lean);
                }
            }
            faces+=count;
            foreach (var fuel in Fuel.All.Where(f=>f.Shape==id))
            {
                var material=source.Clone();
                var pieces=material.Elements.Single(e=>e.Name=="Fuel1").Children!;
                var original=source.Elements.Single(e=>e.Name=="Fuel1").Children!;
                var face=original[0].FacesResolved!.First(f=>f!=null);
                string texture=face.Texture;
                var group=material.Elements.Single(e=>e.Name=="Fuel1");
                pieces=group.Children=BonfireEntity.DressFuel(pieces,fuel,3);
                var dressed=pieces.SelectMany(e=>e.FacesResolved!).Where(f=>f!=null).ToArray();
                check(face.Texture==texture,"original shape preserved "+fuel.Id);
                int changed=dressed.Count(f=>id=="roast" ? f.Texture=="ember" && f.Glow>=190 :
                    f.Texture==(id=="kiln" ? "bituminous" : "charred"));
                check(changed>0 && changed<dressed.Length,"partial ember or charring "+fuel.Id);
                if (id!="roast")
                {
                    check(pieces.Length>=5*original.Length,"subdivided fuel "+fuel.Id);
                    check(dressed.Any(f=>f.Texture=="ember" && f.Glow>0),"exposed core "+fuel.Id);
                    check(dressed.Select(f=>f.Texture).Distinct().Count()>=3,"varied scorch "+fuel.Id);
                }
                string Pattern(int stage,int seed) => string.Join(',',BonfireEntity.DressFuel(
                    original.Select(e=>e.Clone()).ToArray(),fuel,stage,seed)
                    .SelectMany(p=>p.FacesResolved!).Where(f=>f!=null).Select(f=>f.Texture+f.Glow));
                check(Pattern(3,1)==Pattern(3,1) && Pattern(3,1)!=Pattern(3,2),"stable local variation "+fuel.Id);
                check(Pattern(1,1)!=Pattern(4,1) && Pattern(5,1).Contains("ashes"),"burn stages "+fuel.Id);
                material.Textures=new(source.Textures);
                foreach (var name in dressed.Select(f=>f.Texture).Distinct())
                {
                    check(blockTextures.TryGetProperty(name,out _),"registered bed texture "+name);
                    material.Textures[name]=blockTextures.GetProperty(name).GetProperty("base").GetString()!;
                }
                material.Elements=material.Elements.Where(e=>e.Name=="Fuel1").ToArray();
                TestMesh("burning "+fuel.Id,material,new Tile(material));
            }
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
