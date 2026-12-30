using BetterBonfires.Core;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    // Publish a complete snapshot. The particle worker must never touch
    // inventory slots or the meshes being rebuilt on the main thread.
    internal volatile FlameSource[] Emitters=[];

    void UpdateFlames(ReadOnlySpan<float> tops)
    {
        if (!fire.Lit || fire.Active==null)
        {
            Emitters=[];
            return;
        }
        var layout=Layout;
        bool tower=layout.Id=="beacon";
        var material=reserveModel ?? burningModel;
        var fuel=material?.Piece.Loose==true ? Fuel.Brush : material?.Profile ?? fire.Active;
        int seed=Pos.X*31+Pos.Y*7+Pos.Z*13;
        var sources=new FlameSource[layout.Capacity];
        for (int i=0;i<sources.Length;i++)
        {
            var cell=layout.Cells[i];
            var (x,z)=Design.Rotate(cell[0],cell[2],Turns);
            bool pot=IsVessel(Input(i).Itemstack) || IsVessel(Output(i).Itemstack) ||
                HasRack && IsRackContainer((Input(i).Itemstack ?? Output(i).Itemstack)?.Block);
            float spread=tower?2.55f:layout.Capacity>1?3.6f:4.15f;
            sources[i]=new FlameSource(x,z,tops[i],spread,pot,tower,fuel,PileStage,seed+i*917);
        }
        Emitters=sources;
    }
}

// All dimensions here use sixteenths of a block, like the bed meshes.
internal readonly record struct FlameSource(float X,float Z,float Top,float Spread,bool Pot,bool Tower,
    Fuel Fuel,int Stage,int Seed);

// The stock firepit uses short-lived billboard squares for fire, and cubes
// for sparks. Reuse its fire provider in the same async spawn slot. Other
// providers, including modded smoke and secondary effects, stay independent.
internal sealed class FirepitFlame
{
    readonly AdvancedParticleProperties original;
    readonly AdvancedParticleProperties working;
    internal int Index { get; }

    FirepitFlame(int index,AdvancedParticleProperties source)
    {
        Index=index;
        original=source;
        working=source.Clone();
    }

    internal static FirepitFlame? Find(AdvancedParticleProperties[] providers)
    {
        for (int i=0;i<providers.Length;i++)
        {
            var p=providers[i];
            if (p.ParticleModel==EnumParticleModel.Quad && (p.VertexFlags&255)>0 &&
                p.LifeLength.avg is >0 and <=.5f && p.HsvaColor[1].avg>150 && p.HsvaColor[0].avg<55)
                return new FirepitFlame(i,p);
        }
        return null;
    }

    // A few ticks at one gap, then another gap. Changes come from groups
    // of square particles appearing together and rising independently.
    internal AdvancedParticleProperties At(in FlameSource bed,BlockPos pos,float seconds,float exposure,int cells)
    {
        var p=working;
        int beat=(int)(seconds*8);
        int key=bed.Seed+beat*173;
        float pulse=.76f+.46f*(float)BonfireEntity.Noise(bed.Seed+beat/3*379);
        float phase=bed.Stage switch {1=>.72f,2=>1,3=>.92f,4=>.61f,5=>.24f,_=>0};
        float load=Math.Clamp(.78f+bed.Top*.068f,.8f,1.16f);
        float power=phase*load*pulse;
        float lift=bed.Fuel.Id switch
        {
            "brush"=>1.22f, "stick"=>1.08f, "wood"=>1.36f, "peat"=>.7f,
            "charcoal" or "powder" or "anthracite" or "coke"=>.43f,
            _=>.82f
        };
        float angle=(float)BonfireEntity.Noise(key)*MathF.Tau;
        var (sin,cos)=MathF.SinCos(angle);
        float radius=bed.Pot?.95f:.10f+.43f*(float)BonfireEntity.Noise(key+1);
        float r=bed.Spread*radius;
        float baseY=Math.Max(.2f,bed.Top*(1-.32f*radius)-.46f);
        p.basePos.Set(pos.X+.5+(bed.X+cos*r)/16,pos.InternalY+baseY/16-original.PosOffset[1].avg,
            pos.Z+.5+(bed.Z+sin*r)/16);

        // Small flecks rise through the larger, expanding base squares.
        // Both keep the loaded game's hue variation, glow and opacity.
        bool fleck=BonfireEntity.Noise(key+2)<.31;
        float size=Math.Clamp(.30f+.56f*power,.38f,1.08f)*(bed.Fuel.Shape=="roast"?.76f:1);
        p.Size.avg=original.Size.avg*size*(fleck?.87f:1);
        p.Size.var=original.Size.var*size;
        p.SizeEvolve=fleck ? EvolvingNatFloat.create(EnumTransformFunction.LINEAR,-p.Size.avg*.74f)
            : EvolvingNatFloat.create(original.SizeEvolve.Transform,original.SizeEvolve.Factor*size);
        float rise=lift*power*(bed.Pot?.73f:bed.Tower?1.27f:1);
        // The gaps move across the pile, so keep each group tighter than
        // a single stationary emitter, especially over low coals.
        float scatter=bed.Pot?.46f:.66f;
        p.PosOffset[0].var=original.PosOffset[0].var*scatter;
        p.PosOffset[2].var=original.PosOffset[2].var*scatter;
        p.Velocity[0].var=original.Velocity[0].var*scatter;
        p.Velocity[2].var=original.Velocity[2].var*scatter;
        p.Velocity[1].avg=original.Velocity[1].avg*rise*(fleck?2.12f:1.19f);
        p.Velocity[1].var=original.Velocity[1].var*rise;
        float rate=bed.Fuel.Flames*Math.Min(1,power)/MathF.Sqrt(cells);
        p.Quantity.avg=original.Quantity.avg*rate;
        p.Quantity.var=original.Quantity.var*rate;
        // BeginParticle reads the same live wind vector as the original
        // sparks and smoke. The engine supplies shelter separately per bed.
        p.WindAffectednesAtPos=exposure*(fleck?.86f:.44f);
        return p;
    }
}
