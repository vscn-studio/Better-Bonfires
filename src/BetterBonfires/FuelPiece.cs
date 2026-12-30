using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

// Normalised source for one piece. The longest axis runs along X and the
// shortest is vertical, including vertical sprites and standing blocks.
internal sealed class FuelPiece
{
    enum Packing { Brick, Stick, Long, Bundle, Leaf, Flat, Chunk, Dust }

    readonly MeshData source;
    readonly Vec3f size;
    readonly Packing packing;
    internal readonly bool Wax;
    internal StrawSurface? Straw { get; private init; }

    FuelPiece(MeshData source,Vec3f size,Packing packing,bool wax)
        => (this.source,this.size,this.packing,Wax)=(source,size,packing,wax);

    // Springy tips reach past the supporting surface. Do not balance the
    // next bundle on a single blade or on the high tip of a frond.
    internal float Support => packing switch
    {
        Packing.Bundle=>.49f,Packing.Leaf=>.41f,Packing.Chunk=>.87f,_=>1
    };

    internal static FuelPiece Prepare(MeshData mesh,string path,PileKind kind,bool sculpted=false,ITexPositionSource? atlas=null)
    {
        if (kind is PileKind.Frond or PileKind.Leaves or PileKind.Fibre or PileKind.Straw) FuelPile.FlattenLeaves(mesh);
        var (_,span)=BonfireEntity.Extents(mesh);
        if (!sculpted && span.Y>Math.Min(span.X,span.Z))
        {
            if (span.Z<span.X) mesh.Rotate(GameMath.PIHALF,0,0);
            else mesh.Rotate(0,0,GameMath.PIHALF);
        }
        var broad=BonfireEntity.Extents(mesh).Size;
        if (broad.Z>broad.X)
            mesh.Rotate(0,GameMath.PIHALF,0);
        if (mesh.Flags!=null)
            for (int i=0;i<mesh.VerticesCount;i++) mesh.Flags[i]&=VertexFlags.ClearWindBitsMask;

        var (origin,dim)=BonfireEntity.Extents(mesh);
        mesh.Translate(.5f-origin.X,-origin.Y,.5f-origin.Z);
        string name=path.Split('-',2)[0];
        Packing style=kind switch
        {
            PileKind.Frond or PileKind.Leaves => Packing.Leaf,
            PileKind.Fibre or PileKind.Straw => Packing.Bundle,
            _ when name.Contains("brick") || name is "briquette" or "peat" => Packing.Brick,
            _ when name is "stick" or "twig" or "twigs" or "kindling" => Packing.Stick,
            _ when name is "powder" or "dust" or "sawdust" or "wooddust" or "charcoaldust" => Packing.Dust,
            _ when dim.X>dim.Z*2.1f => Packing.Long,
            _ when dim.Y<dim.Z*.18f => Packing.Flat,
            _ => Packing.Chunk
        };
        return new FuelPiece(mesh,dim,style,kind==PileKind.Wax)
        {
            Straw=kind==PileKind.Straw && atlas!=null ? new StrawSurface(atlas) : null
        };
    }

    internal bool Loose => packing is Packing.Leaf or Packing.Bundle;
    internal bool Brick => packing==Packing.Brick;
    internal const int VertexBudget=3072;
    internal int VisibleCount(int count) => Math.Min(count,Math.Min(24,VertexBudget/source.VerticesCount));

    internal readonly record struct Dimensions(int Columns,int Rows,float Length,float Depth,
        float Height,float StepX,float StepZ,float Jitter);

    internal Dimensions Portion(float width,bool hot,int n)
    {
        float ratio=size.Z/size.X;
        int cols=1, rows=1;
        float gap=1.07f, length=.79f, jitter=.045f;
        switch (packing)
        {
            case Packing.Brick:
                // Two lengths across three widths preserves 7:5:2 for peat.
                (cols,rows)=n>42?(3,4):n>20?(2,3):n>10?(1,3):(1,2);
                length=.59f; gap=1.115f; jitter=.052f;
                break;
            case Packing.Stick:
                rows=n>16?6:4; length=.84f; jitter=.18f;
                break;
            case Packing.Long:
                rows=n>12?4:3; cols=n>32?2:1; jitter=.11f;
                break;
            case Packing.Bundle:
                ratio=Math.Clamp(ratio,.25f,.55f);
                length=.73f;
                break;
            case Packing.Leaf:
                ratio=Math.Min(ratio,.69f);
                length=.76f;
                break;
            case Packing.Flat:
                cols=rows=n>16?2:1; length=.66f; jitter=.17f;
                break;
            default:
                cols=rows=n>36?4:n>14?3:2;
                length=.41f; jitter=.21f;
                break;
        }
        if (hot)
        {
            cols=rows=1;
            length=packing switch { Packing.Stick or Packing.Long or Packing.Bundle=>.92f,
                Packing.Brick=>.83f,Packing.Chunk=>.73f,_=>.88f };
        }
        float x=width*Math.Min(length,Math.Min(.89f/(1+gap*(cols-1)),.89f/(ratio*(1+gap*(rows-1)))));
        float z=x*ratio;
        float h=Math.Clamp(x*size.Y/size.X,.075f,width*.244f);
        if (packing==Packing.Dust) h=Math.Min(h,x*.098f);
        if (Loose) h=Math.Clamp(h,x*.12f,x*(packing==Packing.Leaf?.185f:.215f));
        return new Dimensions(cols,rows,x,z,h,x*gap,z*gap,jitter);
    }

    // The footprint can widen abruptly (e.g. two to three bricks per
    // course). Base the total height on the same unit throughout the pile
    // so that adding fuel never makes the pile shorter. Loose beds compress.
    internal float StackHeight(float width,int n,float density)
    {
        var unit=Portion(width,false,1);
        // Dry sheaves and leafy sprays interlock and compress under weight.
        if (Loose) return unit.Height*LooseDepth(n)*density;
        int courses=1+(n-1)/(unit.Columns*unit.Rows);
        float resting=1+(courses-1)*Support;
        return unit.Height*MathF.Pow(resting,.8f)*density;
    }

    static float LooseDepth(int n) => 1+.38f*MathF.Pow(n-1,.62f);

    // Overlapping sweeps spread cut stems over the bed. A stable spiral
    // keeps earlier bundles in place and brings the last few to the crown.
    internal void Scatter(List<MeshData> meshes,float[] centre,float width,float y,float total,int n,int seed,int stage)
    {
        float bearing=(float)BonfireEntity.Noise(seed+32)*GameMath.PI;
        var unit=Portion(width,false,1);
        float depth=total/LooseDepth(n);
        float top=0;
        for (int i=0;i<n;i++)
        {
            int k=seed+993*i;
            float t=n==1?0:(float)i/(n-1);
            float a=bearing+i*2.39996f+Jitter(k)*.23f;
            float reach=n==1 ? 0 : width*(.157f+.041f*Jitter(k+1))*(1-.58f*t*t);
            float x=reach*MathF.Cos(a), z=reach*MathF.Sin(a);
            float length=(1+.079f*Jitter(k+2))*(1-.115f*t);
            float yaw=packing==Packing.Leaf ? a+1.32f+Jitter(k+3)*.73f :
                bearing+.86f*MathF.Sin(1.97f*i)+Jitter(k+3)*.39f;
            float h=depth*(1+.16f*Jitter(k+4));
            // Settle the tip into the previous layer.
            float baseY=Math.Clamp(t*(total-h),0,top*.92f);
            h=i==n-1?total-baseY:Math.Min(h,total-baseY);
            top=Math.Max(top,baseY+h);
            var mesh=Place(centre,x,y+baseY,z,unit.Length*length,h,unit.Depth*(1+Jitter(k+5)*.16f),yaw,
                Jitter(k+6)*.19f,Jitter(k+7)*.17f,stage);
            meshes.Add(mesh);
        }
    }

    internal static float Jitter(int seed) => 2*(float)BonfireEntity.Noise(seed)-1;

    internal MeshData Place(float[] centre,float x,float y,float z,float length,float height,float depth,float yaw,
        float slope=0,float roll=0,int stage=0)
    {
        var mesh=source.Clone();
        mesh.Scale(new Vec3f(.5f,0,.5f),length/(16*size.X),height/(16*Math.Max(.00001f,size.Y)),
            depth/(16*Math.Max(.00001f,size.Z)));
        bool curl=stage>0 && Straw!=null;
        if (slope!=0 || roll!=0 || curl)
        {
            // Tilt by a fraction of the piece's thickness rather than its
            // length. Settle the lowest point and keep the vessel clearance.
            float lo=float.MaxValue,hi=float.MinValue;
            for (int i=0;i<mesh.XyzCount;i+=3)
            {
                float rise=slope*(mesh.xyz[i]-.5f)/Math.Max(.001f,length)+
                    roll*(mesh.xyz[i+2]-.5f)/Math.Max(.001f,depth);
                if (curl)
                {
                    // Draw the free ends in first. The middle stays over
                    // its support while the stalks curl up and then wilt.
                    float dx=mesh.xyz[i]-.5f, dz=mesh.xyz[i+2]-.5f;
                    float tip=dx*32/length;
                    float bend=tip*tip*(1+dz*7/depth);
                    rise+=bend*(stage switch { 1=>.22f,2=>.39f,3=>.13f,_=>-.24f })/16;
                    mesh.xyz[i]=.5f+dx*(1-stage*stage*(.009f+.012f*bend));
                    mesh.xyz[i+2]=.5f+dz*(1-stage*.055f)+dx*tip*bend*.042f;
                }
                float v=mesh.xyz[i+1]+=rise*height;
                lo=Math.Min(lo,v);
                hi=Math.Max(hi,v);
            }
            float scale=height/(16*Math.Max(.00001f,hi-lo));
            for (int i=1;i<mesh.XyzCount;i+=3) mesh.xyz[i]=(mesh.xyz[i]-lo)*scale;
        }
        return mesh.Rotate(0,yaw,0).Translate((centre[0]+x)/16,y/16,(centre[2]+z)/16);
    }
}
