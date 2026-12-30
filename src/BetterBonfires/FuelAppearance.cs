using BetterBonfires.Core;
using Vintagestory.API.Common;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    // Stable across redraws, with independent variation for each piece and face.
    internal static double Noise(int seed)
    {
        uint bits=unchecked((uint)seed*747796405u+2891336453u);
        bits=unchecked(((bits>>(int)((bits>>28)+4))^bits)*277803737u);
        return ((bits>>22)^bits)/4294967296d;
    }

    // Split in the element's own coordinates, preserving its pivot and grain.
    // Each pair of neighbours shares an edge, with no interior faces.
    static ShapeElement Slice(ShapeElement original,int axis,double start,double end)
    {
        var part=original.Clone();
        part.ParentElement=original.ParentElement;
        double lo=original.From![axis], length=original.To![axis]-lo;
        part.From![axis]=lo+start*length;
        part.To![axis]=lo+end*length;
        var faces=part.FacesResolved!;
        int lowFace=axis==0 ? 3 : 0, highFace=axis==0 ? 1 : 2;
        if (start>0) faces[lowFace]=null!;
        if (end<1) faces[highFace]=null!;
        for(int side=0;side<faces.Length;side++)
        {
            if (side==lowFace || side==highFace || faces[side] is not { } face) continue;
            int uvAxis=side>=4 && axis==2 ? 1 : 0;
            bool reverse=side is 0 or 1 || side==5 && axis==2;
            if (face.Rotation==90)
            {
                reverse^=uvAxis==0;
                uvAxis=1-uvAxis;
            }
            var uv=(float[])face.Uv.Clone();
            float from=uv[uvAxis],span=uv[uvAxis+2]-from;
            uv[uvAxis]=from+span*(float)(reverse?1-end:start);
            uv[uvAxis+2]=from+span*(float)(reverse?1-start:end);
            faces[side]=new ShapeElementFace { Uv=uv,Texture=face.Texture,Enabled=face.Enabled,Rotation=face.Rotation };
        }
        return part;
    }

    internal static ShapeElement[] DressFuel(ShapeElement[] pieces,Fuel fuel,int stage,int pattern=0)
    {
        bool coal=fuel.Shape=="roast", peat=fuel==Fuel.Peat;
        var result=new List<ShapeElement>(pieces.Length);
        for (int i=0;i<pieces.Length;i++)
        {
            var source=pieces[i];
            bool core=source.Name?.StartsWith("CoalGlow",StringComparison.Ordinal)==true;
            if (core && stage==0) continue;
            if (source.FacesResolved==null || source.From==null || source.To==null)
            {
                result.Add(source);
                continue;
            }
            int seed=(i+pattern*179)*101;
            double x=(source.From[0]+source.To[0])/2,z=(source.From[2]+source.To[2])/2;
            double radius=Math.Sqrt(x*x+z*z);
            double exposure=.18+Noise(seed)*.32-Math.Min(.36,radius*.043)-Math.Min(.32,source.From[1]*.041);
            if (coal || stage==0)
            {
                DressFaces(source,fuel,stage,seed,exposure,core,false);
                result.Add(source);
                continue;
            }
            int axis=source.To[0]-source.From[0]>source.To[2]-source.From[2] ? 0 : 2;
            // The flame usually reaches the middle of a stick first. Preserve
            // cooler ends and a narrow split where the glowing core is exposed.
            double centre=.31+.38*Noise(seed+1);
            double gap=.012+.024*Noise(seed+2);
            double[] cuts=[0,centre*.47,centre-gap,centre+gap,centre+.53*(1-centre),1];
            for (int j=0;j<cuts.Length-1;j++)
            {
                var piece=Slice(source,axis,cuts[j],cuts[j+1]);
                double heat=exposure-.19*Math.Abs(j-2)+Noise(seed+3+j)*.15;
                // Peat chars in patches across a broad surface, unlike the
                // longitudinal grain of a twig. Offset the seams in each strip.
                int strips=peat ? 3 : 1;
                double left=0;
                for (int k=0;k<strips;k++)
                {
                    int key=seed+10+j*17+k*5;
                    double right=k==strips-1 ? 1 : (k+.7+Noise(key)*.6)/strips;
                    var patch=peat ? Slice(piece,2-axis,left,right) : piece;
                    DressFaces(patch,fuel,stage,key,heat+(peat ? Noise(key+1)*.32-.16 : 0),false,j==2);
                    result.Add(patch);
                    left=right;
                }
            }
        }
        return result.ToArray();
    }

    static void DressFaces(ShapeElement piece,Fuel fuel,int stage,int seed,double heat,bool core,bool split)
    {
        var faces=piece.FacesResolved!;
        for(int side=0;side<faces.Length;side++)
        {
            if (faces[side] is not { } face) continue;
            double grain=Noise(seed*13+side);
            double scorch=heat+stage*.16+grain*.24+(side==5?.1:0);
            string texture=fuel.Texture ?? face.Texture;
            int glow=0;
            if (stage>0)
            {
                bool hotCoal=fuel.Shape=="roast" && stage>=2 && scorch>.77 &&
                    grain>(stage==5?.9:stage==4?.48:.65);
                if (!core && stage==5 && grain<.71) texture="ashes";
                else if (!core && stage>=4 && side==4 && grain<.12*(stage-3) && scorch>.56) texture="ashes";
                else if (core || hotCoal || split && stage>=3 && scorch>.86)
                {
                    texture="ember";
                    glow=Math.Clamp((int)(109+stage*24+grain*56),0,255);
                }
                else if (fuel.Shape!="roast")
                {
                    if (scorch>.69) texture=fuel==Fuel.Peat ? "bituminous" : "charred";
                    else if (scorch>.53) texture=fuel==Fuel.Peat ? "charcoal" : "burntlog";
                }
            }
            // Shape.Clone shares the individual face objects with the source.
            faces[side]=new ShapeElementFace { Uv=face.Uv,Texture=texture,Rotation=face.Rotation,
                Enabled=face.Enabled,Glow=glow };
        }
    }
}
