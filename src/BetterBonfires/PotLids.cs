using BetterBonfires.Application;
using BetterBonfires.Core;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace BetterBonfires;

public sealed partial class BonfireEntity
{
    PotLids? lids;
    // The four direct stations on the leaning bonfire are six units apart.
    float PotScale => Layout.Id=="beacon" ? .64f : 1;

    Block CookedVariant(Block pot) => Api.World.GetBlock(pot.CodeWithVariant("type","cooked")) ?? pot;

    Block? LidMaterial(int i)
    {
        var stack=Input(i).Itemstack;
        return IsPot(stack) ? CookedVariant(stack!.Block) : null;
    }

    void UpdateLids()
    {
        bool any=false;
        for (int i=0;i<Layout.Capacity;i++) any|=IsPot(Input(i).Itemstack);
        if (!any) { StopLids(); return; }
        if (lids==null)
        {
            lids=new PotLids(this,capi);
            capi.Event.RegisterRenderer(lids,EnumRenderStage.Opaque,"betterbonfires-lids");
        }
        lids.Update();
    }

    void StopLids()
    {
        if (lids==null) return;
        capi.Event.UnregisterRenderer(lids,EnumRenderStage.Opaque);
        lids.Dispose();
        lids=null;
    }

    // Pot bodies and finished meals are chunk meshes. A single renderer per
    // hearth moves the lids independently at their fractional rack positions.
    sealed class PotLids(BonfireEntity owner, ICoreClientAPI client) : IRenderer
    {
        readonly Block?[] ceramics=new Block?[MaxCells];
        readonly MultiTextureMeshRef?[] meshes=new MultiTextureMeshRef?[MaxCells];
        readonly float[] simmer=new float[MaxCells];
        readonly Matrixf matrix=new();
        ILoadedSound? boiling;
        public double RenderOrder => .5;
        public int RenderRange => 32;

        public void Update()
        {
            for (int i=0;i<owner.Layout.Capacity;i++)
            {
                var ceramic=owner.LidMaterial(i);
                if (ceramics[i]!=ceramic)
                {
                    meshes[i]?.Dispose();
                    meshes[i]=null;
                    ceramics[i]=ceramic;
                    if (ceramic!=null)
                    {
                        var lid=owner.LoadShape("game","block/clay/pot-part-lid");
                        client.Tesselator.TesselateShape(ceramic,lid,out var data);
                        meshes[i]=client.Render.UploadMultiTextureMesh(data);
                    }
                }
            }
            UpdateTemperature();
        }

        public void UpdateTemperature()
        {
            float loudest=0;
            for (int i=0;i<owner.Layout.Capacity;i++)
            {
                simmer[i]=meshes[i]!=null ? Fire.Simmer(owner.InputTemperature(i)) : 0;
                loudest=Math.Max(loudest,simmer[i]);
            }
            // One loop per hearth avoids stacking identical audio from four pots.
            if (loudest<=0) StopBoiling();
            else if (boiling!=null) boiling.SetVolume(loudest);
            else
            {
                boiling=client.World.LoadSound(new SoundParams {
                    Location=new AssetLocation("game:sounds/effect/cooking.ogg"),
                    Position=owner.Pos.ToVec3f().Add(.5f,.25f,.5f),ShouldLoop=true,
                    DisposeOnFinish=false,Range=10,ReferenceDistance=3,Volume=loudest });
                boiling?.Start();
            }
        }

        public void OnRenderFrame(float deltaTime,EnumRenderStage stage)
        {
            var pos=owner.Pos;
            if (client.World.Player?.Entity?.CameraPos is not { } camera ||
                pos.DistanceTo(camera)>RenderRange || owner.Block is not BonfireBlock) return;
            var render=client.Render;
            var shader=render.PreparedStandardShader(pos.X,pos.Y,pos.Z);
            try
            {
                shader.ViewMatrix=render.CameraMatrixOriginf;
                shader.ProjectionMatrix=render.CurrentProjectionMatrix;
                shader.RgbaTint=ColorUtil.WhiteArgbVec;
                shader.NormalShaded=1;
                shader.AlphaTest=.05f;
                float clock=client.World.ElapsedMilliseconds;
                for (int i=0;i<owner.Layout.Capacity;i++)
                {
                    if (meshes[i] is not { } lid) continue;
                    var seat=owner.Layout.Seats[i];
                    var (x,z)=Design.Rotate(seat[0],seat[2],owner.Turns);
                    float t=clock+i*137;
                    float tilt=simmer[i]*GameMath.Sin(t/50)/60;
                    float px=GameMath.Sin(t/300)*5/16, pz=GameMath.Cos(t/300)*5/16;
                    float scale=owner.PotScale;
                    matrix.Identity().Translate(pos.X-camera.X+.5+x/16,pos.Y-camera.Y+(seat[1]+5.5f*scale)/16,pos.Z-camera.Z+.5+z/16)
                        .RotateY(owner.Turns*GameMath.PIHALF)
                        .Scale(scale,scale,scale)
                        .Translate(-px,0,-pz).RotateX(tilt).RotateZ(tilt).Translate(px-.5f,0,pz-.5f);
                    shader.ModelMatrix=matrix.Values;
                    render.RenderMultiTextureMesh(lid,"tex");
                }
            }
            finally { shader.Stop(); }
        }

        void StopBoiling()
        {
            boiling?.Stop();
            boiling?.Dispose();
            boiling=null;
        }

        public void Dispose()
        {
            StopBoiling();
            for (int i=0;i<MaxCells;i++)
            {
                meshes[i]?.Dispose();
                meshes[i]=null;
                ceramics[i]=null;
            }
        }
    }
}
