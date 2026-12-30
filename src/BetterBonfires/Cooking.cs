using BetterBonfires.Application;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    internal float FuelFraction => fire.FractionLeft(FuelCount);
    internal int PileStage => fire.Stage(FuelCount);
    internal float CookingFraction(int n) => progress[n];

    internal (ItemStack Container,ItemSlot[] Slots)? PotContents(int preferred)
    {
        for (int offset=0;offset<Layout.Capacity;offset++)
        {
            int i=(preferred+offset)%Layout.Capacity;
            if (Input(i).Itemstack is { Block:BlockCookingContainer } pot)
                return (pot,IngredientsFor(i).Slots);
        }
        return null;
    }

    internal string RecipeHint(int n)
    {
        var input=Input(n);
        if (input.Itemstack is not { } stack) return "";
        var ingredients=IngredientsFor(n);
        if (!Output(n).Empty && !CanCook(n,ingredients)) return Lang.Get("betterbonfires:collect-output");
        if (HasGrid(stack) && Array.TrueForAll(ingredients.Slots,s=>s.Empty))
            return Lang.Get("betterbonfires:add-ingredients");
        if (stack.Collectible is BlockCookingContainer pot)
            return pot.GetOutputText(Api.World,ingredients,input) ?? Lang.Get("betterbonfires:add-ingredients");
        if (stack.Collectible is BlockSmeltingContainer crucible)
            return crucible.GetOutputText(Api.World,ingredients,input) ?? Lang.Get("betterbonfires:add-ingredients");
        if (stack.Collectible is BlockCookedContainer or BlockSmeltedContainer) return stack.GetName();
        var props=stack.Collectible.GetCombustibleProperties(Api.World,stack,null);
        if (props?.SmeltedStack?.ResolvedItemstack is not { } result || props.SmeltedRatio<=0) return "";
        if (props.RequiresContainer) return Lang.Get("Can't smelt, requires smelting container (i.e. Crucible)");
        if (CanCook(n,ingredients)) return Lang.Get("firepit-gui-willcreate",stack.StackSize/props.SmeltedRatio,result.GetName());
        return props.SmeltingType==EnumSmeltType.Fire ? Lang.Get("Can't smelt, requires a kiln") : "";
    }

    // A station's ingredient slots are stable. Rebuild its recipe and thermal
    // limits only when its contents or rack change, and recheck before output.
    readonly record struct CookingPlan(float Threshold, float Seconds, int Cap, bool Pot);
    readonly CookingPlan?[] plans=new CookingPlan?[MaxCells];
    CookingPlan ResolvePlan(int n,Ingredients ingredients)
    {
        if (!CanCook(n,ingredients)) return default;
        var input=Input(n);
        var stack=input.Itemstack!;
        var obj=stack.Collectible;
        return new CookingPlan(obj.GetMeltingPoint(Api.World,ingredients,input),
            obj.GetMeltingDuration(Api.World,ingredients,input),HeatLimit(stack),HasGrid(stack));
    }

    int HeatLimit(ItemStack stack) => Math.Max(
        stack.Collectible.GetCombustibleProperties(Api.World,stack,null)?.MaxTemperature ?? 0,
        stack.ItemAttributes?["maxTemperature"].AsInt() ?? 0);

    float InputTemperature(int i)
    {
        var stack=Input(i).Itemstack;
        if (stack==null) return 0;
        if (!HasGrid(stack)) return stack.Collectible.GetTemperature(Api.World,stack);
        float min=float.PositiveInfinity;
        for (int j=0;j<4;j++)
        {
            var food=inventory[4+6*i+j].Itemstack;
            if (food!=null) min=Math.Min(min,food.Collectible.GetTemperature(Api.World,food));
        }
        return float.IsPositiveInfinity(min) ? 0 : min;
    }

    float HeatingStep(ItemStack stack,float dt) => dt*Layout.HeatingFactor(StoneCount,IsCrucible(stack));

    void Reheat(ItemStack? stack,float dt)
    {
        if (stack==null || stack.ItemAttributes?["allowHeating"].AsBool()!=true) return;
        float current=stack.Collectible.GetTemperature(Api.World,stack);
        if (current>=fire.Temperature) return;
        float next=Fire.Approach(current,fire.Temperature,2*HeatingStep(stack,dt));
        int cap=HeatLimit(stack);
        stack.Collectible.SetTemperature(Api.World,stack,cap>0 ? Math.Min(cap,next) : next);
    }

    bool CanCook(int n,Ingredients ingredients)
    {
        var stack=Input(n).Itemstack;
        if (stack==null) return false;
        var output=Output(n);
        if (HasGrid(stack) && !GridOpen(n)) return false;
        if (stack.Collectible.GetCombustibleProperties(Api.World,stack,null)?.RequiresContainer==true) return false;
        return stack.Collectible.CanSmelt(Api.World,ingredients,stack,output.Itemstack);
    }

    // The vanilla dirty-pot conversion casts the whole inventory to
    // InventorySmelting. Restrict the same conversion to this pot's slots.
    bool UnpackPot(ItemSlot input,Ingredients ingredients)
    {
        if (input.Itemstack?.Block is not BlockCookedContainer pot ||
            pot.Attributes?["isDirtyPot"].AsBool()!=true ||
            pot.Attributes["emptiedBlockCode"].AsString() is not { } code ||
            Api.World.GetBlock(AssetLocation.Create(code,pot.Code.Domain)) is not BlockCookingContainer empty) return false;
        int count=(int)(pot.GetQuantityServings(Api.World,input.Itemstack)+.001f);
        if (count>0)
        {
            if (!ingredients.Slots[0].Empty || pot.GetNonEmptyContents(Api.World,input.Itemstack).FirstOrDefault() is not { } content)
                return false;
            content.StackSize=count;
            ingredients.Slots[0].Itemstack=content;
            ingredients.Slots[0].MarkDirty();
        }
        input.Itemstack=new ItemStack(empty);
        input.MarkDirty();
        return true;
    }

    bool Cook(int n,float dt)
    {
        var input=Input(n);
        var output=Output(n);
        Reheat(output.Itemstack,dt);
        if (input.Empty) return false;
        var ingredients=IngredientsFor(n);
        if (UnpackPot(input,ingredients)) return true;
        var plan=plans[n] ??= ResolvePlan(n,ingredients);
        if (plan.Seconds<=0 || plan.Threshold<=0)
        {
            Reheat(input.Itemstack,dt);
            return false;
        }
        var stack=input.Itemstack;
        var obj=stack.Collectible;
        float current=InputTemperature(n);
        float temp=Fire.HeatInput(current,fire.Temperature,HeatingStep(stack,dt),plan.Threshold,stack.StackSize,plan.Cap);
        if (current!=temp)
        {
            if (plan.Pot)
            {
                foreach (var slot in ingredients.Slots)
                    if (slot.Itemstack is { } food) food.Collectible.SetTemperature(Api.World,food,temp);
            }
            else obj.SetTemperature(Api.World,stack,temp);
        }
        progress[n]=Fire.Cook(progress[n],dt,temp,plan.Threshold,plan.Seconds);
        if (progress[n]<1) return false;
        plans[n]=null;
        if (!CanCook(n,ingredients)) return false;
        obj.DoSmelt(Api.World,ingredients,input,output);
        UnpackPot(input,ingredients);
        progress[n]=0;
        input.MarkDirty();
        output.MarkDirty();
        foreach (var slot in ingredients.Slots) slot.MarkDirty();
        return true;
    }
}
