using BetterBonfires.Core;

namespace BetterBonfires.Application;

public sealed class Fire
{
    public const double EmberHours = 2;
    public float Remaining { get; private set; }
    public float Duration { get; private set; }
    public double EmberUntil { get; private set; }
    public float Temperature { get; private set; } = 20;
    public float Peak { get; private set; }
    public Fuel? Active { get; private set; }
    public string? Residue { get; private set; }
    public bool Lit => Remaining > 0;
    public bool Hot => Lit || EmberUntil > 0;
    public string Phase => Lit ? "lit" : Hot ? "embers" : "cold";
    public float Heat => Lit ? 10 : Hot ? .25f : 0;

    public void Restore(string fuel, string? residue, float remaining, double emberUntil, float temperature, float peak, float duration)
    {
        Active = fuel is "stick" or "wood" or "charcoal" or "peat" ? Fuel.ById(fuel) : null;
        Residue = residue is "char" or "mixed" or "deep" or "drift" ? residue : null;
        Remaining = Active == null ? 0 : Math.Max(0, remaining);
        Duration = Lit ? Math.Max(Remaining,duration) : 0;
        EmberUntil = Lit || Active == null ? 0 : Math.Max(0,emberUntil);
        Temperature = Math.Clamp(temperature, 20, 2000);
        Peak = Math.Clamp(peak, 0, 2000);
    }

    public bool Ignite(Fuel fuel, float seconds, float peak)
    {
        if (Lit || seconds <= 0 || peak <= 0) return false;
        Active = fuel;
        Remaining = Duration = seconds;
        Peak = peak;
        EmberUntil = 0;
        Residue = fuel.Ash;
        return true;
    }

    public bool SavingFuel(bool idle) => idle && Math.Abs(Temperature-Peak)<50;

    public void Tick(float dt, double hours, bool idle, float durationFactor=1)
    {
        if (Lit)
        {
            // Store raw fuel seconds. Removing a stone immediately removes its
            // efficiency bonus without changing progress on the current charge.
            Remaining = Math.Max(0, Remaining - dt / (durationFactor * (SavingFuel(idle) ? 4 : 1)));
            if (!Lit) EmberUntil = hours + EmberHours;
        }
        else if (hours >= EmberUntil) EmberUntil = 0;
        if (Lit) Temperature=Approach(Temperature,Peak,dt);
    }

    // The native hearth attempts its next charge before it starts cooling.
    public void Cool(float dt)
    {
        if (!Lit) Temperature=Approach(Temperature,20,dt);
    }

    public void Quench()
    {
        EmberUntil = 0;
        Duration = Remaining = Peak = 0;
        Temperature = 20;
    }

    public static float Approach(float from, float to, float dt)
    {
        float distance = Math.Abs(to-from);
        float change = dt + dt * (distance/28);
        return distance<1 || distance<=change ? to : from+MathF.CopySign(change,to-from);
    }

    // Like the firepit, a whole stack shares one heat input. A pot counts as
    // one stack and takes the temperature of its coldest ingredient.
    public static float HeatInput(float current,float furnace,float dt,float threshold,int count,int cap)
    {
        if (current>=furnace || count<1) return current;
        float step = dt*(1+Math.Clamp((furnace-current)/30,0,1.6f));
        if (current>=threshold) step/=11;
        float next=(Approach(current,furnace,step)+(count-1)*current)/count;
        return cap>0 ? Math.Min(cap,next) : next;
    }

    public static float Cook(float progress, float dt, float temperature, float threshold, float seconds)
    {
        if (threshold <= 0 || seconds <= 0) return 0;
        if (temperature < threshold) return Math.Max(0,progress-1/seconds);
        return Math.Min(1,progress + dt * Math.Clamp((int)(temperature/threshold),1,30) / seconds);
    }

    public static float Simmer(float temperature) => Math.Clamp((temperature-50)/50,0,1);
}
