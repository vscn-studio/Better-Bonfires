using Vintagestory.API.Client;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    // Spit3 in mess.json. Keep the two ends free for the forked supports.
    const float SpitYaw=-29*GameMath.DEG2RAD;
    const float SpitSpan=8.2f, SliceHeight=5.2f;
    const int MaxSlices=5, SpitVertexBudget=4096;

    internal static void AddSkewer(List<MeshData> meshes,float[] seat,
        MeshData? raw,int waiting,MeshData? cooked,int ready)
    {
        if (raw==null) waiting=0;
        if (cooked==null) ready=0;
        int total=waiting+ready;
        if (total<=0) return;

        // Tessellate once per material. A very long queue would turn into
        // paper-thin slices. Keep both stages represented on a crowded rod.
        int cost=Math.Max(raw?.VerticesCount??0,cooked?.VerticesCount??0);
        int limit=Math.Clamp(SpitVertexBudget/Math.Max(1,cost),2,MaxSlices);
        int count=Math.Min(total,limit);
        int done=ready==0 ? 0 : waiting==0 ? count :
            Math.Clamp((int)MathF.Round(count*(float)ready/total),1,count-1);
        float pitch=Math.Min(1.52f,SpitSpan/count);
        var centre=new Vec3f(.5f,.5f,.5f);
        for (int j=0;j<count;j++)
        {
            var piece=(j<done ? cooked : raw)!.Clone();
            // Turn the broad face upright, then roll around the spit axis.
            // Fit in local coordinates so neighbouring cuts cannot intersect.
            piece.Rotate(0,0,GameMath.PIHALF);
            float roll=((j*13+3)%31-15)*GameMath.DEG2RAD;
            piece.Rotate(roll,0,0);
            var (origin,size)=Extents(piece);
            origin.Y+=size.Y/2;
            float scale=Math.Min(.91f,SliceHeight/(16*Math.Max(.001f,Math.Max(size.Y,size.Z))));
            float thickness=Math.Min(scale,.77f*pitch/(16*Math.Max(.001f,size.X)));
            float x=(j-(count-1)*.5f)*pitch;
            piece.Scale(origin,thickness,scale,scale)
                .Translate(.5f+x/16-origin.X,.5f-origin.Y,.5f-origin.Z)
                .Rotate(centre,0,SpitYaw,0)
                .Translate(seat[0]/16,seat[1]/16-.5f,seat[2]/16);
            meshes.Add(piece);
        }
    }
}
