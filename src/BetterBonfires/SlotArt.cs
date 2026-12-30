using System.Buffers;
using System.Numerics;
using System.Runtime.InteropServices;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace BetterBonfires;

internal enum SlotIcon { Fuel, Sticks, Stone, Ash, Pot, Meat, Spit, Crucible, Ingredient, Ore, Inactive, Result }

// Project the loaded inventory models on the CPU. Only normalized geometry
// is shared between dialogs. No item render calls or GPU readbacks.
internal static class SlotArt
{
    internal sealed record Model(Vector3[] Points,int[] Indices)
    {
        // Keep only the last GUI scale, with no live Cairo or GL resources.
        internal byte[]? Pixels;
    }
    internal static string Key(SlotIcon icon) => "betterbonfires:slot/"+icon;
    internal static Model Get(ICoreClientAPI api,SlotIcon icon) =>
        ObjectCacheUtil.GetOrCreate(api,Key(icon),()=>Load(api,icon));

    static Model Load(ICoreClientAPI api,SlotIcon icon)
    {
        if (icon==SlotIcon.Inactive) return new([],[]);
        if (icon==SlotIcon.Spit) return Skewer(Get(api,SlotIcon.Meat));
        string code=icon switch
        {
            SlotIcon.Fuel=>"game:firewood", SlotIcon.Sticks=>"game:stick",
            SlotIcon.Stone=>"game:stone-granite", SlotIcon.Ash=>"vsslssmod:ash",
            SlotIcon.Pot=>"game:claypot-red-fired", SlotIcon.Meat=>"game:redmeat-raw",
            SlotIcon.Crucible=>"game:crucible-red-fired", SlotIcon.Ingredient=>"game:vegetable-bellpepper",
            SlotIcon.Ore=>"game:nugget-nativecopper", _=>"game:bowl-red-fired"
        };
        try
        {
            bool block=icon is SlotIcon.Pot or SlotIcon.Crucible or SlotIcon.Result;
            var id=new AssetLocation(code);
            CollectibleObject? obj=block ? api.World.GetBlock(id) : api.World.GetItem(id);
            if (obj is not {IsMissing:false}) return new([],[]);
            MeshData mesh;
            if (obj is Block vessel) mesh=api.TesselatorManager.GetDefaultBlockMesh(vessel);
            else api.Tesselator.TesselateItem((Item)obj,out mesh);
            return Project(mesh,obj.GuiTransform,block);
        }
        catch (Exception e)
        {
            api.Logger.Warning("[betterbonfires] Could not outline {0}: {1}",code,e.Message);
            return new([],[]);
        }
    }

    internal static Model Project(MeshData mesh,ModelTransform transform,bool block)
    {
        if (mesh.VerticesCount is <=0 or >32768 || mesh.IndicesCount<=0) return new([],[]);
        var r=transform.Rotation;
        var s=transform.ScaleXYZ;
        const float rad=MathF.PI/180;
        // InventoryItemRenderer applies an extra half turn to blocks.
        var view=Matrix4x4.CreateRotationZ(r.Z*rad)*Matrix4x4.CreateRotationY(r.Y*rad)*
            Matrix4x4.CreateRotationX((r.X+(block?180:0))*rad)*Matrix4x4.CreateScale(s.X,s.Y,s.Z);
        var points=new Vector3[mesh.VerticesCount];
        var lo=new Vector3(float.MaxValue);
        var hi=new Vector3(float.MinValue);
        for (int i=0;i<points.Length;i++)
        {
            var p=Vector3.Transform(new Vector3(mesh.xyz.AsSpan(i*3,3)),view);
            lo=Vector3.Min(lo,p);
            hi=Vector3.Max(hi,p);
            points[i]=p;
        }
        float extent=Math.Max(hi.X-lo.X,hi.Y-lo.Y);
        if (!float.IsFinite(extent) || extent<.0001f) return new([],[]);
        for (int i=0;i<points.Length;i++) points[i]=(points[i]-(lo+hi)/2)/extent;
        return new(points,mesh.Indices[..mesh.IndicesCount]);
    }

    internal static Model Skewer(Model meat)
    {
        // Two portions threaded on the same diagonal shaft as the spit row.
        List<Vector3> points=[new(-.5f,.47f,-1),new(-.47f,.5f,-1),new(.5f,-.47f,-1),new(.47f,-.5f,-1)];
        List<int> indices=[0,1,2,0,2,3];
        foreach (float offset in new[]{-.16f,.16f})
        {
            int start=points.Count;
            foreach (var p in meat.Points) points.Add(p*.44f+new Vector3(offset,-offset,0));
            foreach (int i in meat.Indices) indices.Add(start+i);
        }
        return new(points.ToArray(),indices.ToArray());
    }

    static void Shape(Context c,params double[] points)
    {
        c.MoveTo(points[0],points[1]);
        for (int i=2;i<points.Length;i+=2) c.LineTo(points[i],points[i+1]);
        c.ClosePath();
    }

    // A smooth outer contour and softer interior creases read at hotbar size.
    internal static void Draw(Context c,SlotIcon icon,int size,Model model)
    {
        if (icon==SlotIcon.Inactive)
        {
            c.SetSourceRGBA(0,0,0,.14);
            c.Rectangle(1,1,size-2,size-2);
            c.Fill();
            return;
        }
        if (model.Points.Length==0 || size<8) return;
        if (model.Pixels?.Length!=size*size*4) model.Pixels=Rasterize(icon,size,model);
        using var stamp=new ImageSurface(Format.Argb32,size,size);
        Marshal.Copy(model.Pixels,0,stamp.DataPtr,model.Pixels.Length);
        stamp.MarkDirty();
        c.Save();
        c.SetSourceSurface(stamp,0,0);
        c.Paint();
        c.Restore();
    }

    static byte[] Rasterize(SlotIcon icon,int side,Model model)
    {
        int samples=side<=96 ? 3 : 2;
        int size=side*samples,n=size*size;
        var z=ArrayPool<float>.Shared.Rent(n);
        var normals=ArrayPool<Vector3>.Shared.Rent(n);
        try
        {
            Array.Fill(z,float.NegativeInfinity,0,n);
            ProjectFaces(size,model,z,normals);
            var alpha=new byte[side*side*4];
            int width=Math.Max(2,(int)Math.Round(size/46d));
            int inner=Math.Max(1,(int)Math.Round(width*.72f));
            bool Ridge(int a,int b) => icon!=SlotIcon.Ash && float.IsFinite(z[b]) &&
                (z[a]-z[b]>size*.085f || Vector3.Dot(normals[a],normals[b])<.38f);
            for (int y=1;y<side-1;y++)
            for (int x=1;x<side-1;x++)
            {
                int sum=0;
                for (int row=0;row<samples;row++)
                for (int col=0;col<samples;col++)
                {
                    int i=(y*samples+row)*size+x*samples+col;
                    if (!float.IsFinite(z[i])) continue;
                    bool edge=!float.IsFinite(z[i-width]) || !float.IsFinite(z[i+width]) ||
                        !float.IsFinite(z[i-width*size]) || !float.IsFinite(z[i+width*size]);
                    bool seam=Ridge(i,i+inner) || Ridge(i,i+inner*size);
                    sum+=edge ? 56 : seam ? 34 : 4+(int)(4*(1-normals[i].Z));
                }
                alpha[(x+y*side)*4+3]=(byte)(sum/(samples*samples));
            }
            return alpha;
        }
        finally
        {
            ArrayPool<float>.Shared.Return(z);
            ArrayPool<Vector3>.Shared.Return(normals);
        }
    }

    static void ProjectFaces(int size,Model model,float[] z,Vector3[] normals)
    {
        var pos=new Vector3[model.Points.Length];
        for (int i=0;i<pos.Length;i++) pos[i]=model.Points[i]*(size*.75f)+new Vector3((size-1)*.5f);
        for (int i=0;i+2<model.Indices.Length;i+=3)
        {
            var a=pos[model.Indices[i]];
            var b=pos[model.Indices[i+1]];
            var d=pos[model.Indices[i+2]];
            var u=b-a;
            var v=d-a;
            var normal=Vector3.Cross(u,v);
            if (Math.Abs(normal.Z)<.00001f) continue;
            var face=Vector3.Normalize(normal)*Math.Sign(normal.Z);
            var min=Vector3.Min(a,Vector3.Min(b,d));
            var max=Vector3.Max(a,Vector3.Max(b,d));
            for (int y=(int)Math.Ceiling(min.Y);y<=max.Y;y++)
            for (int x=(int)Math.Ceiling(min.X);x<=max.X;x++)
            {
                float s=((x-a.X)*v.Y-(y-a.Y)*v.X)/normal.Z;
                float t=((y-a.Y)*u.X-(x-a.X)*u.Y)/normal.Z;
                if (s<-.0001f || t<-.0001f || s+t>1.0001f) continue;
                float depth=a.Z+u.Z*s+v.Z*t;
                int index=x+y*size;
                if (depth<=z[index]) continue;
                z[index]=depth;
                normals[index]=face;
            }
        }
    }

    internal static void DrawSpit(Context c,int y)
    {
        c.Save();
        c.Translate(158,y);
        c.SetSourceRGBA(0,0,0,.35);
        Shape(c,-90,-2,82,-2,93,0,82,2,-90,2);
        Shape(c,-74,-11,-67,-5,-61,-11,-58,-10,-65,-1,-65,14,-69,14,-69,-1,-77,-10);
        Shape(c,74,-11,67,-5,61,-11,58,-10,65,-1,65,14,69,14,69,-1,77,-10);
        c.Fill();
        c.Restore();
    }
}
