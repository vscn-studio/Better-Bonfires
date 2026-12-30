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

    // Extra radiant heat is shared across the entire footprint. The furnace
    // and the individual cooking stations keep the vanilla temperature curve.
    public int WarmthPercent => Id switch
    {
        "hearth" or "mess" => 15,
        "kiln" => 30,
        "beacon" => 50,
        _ => 0
    };

    public const int NativeRingPercent = 30;
    public const int EdgingPercent = 20;
    public float FuelDurationFactor(int stones) => Stones<=0 ? 1 :
        1 + EdgingPercent / 100f * Math.Clamp(stones,0,Stones) / Stones;
    public float HeatFactor => 1 + WarmthPercent / 100f;
    public int RadiusX => Length > 18 ? 1 : 0;
    public int RadiusZ => Width > 18 ? 1 : 0;
    public int FuelLimit => Math.Min(32, 4 * Layers * Capacity);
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

public sealed record Fuel(string Id, string Shape, float Flames, float Smoke, float Sparks, string Ash)
{
    public static Fuel? Find(string? code) => code switch
    {
        "game:stick" => Twigs, "game:firewood" => Logs,
        "game:charcoal" => Charcoal, "game:peatbrick" => Peat, _ => null
    };
    public static readonly Fuel Twigs = new("stick", "tripod", 1f, .7f, 1.4f, "drift");
    public static readonly Fuel Logs = new("wood", "hearth", 1f, 1f, 1f, "mixed");
    public static readonly Fuel Charcoal = new("charcoal", "roast", .42f, .28f, .5f, "char");
    public static readonly Fuel Peat = new("peat", "kiln", .7f, 1.4f, .6f, "deep");
    public static Fuel ById(string id) => id switch
    {
        "stick" => Twigs, "charcoal" => Charcoal, "peat" => Peat, _ => Logs
    };
}
