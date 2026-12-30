using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace BetterBonfires;

// Chunk lighting replaces the item's vertex colours. Bake the visible burn
// front into the cloned quads, using block atlas tiles and real glow flags.
internal sealed class StrawSurface(ITexPositionSource atlas)
{
    readonly TextureAtlasPosition?[] tiles=[atlas["strawscorched"],atlas["strawblack"],atlas["strawhot"],atlas["ashes"]];

    internal void Scorch(MeshData mesh,float[] centre,int stage,int seed)
    {
        if (stage is <1 or >4 || mesh.TextureIndicesCount*4!=mesh.VerticesCount ||
            mesh.IndicesCount!=mesh.TextureIndicesCount*6 || mesh.TextureIds.Length>250) return;
        for (int f=0;f<mesh.TextureIndicesCount;f++)
        {
            int p=12*f;
            float x=(mesh.xyz[p]+mesh.xyz[p+6])*8-8-centre[0];
            float z=(mesh.xyz[p+2]+mesh.xyz[p+8])*8-8-centre[2];
            float y=(mesh.xyz[p+1]+mesh.xyz[p+7])*8;
            float edge=Math.Min(1,(x*x+z*z)/25);
            int key=seed+37*f;
            float patch=(float)BonfireEntity.Noise(key);
            float exposure=patch+.32f*(1-edge)-.043f*y;
            // A few deep streaks darken early. Red cracks open through
            // the black fibres before the pale crust takes over.
            int material=stage switch
            {
                1=>exposure>.96f ? 0 : -1,
                2=>exposure>1.05f ? 1 : exposure>.29f ? 0 : -1,
                3=>exposure>.99f ? 2 : exposure>.24f ? 1 : 0,
                _=>exposure<.19f ? 3 : exposure>.68f ? 2 : 1
            };
            if (material<0 || tiles[material] is not { } tile) continue;
            mesh.TextureIndices[f]=mesh.getTextureIndex(tile.atlasTextureId);
            // Run the straw grain along the longest edge of the original
            // quad. Keep the sample inside the tile, even on narrow tips.
            float a=Edge(mesh.xyz,p,p+3),b=Edge(mesh.xyz,p,p+9);
            float width=Math.Clamp(Math.Min(a,b)*2,.08f,.72f);
            float height=Math.Clamp(Math.Max(a,b)*2.8f,.27f,.93f);
            float u=.03f+(.94f-width)*(float)BonfireEntity.Noise(key+1);
            float v=.03f+(.94f-height)*(float)BonfireEntity.Noise(key+2);
            if (material==3) { u=v=.32f; width=height=.36f; }
            int glow=material==2 ? (int)((stage==4?136:80)+patch*62) : 0;
            for (int j=0;j<4;j++)
            {
                int vertex=4*f+j;
                bool along=j is 1 or 2, across=j>=2;
                float s=u+((a>b?across:along)?width:0);
                float t=v+((a>b?along:across)?height:0);
                mesh.Uv[vertex*2]=tile.x1+s*(tile.x2-tile.x1);
                mesh.Uv[vertex*2+1]=tile.y1+t*(tile.y2-tile.y1);
                mesh.Flags[vertex]=(mesh.Flags[vertex]&~VertexFlags.GlowLevelBitMask)|glow;
                // The new tile already contains the full colour.
                mesh.Rgba[4*vertex]=mesh.Rgba[4*vertex+1]=mesh.Rgba[4*vertex+2]=255;
            }
        }
    }

    static float Edge(float[] xyz,int i,int j)
    {
        float x=xyz[i]-xyz[j],y=xyz[i+1]-xyz[j+1],z=xyz[i+2]-xyz[j+2];
        return MathF.Sqrt(x*x+y*y+z*z);
    }
}
