using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

internal enum PileKind { Original, Fibre, Straw, Leaves, Frond, Wax }

// Keep the game's own mesh and texture on the terrain atlas. The category
// only affects packing and the response to heat. No botanical models here.
internal static class FuelPile
{
    internal static PileKind Kind(AssetLocation code,EnumBlockMaterial? material=null)
    {
        // Hay blocks also declare Plant. Keep them with the loose sheaves.
        if (Fuel.IsStraw(code.Path)) return PileKind.Straw;
        if (material==EnumBlockMaterial.Leaves) return PileKind.Leaves;
        if (material==EnumBlockMaterial.Plant) return PileKind.Frond;
        return code.Path.Split('-',2)[0] switch
        {
            "cattailtops" or "papyrustops" or
                "flaxfibers" or "flaxtwine" or "plantdebris" or "dryreed" => PileKind.Fibre,
            "beeswax" or "wax" => PileKind.Wax,
            _=>PileKind.Original
        };
    }

    // Static renderer-only items still get a small portion of their own
    // material. A single atlas-mapped cuboid keeps this fallback bounded.
    internal static MeshData Fallback(TextureAtlasPosition texture)
    {
        var mesh=CubeMeshUtil.GetCube();
        mesh.Indices=(int[])mesh.Indices.Clone();
        mesh.IndicesMax=mesh.IndicesCount;
        mesh.TextureIndicesCount=6;
        Array.Fill(mesh.Rgba,(byte)255);
        mesh.SetTexPos(texture);
        CubeMeshUtil.SetXyzFacesAndPacketNormals(mesh);
        return mesh.Scale(new Vec3f(),.4f,.13f,.28f);
    }

    // Native foliage may include an identical quad facing in each direction.
    // Compact complete quads once, preserving vertex and per-face metadata.
    internal static void FlattenLeaves(MeshData mesh)
    {
        int count=mesh.VerticesCount/4;
        if (mesh.VerticesCount!=count*4 || mesh.IndicesCount!=count*6 ||
            mesh.CustomBytes!=null || mesh.CustomInts!=null || mesh.CustomFloats!=null || mesh.CustomShorts!=null) return;
        var faces=new HashSet<(int,int,int,int)>();
        Span<int> corners=stackalloc int[4];
        int keep=0;
        for (int f=0;f<count;f++)
        {
            for (int j=0;j<4;j++)
            {
                int p=12*f+3*j;
                corners[j]=HashCode.Combine(mesh.xyz[p],mesh.xyz[p+1],mesh.xyz[p+2]);
            }
            corners.Sort();
            if (!faces.Add((corners[0],corners[1],corners[2],corners[3]))) continue;
            if (keep!=f)
            {
                Array.Copy(mesh.xyz,f*12,mesh.xyz,keep*12,12);
                if (mesh.Uv!=null) Array.Copy(mesh.Uv,f*8,mesh.Uv,keep*8,8);
                if (mesh.Rgba!=null) Array.Copy(mesh.Rgba,f*16,mesh.Rgba,keep*16,16);
                if (mesh.Flags!=null) Array.Copy(mesh.Flags,f*4,mesh.Flags,keep*4,4);
                if (mesh.NormalsCount>0) Array.Copy(mesh.Normals,f*4,mesh.Normals,keep*4,4);
                if (mesh.TextureIndicesCount>0) mesh.TextureIndices[keep]=mesh.TextureIndices[f];
                if (mesh.XyzFacesCount>0) mesh.XyzFaces[keep]=mesh.XyzFaces[f];
                if (mesh.ColorMapIdsCount>0)
                {
                    mesh.ClimateColorMapIds[keep]=mesh.ClimateColorMapIds[f];
                    mesh.SeasonColorMapIds[keep]=mesh.SeasonColorMapIds[f];
                }
                for (int j=0;j<6;j++) mesh.Indices[6*keep+j]=mesh.Indices[6*f+j]-4*(f-keep);
            }
            keep++;
        }
        mesh.VerticesCount=keep*4;
        mesh.IndicesCount=keep*6;
        mesh.NormalsCount=Math.Min(mesh.NormalsCount,keep*4);
        mesh.TextureIndicesCount=Math.Min(mesh.TextureIndicesCount,keep);
        mesh.XyzFacesCount=Math.Min(mesh.XyzFacesCount,keep);
        mesh.ColorMapIdsCount=Math.Min(mesh.ColorMapIdsCount,keep);
        if (mesh.RenderPassesAndExtraBits==null || mesh.RenderPassesAndExtraBits.Length<keep)
            mesh.RenderPassesAndExtraBits=new short[keep];
        mesh.RenderPassCount=keep;
        Array.Fill(mesh.RenderPassesAndExtraBits,(short)EnumChunkRenderPass.OpaqueNoCull,0,keep);
    }
}
