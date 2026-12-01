using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.World;
using SpaceEngineersVR.Player.Control;
using SpaceEngineersVR.Plugin;
using VRage.Game.ModAPI;
using VRage.Input;
using VRage.Utils;

namespace SpaceEngineersVR.Player
{
    internal static class NativeActions
    {
        private static readonly ActionFrame frame = new ActionFrame();
        // Explicit wheel choices need native pulses while ordinary gameplay controls stay gated.
        private static readonly ActionFrame radialFrame = new ActionFrame();
        internal static bool RadialPulsePending => InputRouter.RadialOpen && InputRouter.Mode==InputMode.Radial && radialFrame.HasCurrentOrPrevious;
        private static IMyControllableEntity owner;
        private static bool wheelJumpHeld;
        public static void Pulse(MyStringId action)
        {
            if(action==MyControlsSpace.DAMPING_RELATIVE) { DampenerTargeting.Activate(); return; }
            if(action==MyControlsSpace.DAMPING) { DampenerTargeting.Cancel(); GridSelection.CancelDampeners(); }
            (InputRouter.RadialOpen ? radialFrame : frame).Queue(action);
        }
        public static void Update()
        {
            bool enabled = InputRouter.Gameplay && !Main.MenuOpen;
            // X is shared with menus and the quick wheel, so an interrupted hold must not resume a rover jump.
            var jump=Controls.Static.Jetpack;
            wheelJumpHeld=enabled && WheelJumpAllowed && (jump.HasPressed || wheelJumpHeld && jump.IsPressed);
            if (enabled)
            {
                owner = MySession.Static?.ControlledEntity;
                if(HelmetHud.Reveal) frame.Queue(MyControlsSpace.SIGNALS_FULLY_VISIBLE);
                if(wheelJumpHeld) frame.Queue(MyControlsSpace.WHEEL_JUMP);
                if(DriveInput.Braking) frame.Queue(MyControlsSpace.JUMP);
                if(SprintAllowed && Controls.Static.Sprint.IsPressed) frame.Queue(MyControlsSpace.SPRINT);
                // The Paint Gun polls the fire control.
                if(PaintGun.Firing && PaintGun.Equipped) frame.Queue(MyControlsSpace.PRIMARY_TOOL_ACTION);
                if(!RemoteView.Immersive) PlacementControls.Queue(frame, PlacementControls.Mode, Controls.Static.Fire.IsPressed,
                    Controls.Static.ActionGripClick.IsPressed, ClearTerrain.Active);
            }
            frame.Advance(enabled);
            bool radialEnabled=InputRouter.RadialOpen && InputRouter.Mode==InputMode.Radial && !Main.MenuOpen;
            if(radialEnabled) owner=MySession.Static?.ControlledEntity;
            radialFrame.Advance(radialEnabled);
        }
        // Support grip sprints on foot and descends on the jetpack; ladders use the stick.
        internal static bool SprintAllowed => !RemoteView.Immersive && (InputRouter.Mode==InputMode.Walking || InputRouter.Mode==InputMode.Building) &&
            MySession.Static?.ControlledEntity is Sandbox.Game.Entities.Character.MyCharacter character && !character.IsOnLadder &&
            !WeaponHandling.ConsumesSupportGrip && ThirdPersonView.DescentReady && !PlacementControls.Adjusting;
        // A turret entered from a seat passes wheel jump to that seat, as on the desktop.
        internal static MyShipController WheelShip => InputRouter.Mode==InputMode.Piloting ? MySession.Static?.ControlledEntity as MyShipController :
            InputRouter.Mode==InputMode.Turret ? RemoteView.Previous as MyShipController : null;
        internal static bool WheelJumpAllowed => !RemoteView.Immersive && WheelShip?.ControlWheels==true && !ToolbarWheel.QuickPending && !FloatingWindows.OwnsInput && !PlacementControls.Adjusting && !CockpitControls.Adjusting && !ThirdPersonView.Manipulating;
        public static bool Read(MyStringId action, MyControlStateType type) =>
            Main.VrActive && !Main.MenuOpen &&
            (InputRouter.Gameplay && frame.Read(action,type) || InputRouter.RadialOpen && InputRouter.Mode==InputMode.Radial && radialFrame.Read(action,type)) &&
            !Blocked(action) &&
            !(PlacementControls.ModDistanceScope && (action==MyControlsSpace.MOVE_FURTHER || action==MyControlsSpace.MOVE_CLOSER));

        // WeaponCore blocks vanilla fire while it fires itself. Only honoured with WeaponCore: TouchScreenAPI and Arthur's LCD
        // block fire while the head faces their screens, which in VR is not where the hand points.
        internal static bool Blocked(MyStringId action) => WeaponCoreBridge.ApiReady && MyInput.Static?.IsControlBlocked(action)==true;

        private static bool WasHeld(MyStringId action) => frame.Read(action, MyControlStateType.PRESSED) || frame.Read(action, MyControlStateType.NEW_RELEASED) ||
            radialFrame.Read(action,MyControlStateType.PRESSED) || radialFrame.Read(action,MyControlStateType.NEW_RELEASED);
        public static void Reset()
        {
            // The wheel/dashboard do not necessarily invoke the native screen's
            // InputLost. Cancel pending line/plane build/remove strokes before any
            // synthetic release; StopBuilding would commit the pending operation.
            if (PlacementControls.BlockTool) MyCubeBuilder.Static?.InputLost();
            if (WasHeld(MyControlsSpace.PRIMARY_TOOL_ACTION)) owner?.EndShoot(MyShootActionEnum.PrimaryAction);
            if (WasHeld(MyControlsSpace.SECONDARY_TOOL_ACTION)) owner?.EndShoot(MyShootActionEnum.SecondaryAction);
            if(WasHeld(MyControlsSpace.WHEEL_JUMP)) (owner as Sandbox.Game.Entities.Interfaces.IMyWheelControllableEntity)?.WheelJump(false);
            frame.Reset(); owner = null; wheelJumpHeld = false;
            radialFrame.Reset();
        }
    }
}
