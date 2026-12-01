using System;
using System.Collections.Generic;
using SharpDX.Direct3D11;
using SharpDX.DXGI;
using SpaceEngineersVR.Plugin;
using SpaceEngineersVR.Wrappers;
using VRageMath;

namespace SpaceEngineersVR.Player
{
    internal static class RemoteFeed
    {
        private static readonly TextureCopy image=new TextureCopy();
        private static long source;
        private static int wait;
        internal static Vector2I Resolution => Size(Common.Config?.RemoteFeedScale ?? 5f/6);
        // A width in 16-pixel steps keeps the height an exact 16:9 integer.
        internal static Vector2I Size(float scale)
        {
            int width=(int)Math.Round(1920*scale/16)*16;
            return new Vector2I(width,width*9/16);
        }
        public static void Render(RemoteView.View view)
        {
            if(view==null) { image.Dispose(); source=0; FeedCamera.Reset(); FeedShadows.Camera.Release(); return; }
            if(view.Immersive)
            {
                if(source!=0 || image.View!=null) { image.Dispose(); source=0; wait=0; FeedShadows.Camera.Release(); }
                FeedCamera.Reset();
                return;
            }
            // A new camera renders immediately.
            if(source==view.Source && --wait>0) return;
            wait=Common.Config?.RemoteFeedInterval ?? 2;
            source=0;
            var size=Resolution;
            var feed=MyManagers.RwTexturesPool.BorrowRtv("SEVR.Remote",size.X,size.Y,Format.R8G8B8A8_UNorm_SRgb);
            object ambient=null;
            long started=FeatureTiming.Start();
            GpuTiming.Begin(GpuTiming.Area.RemoteFeed);
            try
            {
                using(var resources=MyRender11.Resolution==size ? null:new EyeResolution.Scene(size,EyeResolution.Scene.Camera))
                using(var exposure=new RemoteExposure())
                using(var isolated=new RemoteScene(FeedShadows.Camera,view.Character,view.FirstPersonMaterials))
                {
                    MyRender11.DrawGameScene(feed,out ambient);
                    FeedCamera.Capture(view.Source);
                }
                var rendered=(Texture2D)feed.GetResource();
                RemoteHud.Composite(rendered,view);
                RemoteCombat.DrawAmmo(rendered,view);
                image.Store(rendered);
                source=view.Source;
            }
            finally
            {
                if(ambient!=null) new BorrowedRtvTexture(ambient).Release();
                feed.Release();
                FeatureTiming.End(FeatureTiming.Area.RemoteFeed,started);
                GpuTiming.End(GpuTiming.Area.RemoteFeed);
            }
        }
        public static void Reset()
        {
            image.Dispose(); source=0; wait=0; FeedShadows.Camera.Release();
            WindowFrame.Reset("Remote"); RemoteExposure.Reset(RemoteExposure.Camera);
        }
        internal static void Paint(OverlayCanvas canvas,RemoteView.View view) => WindowFrame.Paint(canvas,Frame(view));
        private static WindowFrame.Snapshot Frame(RemoteView.View view) => new WindowFrame.Snapshot {Pose=(Matrix)view.Pose,Width=view.Width,Height=view.Height,
            Hover=view.Hover,Zoom=true,SignalMode=view.SignalMode,Aim=view.AimMode,Pan=view.PanMode,FaceOpacity=view.Face ? view.FaceOpacity:-1};
        internal const float FaceDistance=50,FaceHeightDegrees=22.5f,NearestFace=3,FarthestFace=3000;
        internal static void FaceLayout(MatrixD head,MatrixD orientation,float distance,out MatrixD pose,out float width,out float height)
        {
            height=2*distance*(float)Math.Tan(MathHelper.ToRadians(FaceHeightDegrees)/2); width=height*16/9;
            pose=MatrixD.CreateTranslation(0,0,-distance)*orientation.GetOrientation();
            pose.Translation+=head.Translation;
        }
        // WeaponCore's HUD on the feed does not follow the VR pointer, so the target a grip release would lock is bracketed.
        private const float BracketWidth=.004f;
        private static readonly Vector4 pointedColor=new Vector4(1,0,0,1);
        private static void AddPointed(List<NativeSprite> sprites,RemoteView.View remote,MatrixD view,MatrixD projection)
        {
            if(!remote.Pointed.HasValue) return;
            var sphere=remote.Pointed.Value;
            if(!FeedCamera.TryProject(remote.Source,sphere.Center,sphere.Radius,out var p)) return;
            float w=BracketWidth;
            // Inset by half a bar so the brackets stay on the image at its edges.
            float left=Math.Max(-remote.Width/2+p.X*remote.Width-p.Z*remote.Width,-remote.Width/2+w/2),
                right=Math.Min(-remote.Width/2+p.X*remote.Width+p.Z*remote.Width,remote.Width/2-w/2),
                bottom=Math.Max(remote.Height/2-p.Y*remote.Height-p.W*remote.Height,-remote.Height/2+w/2),
                top=Math.Min(remote.Height/2-p.Y*remote.Height+p.W*remote.Height,remote.Height/2-w/2);
            if(left>=right || bottom>=top) return;
            var half=new Vector2((right-left)/2,(top-bottom)/2);
            foreach(var (from,to) in SignalPainter.Brackets(new Vector2((left+right)/2,(bottom+top)/2),half,Math.Min(half.X,half.Y)*.45f))
                sprites.Add(Bar(remote.Pose,new VRageMath.RectangleF(Math.Min(from.X,to.X)-w/2,Math.Max(from.Y,to.Y)+w/2,Math.Abs(to.X-from.X)+w,Math.Abs(to.Y-from.Y)+w),view,projection));
        }
        private static NativeSprite Bar(MatrixD pose,VRageMath.RectangleF bounds,MatrixD view,MatrixD projection)
        {
            var bar=PhysicalSurface.Quad(null,pose,bounds,new Vector4(0,0,1,1),pointedColor,view,projection);
            bar.Path=@"Textures\GUI\Blank.dds";
            return bar;
        }
        public static void Draw(Texture2D target,RemoteView.View remote,MatrixD view,MatrixD projection,MatrixD head)
        {
            if(remote==null || image.View==null || source!=remote.Source) return;
            if(remote.Immersive) return;
            // On the face, the window keeps only its frame so its buttons stay where they were.
            if(remote.Face)
            {
                var orientation=head; float distance=FaceDistance;
                if(FeedCamera.TryCamera(remote.Source,out var position,out var camera))
                {
                    var tracking=camera.GetOrientation()*remote.WorldToTracking.GetOrientation();
                    var forward=tracking.Forward;
                    // Centred on the camera's ray at the turret's range, so the picture lines up with the world for targets near it.
                    if(remote.FaceDepth>0)
                    {
                        var centre=Vector3D.Transform(position+camera.Forward*remote.FaceDepth,remote.WorldToTracking)-head.Translation;
                        if(centre.LengthSquared()>1) { distance=(float)MathHelper.Clamp(centre.Length(),NearestFace,FarthestFace); forward=centre; }
                    }
                    var built=MatrixD.CreateWorld(Vector3D.Zero,Vector3D.Normalize(forward),Vector3D.Normalize(tracking.Up));
                    if(built.IsValid()) orientation=built;
                }
                DrawFace(target,image.View,head,orientation,distance,view,projection,remote.FaceOpacity,NativeHandLayer.Depth);
            }
            DrawPanel(target,remote.Face ? null:image.View,remote,view,projection,NativeHandLayer.Depth);
        }
        internal static void DrawFace(Texture2D target,ShaderResourceView image,MatrixD head,MatrixD orientation,float distance,MatrixD view,MatrixD projection,
            int opacity=WindowFrame.MinOpacity,ShaderResourceView hands=null)
        {
            FaceLayout(head,orientation,distance,out var pose,out float width,out float height);
            var picture=PhysicalSurface.Quad(image,pose,new VRageMath.RectangleF(-width/2,height/2,width,height),new Vector4(0,0,1,1),
                new Vector4(1,1,1,opacity/100f),view,projection);
            picture.Opaque=opacity==WindowFrame.MaxOpacity;
            NativeSprites.Draw(target,new[] {picture},handDepth:hands);
        }
        internal static void DrawPanel(Texture2D target,ShaderResourceView image,RemoteView.View remote,MatrixD view,MatrixD projection,ShaderResourceView hands=null)
        {
            if(image!=null)
            {
                var sprites=new List<NativeSprite> {PhysicalSurface.Quad(image,remote.Pose,new VRageMath.RectangleF(-remote.Width/2,remote.Height/2,remote.Width,remote.Height),new Vector4(0,0,1,1),Vector4.One,view,projection)};
                AddPointed(sprites,remote,view,projection);
                NativeSprites.Draw(target,sprites,handDepth:hands);
            }
            WindowFrame.Draw(target,"Remote",Frame(remote),view,projection,hands);
            if(remote.RayStart.HasValue && remote.RayEnd.HasValue)
            {
                var delta=remote.RayEnd.Value-remote.RayStart.Value;
                if(delta.LengthSquared()>.0001)
                    PhysicalSurface.Draw(target,new[] {new SurfaceView {Id="CameraRay",Style=SurfaceStyle.Pointer,Width=.002f,Height=(float)delta.Length(),LeftHand=remote.LeftHand,
                        Pose=MatrixD.CreateWorld((remote.RayStart.Value+remote.RayEnd.Value)*.5,Vector3D.Normalize(delta),remote.Pose.Up)}},view,projection,null);
            }
        }
    }
}
