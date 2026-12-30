using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace BetterBonfires;

// Bind only the public Cook UI extension API. The proxy lets a server or
// client without Cook UI load every type without resolving CookUi.dll.
internal class CookUiCompat : DispatchProxy
{
    const string StationId="betterbonfires:bonfire";
    ConstructorInfo constructor=null!;

    internal static void Connect(ICoreClientAPI api)
    {
        if (!api.ModLoader.IsModEnabled("cookui")) return;
        try
        {
            var system=api.ModLoader.GetModSystem("CookUi.CookUiModSystem") ??
                throw new MissingMemberException("CookUiModSystem");
            Register(api,system);
        }
        catch (Exception e)
        {
            api.Logger.Warning("[betterbonfires] Cook UI registration failed: {0}",e.GetBaseException().Message);
        }
    }

    internal static CookUiCompat Register(ICoreClientAPI api,ModSystem system)
    {
        var type=system.GetType();
        Type Contract(string name) => type.Assembly.GetType("CookUi."+name,true)!;
        var station=(CookUiCompat)Create(Contract("ICookingStation"),typeof(CookUiCompat));
        station.constructor=Contract("StationContents").GetConstructor([typeof(ItemStack),typeof(IReadOnlyList<ItemSlot>)])
            ?? throw new MissingMethodException("StationContents");
        var source=Contract("CookingRecipeSource").GetMethod("Vanilla",[typeof(ICoreClientAPI)])?.Invoke(null,[api])
            ?? throw new MissingMethodException("CookingRecipeSource.Vanilla");
        type.GetMethod("RegisterStation")!.Invoke(system,[station]);
        type.GetMethod("RegisterRecipeSource")!.Invoke(system,[StationId,source]);
        return station;
    }

    protected override object? Invoke(MethodInfo? method,object?[]? args) => method?.Name switch
    {
        "get_Id" => StationId,
        "get_Title" => Lang.Get("cookui:panel-title"),
        "GetContents" when args?[0] is CookingDialog dialog => dialog.CurrentPot(this),
        _ => null
    };

    internal object Contents(ItemStack pot,ItemSlot[] slots) => constructor.Invoke([pot,slots]);
}

// Owned by the open dialog, never by the globally registered station.
internal sealed class PotSelection
{
    ItemSlot[]? candidate;
    long since;
    ItemStack? lastPot;
    object? lastContents;

    internal object? Read(CookUiCompat station,(ItemStack Container,ItemSlot[] Slots)? pot,long now)
    {
        // Cook UI 0.0.9 can expand the entire recipe catalogue for an
        // empty pot. Ignore empty pots and brief sweeps across other rows.
        if (pot is not { } current || Array.TrueForAll(current.Slots,s=>s.Empty))
        {
            candidate=null;
            lastPot=null;
            return lastContents=null;
        }
        if (candidate!=current.Slots)
        {
            candidate=current.Slots;
            since=now;
            lastPot=null;
            lastContents=null;
        }
        if (now-since<200) return null;
        if (lastPot!=current.Container)
        {
            lastContents=station.Contents(current.Container,current.Slots);
            lastPot=current.Container;
        }
        return lastContents;
    }
}
