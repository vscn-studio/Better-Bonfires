using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    static float Settlement(int stage,bool loose,bool wax)
    {
        float age=stage*.2f;
        return 1-age*age*(wax?.92f:loose?.84f:.69f);
    }

    // Sample heat in bed coordinates, not on the source item. All pieces
    // follow the same phase. The centre chars deeper, with cooler edges.
    internal static void ShadePile(MeshData mesh,float[] centre,int stage,int seed,bool loose,bool wax)
    {
        if (stage<=0) return;
        if (stage>=2 && mesh.ColorMapIdsCount>0)
        {
            Array.Clear(mesh.ClimateColorMapIds,0,mesh.ColorMapIdsCount);
            Array.Clear(mesh.SeasonColorMapIds,0,mesh.ColorMapIdsCount);
        }
        float offset=FuelPiece.Jitter(seed)*.09f;
        float floor=float.MaxValue,top=float.MinValue;
        if (loose && stage<=3)
            for (int i=1;i<mesh.XyzCount;i+=3)
            {
                floor=Math.Min(floor,mesh.xyz[i]);
                top=Math.Max(top,mesh.xyz[i]);
            }
        for (int i=0;i<mesh.VerticesCount;i++)
        {
            int p=i*3,v=i*4;
            float x=mesh.xyz[p]*16-8-centre[0],z=mesh.xyz[p+2]*16-8-centre[2];
            float radius=Math.Min(1,(x*x+z*z)/32);
            float patch=(float)Noise(seed+(int)MathF.Floor(x)*37+(int)MathF.Floor(z)*17);
            float heat=Math.Clamp(.18f*stage+.25f*patch+offset-.15f*radius-.013f*mesh.xyz[p+1]*16,.04f,1);
            if (loose && stage<=3)
            {
                float bend=(radius-.3f)*(4-stage)*.29f;
                mesh.xyz[p+1]+=bend*Math.Min(top-mesh.xyz[p+1],mesh.xyz[p+1]-floor);
            }
            if (wax) continue;
            int glow=mesh.Flags[i]&VertexFlags.GlowLevelBitMask;
            if (glow!=0)
            {
                // Break up the bright faces on adjacent pieces of coal.
                float intensity=(.32f+.68f*patch)*(1-.37f*radius);
                mesh.Flags[i]=(mesh.Flags[i]&~VertexFlags.GlowLevelBitMask)|(int)(glow*intensity);
                mesh.Rgba[v]=(byte)(mesh.Rgba[v]*intensity);
                mesh.Rgba[v+1]=(byte)(mesh.Rgba[v+1]*intensity);
                mesh.Rgba[v+2]=(byte)(mesh.Rgba[v+2]*intensity);
                continue;
            }
            float charred=Math.Clamp((heat-.24f)*1.65f,0,.91f);
            float red=1-charred*.85f;
            float green=(1-charred)*(1-.29f*heat);
            float blue=(1-charred)*(1-.55f*heat);
            if (stage==2 && loose)
            {
                red*=.95f;
                green*=.67f;
                blue*=.37f;
            }
            if (stage>=3)
            {
                float coal=Math.Clamp((heat-.46f)*1.85f,.04f,1);
                float hot=coal*(.16f+.84f*patch*patch)*(stage==4?.95f:.33f);
                if (stage==5) hot*=.17f;
                if (loose)
                {
                    red*=.57f;
                    green*=.49f;
                    blue*=.41f;
                }
                red+=hot*(1-red);
                green*=1-hot*.68f;
                blue*=1-hot*.83f;
                mesh.Flags[i]|=(int)(hot*215);
                if (stage==5)
                {
                    // The last thin crust loses the source's green tint.
                    red=.47f+patch*.5f;
                    green=red*.94f;
                    blue=red*.87f;
                }
            }
            mesh.Rgba[v]=(byte)(mesh.Rgba[v]*red);
            mesh.Rgba[v+1]=(byte)(mesh.Rgba[v+1]*green);
            mesh.Rgba[v+2]=(byte)(mesh.Rgba[v+2]*blue);
        }
    }

    // A few coals and fragments per bed, independent of how many objects
    // are stacked over it. One cached shape for each of the late stages.
    internal static Shape CinderBed(int stage)
    {
        // At the end the whole bed is made of ash and dark, broken ribs.
        // No faces (including the underside) inherit the previous item's UVs.
        int count=stage==5?23:12;
        var pieces=new ShapeElement[count];
        for (int i=0;i<count;i++)
        {
            int k=i*71;
            bool crust=i>=16;
            double a=i*2.39996,r=4.24*Math.Sqrt((i+.5)/Math.Min(16,count));
            double x=8+Math.Cos(a)*r,z=8+Math.Sin(a)*r;
            double length=.4+.78*Noise(k),w=.24+.36*Noise(k+1);
            double y=.13+.05*Noise(k+2),h=(.15+.27*Noise(k+3))*(stage==5?.58:1);
            if (crust)
            {
                z=8+(i-19)*.77;
                x=8+Noise(k)-.5;
                length=3.28-.19*(i-19)*(i-19);
                w=.53;
                h=.22+.13*Noise(k+1)-.015*(i-19)*(i-19);
            }
            else if (stage==5) y+=Math.Max(0,.29-.021*r*r);
            int ember=stage==3?4:stage==4?2:9;
            bool hot=!crust && i%ember==0;
            string mat=crust && i%3!=0 ? "charcoal" : stage==5 || i%3==0 ? "ashes" : "charcoal";
            var piece=pieces[i]=new ShapeElement
            {
                Name=mat,From=[x-length,y,z-w],To=[x+length,y+h,z+w],
                RotationOrigin=[x,y,z],RotationY=crust?Noise(k+4)*14-7:Noise(k+4)*170,RotationX=Noise(k+5)*12-6
            };
            for (int f=0;f<(stage==5?6:5);f++)
            {
                bool lit=hot && (f==4 || f==i%4);
                piece.FacesResolved![f]=new ShapeElementFace
                {
                    Texture=lit?"ember":mat,Glow=lit?(stage==5?114:192):0,
                    Uv=!lit && stage==5 ? [3+i%5,5,8+i%5,10] : [i%6,3,i%6+6,7]
                };
            }
        }
        return new Shape { Elements=pieces,Textures=[] };
    }

    void AddCinders(List<MeshData> meshes,int cell,int stage,int seed)
    {
        var lumps=ObjectCacheUtil.GetOrCreate(capi,"betterbonfires:cinders/"+stage,()=>
        {
            capi.Tesselator.TesselateShape("betterbonfires embers",CinderBed(stage),out var data,BedTextures());
            return data;
        }).Clone();
        float scale=Layout.Id=="beacon"?.54f:Layout.Capacity>1?.8f:1;
        var centre=Layout.Cells[cell];
        lumps.Scale(new Vec3f(.5f,0,.5f),scale,scale,scale);
        lumps.Rotate(0,(float)Noise(seed+cell)*GameMath.TWOPI,0);
        meshes.Add(lumps.Translate(centre[0]/16,0,centre[2]/16));
    }
}
