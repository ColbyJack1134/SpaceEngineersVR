using System;
using System.Reflection;
using System.Drawing;
using Sandbox.Game.World;
using Sandbox.Engine.Utils;
using SpaceEngineersVR.Player.Control;
using SpaceEngineersVR.Plugin;
using VRageMath;
using HarmonyLib;
using Sandbox.Game.GUI.HudViewers;

namespace SpaceEngineersVR.Player
{
    internal static class HelmetHud
    {
        // Zero really means empty; notifications do not temporarily resurrect the HUD.
        public static int Mode => Common.Config.WaypointMode;
        public static bool VisorClosed { get; private set; }
        internal static float HudAlpha => Common.Config.HudWithVisorOpen ? 1:VisorClosure;
        public static bool Visible => HudAlpha>0;
        // 0 open to 1 closed along the visor animation; the HUD and the dirt texture follow it.
        internal static float VisorClosure { get { var current=transition; return current==null ? (VisorClosed ? 1:0):Closure(Elapsed(current),current.Closing); } }
        public static bool Markers => Visible && Mode >= 1;
        public static bool Names => Visible && Mode == 2;
        internal static bool Reveal { get; private set; }
        private static MyHudMarkerRender.SignalMode? forcedSignals;
        private static MyHudMarkerRender.SignalMode desktopSignals;
        private static float ownRange=-1,friendlyRange=-1,otherRange=-1;
        private static readonly InputGate leftTrigger=new InputGate(),leftGrip=new InputGate();
        private static readonly VisorGesture visorGesture=new VisorGesture();
        private static readonly HeadGesture rightGesture=new HeadGesture(),leftZone=new HeadGesture();
        internal static bool ProtectsRight { get; private set; }
        internal static bool ProtectsFire { get; private set; }
        internal static bool ViewGestureHeld { get; private set; }
        private static bool leftConsumed,rightConsumed,leftWorking,rightWorking,leftWasDown,rightWasDown,wasNearLeft,wasNearRight;
        // After cycling profiles the cycling hand is still at the helmet; hold off the proximity reveal so the new profile is visible.
        internal const double RevealPause=1.5;
        private static DateTime revealPauseUntil;
        private static long characterId;
        private sealed class Transition
        {
            public readonly DateTime Started=DateTime.UtcNow;
            public readonly bool Closing;
            public Transition(bool closing) { Closing=closing; }
        }
        internal const float Duration=.55f, FadeDuration=18f;
        private static float Elapsed(Transition value) => (float)(DateTime.UtcNow-value.Started).TotalSeconds;
        private static volatile Transition transition;
        private static OverlayCanvas visor;
        private static bool animationFailed;
        internal static bool Consumes(Controller hand) => hand==Player.HandL ? leftConsumed : rightConsumed;
        internal static bool NearTemple(Matrix hand, Matrix head,bool left=false)
        {
            Vector3 p=(hand*Matrix.Invert(head)).Translation;
            if(left) p.X=-p.X;
            return p.X>0.10f && InHeadZone(p);
        }
        private static readonly FieldInfo signalNotice=AccessTools.Field(typeof(MyHudMarkerRender),"m_signalModeNotification");
        private static void UpdateSignalMode() =>
            SyncSignals(VrSubmit.HeadsetAsleep,Mode>0 ? MyHudMarkerRender.SignalMode.NoNames:MyHudMarkerRender.SignalMode.Off);
        // Native markers feed the VR HUD, so the mode is forced while the headset renders; H cycles the desktop mode underneath.
        internal static void SyncSignals(bool asleep,MyHudMarkerRender.SignalMode vr)
        {
            if(asleep) { RestoreSignals(); return; }
            var native=RemoteHud.GlobalSignalMode;
            if(forcedSignals==null) desktopSignals=native;
            if(native!=vr) SetSignalMode(vr);
            forcedSignals=vr;
        }
        internal static void RestoreSignals()
        {
            if(forcedSignals==null) return;
            SetSignalMode(desktopSignals);
            forcedSignals=null;
        }
        internal static void BeforeSignalChange() { if(forcedSignals!=null) SetSignalMode(desktopSignals); }
        // The H notice would show in VR, which keeps the forced mode.
        internal static void AfterSignalChange()
        {
            if(forcedSignals==null) return;
            desktopSignals=RemoteHud.GlobalSignalMode;
            SetSignalMode(forcedSignals.Value);
            if(signalNotice?.GetValue(null) is Sandbox.Game.Gui.MyHudNotification notice) { Sandbox.Game.Gui.MyHud.Notifications?.Remove(notice); signalNotice.SetValue(null,null); }
        }
        private static void SetSignalMode(MyHudMarkerRender.SignalMode mode) => RemoteHud.GlobalSignalMode=mode;
        internal static bool NearHead(Matrix hand,Matrix head)
        {
            Vector3 p=(hand*Matrix.Invert(head)).Translation;
            return InHeadZone(p);
        }
        private static bool InHeadZone(Vector3 p) => Math.Abs(p.X)<.24f && p.Y>-.12f && p.Y<.16f && p.Z>-.13f && p.Z<.27f;
        // Tab (HudState 0) hides only the desktop HUD; cutscenes and scenario minimal HUDs hide both.
        internal static bool NativeSuppressed => Sandbox.Game.Gui.MyHud.CutsceneHud || Sandbox.Game.Gui.MyHud.MinimalHud && !Sandbox.Game.Gui.MyHud.IsHudMinimal;
        public static void Update()
        {
            var character=MySession.Static?.LocalCharacter;
            bool closed=character?.OxygenComponent?.HelmetEnabled == true;
            if(characterId!=character?.EntityId || !Main.WorldAvailable || character?.IsDead!=false)
            { characterId=character?.EntityId ?? 0; transition=null; }
            else if(closed!=VisorClosed) transition=new Transition(closed);
            VisorClosed=closed;
            UpdateSignalMode();
            var config=Common.Config;
            if(ownRange!=config.OwnSignalRange) MyHudMarkerRender.OwnerAntennaRange=ownRange=config.OwnSignalRange;
            if(friendlyRange!=config.FriendlySignalRange) MyHudMarkerRender.FriendAntennaRange=friendlyRange=config.FriendlySignalRange;
            if(otherRange!=config.OtherSignalRange) MyHudMarkerRender.EnemyAntennaRange=otherRange=config.OtherSignalRange;
            var c=Controls.Static;
            float leftPressure=c.LeftTriggerPressure.RawPosition.X;
            bool rightDown=c.PointerPressure.RawPosition.X>.025f || c.Primary.RawPressed,leftDown=leftPressure>.025f;
            if(!leftDown) leftConsumed=false;
            if(!rightDown) rightConsumed=false;
            // Rifles and block tools fire or place with the trigger, so the HUD gesture must not catch a hand working near the face.
            bool triggerTool=character?.CurrentWeapon is Sandbox.Game.Weapons.MyAutomaticRifleGun || PlacementControls.OwnsTools;
            // A trigger pressed away from the face keeps working at the helmet until release.
            if(!rightDown) rightWorking=false; else if(!rightWasDown && !wasNearRight) rightWorking=true;
            if(!leftDown) leftWorking=false; else if(!leftWasDown && !wasNearLeft) leftWorking=true;
            rightWasDown=rightDown; leftWasDown=leftDown;
            bool rightGun=triggerTool && !Handedness.Swapped || rightWorking,leftGun=triggerTool && Handedness.Swapped || leftWorking;
            if(rightGun) rightConsumed=false;
            if(leftGun) leftConsumed=false;
            bool active=InputRouter.Gameplay && !Main.MenuOpen && !ThirdPersonView.Manipulating && !SpectatorView.Manipulating && Player.Headset.pose.isTracked;
            bool guard=InputRouter.Gameplay && !Main.MenuOpen && Player.Headset.pose.isTracked;
            rightGesture.Update(active && Player.HandR.pose.isTracked && c.Primary.Active,
                Player.HandR.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix,c.Primary.RawPressed,triggerAllowed:!rightGun);
            leftZone.Update(active && Player.HandL.pose.isTracked,Player.HandL.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix,false,left:true);
            // Hands holding an item stay quiet so aiming does not tick.
            if(rightGesture.Entered && !WeaponHandling.Holding(Player.HandR) && !SpatialUi.WristHovered) Player.HandR.Vibrate(0,.015f,80,.12f);
            if(leftZone.Entered && !WeaponHandling.Holding(Player.HandL) && !CockpitControls.Held(Player.HandL)) Player.HandL.Vibrate(0,.015f,80,.12f);
            bool nearLeft=guard && Player.HandL.pose.isTracked && NearHead(Player.HandL.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix);
            bool nearRight=guard && Player.HandR.pose.isTracked && (rightGesture.Inside || NearHead(Player.HandR.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix));
            wasNearLeft=nearLeft; wasNearRight=nearRight;
            Reveal=active && Markers && (Mode==2 || (nearLeft && !leftGun || nearRight && !rightGun) && DateTime.UtcNow>=revealPauseUntil);
            bool visorPressed=visorGesture.Update(active && Player.HandR.pose.isTracked && c.Secondary.Active,
                rightGesture.Inside,c.Secondary.RawPressed,CameraRig.Detached,
                CameraRig.Detached && c.GestureGrip(Player.HandL)>InteractionInput.GripEngaged &&
                c.GestureGrip(Player.HandR)>InteractionInput.GripEngaged,DateTime.UtcNow);
            if(!c.GripPressed(Player.HandL,InteractionInput.GripReleased)) ViewGestureHeld=false;
            leftGrip.Update(active && Player.HandL.pose.isTracked && (c.UsesIndexGrip(Player.HandL) || c.LeftGripPressure.Active),c.GripPressed(Player.HandL,.55f));
            if(leftGrip.Pressed && InputRouter.Gameplay && !CockpitControls.Held(Player.HandL) &&
                !CockpitTouch.Owns(Player.HandL) && NearTemple(Player.HandL.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix,true))
            {
                ViewGestureHeld=true; if(SpectatorView.Active) SpectatorView.Exit(); else RemoteView.CycleView(); Player.HandL.Vibrate(0,.035f,120,.25f);
            }
            if(ViewGestureHeld) { c.LeftGripPressure.BlockUntilRelease(); c.BlockGripRoles(Player.HandL); }
            leftTrigger.Update(active && Player.HandL.pose.isTracked && c.LeftTriggerPressure.Active,leftPressure>.55f);
            if(active && Player.HandL.pose.isTracked && leftTrigger.Pressed && !leftGun &&
                !CockpitControls.Held(Player.HandL) && !CockpitTouch.Owns(Player.HandL) &&
                !WeaponHandling.GripsItem(Player.HandL) && NearTemple(Player.HandL.GripTracking,Player.Headset.pose.deviceToAbsolute.matrix,true))
            {
                if(SpectatorView.Active) MySpectatorCameraController.Static.SwitchLight(); else MySession.Static?.LocalCharacter?.SwitchLights();
                leftConsumed=true;
                Player.HandL.Vibrate(0,.035f,120,.25f);
            }
            if(!leftGun && nearLeft && leftDown) leftConsumed=true;
            if(!rightGun && nearRight && rightDown) rightConsumed=true;
            ProtectsRight=!rightGun && (nearRight || rightConsumed);
            ProtectsFire=Handedness.Swapped ? !leftGun && (nearLeft || leftConsumed) : ProtectsRight;
            if(nearLeft) { c.LeftGripPressure.BlockUntilRelease(); c.BlockGripRoles(Player.HandL); }
            if(!rightGun && (nearRight || rightConsumed)) { c.Primary.BlockUntilRelease(); c.BlockTriggerRoles(Player.HandR); }
            if(nearRight) { c.RightGripPressure.BlockUntilRelease(); c.BlockGripRoles(Player.HandR); }
            if(leftConsumed)
            {
                c.LeftClick.BlockUntilRelease(); c.LeftTriggerPressure.BlockUntilRelease(); c.BlockTriggerRoles(Player.HandL);
                c.ThrustForward.BlockUntilRelease(); c.JumpOrClimbUp.BlockUntilRelease();
            }
            if(!active || !Player.HandR.pose.isTracked || !rightGesture.Inside) return;
            // A press on the wrist tablet near the face belongs to the tablet.
            if (!rightGun && rightGesture.Pressed && !CockpitTouch.OwnsRight && !CockpitControls.Held(Player.HandR) && !SpatialUi.WristHovered)
            {
                Common.Config.CycleHud();
                revealPauseUntil=DateTime.UtcNow.AddSeconds(RevealPause);
                rightConsumed=true;
                c.Primary.BlockUntilRelease();
                Player.HandR.Vibrate(0,0.035f,130,0.35f);
            }
            if (visorPressed && !SpatialUi.WristHovered)
            {
                GameActions.HelmetAction.Run();
                c.BlockGripRoles(Player.HandR);
                Player.HandR.Vibrate(0,0.06f,95,0.45f);
            }
        }
        internal static float Closure(float elapsed,bool closing)
        {
            float t=MathHelper.Clamp(elapsed/Duration,0,1);
            float eased=t*t*(3-2*t);
            return closing ? eased : 1-eased;
        }
        internal static float TintAlpha(float elapsed) => 1-MathHelper.SmoothStep(0,1,MathHelper.Clamp((elapsed-Duration)/FadeDuration,0,1));
        internal static void PaintGlass(OverlayCanvas target,float bottom)
        {
            target.Clear(System.Drawing.Color.Transparent);
            using(var glass=new System.Drawing.Drawing2D.LinearGradientBrush(
                new System.Drawing.Rectangle(0,0,target.Width,target.Height),
                System.Drawing.Color.FromArgb(12,22,22,21),System.Drawing.Color.FromArgb(7,29,29,27),90f))
                target.Graphics.FillRectangle(glass,0,Math.Min(0,bottom-target.Height),target.Width,Math.Max(0,bottom));
            using(var rim=new Pen(System.Drawing.Color.FromArgb(110,45,45,42),3))
                target.Graphics.DrawBezier(rim,0,bottom-13,target.Width*.25f,bottom+3,target.Width*.75f,bottom+3,target.Width,bottom-13);
        }
        internal static void PaintTransition(OverlayCanvas target,float progress,bool closing)
        {
            float closure=Closure(progress*Duration,closing);
            PaintGlass(target,target.Height*(1.12f*closure-.06f));
        }
        public static void DrawTransition()
        {
            long started=FeatureTiming.Start();
            try { DrawTransitionCore(); }
            finally { FeatureTiming.End(FeatureTiming.Area.Visor,started); }
        }
        private static void DrawTransitionCore()
        {
            if(animationFailed || !Main.WorldAvailable || Main.MenuOpen)
            { visor?.Hide(); return; }
            try
            {
                if(visor==null)
                {
                    visor=new OverlayCanvas("Visor transition",1024,768,3.2f);
                    visor.Position(Matrix.CreateTranslation(0,3,-.8f),true); visor.Show(0);
                    PaintGlass(visor,visor.Height-1); visor.Upload();
                }
                var current=transition;
                if(current==null) { visor.Hide(); return; }
                float elapsed=Elapsed(current);
                float alpha=current.Closing ? TintAlpha(elapsed) : 1;
                if((!current.Closing && elapsed>=Duration) || alpha<=0) { visor.Hide(); return; }
                float closure=Closure(elapsed,current.Closing);
                visor.Position(Matrix.CreateTranslation(0,2.4f*(1-closure),-.8f),true);
                visor.Show(alpha);
            }
            catch(Exception ex) { animationFailed=true; visor?.Hide(); Logger.Warning(ex,"Visor transition unavailable"); }
        }
    }

    [HarmonyPatchCategory("HudMarkers")]
    [HarmonyPatch(typeof(MyHudMarkerRender),nameof(MyHudMarkerRender.ChangeSignalMode))]
    internal static class SignalModePatch
    {
        private static void Prefix() => HelmetHud.BeforeSignalChange();
        private static void Postfix() => HelmetHud.AfterSignalChange();
    }
}
