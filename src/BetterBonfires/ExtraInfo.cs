using System.Reflection;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace BetterBonfires;

// Extra Info 2.2.1 patches BlockEntityFirepit only. Resolve its public
// formatter once per client and read the live config on each HUD request.
internal sealed class ExtraInfo
{
    readonly PropertyInfo config;
    readonly PropertyInfo enabled, fuel, bars, time;
    readonly Type properties;
    readonly MethodInfo format;
    readonly Dictionary<string,FieldInfo> fields;
    bool disabled;

    internal ExtraInfo(Type core)
    {
        config=core.GetProperty("Config") ?? throw new MissingMemberException("Config");
        PropertyInfo Option(string name) => config.PropertyType.GetProperty(name) ?? throw new MissingMemberException(name);
        enabled=Option("ShowFirepitProgress");
        fuel=Option("ShowFuelProgress");
        bars=Option("ShowProgressBars");
        time=Option("ShowRealTimeInfo");
        properties=core.Assembly.GetType("ExtraInfo.TimeBasedProgressBarProperties",true)!;
        fields=properties.GetFields().ToDictionary(f=>f.Name);
        format=core.Assembly.GetType("ExtraInfo.TimeFormatter",true)!
            .GetMethod("BuildTimeBlockPlusProgressBar",[typeof(ICoreAPI),properties,typeof(bool)])
            ?? throw new MissingMethodException("BuildTimeBlockPlusProgressBar");
    }

    internal static ExtraInfo? Connect(ICoreAPI api)
    {
        if (api.ModLoader.GetModSystem("ExtraInfo.Systems.Core") is not { } core) return null;
        try { return new ExtraInfo(core.GetType()); }
        catch (Exception ex)
        {
            api.Logger.Warning("[betterbonfires] Unsupported Extra Info version: {0}",ex.Message);
            return null;
        }
    }

    internal string? Describe(BonfireEntity fire,int seat)
    {
        if (disabled) return null;
        try
        {
            var settings=config.GetValue(null);
            if (settings==null || enabled.GetValue(settings) is not true) return null;
            bool showBars=bars.GetValue(settings) is true, showTime=time.GetValue(settings) is true;
            if (!showBars && !showTime) return null;
            var result=new StringBuilder();
            void Line(string key,string name,double total,double remaining,bool reverse,bool totalFuel)
            {
                if (total<=0 || (totalFuel && !showTime)) return;
                var args=Activator.CreateInstance(properties)!;
                fields["HeaderKey"].SetValue(args,Lang.Get("extrainfo:firepit-progress-"+key)+name);
                fields["HoursTotal"].SetValue(args,total);
                fields["HoursLeft"].SetValue(args,Math.Clamp(remaining,0,total));
                fields["IsRawSeconds"].SetValue(args,true);
                fields["ShowInGameTime"].SetValue(args,false);
                fields["ShowProgressBar"].SetValue(args,showBars && !totalFuel);
                fields["ShowRealTime"].SetValue(args,showTime);
                if (format.Invoke(null,[fire.Api,args,reverse]) is string { Length:>0 } line)
                    result.AppendLine(line);
            }
            if (!fire.WriteProgress(seat,fuel.GetValue(settings) is true,result,Line)) return null;
            return result.ToString();
        }
        catch (Exception ex)
        {
            disabled=true;
            fire.Api.Logger.Warning("[betterbonfires] Extra Info display disabled: {0}",ex.GetBaseException().Message);
            return null;
        }
    }
}

public sealed partial class BonfireEntity
{
    internal bool WriteProgress(int i,bool showFuel,StringBuilder result,Action<string,string,double,double,bool,bool> line)
    {
        var input=Input(i);
        var output=Output(i);
        bool described=false;
        if (!input.Empty)
        {
            var ingredients=IngredientsFor(i);
            if (CanCook(i,ingredients))
            {
                var stack=input.Itemstack;
                float duration=stack.Collectible.GetMeltingDuration(Api.World,ingredients,input);
                if (duration>0)
                {
                    int count=input.StackSize+output.StackSize;
                    if (count>1)
                        line("smeltable-total"," "+Lang.Get("{0}x {1}",count,stack.GetName()),
                            duration*count,duration*(input.StackSize-progress[i]),false,false);
                    line("smeltable-current"," "+stack.GetName(),duration,duration*(1-progress[i]),false,false);
                    described=true;
                }
            }
        }
        if (!described && (input.Itemstack ?? output.Itemstack) is { } item)
            result.AppendLine(item.GetName()+(item.StackSize>1 ? $" × {item.StackSize}" : ""));
        if (showFuel && fire.Lit)
        {
            float bonus=FuelDurationFactor*(fire.SavingFuel(Idle) ? 4 : 1);
            float seconds=Reserve.Itemstack?.Collectible.GetCombustibleProperties(Api.World,Reserve.Itemstack,Pos)?.BurnDuration ?? 0;
            float reserve=seconds*Reserve.StackSize;
            if (reserve>0)
                line("fuel-total","",(fire.Duration+reserve)*bonus,(fire.Remaining+reserve)*bonus,true,true);
            line("fuel-current","",fire.Duration*bonus,fire.Remaining*bonus,true,false);
            described=true;
        }
        return described;
    }
}
