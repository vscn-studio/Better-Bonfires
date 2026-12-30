using System.Text.Json;

namespace BetterBonfires.Core;

public sealed record Design(string Id, string Fuel, string? Ash, int Length, int Width, int Layers,
    int Rack, int Stones, float[][] Cells, float[][] Seats, string[] Kinds)
{
    public static readonly IReadOnlyDictionary<string, Design> All = Load();

    static Dictionary<string, Design> Load()
    {
        using var stream = typeof(Design).Assembly.GetManifestResourceStream("BetterBonfires.Layouts")!;
        var rows = JsonSerializer.Deserialize<Design[]>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        return rows.ToDictionary(r => r.Id);
    }

    public int Capacity => Cells.Length;

    // Radiant warmth across the footprint is independent of the stone ring.
    public int WarmthPercent => Id switch
    {
        "hearth" or "mess" => 15,
        "kiln" => 30,
        "beacon" => 50,
        _ => 0
    };

    public const int NativeRingPercent = 30;
    public const int EdgingPercent = 20;
    public const int HeatingPercent = 25, CruciblePercent = 50;
    float Coverage(int stones) => Stones<=0 ? 0 : Math.Clamp(stones,0,Stones)/(float)Stones;
    public float FuelDurationFactor(int stones) => 1 + EdgingPercent / 100f * Coverage(stones);
    public static float HeatingBonus(bool crucible) => (crucible ? CruciblePercent : HeatingPercent)/100f;
    public float HeatingFactor(int stones,bool crucible=false) => 1 + HeatingBonus(crucible)*Coverage(stones);
    public float HeatFactor => 1 + WarmthPercent / 100f;
    public int RadiusX => Length > 18 ? 1 : 0;
    public int RadiusZ => Width > 18 ? 1 : 0;
    public int BuildCost => Capacity switch { 1 => 4, 2 => 6, 3 => 8, _ => 12 };
    public string VariantId(int turns) => RadiusX != RadiusZ && (turns & 1) != 0 ? Id+"ns" : Id;
    public static (float X, float Z) Rotate(float x, float z, int turns) => (turns & 3) switch
    {
        1 => (z,-x), 2 => (-x,-z), 3 => (-z,x), _ => (x,z)
    };

    public int NearestSeat(float x, float z, int turns)
    {
        (x,z)=Rotate(x,z,-turns);
        int nearest=0;
        float best=float.PositiveInfinity;
        for(int i=0;i<Capacity;i++)
        {
            float dx=Seats[i][0]-x, dz=Seats[i][2]-z;
            float distance=dx*dx+dz*dz;
            if(distance<best) { best=distance; nearest=i; }
        }
        return nearest;
    }

    public bool CanHang(int index) => Kinds[index] == "pot";
    public static string AshShape(string ash) => ash == "mixed" ? "ashfall" : "ash_" + ash;
}

// Profiles describe the bed and effects. The stack itself supplies burn time
// and temperature, including for fuels registered by other mods.
public sealed record Fuel(string Id, string Shape, float Flames, float Smoke, float Sparks, string Ash, string? Texture=null)
{
    public static readonly Fuel Twigs = new("stick", "tripod", 1f, .7f, 1.4f, "drift");
    public static readonly Fuel Logs = new("wood", "hearth", 1f, 1f, 1f, "mixed");
    public static readonly Fuel Charcoal = new("charcoal", "roast", .42f, .28f, .5f, "char", "charcoal");
    public static readonly Fuel Powder = new("powder","roast",.37f,.44f,.85f,"char","charcoaldust");
    public static readonly Fuel Peat = new("peat", "kiln", .7f, 1.4f, .6f, "deep");
    public static readonly Fuel Brush = new("brush","tripod",1.25f,1.1f,1.65f,"drift","straw");
    public static readonly Fuel Lignite = new("lignite","roast",.8f,1.5f,.65f,"deep","lignite");
    public static readonly Fuel Coal = new("coal","roast",.68f,1.25f,.7f,"char","bituminous");
    public static readonly Fuel Anthracite = new("anthracite","roast",.35f,.4f,.45f,"char","anthracite");
    public static readonly Fuel Coke = new("coke","roast",.32f,.23f,.55f,"char","coke");
    public static readonly Fuel Contaminated = new("contaminated","roast",.55f,1.6f,.55f,"deep","contaminated");
    public static readonly IReadOnlyList<Fuel> All = [Twigs,Logs,Charcoal,Powder,Peat,Brush,Lignite,Coal,Anthracite,Coke,Contaminated];
    static readonly IReadOnlyDictionary<string,Fuel> Profiles=All.ToDictionary(f=>f.Id);

    public static bool IsStraw(string path)
    {
        int suffix=path.IndexOf('-');
        var name=path.AsSpan(0,suffix<0 ? path.Length : suffix);
        return name is "drygrass" or "grassbundle" or "drygrassbundle" or "hay" or "haybundle" or
            "haybale" or "thatch" or "straw" or "strawbundle";
    }
    public static Fuel? ById(string id) => Profiles.GetValueOrDefault(id);

    public static Fuel? Find(string? code) => code switch
    {
        "game:stick" => Twigs, "game:firewood" or "game:firewood-aged" => Logs,
        "game:charcoal" => Charcoal, "game:peatbrick" => Peat,
        "game:ore-lignite" => Lignite, "game:ore-bituminouscoal" => Coal,
        "game:ore-anthracite" => Anthracite, "game:coke" => Coke,
        "game:coal-contaminated" => Contaminated,
        "game:powder-charcoal" => Powder,
        "game:drygrass" or "game:thatch" or "game:plantdebris-leafy" or "game:cattailtops" or "game:papyrustops" => Brush,
        _ => null
    };

    public static Fuel Profile(string code,int temperature,float seconds)
    {
        if (Find(code) is { } known) return known;
        var path=code.AsSpan(code.IndexOf(':')+1);
        if (Supplement(path.ToString()) is { } fuel) return fuel.Profile;
        if (path.StartsWith("peat")) return Peat;
        if (path.Contains("charcoal",StringComparison.Ordinal)) return Charcoal;
        if (temperature>=1000 || path.Contains("coal",StringComparison.Ordinal)) return Coal;
        if (path.StartsWith("plank") || path.StartsWith("log-")) return Logs;
        return seconds<=5 ? Brush : seconds<=12 ? Twigs : Logs;
    }

    // Local estimates for unclassified materials. A powder is only fuel
    // when the actual material is carbon. Never change global item data.
    public static (Fuel Profile,int Temperature,float Seconds)? Supplement(string path) => path switch
    {
        "powder-charcoal" or "charcoalpowder" or "charcoaldust" or "dust-charcoal" or "charcoal-dust"
            or "charcoal-powder" or "groundcharcoal" or "powder-carbon" or "carbondust" => (Powder,1100,24),
        "powder-coal" or "dust-coal" or "coaldust" or "coal-dust" or "coalpowder" or "coal-powder"
            or "powder-bituminouscoal" or "powder-anthracite" or "powder-coke" => (Powder,1050,30),
        "peatdust" or "powder-peat" or "peat-dry" => (Peat,750,12),
        "sawdust" or "woodchips" or "woodshavings" or "wooddust" or "shavings" or "bark" or "oakbark"
            or "kindling" or "twigs" or "twig" => (Twigs,600,5),
        "flaxfibers" or "flaxtwine" or "papyrustops" or "cattailtops" or "drygrass" or "thatch"
            or "straw" or "hay" or "dryreed" or "plantdebris-leafy" or "dryrushes" => (Brush,550,4),
        "paper" or "paper-parchment" or "parchment" or "pulp-wood" or "pulp-linen" => (Brush,400,2),
        "rope" or "linen" or "linencloth" or "cloth" => (Brush,550,9),
        "beeswax" or "wax" or "candle" => (Brush,500,16),
        "fat" => (Brush,400,30),
        _ when path.StartsWith("cloth-",StringComparison.Ordinal) => (Brush,550,9),
        _ when path.StartsWith("bark-",StringComparison.Ordinal) || path.StartsWith("woodchips-",StringComparison.Ordinal)
            || path.StartsWith("sawdust-",StringComparison.Ordinal) => (Twigs,600,5),
        _ => null
    };
}
