using BetterBonfires.Application;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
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
            obj.GetMeltingDuration(Api.World,ingredients,input),HeatLimit(stack),IsPot(stack));
    }

    int HeatLimit(ItemStack stack) => Math.Max(
        stack.Collectible.GetCombustibleProperties(Api.World,stack,null)?.MaxTemperature ?? 0,
        stack.ItemAttributes?["maxTemperature"].AsInt() ?? 0);

    float InputTemperature(int i)
    {
        var stack=Input(i).Itemstack;
        if (stack==null) return 0;
        if (!IsPot(stack)) return stack.Collectible.GetTemperature(Api.World,stack);
        float min=float.PositiveInfinity;
        for (int j=0;j<4;j++)
        {
            var food=inventory[4+6*i+j].Itemstack;
            if (food!=null) min=Math.Min(min,food.Collectible.GetTemperature(Api.World,food));
        }
        return float.IsPositiveInfinity(min) ? 0 : min;
    }

    void HeatOutput(ItemStack? stack,float dt)
    {
        if (stack?.ItemAttributes?["allowHeating"].AsBool()!=true) return;
        float current=stack.Collectible.GetTemperature(Api.World,stack);
        if (current>=fire.Temperature) return;
        float next=Fire.Approach(current,fire.Temperature,2*dt);
        int cap=HeatLimit(stack);
        stack.Collectible.SetTemperature(Api.World,stack,cap>0 ? Math.Min(cap,next) : next);
    }

    bool CanCook(int n,Ingredients ingredients)
    {
        var stack=Input(n).Itemstack;
        if (stack==null) return false;
        var output=Output(n);
        if (IsPot(stack))
        {
            if (!output.Empty || !HasRack || !Layout.CanHang(n)) return false;
            var pot=(BlockCookingContainer)stack.Collectible;
            var recipe=pot.GetMatchingCookingRecipe(Api.World,pot.GetCookingStacks(ingredients,false),out int servings);
            // CooksInto recipes keep contents in the input and need a different
            // inventory contract. This bed accepts meals and direct roasts.
            return recipe is { CooksInto:null } && servings>0 &&
                servings<=pot.MaxServingSize;
        }
        return IsRoastable(stack) && stack.Collectible.CanSmelt(Api.World,ingredients,stack,output.Itemstack);
    }

    bool Cook(int n,float dt)
    {
        var input=Input(n);
        var output=Output(n);
        HeatOutput(output.Itemstack,dt);
        if (input.Empty) return false;
        var ingredients=IngredientsFor(n);
        var plan=plans[n] ??= ResolvePlan(n,ingredients);
        if (plan.Seconds<=0 || plan.Threshold<=0) return false;
        var stack=input.Itemstack;
        var obj=stack.Collectible;
        float current=InputTemperature(n);
        float temp=Fire.HeatInput(current,fire.Temperature,dt,plan.Threshold,stack.StackSize,plan.Cap);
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
        progress[n]=0;
        input.MarkDirty();
        output.MarkDirty();
        foreach (var slot in ingredients.Slots) slot.MarkDirty();
        return true;
    }
}
