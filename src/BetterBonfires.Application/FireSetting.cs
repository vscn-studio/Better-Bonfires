namespace BetterBonfires.Application;

public enum Fracture { None, Crack, Break }

// Temperatures are surface temperatures in Celsius. The thresholds and time
// constants are gameplay estimates for rock families, not material constants.
public sealed record RockProfile(int CrackAt,int BreakAt,float HeatingSeconds,bool Quartz=false)
{
    static readonly RockProfile Bedded=new(220,510,32);
    static readonly RockProfile Carbonate=new(300,650,40);
    static readonly RockProfile Sandstone=new(350,590,38,true);
    static readonly RockProfile Granite=new(400,740,48,true);
    static readonly RockProfile Dense=new(460,930,58);
    static readonly RockProfile Glass=new(260,600,34);
    static readonly RockProfile Porous=new(280,560,36);

    public static RockProfile? For(string? rock) => rock switch
    {
        "shale" or "slate" or "phyllite" or "claystone" => Bedded,
        "limestone" or "travertine" or "whitemarble" or "redmarble" or "greenmarble" => Carbonate,
        "sandstone" or "conglomerate" or "chert" => Sandstone,
        "granite" or "suevite" => Granite,
        "basalt" or "andesite" or "peridotite" or "kimberlite" => Dense,
        "obsidian" => Glass,
        "chalk" or "tuff" or "scoria" or "bauxite" => Porous,
        _ => null
    };
}

public sealed class RockHeat(RockProfile profile)
{
    public float Temperature { get; private set; }=20;
    public float Stress { get; private set; }
    public bool Ready => Temperature>=profile.CrackAt && Stress>=.12f;
    public bool CanSplit(bool cracked) => Temperature>=SplitThreshold(cracked) && Stress>=.45f;
    float SplitThreshold(bool cracked) => cracked ? profile.BreakAt*.77f : profile.BreakAt;

    // Effective fraction of radiant flux intercepted by the exposed face.
    // Include the rising plume above the bed. Apply attenuation to the fourth
    // power of absolute temperature, not directly to a Celsius reading.
    public static float Equilibrium(float fire,int horizontalSquared,int up,float heatFactor)
    {
        float view=(horizontalSquared,up) switch
        {
            (0,1)=>.63f, (0,2)=>.10f,
            (1,0)=>.26f, (1,1)=>.20f,
            (2,0)=>.075f, (2,1)=>.06f,
            _=>0
        };
        if (view==0 || fire<=20) return 20;
        const float ambient=293.15f;
        float hot=Math.Min(fire,1150)+273.15f;
        float background=ambient*ambient*ambient*ambient;
        float flux=background+Math.Min(.85f,view*heatFactor)*(hot*hot*hot*hot-background);
        return MathF.Sqrt(MathF.Sqrt(flux))-273.15f;
    }

    public void Tick(float target,float seconds)
    {
        float tau=target>Temperature ? profile.HeatingSeconds : 45;
        Temperature+=(target-Temperature)*(1-MathF.Exp(-seconds/tau));
        if (Temperature<profile.CrackAt)
        {
            Stress=Math.Max(0,Stress-seconds/100);
            return;
        }
        float severity=(Temperature-profile.CrackAt)/(profile.BreakAt-profile.CrackAt);
        // Expansion through the alpha/beta quartz transition promotes spalling.
        float rate=profile.Quartz && Temperature>=573 ? 1.55f : 1;
        Stress=Math.Min(1,Stress+seconds*(.16f+severity)*rate/50);
    }

    public Fracture Quench(float litres,float waterCelsius,bool cracked,double roll)
    {
        if (litres<=0 || !Ready) return Fracture.None;
        float shock=(Temperature-waterCelsius)*MathF.Sqrt(Math.Min(1,litres/5));
        float relative=Math.Clamp((shock-(profile.CrackAt-100))/(profile.BreakAt-profile.CrackAt),0,1);
        float chance=relative*(.28f+.66f*Stress);
        // A pre-existing crack lowers the energy needed for full separation.
        float limit=SplitThreshold(cracked);
        if (CanSplit(cracked) && shock>=limit-100)
        {
            float split=Math.Clamp((shock-limit+100)/275,0,1);
            if (roll<chance*split*(cracked ? 1 : .55f)) return Fracture.Break;
        }
        return !cracked && roll<chance ? Fracture.Crack : Fracture.None;
    }
}
