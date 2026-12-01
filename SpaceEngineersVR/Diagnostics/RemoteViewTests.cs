#if SEVR_DIAGNOSTICS
using System;
using System.Linq;
using System.IO;
using SharpDX.Direct3D11;
using System.Runtime.Serialization;
using HarmonyLib;
using Sandbox.Game.Entities;
using Sandbox.Game.Weapons;
using SpaceEngineers.Game.Entities.Blocks;
using SpaceEngineersVR.Player;
using SpaceEngineersVR.Player.Control;
using Valve.VR;
using VRageMath;

namespace SpaceEngineersVR.Diagnostics
{
    internal static class RemoteViewTests
    {
        private static void Require(bool value,string message) { if(!value) throw new Exception(message); }
        private static T Entity<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));
        private static void Set(object instance,string name,object value) => AccessTools.Field(instance.GetType(),name).SetValue(instance,value);
        private static void Near(MatrixD actual,MatrixD expected,string message)
        {
            Require(Vector3D.Distance(actual.Translation,expected.Translation)<.00001 &&
                Vector3D.Distance(actual.Right,expected.Right)<.00001 && Vector3D.Distance(actual.Up,expected.Up)<.00001,message);
        }
        private static void Ammo(Action<string> log)
        {
            foreach(string name in new[] {"MyLargeGatlingBarrel","MyLargeMissileBarrel"})
            {
                var type=typeof(MyTurretControlBlock).Assembly.GetType("SpaceEngineers.Game.Entities.Weapons.Barrels."+name,true);
                var field=RemoteCombat.BurstField(type);
                Require(field?.FieldType==typeof(int),"Native turret burst field changed: "+name);
                var barrel=FormatterServices.GetUninitializedObject(type);
                for(int cycle=0;cycle<3;cycle++)
                {
                    for(int shot=0;shot<=140;shot++)
                    {
                        field.SetValue(barrel,140-shot);
                        Require(RemoteCombat.BurstCount((int)field.GetValue(barrel),140,false,int.MaxValue)==140-shot,"Turret burst countdown differs from native barrel");
                    }
                    field.SetValue(barrel,140);
                    Require(RemoteCombat.BurstCount((int)field.GetValue(barrel),140,true,int.MaxValue)==0,"Reload displays refilled barrel count before completion");
                    Require(RemoteCombat.BurstCount((int)field.GetValue(barrel),140,false,int.MaxValue)==140,"Turret refill retains inventory-box offset");
                }
            }
            Require(RemoteCombat.BurstCount(140,140,false,78)==78 && RemoteCombat.BurstCount(140,140,true,78)==0,"Last inventory rounds or timed reload count incorrect");
            Require(RemoteCombat.BurstCount(-1,140,false,0)==0,"Empty turret shows negative ammunition");
            log("PASS turret ammo: installed Gatling/missile barrel counters, three burst/reload cycles, infinite ammo, last partial box and empty supply.");
        }
        internal static void PaintSource(OverlayCanvas source)
        {
                source.Clear(System.Drawing.Color.FromArgb(20,45,62));
                using(var pen=new System.Drawing.Pen(System.Drawing.Color.FromArgb(70,120,135),3))
                {
                    for(int x=0;x<1920;x+=120) source.Graphics.DrawLine(pen,x,0,x,1080);
                    for(int y=0;y<1080;y+=120) source.Graphics.DrawLine(pen,0,y,1920,y);
                    source.Graphics.DrawEllipse(System.Drawing.Pens.White,900,480,120,120);
                    source.Graphics.DrawLine(System.Drawing.Pens.White,920,540,1000,540);
                    source.Graphics.DrawLine(System.Drawing.Pens.White,960,500,960,580);
                }
        }
        internal static void Preview(Device device,string output)
        {
            using(var source=new OverlayCanvas("Camera fixture",1920,1080,1,false,device))
            using(var target=new OverlayCanvas("Play-space screen",1200,800,1,false,device))
            {
                PaintSource(source);
                source.Upload();
                using(var image=new ShaderResourceView(device,source.Texture))
                {
                    var remote=new RemoteView.View {Pose=MatrixD.CreateTranslation(0,1.5,-1.5),Width=1.4f,Height=1.4f*9/16,Hover=0};
                    foreach(bool lean in new[] {false,true})
                    {
                        target.Clear(System.Drawing.Color.FromArgb(8,14,21)); target.Upload();
                        MatrixD head=MatrixD.CreateTranslation(lean ? .22:0,lean ? 1.6:1.5,lean ? -.1:0);
                        RemoteFeed.DrawPanel(target.Texture,image,remote,MatrixD.Invert(head),VrMath.Projection(-.9f,.9f,-.6f,.6f,.03));
                        UiTests.Save(target.Texture,Path.Combine(output,"remote-window-"+(lean ? "lean":"center")+".png"));
                    }
                    var projection=VrMath.Projection(-.65f,.65f,-.43f,.43f,.03);
                    var face=new RemoteView.View {Pose=MatrixD.CreateTranslation(0,-.08,-1.5),Width=MenuWindow.MinWidth,
                        Height=MenuWindow.MinWidth*9/16,AimMode=2,SignalMode=0,Face=true,Hover=WindowFrame.OpacityHover};
                    foreach(int opacity in new[] {WindowFrame.MinOpacity,WindowFrame.MaxOpacity})
                    {
                        face.FaceOpacity=opacity;
                        target.Clear(System.Drawing.Color.FromArgb(30,62,35)); target.Upload();
                        RemoteFeed.DrawFace(target.Texture,image,MatrixD.Identity,MatrixD.Identity,RemoteFeed.FaceDistance,MatrixD.Identity,projection,opacity);
                        RemoteFeed.DrawPanel(target.Texture,null,face,MatrixD.Identity,projection);
                        UiTests.Save(target.Texture,Path.Combine(output,"turret-opacity-"+opacity+".png"));
                    }
                }
            }
            using(var wheel=new OverlayCanvas("Feed actions wheel",1024,1024,1,false,device))
            {
                foreach(bool camera in new[] {false,true})
                {
                    var feed=GameActions.RemoteWheelActions(!camera,true,camera);
                    if(!camera) feed[0]=new ActionChoice("Exit turret",GameActions.ExitFeed.Run,icon:GameActions.ExitFeed.Icon);
                    VoxelToolRenders.Wheel(wheel,new[] {new ToolbarWheel.Group("Quick actions",GameActions.FeedQuickActions(true,false)),
                        new ToolbarWheel.Group(camera ? "Camera":"Turret",feed)},new[] {0,1},output,camera ? "wheel-camera-":"wheel-turret-",
                        action=>action!=GameActions.CockpitBuild);
                }
                var immersive=AccessTools.Field(typeof(RemoteView),"immersive");
                var previous=(bool)immersive.GetValue(null);
                try
                {
                    immersive.SetValue(null,true);
                    var feed=GameActions.RemoteWheelActions(false,true,false);
                    feed[0]=new ActionChoice("Exit turret",GameActions.ExitFeed.Run,icon:GameActions.ExitFeed.Icon);
                    VoxelToolRenders.Wheel(wheel,new[] {new ToolbarWheel.Group("Quick actions",GameActions.FeedQuickActions(true,false)),
                        new ToolbarWheel.Group("Turret",feed)},new[] {1},output,"wheel-turret-immersive-",
                        action=>action!=GameActions.CockpitBuild);
                }
                finally { immersive.SetValue(null,previous); }
            }
            RemoteFeed.Reset();
        }
        private static void LcdFrustum(Action<string> log)
        {
            var eye=new Vector3D(1e6,-2e5,3e5);
            var view=MatrixD.CreateLookAt(eye,eye+Vector3D.Right,Vector3D.Up);
            var frustum=LcdFeed.Frustum(view,-1.4f,1.2f,-1.3f,1.1f,40);
            Func<Vector3D,bool> seen=offset=>frustum.Contains(new BoundingBoxD(eye+offset-.5,eye+offset+.5))!=ContainmentType.Disjoint;
            Require(seen(new Vector3D(10,0,0)) && seen(new Vector3D(70,0,0)) && seen(new Vector3D(10,0,-12)) && seen(new Vector3D(10,-10,0)),
                "LCD frustum skips a screen in view");
            Require(!seen(new Vector3D(-10,0,0)) && !seen(new Vector3D(0,0,10)) && !seen(new Vector3D(0,10,0)) && !seen(new Vector3D(90,0,0)) &&
                !seen(new Vector3D(10,0,-20)),"LCD frustum keeps a screen out of view");
            log("PASS LCD camera frustum: screens ahead, off-centre and up to twice the range are kept; behind, beside, above and beyond twice the range are skipped.");
        }
        public static void Run(Action<string> log)
        {
            Ammo(log);
            var mode=RemoteView.ViewMode.First;
            foreach(var expected in new[] {RemoteView.ViewMode.Third,RemoteView.ViewMode.Immersive,RemoteView.ViewMode.First})
            {
                mode=RemoteView.NextView(mode,true);
                Require(mode==expected,"Seated camera view cycle changed order");
            }
            Require(RemoteView.NextView(RemoteView.ViewMode.First,false)==RemoteView.ViewMode.Immersive &&
                RemoteView.NextView(RemoteView.ViewMode.Immersive,false)==RemoteView.ViewMode.First,
                "Camera view with third person disabled did not skip that view");
            log("PASS camera view cycle: first/third/immersive when third person is available, feed/immersive otherwise");
            var anchor=MatrixD.CreateWorld(new Vector3D(1234567,24,-7654321),Vector3D.Forward,Vector3D.Up);
            var entry=Matrix.CreateRotationY(.4f);
            var immersiveFrame=new CameraRig.Frame(anchor,Matrix.Invert(entry),rotationOnly:true);
            var turned=Matrix.CreateRotationY(.8f)*Matrix.CreateTranslation(.3f,.2f,-.1f);
            var tracked=VrMath.RenderHead(turned,immersiveFrame);
            var centre=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(anchor),tracked,immersiveFrame.OriginInverse,Matrix.Identity));
            Near(centre,MatrixD.CreateRotationY(.4)*anchor,"Immersive camera head rotation or fixed eye position changed");
            var left=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(anchor),tracked,immersiveFrame.OriginInverse,Matrix.CreateTranslation(-.032f,0,0)));
            var right=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(anchor),tracked,immersiveFrame.OriginInverse,Matrix.CreateTranslation(.032f,0,0)));
            Require(Math.Abs(Vector3D.Distance(left.Translation,right.Translation)-.064)<.00001,
                "Immersive camera lost stereo eye separation");
            Require(RemoteView.CameraLensDepth("LargeCameraBlock",@"Models\Cubes\Large\Camera.mwm")==1.09 &&
                RemoteView.CameraLensDepth("SmallCameraBlock","Models/Cubes/Small/Camera.mwm")==.11 &&
                !RemoteView.CameraLensDepth("LargeCameraTopMounted","Models/Cubes/Large/CameraReskin.mwm").HasValue &&
                !RemoteView.CameraLensDepth("ModCamera","Models/Cubes/Large/Camera.mwm").HasValue,
                "Camera lens inset applied to the wrong installed model");
            Require(RemoteView.CameraCutoutMaterials("LargeCameraBlock",@"Models\Cubes\Large\Camera.mwm").SequenceEqual(new[] {"CameraLens","BlackMattePlastic"}) &&
                RemoteView.CameraCutoutMaterials("SmallCameraBlock","Models/Cubes/Small/Camera.mwm").SequenceEqual(new[] {"CameraLens","PaintedMetal_VeryDark"}) &&
                RemoteView.CameraCutoutMaterials("ModCamera","Models/Cubes/Large/Camera.mwm")==null &&
                RemoteView.TopCameraBody("LargeCameraTopMounted","Models/Cubes/Large/CameraReskin.mwm") &&
                RemoteView.TopCameraBody("SmallCameraTopMounted","Models/Cubes/Small/CameraReskin.mwm") &&
                !RemoteView.TopCameraBody("ModCamera","Models/Cubes/Large/CameraReskin.mwm"),
                "Camera backplate cutout or top camera body gate differs from installed models");
            Require(RemoteView.TurretEyeHeight(@"Models\Cubes\Large\ArtilleryTurret.mwm",2.5)==.7 &&
                RemoteView.TurretEyeHeight("Models/Cubes/Large/GatlingTurretReskin.mwm",2.5)==1.5 &&
                RemoteView.TurretEyeHeight("Models/Cubes/Small/AutocannonTurret_Base.mwm",.5)==.45 &&
                RemoteView.TurretEyeHeight("Models/Mods/CustomTurret.mwm",2.5)==1.5,
                "Turret eye height selection changed");
            var mounted=MatrixD.CreateWorld(new Vector3D(200,5,-30),Vector3D.Right,Vector3D.Up);
            var nativeCamera=RemoteView.TurretViewRoll(mounted,90);
            nativeCamera.Translation+=mounted.Forward*.2;
            var lens=RemoteView.CameraLensAnchor(MatrixD.Invert(nativeCamera),mounted,1.09);
            Require(Vector3D.Distance(lens.Translation,Vector3D.Transform(new Vector3D(0,0,1.09),mounted))<.00001 &&
                Vector3D.Distance(lens.Right,nativeCamera.Right)<.00001 && Vector3D.Distance(lens.Up,nativeCamera.Up)<.00001,
                "Camera lens inset changed native view rotation or block-relative placement");
            var handFrame=new CameraRig.Frame(anchor,immersiveFrame.OriginInverse,rotationOnly:true,
                trackingToWorld:MatrixD.CreateTranslation(-(Vector3D)turned.Translation)*(MatrixD)immersiveFrame.OriginInverse*anchor,immersive:true);
            var renderHead=Matrix.CreateRotationY(.8f)*Matrix.CreateTranslation(.6f,.4f,-.2f);
            var handInFront=Matrix.CreateTranslation(0,0,-.3f)*renderHead;
            Near((MatrixD)handInFront*handFrame.RenderTrackingToWorld(renderHead)*MatrixD.Invert(centre),
                MatrixD.CreateTranslation(0,0,-.3),
                "Immersive camera wheel drifted from a hand held in front of the turned head");
            log("PASS immersive camera pose: head turns, lean stays fixed and stereo eye separation remains");
            var playerAnchor=MatrixD.CreateWorld(new Vector3D(100,5,20),Vector3D.Forward,Vector3D.Up);
            var turretA=MatrixD.CreateWorld(new Vector3D(108,6,18),Vector3D.Forward,Vector3D.Up);
            var turretB=MatrixD.CreateWorld(new Vector3D(109,6,18),Vector3D.Right,Vector3D.Up);
            var aimA=RemoteView.TurretViewAnchor(MatrixD.Invert(turretA),playerAnchor);
            var aimB=RemoteView.TurretViewAnchor(MatrixD.Invert(turretB),playerAnchor);
            Require(Vector3D.Distance(aimA.Translation,turretA.Translation)<.00001 &&
                Vector3D.Distance(aimB.Translation,turretB.Translation)<.00001 &&
                Vector3D.Distance(aimA.Forward,aimB.Forward)<.00001,
                "Immersive turret view followed barrel rotation on top of headset rotation");
            var gatlingCamera=RemoteView.AboveTurret(turretB,MatrixD.CreateWorld(turretB.Translation,Vector3D.Forward,Vector3D.Up),1.5);
            Require(Vector3D.Distance(gatlingCamera.Translation,turretB.Translation+Vector3D.Up*1.5)<.00001,
                "Raised turret eye moved off the block up axis");
            var nativeRolled=RemoteView.TurretViewRoll(gatlingCamera,90);
            var unrolled=RemoteView.TurretViewRoll(nativeRolled,-90);
            Near(unrolled,gatlingCamera,"Gatling view rotation was not removed from the saved anchor");
            var reRolled=RemoteView.TurretViewRoll(unrolled,270);
            Near(reRolled,RemoteView.TurretViewRoll(gatlingCamera,270),
                "Gatling view rotation did not update without following the barrel");
            Require(Vector3D.Distance(reRolled.Translation,gatlingCamera.Translation)<.00001,
                "Turret view rotation moved the fixed eye");
            var grid=MatrixD.CreateWorld(new Vector3D(100,0,20),Vector3D.Forward,Vector3D.Up);
            var local=aimA*MatrixD.Invert(grid);
            var fixedEye=local*grid;
            Require(Vector3D.Distance(fixedEye.Translation,aimB.Translation)>.5 &&
                Vector3D.Distance(fixedEye.Forward,aimB.Forward)<.00001,
                "Immersive turret eye moved with barrel rotation");
            var movedGrid=MatrixD.CreateWorld(new Vector3D(120,0,20),Vector3D.Forward,Vector3D.Up);
            Require(Vector3D.Distance((local*movedGrid).Translation,fixedEye.Translation-new Vector3D(100,0,20)+new Vector3D(120,0,20))<.00001,
                "Immersive turret eye did not follow the ship");
            var block=MatrixD.CreateWorld(new Vector3D(108,3,18),Vector3D.Forward,Vector3D.Up);
            var centeredEye=RemoteView.AboveTurret(turretA,block,.7);
            Require(Vector3D.Distance(centeredEye.Translation,turretA.Translation+block.Up*.7)<.00001 &&
                Vector3D.Distance(centeredEye.Forward,turretA.Forward)<.00001,
                "Raised turret eye changed orientation or left the block up axis");
            var trackedTurret=Matrix.CreateRotationY(.8f)*Matrix.CreateTranslation(.3f,.2f,-.1f);
            var calibratedOrigin=Matrix.Invert(Matrix.CreateRotationY(.2f)*Matrix.CreateTranslation(0,1.6f,.3f));
            var turretRig=new CameraRig.Frame(fixedEye,calibratedOrigin.GetOrientation(),rotationOnly:true,immersive:true,zoom:4);
            var turretHead=RemoteView.ImmersiveHead(turretRig,trackedTurret);
            Require(Vector3D.Distance(turretHead.Translation,fixedEye.Translation)<.00001 &&
                Vector3D.Distance(turretHead.Translation,playerAnchor.Translation)>8,
                "Immersive turret aimed from the seat instead of its fixed eye");
            var offset=Matrix.CreateFromYawPitchRoll(MathHelper.Pi,.3f,-.2f);
            var offsetRig=new CameraRig.Frame((MatrixD)offset*fixedEye,calibratedOrigin.GetOrientation(),rotationOnly:true,immersive:true,zoom:4);
            var turnedEye=RemoteView.ImmersiveHead(offsetRig,trackedTurret);
            Require(Vector3D.Distance(turnedEye.Translation,fixedEye.Translation)<.00001 &&
                Vector3D.Distance(turnedEye.Forward,turretHead.Forward)>.5,
                "Immersive offset changed turret aim or moved the fixed eye incorrectly");
            float l=-1.1f,r=.9f,top=-.8f,bottom=1.2f;
            VrMath.ZoomFrustum(ref l,ref r,ref top,ref bottom,2);
            Require(Math.Abs(l+.55f)<.00001 && Math.Abs(r-.45f)<.00001 &&
                Math.Abs(top+.4f)<.00001 && Math.Abs(bottom-.6f)<.00001,
                "Immersive zoom changed the asymmetric stereo frustum");
            log("PASS immersive turret pose: fixed ship-relative eye, free head rotation and no barrel rotation feedback");
            LcdFrustum(log);
            var transfer=new RemoteView.CameraSwitch();
            object from=new object(),to=new object();
            var now=DateTime.UtcNow; int opened=0;
            transfer.Begin(from,to,now,()=>opened++);
            for(int i=0;i<120;i++) transfer.Update(from,true,now.AddMilliseconds(i*16));
            Require(opened==0 && transfer.Pending,"Camera opened before native turret release completed");
            transfer.Update(to,true,now.AddSeconds(2));
            transfer.Update(to,true,now.AddSeconds(3));
            Require(opened==1 && !transfer.Pending,"Camera transfer did not complete exactly once on the previous owner");
            foreach(int cancellation in new[] {0,1,2,3})
            {
                transfer.Begin(from,to,now,()=>opened++);
                if(cancellation==0) transfer.Cancel();
                transfer.Update(cancellation==1 ? new object():to,cancellation!=2,
                    cancellation==3 ? now.AddSeconds(6):now.AddSeconds(1));
                transfer.Update(to,true,now.AddSeconds(2));
                Require(opened==1 && !transfer.Pending,"Cancelled, unavailable, timed-out or unrelated ownership activated a queued camera");
            }
            log("PASS turret-to-camera transfer waits for native release, activates once and cancels on interruption, owner changes, unavailable camera or timeout");
            var home=Entity<MyCockpit>(); var remote=Entity<MyRemoteControl>();
            var camera=Entity<MyCameraBlock>(); var alternate=Entity<MyCameraBlock>();
            var turret=(MyLargeTurretBase)FormatterServices.GetUninitializedObject(typeof(MyTurretControlBlock).Assembly.GetTypes().First(t=>!t.IsAbstract && typeof(MyLargeTurretBase).IsAssignableFrom(t))); var custom=Entity<MyTurretControlBlock>();
            foreach(var controlled in new Sandbox.Game.Entities.IMyControllableEntity[] {turret,custom})
            {
                var field=AccessTools.Field(controlled.GetType(),"m_turretController");
                var controller=FormatterServices.GetUninitializedObject(field.FieldType);
                field.SetValue(controlled,controller);
                Set(controller,"m_previousControlledEntity",home);
                Require(RemoteView.ShipControllerFor(controlled)==home,"Ship actions ignored the turret's prior cockpit");
                Set(controller,"m_previousControlledEntity",Entity<Sandbox.Game.Entities.Character.MyCharacter>());
                Require(RemoteView.ShipControllerFor(controlled)==null,"An on-foot turret viewer gained ship actions");
            }
            Require(RemoteView.ShipControllerFor(home)==home && RemoteView.ShipControllerFor(remote)==remote,
                "A cockpit or remote camera lost its active ship controller");
            foreach(bool thirdPerson in new[] {false,true})
            {
                var cockpit=GameActions.WheelActions(false,true,thirdPerson);
                Require(cockpit.Length==9 && cockpit.Contains(GameActions.ParkAction) &&
                    GameActions.FeedQuickActions(true,thirdPerson).SequenceEqual(cockpit),"Feed Quick actions lost the usual cockpit layout or Park");
            }
            Require(GameActions.FeedQuickActions(false,false).SequenceEqual(new[] {GameActions.PauseAction,GameActions.TerminalAction}),
                "A feed watched from on foot offered ship controls");
            foreach(object target in new object[] {remote,turret,custom,camera})
            {
                string action=target is MyCameraBlock ? "View":"Control";
                Require(CockpitSwitchState.ViewBlock(target) && CockpitSwitchState.ViewAction(action,target) &&
                    !CockpitSwitchState.ViewAction("OnOff",target),"View/control switch classification or VR action ranking differs from supported blocks");
                Require(CockpitSwitchState.ViewActive(target,target,camera) &&
                    !CockpitSwitchState.ViewActive(target,home,alternate),"View/control switch does not follow actual ownership");
            }
            Require(CockpitSwitchState.ViewActive(remote,remote,camera) && CockpitSwitchState.ViewActive(camera,remote,camera) &&
                !CockpitSwitchState.ViewActive(turret,remote,camera),"Remote camera nesting lights an unrelated control switch");
            var definition=Entity<Sandbox.Definitions.MyCubeBlockDefinition>();
            definition.Id=new VRage.Game.MyDefinitionId(typeof(VRage.Game.MyObjectBuilder_CubeBlock),"SwitchWeaponFixture");
            var weapon=Entity<Sandbox.Game.Screens.Helpers.MyToolbarItemWeapon>();
            weapon.Definition=definition;
            var guns=Entity<Sandbox.Game.GameSystems.MyGridSelectionSystem>();
            home.GridSelectionSystem=guns;
            Set(guns,"m_gunId",definition.Id);
            Require(CockpitSwitchState.WeaponState(weapon,home,out bool weaponActive) && weaponActive,"Selected native weapon does not raise its switch");
            Set(guns,"m_gunId",new VRage.Game.MyDefinitionId(typeof(VRage.Game.MyObjectBuilder_CubeBlock),"OtherWeaponFixture"));
            Require(CockpitSwitchState.WeaponState(weapon,home,out weaponActive) && !weaponActive,"Selecting another native weapon leaves the old switch up");
            Set(guns,"m_gunId",null);
            Require(CockpitSwitchState.WeaponState(weapon,home,out weaponActive) && !weaponActive &&
                CockpitSwitchState.WeaponState(weapon,null,out weaponActive) && !weaponActive,"Cleared selection or absent ship controller leaves a weapon switch up");
            log("PASS view/control switch ownership for cameras, remote controls and both turret types; native weapon selection follows selected, replaced and cleared gun IDs.");
            Set(remote,"m_previousControlledEntity",home);
            Set(camera,"<IsWorking>k__BackingField",true); Set(alternate,"<IsWorking>k__BackingField",true);
            Set(turret,"<IsWorking>k__BackingField",true);
            Require(SeatPanel.RemoteOwner(remote,home)==home && SeatPanel.RemoteOwner(turret,home)==home &&
                SeatPanel.RemoteOwner(custom,home)==home && SeatPanel.RemoteOwner(home,home)==null,
                "Physical seat keypad targets remote controls or changes ordinary cockpit routing");
            Require(RemoteView.PreviousOwner(remote)==home && RemoteView.SeatFor(remote,null)==home,"Remote control lost its physical home cockpit");
            Require(RemoteView.Owner(remote,camera)==remote && RemoteView.Feed(remote,camera)==camera,"Camera stole remote input ownership");
            Require(RemoteView.Owner(remote,null)==remote && RemoteView.Feed(remote,null)==null,"Missing camera removed control or invented a feed");
            Require(RemoteView.Owner(home,camera)==camera && RemoteView.PreviousOwner(home)==home,"Ordinary camera changed flight owner");
            Require(RemoteView.Owner(turret,null)==turret && RemoteView.Feed(turret,null)==turret,"Native turret lost its own feed");
            Require(RemoteView.Owner(custom,camera)==custom && RemoteView.Feed(custom,camera)==camera,"Custom turret camera stole ownership");
            Require(RemoteView.ExitControlled(remote) && RemoteView.ExitControlled(turret) && RemoteView.ExitControlled(custom) &&
                !RemoteView.ExitControlled(home) && !RemoteView.ExitControlled(camera),"A exit would eject the home pilot or only exit the remote's camera");
            Set(camera,"<IsWorking>k__BackingField",false);
            Require(RemoteView.Feed(remote,camera)==null && RemoteView.Owner(remote,camera)==remote,"Camera power loss interrupted remote flight");
            Set(camera,"<IsWorking>k__BackingField",true);
            var closed=AccessTools.PropertySetter(typeof(VRage.Game.Entity.MyEntity),"Closed");
            var marked=AccessTools.PropertySetter(typeof(VRage.Game.Entity.MyEntity),"MarkedForClose");
            Require(closed!=null && marked!=null,"Installed entity lifetime API changed");
            marked.Invoke(camera,new object[] {true});
            Require(RemoteView.Feed(remote,camera)==null && RemoteView.Owner(remote,camera)==remote,"Deleted camera retained a feed or removed remote control");
            closed.Invoke(remote,new object[] {true});
            Require(RemoteView.Owner(remote,alternate)==null && !RemoteView.Live(remote),"Deleted remote retained flight input");
            Require(RemoteView.ShipControllerFor(remote)==null,"Deleted remote retained ship actions");
            Require(RemoteView.Owner(home,null)==null,"Returning to the home cockpit retained remote context");
            log("PASS remote ownership: home seat/keypad, native/custom turret, camera transfer, no camera, camera power/deletion, remote deletion and A-exit policy");

            var previousSession=Sandbox.Game.World.MySession.Static;
            var currentView=AccessTools.Field(typeof(RemoteView),"<Current>k__BackingField");
            var wheelOwner=AccessTools.Field(typeof(RemoteView),"owner");
            object previousView=currentView.GetValue(null);
            object previousOwner=wheelOwner.GetValue(null);
            try
            {
                Sandbox.Game.World.MySession.Static=(Sandbox.Game.World.MySession)FormatterServices.GetUninitializedObject(typeof(Sandbox.Game.World.MySession));
                wheelOwner.SetValue(null,new object());
                Require(!GameActions.CockpitBuild.Enabled,"Cockpit building became selectable while a feed is open");
                currentView.SetValue(null,null);
                Require(GameActions.RemoteWheelActions().SequenceEqual(new[] {GameActions.ExitFeed}),
                    "A remote view without a feed offered actions beyond Exit");
                Set(Sandbox.Game.World.MySession.Static,"m_cameraController",camera);
                currentView.SetValue(null,new RemoteView.View());
                Require(GameActions.RemoteWheelTitle=="Camera" && GameActions.RemoteWheelActions().SequenceEqual(new[] {GameActions.ExitFeed,GameActions.FeedView,GameActions.FeedSignals,GameActions.ZoomIn,GameActions.ZoomOut,
                    GameActions.PreviousCamera,GameActions.NextCamera,GameActions.ResetFeed}),"The camera page lost its feed controls or showed unrelated actions");
                Require(GameActions.RemoteWheelActions(true,true,false).SequenceEqual(new[] {GameActions.ExitFeed,GameActions.FeedView,GameActions.TurretAimAction,GameActions.FeedSignals,GameActions.ZoomIn,GameActions.ZoomOut,
                    GameActions.ResetFeed}),"The turret page lost its feed controls or showed unrelated actions");
            }
            finally { Sandbox.Game.World.MySession.Static=previousSession; currentView.SetValue(null,previousView); wheelOwner.SetValue(null,previousOwner); }
            var terminalShow=AccessTools.Method(typeof(Sandbox.Game.Gui.MyGuiScreenTerminal),nameof(Sandbox.Game.Gui.MyGuiScreenTerminal.Show));
            Require(!PatchProcessor.GetOriginalInstructions(AccessTools.Method(typeof(MyTurretControlBlock),nameof(MyTurretControlBlock.ShowInventory))).Any(i=>i.Calls(terminalShow)),
                "Custom turret controller now opens an inventory of its own; the terminal fallback is obsolete");
            foreach(var opens in new[] {AccessTools.Method(typeof(MyCockpit),nameof(MyCockpit.ShowInventory)),
                AccessTools.Method(typeof(MyLargeTurretBase),nameof(MyLargeTurretBase.ShowInventory)),
                AccessTools.Method(typeof(MyTurretControlBlock),nameof(MyTurretControlBlock.ShowTerminal))})
                Require(PatchProcessor.GetOriginalInstructions(opens).Any(i=>i.Calls(terminalShow)),
                    "Native inventory or turret terminal no longer opens the terminal screen: "+opens.DeclaringType.Name+"."+opens.Name);
            log("PASS feed wheels keep the usual cockpit Quick actions and place camera or turret controls on one page; custom turret inventory retains its terminal fallback");
            foreach(float width in new[] {MenuWindow.MinWidth,1.2f,MenuWindow.MaxWidth})
            {
                float height=width*9/16,y=WindowFrame.SignalsY(height);
                int Control(float x,bool face) => WindowFrame.Control(new Vector3(x,y,0),width,height,.035f,true,false,false,true,true,false,face);
                Require(Control(-.1f,true)==WindowFrame.OpacityHover && Control(.11f,true)==WindowFrame.OpacityHover && Control(0,false)==0,
                    "Face opacity slider missed its rail or still hit outside face mode");
                Require(Control(WindowFrame.AimX(width),true)==WindowFrame.AimHover && Control(WindowFrame.SignalsX(width),true)==WindowFrame.SignalsHover,
                    "The opacity slider displaced the tracking or HUD control");
                Require(WindowFrame.OpacityAt(-width/2,width)==WindowFrame.MinOpacity && WindowFrame.OpacityAt(width/2,width)==WindowFrame.MaxOpacity,
                    "Dragging past the opacity rail failed to clamp to 55% or 100%");
            }
            log("PASS turret opacity rail visibility, hit targets and clamped endpoints from minimum to maximum screen size");

            var type=typeof(RemoteView);
            var window=(MenuWindow)AccessTools.Field(type,"window").GetValue(null);
            Matrix oldPose=window.Pose; float oldWidth=window.Width,oldAspect=window.Aspect;
            object oldOwner=AccessTools.Field(type,"owner").GetValue(null),oldSource=AccessTools.Field(type,"source").GetValue(null);
            var current=AccessTools.Field(type,"<Current>k__BackingField"); object oldCurrent=current.GetValue(null);
            try
            {
                window.Place(Matrix.CreateRotationY(.27f)*Matrix.CreateTranslation(.3f,1.6f,-.2f));
                window.Width=1.4f; window.Aspect=9f/16;
                Matrix initial=window.Pose;
                Matrix hand=Matrix.CreateTranslation(.2f,1.2f,-.4f);
                window.Begin(1,hand,Vector3.Zero);
                hand.Translation+=new Vector3(.13f,.07f,-.1f); window.Move(hand,Vector3.Zero); window.Stop();
                Require(window.Pose!=initial,"Window movement fixture did not move the screen");
                var resize=new Vector3(window.Width/2,-window.Height/2,0);
                window.Begin(2,hand,resize); window.Move(hand,resize+new Vector3(.2f,-.1f,0)); window.Stop();
                Matrix placed=window.Pose; float width=window.Width;
                var origin=Matrix.CreateRotationY(-.6f)*Matrix.CreateTranslation(-.3f,1.5f,.2f);
                Matrix physicalHead=Matrix.CreateTranslation(.03f,1.6f,.02f);
                var projection=VrMath.Projection(-1,1,-1,1,.03);
                var expected=PhysicalSurface.Quad(null,placed,new RectangleF(-width/2,window.Height/2,width,window.Height),new Vector4(0,0,1,1),Vector4.One,MatrixD.Invert(physicalHead),projection);
                AccessTools.Field(type,"owner").SetValue(null,home);
                foreach(object feed in new object[] {alternate,null,turret,alternate})
                foreach(double scale in new[] {1d,3d,80d})
                foreach(double distance in new[] {0d,1000000000d})
                foreach(double pan in new[] {0d,125d})
                {
                    var ship=MatrixD.CreateFromYawPitchRoll(.8,.3,-.4)*MatrixD.CreateTranslation(distance+pan,distance*.2,-distance);
                    var rig=new CameraRig.Frame(ship,Matrix.Invert(origin),17,scale,scale!=1);
                    var worldHand=(MatrixD)hand*rig.TrackingToWorld;
                    Near(worldHand*MatrixD.Invert(rig.TrackingToWorld),hand,"Virtual ship transforms lost tracking-space hand precision");
                    AccessTools.Field(type,"source").SetValue(null,feed);
                    AccessTools.Method(type,"Publish").Invoke(null,new object[] {0});
                    var view=RemoteView.Current;
                    if(feed==null) { Require(view==null && RemoteView.Active,"Feed loss discarded remote context"); continue; }
                    Near(view.Pose,placed,"Feed or first/third-person transition moved screen");
                    Require(view.Width==width,"View transition resized the screen");
                    var actual=PhysicalSurface.Quad(null,view.Pose,new RectangleF(-width/2,view.Height/2,width,view.Height),new Vector4(0,0,1,1),Vector4.One,MatrixD.Invert(physicalHead),projection);
                    Require(actual.TopLeft==expected.TopLeft && actual.BottomRight==expected.BottomRight,"Virtual pan, rotation, zoom or moving ship changed projected screen");
                    MatrixD tip=MatrixD.CreateTranslation(.04,-.03,.15)*view.Pose;
                    Require(window.Pointer((Matrix)tip,out var hit) && Vector3.Distance(hit,new Vector3(.04f,-.03f,0))<.00001,"Window hit-test frame differs from the display");
                }
                var leaned=physicalHead; leaned.Translation+=new Vector3(.2f,.1f,0);
                var parallax=PhysicalSurface.Quad(null,placed,new RectangleF(-width/2,window.Height/2,width,window.Height),new Vector4(0,0,1,1),Vector4.One,MatrixD.Invert(leaned),projection);
                Require(parallax.TopLeft!=expected.TopLeft,"Window followed physical head movement");
                var press=new InteractionPress();
                press.Update(true,true,false,false,true,true); Require(press.Update(true,true,false,true,true,true),"Near trigger could not grab screen");
                press.Block(); Require(!press.Update(true,true,false,true,true,true) && !press.Held,"Held UI trigger crossed view transition");
                var thrust=new Analog(1); var neutral=new InputAnalogActionData_t {bActive=true,activeOrigin=1};
                thrust.AcceptSample(neutral); var held=neutral; held.y=1; thrust.AcceptSample(held); thrust.BlockUntilRelease();
                thrust.AcceptSample(held); Require(thrust.Position==Vector2.Zero,"Held thrust crossed owner/view transition");
                thrust.AcceptSample(neutral); thrust.AcceptSample(held); Require(thrust.Position.Y==1,"Flight failed to rearm after release");
            }
            finally
            {
                window.Stop(); window.Pose=oldPose; window.Width=oldWidth; window.Aspect=oldAspect;
                AccessTools.Field(type,"owner").SetValue(null,oldOwner); AccessTools.Field(type,"source").SetValue(null,oldSource); current.SetValue(null,oldCurrent);
            }
            log("PASS retained window: explicit move/resize, feed loss/replacement, virtual pan/rotation/scale, billion-metre moving origin, physical head/hand motion and release gates");
        }
    }
}
#endif
