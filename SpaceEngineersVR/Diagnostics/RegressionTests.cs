#if SEVR_DIAGNOSTICS
using System;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HarmonyLib;
using SpaceEngineersVR.Player;
using SpaceEngineersVR.Wrappers;
using VRageMath;

namespace SpaceEngineersVR.Diagnostics
{
    public static class RegressionTests
    {
        public static void RunRemoteView(Action<string> log) => RemoteViewTests.Run(log);
        public static void InitializeRenderer(string game)
        {
            if(VRage.MyVRage.Platform!=null) return;
            if(VRage.Utils.MyLog.Default==null) VRage.Utils.MyLog.Default=new VRage.Utils.MyLog();
            var platform=Assembly.LoadFrom(System.IO.Path.Combine(game,"VRage.Platform.Windows.dll")).GetType("VRage.Platform.Windows.MyVRageWindows");
            string data=System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SEVRPrototype","Reports","renderer-data");
            // The platform starts .NET startup profiling; replaying a saved profile compiles methods before the fixtures patch them.
            System.IO.File.Delete(System.IO.Path.Combine(data,"ProfileOptimization","Startup.profile"));
            platform.GetMethod("Init").Invoke(null,new object[] {"SEVR.Diagnostics",VRage.Utils.MyLog.Default,data,false,false});
        }
        private static void Near(double actual,double expected,string name,double epsilon=0.00001)
        {
            if (double.IsNaN(actual) || Math.Abs(actual-expected)>epsilon) throw new Exception(name+": "+actual+" != "+expected);
        }
        private static void NoticeTakeoverCheck()
        {
            var t0=new DateTime(2026,1,1); DateTime At(double s) => t0.AddSeconds(s);
            void Check(bool value,string label) { if(!value) throw new Exception("Notice takeover: "+label); }
            var takeover=new NoticeTakeover();
            Check(takeover.Update(At(0),true,true) && takeover.Update(At(2.9),false,true) && !takeover.Update(At(3.1),false,true),"single notice lasts 3 s");
            takeover.Reset();
            takeover.Update(At(0),true,true); takeover.Update(At(2),true,true);
            Check(takeover.Update(At(4.9),false,true) && !takeover.Update(At(5.1),false,true),"new notice extends to 3 s after it");
            takeover.Reset();
            for(int i=0;i<=5;i++) takeover.Update(At(i),true,true);
            Check(takeover.Update(At(5.9),false,true) && !takeover.Update(At(6.1),false,true),"continuous takeover capped at 6 s");
            Check(!takeover.Update(At(7),true,true) && takeover.Update(At(8.1),false,true),"notice during break waits for it");
            takeover.Reset();
            takeover.Update(At(0),true,true);
            Check(!takeover.Update(At(1),false,false),"disabled takeover hides at once");
        }
        public static void Run(Action<string> log)
        {
            KeyboardInputTests.Run(log);
            WindowFocusTests.Run(log);
            StandingMeasurementTests.Run(log);
            MultiplayerTests.Run(log);
            GrabTests.Run(log);
            var cameraMessageA = new object(); var cameraMessageB = new object();
            var frameA = new CameraRig.Frame(MatrixD.CreateTranslation(100, 0, 0), Matrix.Identity);
            var frameB = new CameraRig.Frame(MatrixD.CreateTranslation(101, 0, 0), Matrix.CreateTranslation(0.1f, 0, 0));
            RenderFrameBridge.Capture(cameraMessageA, frameA);
            var surfacesA=SpatialUi.WristViews(MatrixD.CreateTranslation(100,.3,0),0,1,null,new SurfaceKey[0]);
            RenderFrameBridge.Commit(surfacesA);
            RenderFrameBridge.Capture(cameraMessageB, frameB);
            var surfacesB=SpatialUi.WristViews(MatrixD.CreateTranslation(101,.5,0),1,1,null,new SurfaceKey[0]);
            RenderFrameBridge.Commit(surfacesB);
            RenderFrameBridge.Consume(cameraMessageA);
            if(!ReferenceEquals(RenderFrameBridge.Surfaces,surfacesA)) throw new Exception("Wrist surfaces lost final arm pose or borrowed a newer body batch");
            if (!ReferenceEquals(RenderFrameBridge.Current, frameA)) throw new Exception("Renderer picked a newer simulation pose than its body batch");
            if (!ReferenceEquals(RenderFrameBridge.ForCurrentOwner(frameB),frameA)) throw new Exception("Same-owner render handoff reverted to latest simulation");
            var ejectedFrame=new CameraRig.Frame(MatrixD.CreateTranslation(101,1.63,0),Matrix.Identity,1);
            if (!ReferenceEquals(RenderFrameBridge.ForCurrentOwner(ejectedFrame),ejectedFrame)) throw new Exception("Ejection transition lost validated height before new render packet");
            if (RenderFrameBridge.ForCurrentOwner(null)!=null) throw new Exception("Previous character camera survived owner removal");
            RenderFrameBridge.Consume(cameraMessageB);
            if(!ReferenceEquals(RenderFrameBridge.Surfaces,surfacesB)) throw new Exception("Wrist surfaces did not follow their final arm batch");
            if (!ReferenceEquals(RenderFrameBridge.Current, frameB)) throw new Exception("Camera batch lost paired roomscale origin");
            RenderFrameBridge.Capture(cameraMessageA, null);
            RenderFrameBridge.Commit(new SurfaceView[0]);
            RenderFrameBridge.Consume(cameraMessageA);
            if (RenderFrameBridge.Current != null) throw new Exception("Pooled message retained prior character camera");
            if(RenderFrameBridge.Surfaces.Length!=0) throw new Exception("Pooled message retained prior wrist surfaces");
            log("PASS render camera handoff: delayed batches, final wrist poses, paired origin and pooled message reset");

            var markerProjection=VrMath.Projection(-1,1,-1,1,0.05);
            Vector3D markerOrigin=new Vector3D(1000000,2000000,3000000);
            var leftView=MatrixD.CreateTranslation(-markerOrigin+new Vector3D(0.032,0,0));
            var rightView=MatrixD.CreateTranslation(-markerOrigin-new Vector3D(0.032,0,0));
            if (!WorldMarkers.Project(markerOrigin+new Vector3D(0,0,-2),leftView,markerProjection,out var leftPoint) ||
                !WorldMarkers.Project(markerOrigin+new Vector3D(0,0,-2),rightView,markerProjection,out var rightPoint) || leftPoint.X<=rightPoint.X)
                throw new Exception("World marker lost per-eye stereo parallax");
            if (WorldMarkers.Project(markerOrigin+Vector3D.Backward,leftView,markerProjection,out _) ||
                WorldMarkers.Project(new Vector3D(double.NaN,0,0),leftView,markerProjection,out _))
                throw new Exception("Invalid/behind-eye marker projected into view");
            log("PASS stereo markers: large world coordinates, per-eye parallax, behind-eye/invalid rejection");
            MarkerTests.Run(log);
            SignalTests.Run(log);
            WeaponCoreTests.Run(log);

            var gate = new SpaceEngineersVR.Player.Control.InputGate();
            gate.Update(true, true);
            if (gate.Held) throw new Exception("Startup must not accept a held control");
            gate.Update(true, false);
            gate.Update(true, true);
            if (!gate.Held || !gate.Pressed) throw new Exception("Fresh press lost");
            gate.Update(true, true);
            if (gate.Pressed) throw new Exception("Held button repeated its press");
            gate.Block();
            gate.Update(false, false);
            gate.Update(true, true);
            if (gate.Held || gate.Pressed) throw new Exception("Held input leaked across inactive action sets");
            gate.Update(true, false);
            gate.Update(true, true);
            if (!gate.Pressed) throw new Exception("Release did not rearm input");
            gate.Update(true, false);
            if (!gate.Released || gate.Held) throw new Exception("Release edge lost");
            gate.Update(true, true);
            gate.Update(false, false);
            gate.Update(true, true);
            if (gate.Held) throw new Exception("Input reactivation must require a physical release");
            log("PASS input ownership: startup, held press, context/tracking reset, inactive set, release and rearm");
            LocomotionInputTests.Run(log);
            DriveInputTests.Run(log);
            InteractionRayTests.Run(log);
            ModApiTests.Run(log);
            PbFeedTests.Run(log);
            PointerIntentTests.Run(log);
            StereoStateTests.Run(log);
            AlignmentTests.Run(log);
            RenderingPatchTests.Run(log);
            SmoothFramesTests.Run(log);
            ModHudTests.Run(log);
            ToolContactTests.Run(log);
            HudLifecycleTests.Run(log);
            VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(typeof(VRage.Game.MyDefinitionId).Assembly);
            VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(Assembly.Load("SpaceEngineers.ObjectBuilders"));
            TargetingTests.Run(log);
            Warfare3Tests.Run(log);
            HotkeyTests.Run(log);
            MotionToolTests.Run(log);
            CockpitMaterialTests.Run(log);
            ThirdPersonTests.Run(log);
            ControllerFingerTests.Run(log);
            RemoteViewTests.Run(log);
            ResolutionTests.Run(log);
            DynamicResolutionTests.Run(log);
            DlssTests.Run(log);
            HiddenAreaTests.Run(log);
            StereoExposureTests.Run(log);
            StereoSceneTests.Run(log);
            PerformanceTests.Run(log);
            GameplayFeatureTests.Run(log);
            HoloSightTests.Run(log);
            WindowPlacementTests.Run(log);
            PlacementTests.Run(log);
            VoxelToolTests.Run(log);
            PaintGunTests.Run(log);
            StickPlacementTests.Run(log);
            InteractionTests.Run(log);
            BuildOrientationTests.Run(log);
            BuildInfoTests.Run(log);

            foreach (int count in new[] { 8, 9, 10 })
                for (int sector = 0; sector < count; sector++)
                {
                    double angle = sector * Math.PI * 2 / count;
                    int selected = RadialMath.Sector(new Vector2((float)Math.Sin(angle), (float)Math.Cos(angle)), count);
                    if (selected != sector) throw new Exception("Radial sector/wrap mismatch");
                }
            if (RadialMath.Sector(Vector2.Zero, 9) != -1 || RadialMath.Sector(new Vector2(float.NaN, 1), 9) != -1 ||
                RadialMath.Sector(new Vector2(0.2f, 0.2f), 9) != -1)
                throw new Exception("Radial neutral/invalid input must cancel");
            log("PASS radial selection: native slot counts, full-circle wrap, neutral and invalid cancellation");
            var navigation=new Player.Control.RadialNavigation();
            foreach(int preferred in new[] {0,1})
            {
                navigation.Reset();
                if(navigation.Update(Vector2.UnitX,Vector2.UnitY,preferred)!=(preferred==0 ? Vector2.UnitX:Vector2.UnitY)) throw new Exception("Radial simultaneous input tie changed");
                if(navigation.Update(Vector2.UnitX,-Vector2.UnitY,preferred)!=(preferred==0 ? Vector2.UnitX:-Vector2.UnitY)) throw new Exception("Second radial stick stole navigation");
                if(navigation.Update(Vector2.Zero,Vector2.Zero,preferred)!=Vector2.Zero || navigation.Owner!=-1) throw new Exception("Radial center did not cancel ownership");
                if(navigation.Update(preferred==0 ? Vector2.Zero:Vector2.UnitX,preferred==1 ? Vector2.Zero:Vector2.UnitY,preferred)==Vector2.Zero || navigation.Owner==preferred) throw new Exception("Either radial stick cannot acquire navigation");
                if(navigation.Update(new Vector2(float.NaN,0),new Vector2(float.PositiveInfinity,0),preferred)!=Vector2.Zero) throw new Exception("Invalid radial owner survived");
                navigation.Reset();
                if(navigation.Update(Vector2.Zero,Vector2.Zero,preferred)!=Vector2.Zero) throw new Exception("Radial reset retained selection");
            }
            log("PASS either-stick radial navigation: exclusive ownership, simultaneous tie, centered cancellation, other-stick takeover and reset/invalid input");

            var actions = new Player.Control.ActionFrame();
            var actionId = VRage.Utils.MyStringId.GetOrCompute("SEVR regression action");
            actions.Queue(actionId);
            actions.Advance(true);
            if (!actions.Read(actionId, VRage.Input.MyControlStateType.NEW_PRESSED) ||
                !actions.Read(actionId, VRage.Input.MyControlStateType.PRESSED)) throw new Exception("Native action press lost");
            actions.Queue(actionId); actions.Advance(true);
            if (actions.Read(actionId, VRage.Input.MyControlStateType.NEW_PRESSED)) throw new Exception("Native hold repeated its press");
            actions.Advance(true);
            if (!actions.Read(actionId, VRage.Input.MyControlStateType.NEW_RELEASED)) throw new Exception("Native action release lost");
            actions.Queue(actionId); actions.Advance(false); actions.Advance(true);
            if (actions.Read(actionId, VRage.Input.MyControlStateType.PRESSED)) throw new Exception("Disabled native pulse leaked");
            actions.Queue(actionId); actions.Reset(); actions.Advance(true);
            if (actions.Read(actionId, VRage.Input.MyControlStateType.NEW_PRESSED)) throw new Exception("Reset retained queued native action");
            log("PASS native action frame: press/hold/release, disabled pulse discard and transition cancellation");

            var radialFrame=(Player.Control.ActionFrame)AccessTools.Field(typeof(NativeActions),"radialFrame").GetValue(null);
            var modeField=AccessTools.Field(typeof(InputRouter),"<Mode>k__BackingField");
            var priorMode=modeField.GetValue(null);
            bool priorOpen=InputRouter.RadialOpen;
            try
            {
                modeField.SetValue(null,InputMode.Radial);
                InputRouter.RadialOpen=true;
                radialFrame.Reset(); radialFrame.Queue(actionId); radialFrame.Advance(true);
                if(!NativeActions.RadialPulsePending) throw new Exception("Radial native press skipped");
                radialFrame.Advance(true);
                if(!NativeActions.RadialPulsePending || !radialFrame.Read(actionId,VRage.Input.MyControlStateType.NEW_RELEASED))
                    throw new Exception("Radial native release frame skipped");
                radialFrame.Advance(true);
                if(NativeActions.RadialPulsePending) throw new Exception("Radial native pulse remained active after release");
            }
            finally { radialFrame.Reset(); InputRouter.RadialOpen=priorOpen; modeField.SetValue(null,priorMode); }
            log("PASS radial native pulse: press, release and idle while the wheel stays open");

            var flightMove = FlightAxes.Translation(Vector2.Zero, new Vector2(0.4f, 0.7f), 0.8f, 0.2f, 0, 0);
            Near(flightMove.X, 0.4, "flight lateral"); Near(flightMove.Y, 0.6, "flight up/down cancellation"); Near(flightMove.Z, -0.7, "flight forward");
            Near(FlightAxes.Translation(Vector2.Zero, Vector2.Zero, 0, 1, 0, 1).Y, -1, "flight down");
            Near(FlightAxes.Translation(Vector2.Zero, Vector2.Zero, 0, 1, 0, 1).Z, 1, "flight backward");
            FlightAxes.Rotation(new Vector2(0.4f, 0.6f), false, false, 10, 1, out Vector2 rotation, out float roll);
            Near(rotation.X, 6, "validated jetpack pitch"); Near(rotation.Y, 4, "flight yaw"); Near(roll, 0, "unmodified roll");
            FlightAxes.Rotation(new Vector2(0.4f, 0.6f), true, true, 10, 1, out rotation, out roll);
            Near(rotation.X, -6, "ship pitch convention"); Near(rotation.Y, 0, "roll owns horizontal axis"); Near(roll, 4, "flight roll");
            log("PASS flight axes: XYZ translation, opposing thrust, pitch conventions, yaw/roll ownership");
            RollSensitivityTests.Run(log);
            SettingsUndoTests.Run(log);

            // OpenVR raw top/bottom are signed Y bounds, not negated camera-space Y.
            // Independently checked against IVRSystem.GetProjectionMatrix in VrProbe.
            MatrixD projection=VrMath.Projection(-0.9f,1.1f,-0.8f,1.2f,0.05);
            Vector3D top=Vector3D.Transform(new Vector3D(0,1.2,-1),projection);
            Vector3D bottom=Vector3D.Transform(new Vector3D(0,-0.8,-1),projection);
            Vector3D left=Vector3D.Transform(new Vector3D(-0.9,0,-1),projection);
            Vector3D right=Vector3D.Transform(new Vector3D(1.1,0,-1),projection);
            Near(top.Y,1,"top edge"); Near(bottom.Y,-1,"bottom edge");
            Near(left.X,-1,"left edge"); Near(right.X,1,"right edge");
            Near(Vector3D.Transform(new Vector3D(0,0,-0.05),projection).Z,1,"reversed near depth");
            log("PASS asymmetric OpenVR projection and reversed depth");

            Matrix head=Matrix.CreateRotationY(0.7f); head.Translation=new Vector3(1.2f,1.1f,-0.6f);
            Matrix originInverse=Matrix.Invert(VrMath.TrackingOrigin(head));
            MatrixD baseWorld=MatrixD.CreateRotationY(-0.4); baseWorld.Translation=new Vector3D(1e9,2e9,-3e9);
            MatrixD view=MatrixD.Invert(baseWorld);
            MatrixD leftWorld=MatrixD.Invert(VrMath.EyeView(view,head,originInverse,Matrix.CreateTranslation(-0.032f,0,0)));
            MatrixD rightWorld=MatrixD.Invert(VrMath.EyeView(view,head,originInverse,Matrix.CreateTranslation(0.032f,0,0)));
            Near(Vector3D.Distance(leftWorld.Translation,rightWorld.Translation),0.064,"IPD at large world coordinates");
            Near(Vector3D.Distance((leftWorld.Translation+rightWorld.Translation)*0.5,baseWorld.Translation),0,"seated recenter");
            Near(VrMath.Deadzone(0.1f),0,"deadzone"); Near(VrMath.Deadzone(1),1,"full input");
            log("PASS seated recenter, 64mm stereo separation at large coordinates, input deadzone");

            // A rotation about the tracked head position must not orbit the tracking-room origin.
            Matrix turned=Matrix.CreateRotationX(0.3f)*Matrix.CreateRotationY(1.2f);
            turned.Translation=head.Translation;
            MatrixD turnedWorld=MatrixD.Invert(VrMath.EyeView(view,turned,originInverse,Matrix.Identity));
            Near(Vector3D.Distance(turnedWorld.Translation,baseWorld.Translation),0,"head rotation pivot",0.00001);
            Matrix leaned=turned; leaned.Translation+=new Vector3(0.1f,0.05f,-0.02f);
            MatrixD leanedWorld=MatrixD.Invert(VrMath.EyeView(view,leaned,originInverse,Matrix.Identity));
            Near(Vector3D.Distance(leanedWorld.Translation,turnedWorld.Translation),Math.Sqrt(0.01+0.0025+0.0004),"physical lean scale",0.00001);
            Near(turnedWorld.Right.Length(),1,"rigid camera right");
            Near(Vector3D.Dot(turnedWorld.Right,turnedWorld.Up),0,"rigid camera orthogonality");
            log("PASS head rotation stays at the engineer anchor; physical lean is 1:1 with no camera shear");

            // Recenter at arbitrary facing must preserve full view orientation, including
            // a tilted flight frame. Repeat across +/-180 to catch quadrant/sign mistakes.
            foreach(double yaw in new[] {-3.1,-1.8,-0.2,1.7,3.1})
            {
                Matrix tracked=Matrix.CreateRotationX(0.2f)*Matrix.CreateRotationY((float)yaw);
                tracked.Translation=new Vector3(1,1.6f,-2);
                Matrix oldFloor=Matrix.CreateRotationY(-0.4f);
                Matrix newFloor=VrMath.TrackingOrigin(tracked);
                MatrixD anchor=MatrixD.CreateRotationZ(0.25)*MatrixD.CreateRotationY(0.8);
                MatrixD before=(MatrixD)(tracked*Matrix.Invert(oldFloor))*anchor;
                MatrixD after=(MatrixD)(tracked*Matrix.Invert(newFloor))*VrMath.RecenterAnchor(anchor,oldFloor,newFloor);
                Near(Vector3D.Distance(before.Forward,after.Forward),0,"recenter preserves facing",0.000001);
                Near(Vector3D.Distance(before.Up,after.Up),0,"recenter preserves tilt",0.000001);
            }
            log("PASS recenter preserves world facing across 180-degree turns and tilted flight frames");

            // Cockpit detachment must not overwrite a validated height with an
            // ejection/seated pose. New characters, suits and worlds recalibrate.
            var heightCache=new EyeHeightCalibration();
            var engineer=new object(); var suit=new object();
            Near(heightCache.Get(engineer,suit,1.72,1.7,1.9),1.72,"initial eye calibration");
            Near(heightCache.Get(engineer,suit,0,1.7,1.9),1.72,"cockpit ejection retains standing eyes");
            Near(heightCache.Get(engineer,suit,0.7,1.7,1.9),1.72,"seated animation cannot lower saved eyes");
            Near(heightCache.Get(new object(),suit,0,1.7,1.9),1.7,"spawn in cockpit uses bind height");
            Near(heightCache.Get(engineer,new object(),0,1.55,1.75),1.55,"suit change recalibrates");
            heightCache.Clear();
            Near(heightCache.Get(engineer,suit,0,1.7,1.9),1.7,"world reset clears old calibration");
            Near(heightCache.Get(new object(),suit,double.NaN,double.NaN,1.8),1.62,"missing skeleton uses collision fallback");
            log("PASS eye-height recovery across cockpit ejection, seated startup, character/suit changes and world reset");

            // Physical body yaw is captured after following: it must never feed back into the rig.
            MatrixD rig=MatrixD.Identity;
            for(int tick=0;tick<20000;tick++)
            {
                MatrixD body=MatrixD.CreateRotationY(Math.Sin(tick*0.013)*2.5);
                rig=VrMath.Level(VrMath.AdvanceAnchor(rig,body,body),Vector3D.Up);
            }
            Near(Vector3D.Distance(rig.Forward,Vector3D.Forward),0,"body following cannot accumulate camera yaw",1e-9);
            Near(Vector3D.Distance(rig.Up,Vector3D.Up),0,"body following cannot accumulate roll",1e-9);
            MatrixD stick=VrMath.AdvanceAnchor(rig,MatrixD.Identity,MatrixD.CreateRotationY(0.4));
            Near(Vector3D.Distance(stick.Forward,MatrixD.CreateRotationY(0.4).Forward),0,"stick turn remains effective",1e-9);
            MatrixD flight=MatrixD.CreateRotationZ(0.3)*MatrixD.CreateRotationX(0.2);
            Near(Vector3D.Distance(VrMath.AdvanceAnchor(rig,MatrixD.Identity,flight).Up,flight.Up),0,"intentional flight rotation preserved",1e-9);
            Matrix consumed=VrMath.TrackingOrigin(head);
            Vector3 travel=new Vector3(0.2f,0,-0.1f);
            Matrix movedHead=head; movedHead.Translation+=Vector3.TransformNormal(travel,consumed);
            consumed.Translation+=Vector3.TransformNormal(travel,consumed);
            MatrixD movedAnchor=baseWorld; movedAnchor.Translation+=Vector3D.TransformNormal(travel,baseWorld);
            MatrixD walked=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(movedAnchor),movedHead,Matrix.Invert(consumed),Matrix.Identity));
            Near(Vector3D.Distance(walked.Translation,movedAnchor.Translation),0,"roomscale consumed exactly once",0.00001);
            log("PASS 20,000 body-follow turns without yaw/roll drift, stick/flight rotation and roomscale consumption");

            // Standing up in gravity: the upright pose keeps heading, the view takes only stick yaw, the eye hangs from the capsule centre.
            MatrixD noseDown=MatrixD.CreateWorld(Vector3D.Zero,Vector3D.Down,Vector3D.Forward);
            Near(Vector3D.Distance(VrMath.Level(noseDown,Vector3D.Up).Forward,Vector3D.Forward),0,"nose-down stands up by the shortest turn",1e-9);
            MatrixD inverted=MatrixD.CreateWorld(Vector3D.Zero,Vector3D.Right,Vector3D.Down);
            Near(Vector3D.Distance(VrMath.Level(inverted,Vector3D.Up).Forward,Vector3D.Right),0,"inverted stands up keeping heading",1e-9);
            MatrixD sideways=MatrixD.CreateRotationY(1.1);
            MatrixD tilted=MatrixD.CreateRotationZ(2.0)*MatrixD.CreateRotationX(0.7);
            Near(Vector3D.Distance(VrMath.AdvanceYaw(sideways,tilted,VrMath.Level(tilted,Vector3D.Up),Vector3D.Up).Forward,sideways.Forward),0,
                "standing up does not turn the view",1e-9);
            MatrixD stickTurn=MatrixD.CreateRotationY(0.4);
            Near(Vector3D.Distance(VrMath.AdvanceYaw(sideways,MatrixD.Identity,stickTurn,Vector3D.Up).Forward,VrMath.AdvanceAnchor(sideways,MatrixD.Identity,stickTurn).Forward),0,
                "stick yaw is carried while standing up",1e-9);
            var eye=new Vector3D(0,1.7,0);
            var feet=MatrixD.CreateTranslation(3,4,5);
            Near(Vector3D.Distance(VrMath.EyePosition(feet,sideways,eye,0.9),feet.Translation+eye),0,"upright eye unchanged",1e-9);
            var centre=new Vector3D(3,4,5);
            MatrixD tiltedFeet=tilted; tiltedFeet.Translation=centre-tilted.Up*0.9;
            Near(Vector3D.Distance(VrMath.EyePosition(tiltedFeet,sideways,eye,0.9),centre+Vector3D.Up*0.8),0,"tilted body cannot move the eye",1e-9);
            // The body faces where the head faces at any pitch, including straight down and past it, where the forward flattens or reverses.
            var heading=MatrixD.CreateRotationY(.7);
            foreach(double pitch in new[] {-30.0,-89.9,-90,-135,-170,60,135})
            {
                var look=MatrixD.CreateRotationX(MathHelper.ToRadians(pitch))*MatrixD.CreateRotationZ(.2)*heading;
                if(!VrMath.TryFacing(look,Vector3D.Up,out var facing)) throw new Exception("Body facing lost at pitch "+pitch);
                Near(Vector3D.Distance(facing.Forward,heading.Forward),0,"body facing at pitch "+pitch,1e-9);
            }
            if(VrMath.TryFacing(MatrixD.CreateRotationZ(MathHelper.PiOver2)*heading,Vector3D.Up,out _)) throw new Exception("Body facing guessed a heading for a head on its side");
            // Magnetic boots: the view's up springs toward the body's from rest, at the same pace at any frame rate, within its lag limit.
            var tiltedUp=Vector3D.Normalize(new Vector3D(.3,1,-.2));
            Vector3D Spring(int steps,double seconds)
            {
                Vector3D value=Vector3D.Up,spin=Vector3D.Zero;
                for(int i=0;i<steps;i++) value=VrMath.SpringUp(value,ref spin,tiltedUp,seconds/steps,CameraRig.BootsSmoothing,Math.PI);
                return value;
            }
            Near(Vector3D.Distance(Spring(1,.1),Spring(9,.1)),0,"boots view up depends on frame rate",1e-9);
            Near(Spring(9,.1).Length(),1,"boots view up length",1e-9);
            double start=Math.Acos(Vector3D.Dot(Spring(1,.005),Vector3D.Up)),gap=Math.Acos(Vector3D.Dot(tiltedUp,Vector3D.Up));
            if(start>gap*.01) throw new Exception("Boots view up does not start the turn from rest");
            Near(Vector3D.Distance(Spring(30,3),tiltedUp),0,"boots view up settles",1e-6);
            var spinLimit=Vector3D.Zero;
            Near(Math.Acos(Vector3D.Dot(VrMath.SpringUp(Vector3D.Up,ref spinLimit,Vector3D.Down,0,CameraRig.BootsSmoothing,1),Vector3D.Down)),1,"boots view up lag limit on a reversed surface",1e-9);
            // Small voxel tilts leave the reference still; larger ones are trailed at the limit.
            var smallTilt=Vector3D.Transform(Vector3D.Up,QuaternionD.CreateFromAxisAngle(Vector3D.Right,CameraRig.BootsDeadband*.9));
            Near(Vector3D.Distance(VrMath.Deadband(Vector3D.Up,smallTilt,CameraRig.BootsDeadband),Vector3D.Up),0,"boots small tilt ignored",1e-12);
            var slope=Vector3D.Transform(Vector3D.Up,QuaternionD.CreateFromAxisAngle(Vector3D.Right,.5));
            Near(Math.Acos(MathHelper.Clamp(Vector3D.Dot(VrMath.Deadband(Vector3D.Up,slope,CameraRig.BootsDeadband),slope),-1,1)),CameraRig.BootsDeadband,"boots slope trailed at the limit",1e-9);
            log("PASS stand-up keeps heading and eye position on the capsule centre");

            // Standing sway affects the eyes without touching the capsule. The old
            // 1cm cutoff consumed the whole offset at once; the new boundary is continuous.
            for(int tick=0;tick<600;tick++)
            {
                var sway=new Vector3((float)Math.Sin(tick*0.03)*0.02f,0.01f,(float)Math.Cos(tick*0.04)*0.01f);
                Near(VrMath.RoomscaleTravel(sway).Length(),0,"standing sway must not move capsule",1e-8);
            }
            Near(VrMath.RoomscaleTravel(new Vector3(VrMath.RoomscaleBodyRadius+0.000001f,0,0)).X,
                0.000001,"crossing sway boundary must not snap",1e-8);
            if(VrMath.HasStepRise(0.005) || VrMath.HasStepRise(0.01) || !VrMath.HasStepRise(0.2))
                throw new Exception("Step-up must reject floor skin but accept a real stair");

            Matrix initialFloor=Matrix.CreateRotationY(0.7f);
            Matrix floor=initialFloor;
            MatrixD physical=MatrixD.CreateRotationY(-0.4); physical.Translation=new Vector3D(1e9,2e9,-3e9);
            MatrixD initialPhysical=physical;
            for(int tick=0;tick<1200;tick++)
            {
                Matrix tracked=Matrix.CreateRotationY(0.7f);
                tracked.Translation=Vector3.TransformNormal(new Vector3((float)Math.Sin(tick*0.01)*0.4f,
                    (float)Math.Sin(tick*0.03)*0.005f,tick*0.001f),initialFloor);
                Vector3 remaining=VrMath.Affine(tracked*Matrix.Invert(floor)).Translation;
                Vector3 transfer=VrMath.RoomscaleTravel(remaining);
                physical.Translation+=Vector3D.TransformNormal(transfer,physical);
                floor.Translation+=Vector3.TransformNormal(transfer,floor);
                // The entity repeatedly loses/regains its render-only foot offset,
                // just as it does when roomscale writes followed by engine IK alternate.
                MatrixD visual=physical; visual.Translation+=visual.Up*(tick%2==0 ? 0.08 : -0.03);
                MatrixD cameraAnchor=VrMath.PhysicsAnchoredBody(visual,physical.Translation);
                MatrixD actualEye=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(cameraAnchor),tracked,Matrix.Invert(floor),Matrix.Identity));
                MatrixD expectedEye=MatrixD.Invert(VrMath.EyeView(MatrixD.Invert(initialPhysical),tracked,Matrix.Invert(initialFloor),Matrix.Identity));
                Near(Vector3D.Distance(actualEye.Translation,expectedEye.Translation),0,"roomscale transfer and visual foot offsets cannot teleport eyes",0.00002);
            }
            log("PASS idle sway, continuous body-follow boundary, flat-floor step rejection and 1,200 roomscale transfers with changing visual foot offsets");

            Vector3 directed=VrMath.DirectedMove(Vector3.Forward,Vector3.Right);
            Near(directed.X,1,"head-directed rightward movement"); Near(directed.Z,0,"head-directed forward axis");
            Near(VrMath.DirectedMove(Vector3.Up,Vector3.Right).Y,1,"vertical thrust preserved");
            Matrix panel=Matrix.CreateTranslation(0,1,-2);
            Matrix hand=Matrix.CreateTranslation(0,1,0);
            if (!VrMath.PanelHit(hand,panel,2.4f,1.35f,out Vector2 uv)) throw new Exception("panel centre miss");
            Near(uv.X,0.5,"panel centre x"); Near(uv.Y,0.5,"panel centre y");
            hand.Translation=new Vector3(-1.2f,1.675f,0);
            if (!VrMath.PanelHit(hand,panel,2.4f,1.35f,out uv)) throw new Exception("panel corner miss");
            Near(uv.X,0,"panel left"); Near(uv.Y,0,"panel top");
            hand.Translation=new Vector3(2,1.2f,0);
            if(VrMath.PanelHit(hand,panel,2.4f,1.35f,out uv)) throw new Exception("ray beside the panel accepted");
            if(!VrMath.PanelHit(hand,panel,2.4f,1.35f,out uv,true)) throw new Exception("edge projection missed the panel plane");
            Near(uv.X,1,"panel edge x"); Near(uv.Y,0.5f-0.2f/1.35f,"panel edge y");
            hand=Matrix.CreateRotationY(MathHelper.Pi); hand.Translation=new Vector3(0,1,0);
            if(VrMath.PanelHit(hand,panel,2.4f,1.35f,out uv)) throw new Exception("backward ray accepted");
            if(VrMath.PanelHit(hand,panel,2.4f,1.35f,out uv,true)) throw new Exception("backward ray reached the panel edge");
            log("PASS directional locomotion and panel pointer projection");

            Type environment=AccessTools.TypeByName("VRageRender.MyEnvironment");
            Type matricesType=AccessTools.Field(environment,"Matrices").FieldType;
            object actual=FormatterServices.GetUninitializedObject(matricesType);
            var wrapper=new EnvironmentMatrices(actual);
            wrapper.FovH=0.9f;
            wrapper.ViewFrustumClippedD=new BoundingFrustumD(MatrixD.Identity);
            var snapshot=wrapper.Capture();
            wrapper.FovH=1.4f;
            wrapper.ViewFrustumClippedD=new BoundingFrustumD(MatrixD.CreateScale(2));
            wrapper.Restore(snapshot);
            Near(wrapper.FovH,0.9,"camera restore");
            Near(wrapper.ViewFrustumClippedD.Matrix.M11,1,"frustum restore");
            log("PASS renderer camera snapshot/restore on the installed engine type");

            Type sceneType=AccessTools.TypeByName("VRage.Render11.Scene.MyScene11");
            Type sceneEnvironment=AccessTools.Field(sceneType,"Environment")?.FieldType ?? AccessTools.Property(sceneType,"Environment")?.PropertyType;
            if (sceneEnvironment == null || AccessTools.Field(sceneEnvironment,"CameraPosition")?.FieldType != typeof(Vector3D))
                throw new Exception("Scene camera accessor is incompatible");
            object scene = FormatterServices.GetUninitializedObject(sceneType);
            var sceneCamera = new SceneCamera(scene);
            sceneCamera.Position = new Vector3D(1,2,3);
            object engineEnvironment = AccessTools.Field(sceneType,"Environment").GetValue(scene);
            var enginePosition = (Vector3D)AccessTools.Field(sceneEnvironment,"CameraPosition").GetValue(engineEnvironment);
            Near(enginePosition.Y,2,"scene struct camera write");
            log("PASS scene camera accessor writes through the engine's value-type environment");

            ArmTests.Run(log);
            PhysicalControlTests.Run(log);
            SpatialUiTests.Run(log);
            BuildPlannerTests.Run(log);
            DesktopTests.Run(log);
            CockpitTests.Run(log);
            FlightControlTests.Run(log);
            CockpitReferenceTests.Run(log);
            CockpitRigTests.Run(log);
            CockpitAssignmentTests.Run(log);
            ArthurLcdTests.Run(log);
            OptionalLcdTests.Run(log);
            CockpitSteeringTests.Run(log);
            CockpitStateTests.Run(log);
            AnalogControlTests.Run(log);
            CockpitProbeTests.Run(log);

            PatchGroupTests.Run(log);
            try
            {
                // The deferred double-click group needs the renderer; NativeIntegrationTests checks it in-game.
                Plugin.PatchGroups.Apply(typeof(Plugin.Main).Assembly);
                int count=Plugin.PatchGroups.PatchedMethods;
                var off=Plugin.PatchGroups.Off.Select(g=>g.Name+": "+g.Failure).ToArray();
                if(off.Length>0) throw new Exception("Patch groups off: "+string.Join("; ",off));
                if(count<3) throw new Exception("Expected input, weapon and aiming patches; found "+count);
                log("PASS installed "+count+" gameplay Harmony patches in "+Plugin.PatchGroups.All.Length+" groups (no game/VR execution); render patching is tested in-game");
                if(!NativeNotices.Available) throw new Exception("Native HUD notification fields changed");
                log("PASS native notices: installed native notification fields resolved");
                NoticeTakeoverCheck();
                log("PASS notice takeover: 3 s per new notice, extended up to 6 s, 2 s break, held notices resume, disabled immediately");
            }
            finally { Plugin.PatchGroups.Remove(); }
        }
        // Loaded from bytes so the identical assembly identity does not resolve to this one.
        public static void PatchTest(string assemblyPath,Action<string> log)
        {
            var hub=System.Reflection.Assembly.Load(System.IO.File.ReadAllBytes(assemblyPath));
            VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(typeof(VRage.Game.MyDefinitionId).Assembly);
            VRage.ObjectBuilders.MyObjectBuilderType.RegisterFromAssembly(Assembly.Load("SpaceEngineers.ObjectBuilders"));
            if(hub.GetType("SpaceEngineersVR.Diagnostics.RegressionTests")!=null) throw new Exception("Hub build contains diagnostics code");
            if(hub.GetType("SpaceEngineersVR.Diagnostics.CompatibilityProbe")==null) throw new Exception("Hub build lacks the compatibility probe");
            int expected=Attach(typeof(Plugin.Main).Assembly,"SpaceEngineersVR.PatchTest.Local");
            int count=Attach(hub,"SpaceEngineersVR.PatchTest.Hub");
            if(count!=expected) throw new Exception("Hub build attached "+count+" patches; this build attaches "+expected);
            log("PASS hub build "+hub.GetName().Version+": "+count+" gameplay and render patches attach as in this build; no diagnostics code");
        }
        private static int Attach(System.Reflection.Assembly assembly,string id)
        {
            var groups=assembly.GetType("SpaceEngineersVR.Plugin.PatchGroups",true);
            var flags=BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public;
            try
            {
                groups.GetMethod("Apply",flags).Invoke(null,new object[] {assembly});
                var off=(System.Collections.IEnumerable)groups.GetProperty("Off",flags).GetValue(null);
                if(off.Cast<object>().Any()) throw new Exception(id+" left patch groups off");
                return (int)groups.GetProperty("PatchedMethods",flags).GetValue(null);
            }
            finally { groups.GetMethod("Remove",flags).Invoke(null,null); }
        }
    }
}
#endif
