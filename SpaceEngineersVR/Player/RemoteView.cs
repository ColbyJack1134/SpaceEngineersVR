using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.GameSystems;
using Sandbox.ModAPI.Interfaces;
using Sandbox.Game.Weapons;
using Sandbox.Game.World;
using SpaceEngineers.Game.Entities.Blocks;
using SpaceEngineers.Game.Entities.Weapons;
using SpaceEngineersVR.Config;
using SpaceEngineersVR.Player.Control;
using SpaceEngineersVR.Plugin;
using VRageMath;
using VRage.Input;
using VRage.Game.Entity;
using VRageRender;
using VRageRender.Import;

namespace SpaceEngineersVR.Player
{
    internal static class RemoteView
    {
        internal sealed class View
        {
            // Raw tracking space in metres, shared by drawing, contact and window manipulation.
            public MatrixD Pose;
            public float Width,Height;
            public int Hover;
            public int SignalMode;
            public int Ammo=-1,Capacity;
            public long Source;
            public Vector3D? RayStart,RayEnd;
            // The WeaponCore target a grip release would lock, projected onto the image when drawn.
            public BoundingSphereD? Pointed;
            public bool LeftHand;
            public uint Character=uint.MaxValue;
            public string[] FirstPersonMaterials;
            public bool Face;
            public bool Immersive;
            public int FaceOpacity=MenuWindowSetting.DefaultFaceOpacity;
            public MatrixD WorldToTracking=MatrixD.Identity;
            public float FaceDepth;
            public int AimMode=-1;
            public int PanMode=-1;
        }
        private static readonly MenuWindow window=new MenuWindow { BarOffset=.035f,TopMargin=.08f };
        private static readonly WindowInteraction interaction=new WindowInteraction(window);
        private static readonly Action<MyLargeTurretBase,float> turretZoom=AccessTools.MethodDelegate<Action<MyLargeTurretBase,float>>(AccessTools.Method(typeof(MyLargeTurretBase),"ChangeZoomPrecise"));
        private static readonly AccessTools.FieldRef<MyLargeTurretBase,MyEntity> turretYawBase=AccessTools.FieldRefAccess<MyLargeTurretBase,MyEntity>("m_base1");
        private static readonly AccessTools.FieldRef<MyLargeTurretBase,MyEntity> turretHead=AccessTools.FieldRefAccess<MyLargeTurretBase,MyEntity>("m_base2");
        private static object owner,source;
        private static MyCockpit seat;
        private static DateTime last;
        private static int epoch=100000;
        private static string key;
        private static string world;
        private static bool placementDirty;
        private static bool opacityDirty;
        private static int faceOpacity=MenuWindowSetting.DefaultFaceOpacity;
        private static bool FaceScreen => source is MyLargeTurretBase && TurretHeadAim.Face;
        private static bool recenter;
        private static bool immersive;
        private static Matrix immersiveOriginInverse=Matrix.Identity;
        private static MatrixD? turretViewInGrid;
        private static bool turretInset;
        private static MyCameraBlock convertedCamera;
        private static uint[] convertedCameraActors;
        private static float immersiveYaw,immersivePitch,immersiveRoll,immersiveZoom=1;
        private static Matrix ImmersiveOffset => Matrix.CreateFromYawPitchRoll(immersiveYaw,immersivePitch,immersiveRoll);
        private static int immersiveEpoch=300000;
        internal static bool Immersive => immersive;
        internal static bool ImmersiveCamera => immersive && source is MyCameraBlock;
        private static CameraRig.Frame immersiveRig;
        internal static CameraRig.Frame ImmersiveRig => Volatile.Read(ref immersiveRig);
        internal static MatrixD ImmersiveHead(Matrix tracked)
        {
            var rig=ImmersiveRig;
            if(rig==null) return (MatrixD)tracked*PhysicalTrackingToWorld;
            return ImmersiveHead(rig,tracked);
        }
        internal static MatrixD ImmersiveHead(CameraRig.Frame rig,Matrix tracked)
        {
            return MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(rig.Anchor),VrMath.RenderHead(tracked,rig),
                rig.OriginInverse,Matrix.Identity,rig.UnitsPerMeter));
        }
        private static bool cameraPanning;
        private static Vector3D? rayStart,rayEnd;
        private static int lastHover;
        public static bool Pointing => Current?.Hover>0 || interaction.DirectHeld;
        internal static bool PointingFor(Controller hand) => hand==Hand && Pointing;
        private static bool left;
        private static MyCameraBlock pendingCamera;
        private static readonly CameraSwitch cameraSwitch=new CameraSwitch();
        internal sealed class CameraSwitch
        {
            private object turret,previous;
            private DateTime until;
            private Action activate;
            internal bool Pending => activate!=null;
            internal void Begin(object from,object to,DateTime now,Action action)
            { turret=from; previous=to; until=now.AddSeconds(5); activate=action; }
            internal void Cancel() { turret=previous=null; activate=null; }
            internal void Update(object controlled,bool available,DateTime now)
            {
                if(activate==null) return;
                if(!available || now>until || controlled!=turret && controlled!=previous) { Cancel(); return; }
                if(controlled!=previous) return;
                var action=activate; Cancel(); action();
            }
        }
        private static Controller Hand => left ? Player.HandL:Player.HandR;
        internal static bool TryAttachment(Controller hand,out MatrixD wrist,out Vector3D point,out float blend,bool tracking=false) =>
            interaction.TryAttachment(hand,PhysicalTrackingToWorld,tracking,out wrist,out point,out blend) & Current!=null;
        private static MatrixD Aim(Controller hand) => WindowInteraction.Aim(hand,PhysicalTrackingToWorld);
        private static bool Free(Controller hand) => hand.pose.isTracked && !CockpitControls.Held(hand) && !DesktopWindow.OwnsInput &&
            (hand==Player.HandL ? !CockpitTouch.Owns(hand) : !SpatialUi.OwnsRight && !CockpitTouch.OwnsRight);

        public static View Current { get; private set; }
        public static CameraRig.Frame SeatedRig { get; private set; }
        public static bool Active => owner!=null;
        internal static bool CameraSource => source is MyCameraBlock || source is MyLargeTurretBase;
        public static bool RemoteGrid => MySession.Static?.ControlledEntity is MyRemoteControl;
        public static bool OwnsInput { get; private set; }
        // Where the pointing hand's ray meets the feed image (0..1, top-left origin); null when off the image or on the frame.
        internal static Vector2? ImageUV { get; private set; }
        internal static Controller PointerHand => Hand;
        public static bool Turret => IsTurret(MySession.Static?.ControlledEntity);
        internal static bool IsTurret(object entity) => entity is MyLargeTurretBase || entity is MyTurretControlBlock;
        public static MyCockpit HomeSeat => Active ? seat : null;
        internal static MatrixD PhysicalTrackingToWorld => (MatrixD)Player.PlayerToAbsolute.inverted*PhysicalAnchor;
        private static MatrixD PhysicalAnchor => seat!=null ? seat.GetHeadMatrix(true,true):CameraRig.Anchor;
        internal static bool Live(object entity) => entity!=null && (!(entity is VRage.Game.Entity.MyEntity native) || !native.Closed && !native.MarkedForClose);
        internal static bool ExitControlled(object controlled) => controlled is MyRemoteControl || IsTurret(controlled);
        internal static object Owner(object controlled,object camera) => !Live(controlled) ? null : ExitControlled(controlled) ? controlled : camera is MyCameraBlock && Live(camera) ? camera:null;
        internal static object Feed(object controlled,object camera) => camera is MyCameraBlock block ? Usable(block) ? (object)block:null : controlled is MyLargeTurretBase turret && Usable(turret) ? turret:null;
        internal static bool Usable(Sandbox.Game.Entities.Cube.MyFunctionalBlock block) => block!=null && !block.Closed && !block.MarkedForClose && block.IsWorking;
        internal static Sandbox.Game.Entities.IMyControllableEntity PreviousOwner(Sandbox.Game.Entities.IMyControllableEntity controlled) =>
            controlled is MyLargeTurretBase turret ? turret.PreviousControlledEntity :
            controlled is MyTurretControlBlock custom ? custom.PreviousControlledEntity :
            controlled is MyRemoteControl remote ? remote.PreviousControlledEntity : controlled;
        internal static Sandbox.Game.Entities.IMyControllableEntity Previous => PreviousOwner(MySession.Static?.ControlledEntity);
        internal static MyShipController ShipControllerFor(Sandbox.Game.Entities.IMyControllableEntity controlled)
        {
            if(!Live(controlled)) return null;
            var ship=controlled as MyShipController ?? PreviousOwner(controlled) as MyShipController;
            return Live(ship) ? ship:null;
        }
        internal static MyShipController ShipController => Active ? ShipControllerFor(MySession.Static?.ControlledEntity):null;
        internal static MyCockpit SeatFor(Sandbox.Game.Entities.IMyControllableEntity controlled,MyCharacter character) =>
            character?.Parent as MyCockpit ?? PreviousOwner(controlled) as MyCockpit;
        public static bool CharacterAnchor => Active && seat==null && MySession.Static?.LocalCharacter==Previous;
        // Native control can change during a switch action, before UpdateContext runs again.
        public static bool UsesSeat(MyCockpit candidate) => candidate!=null &&
            (Active && candidate==seat || (Turret || RemoteGrid || MySession.Static?.CameraController is MyCameraBlock) && Previous==candidate);
        public static void Reset()
        {
            CancelCameraSwitch();
            RestoreCameraHousing();
            if(seat!=null && !seat.Closed) seat.Pilot?.EnableHead(ThirdPersonView.Active);
            if(placementDirty) Save();
            SaveOpacity();
            owner=source=null; seat=null; Current=null; aimMode=0; cameraPanning=false; SeatedRig=null; Volatile.Write(ref immersiveRig,null); immersive=false; turretViewInGrid=null; turretInset=false; ResetImmersiveOffset(); OwnsInput=false;
            faceOpacity=MenuWindowSetting.DefaultFaceOpacity;
            interaction.Reset(true); recenter=false; rayStart=rayEnd=null; lastHover=0; epoch++;
        }
        public static void Recenter() { recenter=true; }
        internal static void RecenterImmersive()
        {
            if(!immersive || !Player.Headset.pose.isTracked) return;
            immersiveOriginInverse=Matrix.Invert(Player.Headset.pose.deviceToAbsolute.matrix.GetOrientation());
            ResetImmersiveOffset();
            immersiveEpoch++;
            Refresh();
        }
        internal static void Follow(Matrix oldOrigin,Matrix newOrigin)
        { if(Active && seat!=null) { window.Cancel(); window.Pose=WindowSpots.Follow(window.Pose,oldOrigin,newOrigin); } }
        public static void ReleaseInput()
        {
            if(placementDirty) Save();
            SaveOpacity();
            interaction.Reset(); OwnsInput=false; lastHover=0;
            Controls.Static.BlockUntilRelease(); Components.VRMovementComponent.StopActive();
        }
        public static void Exit()
        {
            CancelCameraSwitch();
            ReleaseInput();
            var controlled=MySession.Static?.ControlledEntity;
            // First exit leaves the camera, the next one the remote control.
            if(RemoteGrid && MySession.Static.CameraController is MyCameraBlock remoteCamera)
            { remoteCamera.CubeGrid.GridSystems.CameraSystem.ResetCamera(); return; }
            if(ExitControlled(controlled)) controlled.Use();
            else if(MySession.Static?.CameraController is MyCameraBlock camera) camera.CubeGrid.GridSystems.CameraSystem.ResetCamera();
        }
        public static void CycleView()
        {
            if(!Active || !CameraSource) { ThirdPersonView.Toggle(); return; }
            var current=immersive ? ViewMode.Immersive : ThirdPersonView.Active ? ViewMode.Third : ViewMode.First;
            var next=NextView(current,ThirdPersonView.Available);
            ReleaseInput();
            if(next!=ViewMode.Immersive) RestoreCameraHousing();
            if(current==ViewMode.Third) ThirdPersonView.Toggle();
            else if(next==ViewMode.Third) { ThirdPersonView.Toggle(); return; }
            immersive=next==ViewMode.Immersive;
            turretViewInGrid=null;
            turretInset=false;
            ResetImmersiveOffset();
            if(immersive)
            {
                CockpitControls.Release(); CockpitTouch.Reset();
                var head=Player.Headset.pose.deviceToAbsolute.matrix.GetOrientation();
                immersiveOriginInverse=Matrix.Invert(head);
            }
            immersiveEpoch++;
            Refresh();
        }
        internal enum ViewMode { First, Third, Immersive }
        private static void ResetImmersiveOffset()
        { immersiveYaw=immersivePitch=immersiveRoll=0; immersiveZoom=1; }
        internal static void ResetImmersiveView()
        { if(!immersive) return; ResetImmersiveOffset(); Refresh(); }
        internal static ViewMode NextView(ViewMode current,bool thirdPersonAvailable) => thirdPersonAvailable ?
            current==ViewMode.First ? ViewMode.Third : current==ViewMode.Third ? ViewMode.Immersive : ViewMode.First :
            current==ViewMode.Immersive ? ViewMode.First : ViewMode.Immersive;
        internal static MatrixD TurretViewAnchor(MatrixD cameraView,MatrixD playerAnchor)
        {
            var anchor=playerAnchor.GetOrientation();
            anchor.Translation=MatrixD.Invert(cameraView).Translation;
            return anchor;
        }
        internal static MatrixD GatlingViewAnchor(MatrixD cameraView,float forwardOffset)
        {
            var anchor=MatrixD.Invert(cameraView);
            anchor.Translation-=anchor.Forward*forwardOffset;
            return anchor;
        }
        internal static double? CameraLensDepth(string subtype,string model)
        {
            string path=model?.Replace('\\','/');
            if(subtype=="LargeCameraBlock" && string.Equals(path,"Models/Cubes/Large/Camera.mwm",StringComparison.OrdinalIgnoreCase)) return 1.09;
            if(subtype=="SmallCameraBlock" && string.Equals(path,"Models/Cubes/Small/Camera.mwm",StringComparison.OrdinalIgnoreCase)) return .11;
            return null;
        }
        internal static bool TopCameraBody(string subtype,string model) =>
            (subtype=="LargeCameraTopMounted" && string.Equals(model?.Replace('\\','/'),"Models/Cubes/Large/CameraReskin.mwm",StringComparison.OrdinalIgnoreCase)) ||
            (subtype=="SmallCameraTopMounted" && string.Equals(model?.Replace('\\','/'),"Models/Cubes/Small/CameraReskin.mwm",StringComparison.OrdinalIgnoreCase));
        internal static string[] CameraCutoutMaterials(string subtype,string model) =>
            CameraLensDepth(subtype,model).HasValue ? subtype=="LargeCameraBlock" ? largeCameraCutout:smallCameraCutout:null;
        internal static MatrixD CameraLensAnchor(MatrixD cameraView,MatrixD blockWorld,double depth)
        {
            var anchor=MatrixD.Invert(cameraView);
            anchor.Translation=Vector3D.Transform(new Vector3D(0,0,depth),blockWorld);
            return anchor;
        }
        internal static MatrixD TurretViewRoll(MatrixD anchor,int degrees)
        {
            MyViewRotation.ApplyRoll(degrees,ref anchor);
            return anchor;
        }
        private static readonly HashSet<string> stockTurretModels=new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Models/Cubes/Large/GatlingTurret.mwm","Models/Cubes/Small/GatlingTurret.mwm",
            "Models/Cubes/Large/GatlingTurretReskin.mwm","Models/Cubes/Small/GatlingTurretReskin.mwm",
            "Models/Cubes/Large/MissileTurret.mwm","Models/Cubes/Small/MissileTurret.mwm",
            "Models/Cubes/Large/RocketTurretReskin.mwm","Models/Cubes/Small/RocketTurretReskin.mwm",
            "Models/Cubes/Large/InteriorTurret.mwm","Models/Cubes/Large/HeavyCalibreTurret.mwm",
            "Models/Cubes/Large/MediumCalibreTurret.mwm","Models/Cubes/Small/MediumCalibreTurret_Base.mwm",
            "Models/Cubes/Large/ArtilleryTurret.mwm","Models/Cubes/Large/AssaultTurretReskin.mwm",
            "Models/Cubes/Small/AssaultTurretReskin.mwm","Models/Cubes/Small/AutocannonTurret_Base.mwm",
            "Models/Cubes/Small/AutocannonTurretReskin_Base.mwm"
        };
        private static readonly string[] largeCameraCutout={"CameraLens","BlackMattePlastic"};
        private static readonly string[] smallCameraCutout={"CameraLens","PaintedMetal_VeryDark"};
        internal static bool StockTurretModel(string model) => model!=null && stockTurretModels.Contains(model.Replace('\\','/'));
        private static bool Type2Gatling(MyLargeTurretBase turret) =>
            string.Equals(turret.BlockDefinition.Model?.Replace('\\','/'),"Models/Cubes/Large/GatlingTurretReskin.mwm",StringComparison.OrdinalIgnoreCase);
        private static bool CenteredArtillery(MyLargeTurretBase turret)
        {
            string model=turret.BlockDefinition.Model?.Replace('\\','/');
            return string.Equals(model,"Models/Cubes/Large/ArtilleryTurret.mwm",StringComparison.OrdinalIgnoreCase) ||
                string.Equals(model,"Models/Cubes/Large/HeavyCalibreTurret.mwm",StringComparison.OrdinalIgnoreCase);
        }
        private static bool Type2Assault(MyLargeTurretBase turret) =>
            string.Equals(turret.BlockDefinition.Model?.Replace('\\','/'),"Models/Cubes/Large/AssaultTurretReskin.mwm",StringComparison.OrdinalIgnoreCase);
        private static void RestoreCameraHousing()
        {
            if(convertedCameraActors==null) return;
            foreach(uint id in convertedCameraActors)
                MyRenderProxy.UpdateModelProperties(id,"PaintedMetal_Colorable",0,RenderFlags.NoBackFaceCulling,null,null);
            convertedCamera=null;
            convertedCameraActors=null;
        }
        internal static MatrixD CenterTurretEye(MatrixD head,MatrixD block)
        {
            // The installed artillery barrel model places its camera 0.534 m above the head origin.
            head.Translation=block.Translation+block.Up*(Vector3D.Dot(head.Translation-block.Translation,block.Up)+.534);
            return head;
        }
        private static bool RegularGatling(MyLargeTurretBase turret) =>
            turret is MyLargeGatlingTurret && string.IsNullOrEmpty(turret.BlockDefinition.Id.SubtypeName) &&
            turret.BlockDefinition.ForwardCameraOffset>0;
        internal static bool SuppressTurretShotEffects(MyGunBase gun) =>
            !Common.Config.ImmersiveTurretEffects && immersive && turretInset && gun?.User is MyLargeTurretBase turret &&
            ReferenceEquals(source,turret) && ReferenceEquals(turret.GunBase,gun);
        private static uint[] TurretOcclusionActors(MyLargeTurretBase turret)
        {
            var actors=new List<uint>();
            string model=turret.BlockDefinition.Model?.Replace('\\','/');
            bool clearYawBase=string.Equals(model,"Models/Cubes/Large/GatlingTurret.mwm",StringComparison.OrdinalIgnoreCase);
            var part=clearYawBase ? turretHead(turret):turretYawBase(turret);
            if(part!=null) Collect(part,actors,clearYawBase);
            if(Type2Gatling(turret) || Type2Assault(turret))
            {
                var head=turretHead(turret);
                if(head!=null) Collect(head,actors);
            }
            return actors.ToArray();
        }
        private static uint[] CameraActors(MyCameraBlock camera)
        {
            var actors=new List<uint>();
            Collect(camera,actors);
            return actors.ToArray();
        }
        private static void Collect(MyEntity part,List<uint> actors,bool children=true)
        {
            if(part.Render!=null)
                foreach(uint id in part.Render.RenderObjectIDs) if(id!=uint.MaxValue) actors.Add(id);
            if(children) foreach(var child in part.Subparts.Values) Collect(child,actors);
        }
        private static void CancelCameraSwitch()
        { pendingCamera=null; cameraSwitch.Cancel(); }
        internal static bool SwitchToCamera(MyCameraBlock camera)
        {
            var controlled=MySession.Static?.ControlledEntity;
            if(!IsTurret(controlled)) return false;
            if(!AvailableCamera(camera)) return false;
            var previous=PreviousOwner(controlled);
            if(!Live(previous)) return false;
            Exit();
            pendingCamera=camera;
            cameraSwitch.Begin(controlled,previous,DateTime.UtcNow,()=> {
                CancelCameraSwitch(); ReleaseInput(); camera.RequestSetView();
            });
            return true;
        }
        private static void UpdateCameraSwitch()
        {
            if(pendingCamera==null) return;
            var session=MySession.Static;
            bool available=Main.WorldAvailable && session?.LocalCharacter?.IsDead==false && !Main.MenuOpen &&
                Player.Headset.pose.isTracked && AvailableCamera(pendingCamera);
            cameraSwitch.Update(session?.ControlledEntity,available,DateTime.UtcNow);
            if(!cameraSwitch.Pending) pendingCamera=null;
        }
        public static void UpdateContext()
        {
            if(immersive && VrSubmit.HeadsetAsleep) EndImmersiveForDesktop();
            UpdateCameraSwitch();
            var session=MySession.Static;
            var character=session?.LocalCharacter;
            object next=Owner(session?.ControlledEntity,session?.CameraController);
            if(character==null || character.IsDead || !Main.WorldAvailable || !Plugin.PatchGroups.CameraFeeds.Enabled || next is VRage.Game.Entity.MyEntity entity && (entity.Closed || entity.MarkedForClose)) next=null;
            var home=next==null ? null:SeatFor(session.ControlledEntity,character);
            if(home!=null && (home.Closed || home.MarkedForClose || home.Pilot!=character)) next=null;
            if(next==null) { if(Active) { ReleaseInput(); Reset(); } return; }
            bool changed=!ReferenceEquals(owner,next);
            if(!Active || seat!=home)
            {
                ReleaseInput(); Reset(); owner=next; seat=home;
                key="Remote/"+(seat?.BlockDefinition.Id.SubtypeName ?? "Character");
                world=session.CurrentPath;
                if(seat==null) { CameraRig.Begin(character); CameraRig.End(character); }
                Place(); Restore();
            }
            else if(changed) { ReleaseInput(); owner=next; cameraPanning=false; }
            if(changed && next is MyRemoteControl remote && !(session.CameraController is MyCameraBlock))
            {
                // Native AssignControl opens this camera only for character-origin control.
                long id=((Sandbox.ModAPI.Ingame.IMyTerminalBlock)remote).GetValue<long>("CameraList");
                MyEntities.TryGetEntityById(id,out var assigned);
                var camera=assigned as MyCameraBlock;
                if(!AvailableCamera(camera)) camera=remote.CubeGrid.GetFatBlocks<MyCameraBlock>().FirstOrDefault(AvailableCamera);
                camera?.RequestSetView();
            }
            var feed=Feed(session.ControlledEntity,session.CameraController);
            if(!ReferenceEquals(source,feed)) { RestoreCameraHousing(); ReleaseInput(); source=feed; cameraPanning=false; immersive=false; turretViewInGrid=null; turretInset=false; ResetImmersiveOffset(); Volatile.Write(ref immersiveRig,null); immersiveEpoch++; }
            if(PannableCamera==null) cameraPanning=false;
            var saved=Feed();
            aimMode=Clamp(saved?.AimMode ?? 0,2);
            if(!opacityDirty) faceOpacity=ClampOpacity(saved?.FaceOpacity ?? MenuWindowSetting.DefaultFaceOpacity);
            Refresh();
        }
        private static void EndImmersiveForDesktop()
        {
            RestoreCameraHousing();
            ReleaseInput();
            immersive=false; turretViewInGrid=null; turretInset=false;
            ResetImmersiveOffset(); Volatile.Write(ref immersiveRig,null); immersiveEpoch++;
        }
        private static bool AvailableCamera(MyCameraBlock camera) => Usable(camera) && MyGridCameraSystem.CameraIsInRangeAndPlayerHasAccessLocal(camera);
        public static void Refresh()
        {
            if(!Active) return;
            CameraRig.Frame nextRig=null;
            if(immersive && Player.Headset.pose.isTracked)
            {
                MatrixD view=source is MyCameraBlock camera ? camera.GetViewMatrix() :
                    source is MyLargeTurretBase turret ? turret.GetHeadMatrix(true,true) : MatrixD.Identity;
                if(view.IsValid())
                {
                    MatrixD anchor;
                    uint[] cameraActors=null;
                    string[] hiddenMaterials=null;
                    double nearClip=0;
                    if(source is MyLargeTurretBase large)
                    {
                        var grid=large.CubeGrid.WorldMatrix;
                        if(!turretViewInGrid.HasValue)
                        {
                            var headPart=turretHead(large);
                            turretInset=headPart!=null && StockTurretModel(large.BlockDefinition.Model) && TurretOcclusionActors(large).Length>0;
                            var entry=turretInset ? RegularGatling(large) ?
                                TurretViewRoll(GatlingViewAnchor(view,large.BlockDefinition.ForwardCameraOffset),-large.ViewRotation) : headPart.WorldMatrix :
                                TurretViewAnchor(view,PhysicalAnchor);
                            if(turretInset && CenteredArtillery(large)) entry=CenterTurretEye(entry,large.WorldMatrix);
                            turretViewInGrid=entry*MatrixD.Invert(grid);
                        }
                        anchor=TurretViewRoll(turretViewInGrid.Value*grid,large.ViewRotation);
                        if(turretInset && !RegularGatling(large)) nearClip=.4*large.CubeGrid.GridSize;
                    }
                    else if(source is MyCameraBlock block)
                    {
                        cameraActors=CameraActors(block);
                        string subtype=block.BlockDefinition.Id.SubtypeName,model=block.BlockDefinition.Model;
                        var inset=CameraLensDepth(subtype,model);
                        anchor=inset.HasValue && cameraActors.Length>0 ? CameraLensAnchor(view,block.WorldMatrix,inset.Value) : MatrixD.Invert(view);
                        if(inset.HasValue && cameraActors.Length>0 && (!ReferenceEquals(convertedCamera,block) ||
                            convertedCameraActors==null || convertedCameraActors[0]!=cameraActors[0]))
                        {
                            RestoreCameraHousing();
                            // The native model-property update resolves camera proxy materials before the eye cutout.
                            foreach(uint id in cameraActors)
                                MyRenderProxy.UpdateModelProperties(id,"PaintedMetal_Colorable",RenderFlags.NoBackFaceCulling,0,null,null);
                            convertedCamera=block;
                            convertedCameraActors=cameraActors;
                        }
                        else if(!inset.HasValue || cameraActors.Length==0) RestoreCameraHousing();
                        if(TopCameraBody(subtype,model)) cameraActors=null;
                        else if(inset.HasValue && cameraActors.Length>0) hiddenMaterials=CameraCutoutMaterials(subtype,model);
                    }
                    else anchor=MatrixD.Invert(view);
                    bool turretSource=source is MyLargeTurretBase;
                    var origin=turretSource && !turretInset ?
                        Player.PlayerToAbsolute.inverted.GetOrientation() : immersiveOriginInverse;
                    if(turretSource) anchor=(MatrixD)ImmersiveOffset*anchor;
                    var head=Player.Headset.pose.deviceToAbsolute.matrix;
                    var trackingToWorld=MatrixD.CreateTranslation(-(Vector3D)head.Translation)*(MatrixD)origin*anchor;
                    var hidden=turretInset && source is MyLargeTurretBase activeTurret ? TurretOcclusionActors(activeTurret):cameraActors;
                    nextRig=new CameraRig.Frame(anchor,origin,immersiveEpoch,rotationOnly:true,trackingToWorld:trackingToWorld,zoom:immersiveZoom,immersive:true,hiddenActors:hidden,hiddenMaterials:hiddenMaterials,nearClip:nearClip);
                }
                else { immersive=false; RestoreCameraHousing(); }
            }
            if(seat!=null)
            {
                SeatedRig=new CameraRig.Frame(seat.GetHeadMatrix(true,true),Player.PlayerToAbsolute.inverted,epoch);
                // Native camera release shows the pilot's head.
                seat.Pilot?.EnableHead(ThirdPersonView.Active || immersive);
            }
            Volatile.Write(ref immersiveRig,nextRig);
            Publish();
        }
        private static void Place()
        {
            var head=Player.Headset.pose.deviceToAbsolute.matrix;
            window.Aspect=9f/16;
            if(seat!=null && CockpitScreens.Main(seat,((MatrixD)head*PhysicalTrackingToWorld).Translation,out var screen,out var area))
            {
                window.Stop(); window.Width=CockpitScreens.Fit(area,window.Aspect,MenuWindow.MinWidth);
                window.Pose=(Matrix)(screen*MatrixD.Invert(PhysicalTrackingToWorld));
            }
            else window.Place(head);
            interaction.Reset();
            recenter=false;
        }
        public static void Update()
        {
            OwnsInput=false; rayStart=rayEnd=null; ImageUV=null;
            if(Current==null) { interaction.Reset(); return; }
            if(immersive) { interaction.Reset(); Publish(); return; }
            if(recenter) { Place(); Save(); }
            var now=DateTime.UtcNow; float seconds=(float)Math.Min(.05,Math.Max(0,(now-last).TotalSeconds)); last=now;
            var controls=Controls.Static;
            if((!Turret || TurretHeadAim.Active) && PanningCamera==null && InputRouter.Gameplay && !Main.MenuOpen && CockpitControls.OwnsRightThumb)
                Zoom(-controls.ThrustRotate.Position.Y*seconds*ZoomSpeed);
            if(InputRouter.Gameplay && !Main.MenuOpen) left=interaction.PickHand(Hand,Free,Aim)==Player.HandL;
            var hand=Hand;
            bool available=InputRouter.Gameplay && !Main.MenuOpen && !ThirdPersonView.Manipulating && Free(hand);
            if(!available) { interaction.Reset(); if(placementDirty) Save(); SaveOpacity(); window.Stop(); lastHover=0; Publish(); return; }
            bool face=FaceScreen;
            if(!face && interaction.HeldAction==WindowFrame.OpacityHover) ReleaseInput();
            MatrixD aim=Aim(hand);
            var Reachable=WindowInteraction.Reachable(window,aim,PhysicalTrackingToWorld);
            int ExtraHit(Vector3 point,bool near)
            {
                int control=WindowFrame.Control(point,window.Width,window.Height,window.BarOffset,true,false,false,true,TurretHeadAim.Available,PannableCamera!=null,face);
                if(control!=0) return control;
                return near && !face && Math.Abs(point.X)<window.Width/2 && Math.Abs(point.Y)<window.Height/2 ? 1:0;
            }
            bool wasSliding=interaction.HeldAction==WindowFrame.OpacityHover;
            interaction.Update(hand,(Matrix)aim,seconds,ExtraHit,Reachable);
            int hover=interaction.Hover;
            if(interaction.Hit && hover==0 && !interaction.Active)
            {
                var point=interaction.Point;
                if(!face && Math.Abs(point.X)<window.Width/2 && Math.Abs(point.Y)<window.Height/2) ImageUV=window.UV(point);
            }
            OwnsInput=interaction.Active || interaction.Released;
            if(interaction.Changed) placementDirty=true;
            if(interaction.Released && !wasSliding) Save();
            if(wasSliding && !interaction.Active) SaveOpacity();
            if(interaction.Ray(aim,Reachable,out var start,out var end)) {rayStart=start; rayEnd=end;}
            if(interaction.HeldAction==WindowFrame.OpacityHover)
            {
                hover=WindowFrame.OpacityHover;
                if(interaction.Hit && Reachable(interaction.Point))
                {
                    int opacity=WindowFrame.OpacityAt(interaction.Point.X,window.Width);
                    opacityDirty|=faceOpacity!=opacity;
                    faceOpacity=opacity;
                }
            }
            else if(interaction.Captured)
            {
                interaction.Grab(hand,PhysicalTrackingToWorld);
                if(interaction.HeldAction==WindowFrame.SignalsHover) CycleSignals();
                if(interaction.HeldAction==WindowFrame.AimHover) CycleAim();
                if(interaction.HeldAction==WindowFrame.PanHover) TogglePanning();
                if(interaction.HeldAction==3 || interaction.HeldAction==4) Zoom(interaction.HeldAction==3 ? .12f:-.12f);
            }
            else if(interaction.Active && (hover==3 || hover==4) && interaction.HeldAction==hover) Zoom((hover==3 ? 1:-1)*seconds*.6f);
            // Turret and remote-grid feeds keep firing through the image; only their buttons and handles claim input.
            if(hover!=0 || interaction.Active || rayStart.HasValue && !Turret && !RemoteGrid) WindowInteraction.Claim(hand);
            lastHover=hover;
            Publish(window.Drag!=0 ? window.Drag:hover);
        }
        internal static int NextSignalMode(int mode) => (mode+1)%4;
        internal static float ZoomX(float width,bool plus) => WindowFrame.ZoomX(width,plus);
        // Feed preferences are kept per block and world.
        private static long FeedId => (source as VRage.Game.Entity.MyEntity)?.EntityId ?? 0;
        private static MenuWindowSetting Feed()
        {
            long id=FeedId;
            return Common.Config?.MenuWindows?.FirstOrDefault(s=>s.Screen=="CameraSignals" && s.World==world && s.Cockpit==id);
        }
        private static void StoreFeed(Action<MenuWindowSetting> change)
        {
            long id=FeedId; var old=Feed();
            var saved=new MenuWindowSetting {Screen="CameraSignals",World=world,Cockpit=id,SignalMode=old?.SignalMode ?? 0,
                AimMode=old?.AimMode ?? 0,FaceOpacity=old?.FaceOpacity ?? MenuWindowSetting.DefaultFaceOpacity};
            change(saved);
            Common.Config.MenuWindows=Common.Config.MenuWindows.Where(s=>s.Screen!=saved.Screen || s.World!=world || s.Cockpit!=id).Concat(new[] {saved}).ToArray();
            aimMode=Clamp(saved.AimMode,2);
        }
        private static int ClampOpacity(int opacity) => Math.Max(WindowFrame.MinOpacity,Math.Min(WindowFrame.MaxOpacity,opacity));
        private static void SaveOpacity()
        {
            if(!opacityDirty) return;
            opacityDirty=false;
            StoreFeed(s=>s.FaceOpacity=faceOpacity);
        }
        private static int Clamp(int mode,int max) => Math.Max(0,Math.Min(max,mode));
        private static int ReadSignalMode() => Clamp(Feed()?.SignalMode ?? 0,3);
        private static int aimMode;
        internal static int AimMode => Active ? aimMode : 0;
        internal static void CycleAim() => StoreFeed(s=>s.AimMode=(Clamp(s.AimMode,2)+1)%3);
        internal static void CycleSignals() => StoreFeed(s=>s.SignalMode=NextSignalMode(Clamp(s.SignalMode,3)));
        private static readonly string[] signalNames={"default","full","no names","off"};
        internal static string SignalsLabel => "Screen signals: "+signalNames[ReadSignalMode()];
        private static void Publish(int hover=-1)
        {
            if(!Active || source==null) { Current=null; return; }
            RemoteCombat.ReadAmmo(source as MyLargeTurretBase,out int ammo,out int capacity);
            var character=MySession.Static?.LocalCharacter;
            long feed=(source as VRage.Game.Entity.MyEntity)?.EntityId ?? 0;
            var pointed=TargetLock.Preview;
            BoundingSphereD? pointedSphere=pointed!=null && !pointed.Closed ? pointed.PositionComp.WorldVolume : (BoundingSphereD?)null;
            bool face=FaceScreen;
            Current=new View { Pose=(MatrixD)window.Pose,Width=window.Width,Height=window.Height,Hover=hover<0 ? window.Drag!=0 ? window.Drag:lastHover : hover,
                SignalMode=ReadSignalMode(),Ammo=ammo,Capacity=capacity,Pointed=pointedSphere,FaceOpacity=faceOpacity,
                RayStart=rayStart,RayEnd=rayEnd,LeftHand=left,Source=feed,Face=face,Immersive=immersive,WorldToTracking=face ? MatrixD.Invert(PhysicalTrackingToWorld):MatrixD.Identity,FaceDepth=face && MySession.Static.ControlledEntity is MyLargeTurretBase faced ? TurretHeadAim.FaceDepth(faced):0,
                AimMode=TurretHeadAim.Available ? TurretHeadAim.Mode : -1,
                PanMode=PannableCamera==null ? -1:cameraPanning ? 1:0,
                Character=character?.Render.GetRenderObjectID() ?? uint.MaxValue,FirstPersonMaterials=FirstPersonMaterials(character?.Definition) };
        }
        private static Sandbox.Definitions.MyCharacterDefinition materialsDefinition;
        private static string[] materials;
        // EnableHead and EnableBag hide these from every view, the feed included.
        internal static string[] FirstPersonMaterials(Sandbox.Definitions.MyCharacterDefinition definition)
        {
            if(definition==null) return null;
            if(definition!=materialsDefinition)
            { materials=(definition.MaterialsDisabledIn1st ?? new string[0]).Concat(new[] {"Backpack"}).ToArray(); materialsDefinition=definition; }
            return materials;
        }
        internal static void Axes(Vector2 right,Vector2 left,float speed,out Vector2 aim,out float zoom)
        { aim=new Vector2(-VrMath.Deadzone(right.Y),VrMath.Deadzone(right.X))*speed; zoom=-VrMath.Deadzone(left.Y); }
        internal static void ControlImmersive()
        {
            var controlled=MySession.Static?.ControlledEntity;
            if(ImmersiveCamera)
            {
                controlled?.MoveAndRotate(Vector3.Zero,Vector2.Zero,0);
                controlled?.MoveAndRotateStopped();
                return;
            }
            var right=Controls.Static.ThrustRotate.Position;
            var left=Controls.Static.ThrustLRFB.Position;
            if(FloatingWindows.OwnsInput || CockpitControls.Adjusting) right=left=Vector2.Zero;
            const float step=1f/60;
            immersiveYaw=MathHelper.WrapAngle(immersiveYaw-right.X*MathHelper.ToRadians(90)*step);
            immersivePitch=MathHelper.Clamp(immersivePitch+right.Y*MathHelper.ToRadians(90)*step,
                -MathHelper.ToRadians(89),MathHelper.ToRadians(89));
            immersiveRoll=MathHelper.WrapAngle(immersiveRoll+left.X*MathHelper.ToRadians(60)*step);
            immersiveZoom=MathHelper.Clamp(immersiveZoom*(float)Math.Exp(left.Y*step*Common.Config.CameraZoomSensitivity),1,4);
            Refresh();
            if(controlled is MyLargeTurretBase turret)
            {
                if(Previous is MyShipController) ControlHeadTurret(Vector3.Zero,Vector2.Zero,0);
                else turret.MoveAndRotate(Vector3.Zero,TurretHeadAim.Indicator(turret),0);
            }
            else { controlled?.MoveAndRotate(Vector3.Zero,Vector2.Zero,0); controlled?.MoveAndRotateStopped(); }
        }
        private static void ReadAim(float speed,out Vector2 aim,out float zoom)
        {
            var controls=Controls.Static;
            Axes(controls.ThrustRotate.Position,controls.ThrustLRFB.Position,speed,out aim,out zoom);
            if(controls.ThrustRoll.IsPressed) { zoom-=VrMath.Deadzone(controls.ThrustRotate.Position.Y); aim.X=0; }
            CockpitControls.ApplyTurret(speed,ref aim,ref zoom);
            aim*=Common.Config.TurretAimSensitivity;
            if(OwnsInput || CockpitControls.Adjusting) { aim=Vector2.Zero; zoom=0; }
        }
        internal static MyCameraBlock PannableCamera => !Turret && source is MyCameraBlock camera && camera.IsActive && camera.EnablePanning && Usable(camera) ? camera:null;
        internal static MyCameraBlock PanningCamera => cameraPanning ? PannableCamera:null;
        internal static void TogglePanning()
        {
            if(PannableCamera==null) return;
            cameraPanning=!cameraPanning;
            ReleaseInput(); InputRouter.Update();
        }
        internal static void ControlCamera(float speed,bool keyboardOnly)
        {
            var camera=PanningCamera;
            if(camera==null) return;
            var aim=Vector2.Zero; float zoom=0;
            if(!keyboardOnly) ReadAim(speed,out aim,out zoom);
            if(Common.Config.EnableKeyboardAndMouseControls && VRage.Input.MyInput.Static!=null) aim+=VRage.Input.MyInput.Static.GetRotation();
            if(FloatingWindows.OwnsInput || CockpitControls.Adjusting) { aim=Vector2.Zero; zoom=0; }
            MySession.Static.ControlledEntity?.MoveAndRotate(Vector3.Zero,Vector2.Zero,0);
            MySession.Static.ControlledEntity?.MoveAndRotateStopped();
            camera.Rotate(aim,0);
            Zoom(zoom*ZoomSpeed/60);
        }
        public static void ControlTurret(float speed)
        {
            ReadAim(speed,out var aim,out float zoom);
            var turret=MySession.Static.ControlledEntity; var move=Vector3.Zero; float roll=0;
            if(TurretHeadAim.Active && turret is MyLargeTurretBase large) { aim=TurretHeadAim.Indicator(large); TurretHeadAim.LimitZoom(large); }
            else KeyboardMouseInput.Add(turret,ref move,ref aim,ref roll);
            turret.MoveAndRotate(Vector3.Zero,aim,0);
            Zoom(zoom*ZoomSpeed/60);
        }
        // Radians of field of view per second at full stick; stick zoom runs once per simulation update.
        private const float ZoomSpeed=.6f;
        internal static float StickZoom(float stick) => -VrMath.Deadzone(stick)*ZoomSpeed/60;
        // Two native calls: the first turns the turret, the second (rotate-ship form) passes the flight input to the ship, as vanilla does with Alt held.
        internal static void ControlHeadTurret(Vector3 move,Vector2 rotate,float roll)
        {
            if(!(MySession.Static.ControlledEntity is MyLargeTurretBase turret)) return;
            TurretHeadAim.LimitZoom(turret);
            turret.MoveAndRotate(Vector3.Zero,TurretHeadAim.Indicator(turret),0,false,false);
            turret.MoveAndRotate(move,rotate,roll,false,true);
        }
        public static void Zoom(float delta)
        {
            if(delta==0 || source==null) return;
            delta*=Common.Config.CameraZoomSensitivity;
            if(immersive)
            {
                immersiveZoom=MathHelper.Clamp(immersiveZoom*(float)Math.Exp(-delta),1,4);
                Refresh();
                return;
            }
            if(source is MyLargeTurretBase turret) turretZoom(turret,delta);
            else if(source is MyCameraBlock camera) camera.ChangeZoomPrecise(delta);
        }
        private static MatrixD TrackingToSeat => (MatrixD)Player.PlayerToAbsolute.inverted*(PhysicalAnchor*seat.PositionComp.WorldMatrixNormalizedInv);
        private static void Save()
        {
            placementDirty=false;
            if(seat==null) return;
            WindowSpots.Store(key,(Matrix)((MatrixD)window.Pose*TrackingToSeat),window.Width,window.Height);
        }
        private static void Restore()
        {
            if(seat==null) return;
            if(!WindowSpots.Find(key,out var local,out var saved) || !saved.Width.IsValid() || saved.Width<MenuWindow.MinWidth || saved.Width>MenuWindow.MaxWidth) return;
            window.Pose=(Matrix)((MatrixD)local*MatrixD.Invert(TrackingToSeat)); window.Width=saved.Width;
        }
    }
}
