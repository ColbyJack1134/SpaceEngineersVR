using Sandbox;
using SpaceEngineersVR.Multiplayer;
using SpaceEngineersVR.Plugin;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Entities.Character.Components;
using Sandbox.Game.World;
using SpaceEngineers.Game.Entities.Blocks;
using System.Runtime.CompilerServices;
using VRage.Game.ModAPI;
using VRageMath;

namespace SpaceEngineersVR.Player.Components
{

    internal class VRMovementComponent : MyCharacterComponent
    {
        private static VRMovementComponent active;
        private Sandbox.Game.Entities.IMyControllableEntity inputOwner;
        private bool virtualStickHeld,handTranslationHeld,handMoveGrip;
        private readonly CockpitFeedback.StickPulse virtualSteeringDetent=new CockpitFeedback.StickPulse(),virtualTranslationDetent=new CockpitFeedback.StickPulse();
        private readonly CockpitFeedback.MotionPulse virtualSteeringMotion=new CockpitFeedback.MotionPulse(),virtualTranslationMotion=new CockpitFeedback.MotionPulse();
        private System.DateTime virtualSteeringPulse,virtualTranslationPulse,virtualSteeringGrab,virtualTranslationGrab;
        private Vector3 handTranslationOrigin;
        private bool firstMovementTick = true;
        private bool firstCameraAfterTick = true;
        private Matrix virtualStickOrigin;
        private bool hadControllerMovement;
        private bool wasShooting;
        private MyCharacter placerUseOwner;
        private bool wasSecondary;
        // A vanilla secondary shot in progress; tracked apart from the press, which also drives targeting.
        private bool secondaryShooting;
        private bool lockChordWas;
        private readonly Control.InputGate stickSecondary=new Control.InputGate();
        private readonly Control.TurnInput turnInput=new Control.TurnInput();
        internal static readonly Control.CrouchControl Crouch=new Control.CrouchControl();
        internal static float HeadDrop => -Player.Headset.deviceToPlayer.Translation.Y;
        private MyShipController jumpOwner;
        private System.DateTime nextInputTrace;
        private static float traceGas,traceMoveZ;
        private static bool traceFromTurret;
        private static int zeroMoveTicks;
        private static System.DateTime nextStuckThrustReport;

        public const float RotationSpeed = 10;

        public override void OnAddedToContainer()
        {
            // The base registers this component for character update ticks.
            base.OnAddedToContainer();
            this.NeedsUpdateBeforeSimulation = true;
            this.NeedsUpdateAfterSimulation = true;
        }

        public override void UpdateBeforeSimulation()
        {
            TrackedArms.Restore(Character);
            if (Character != MySession.Static?.LocalCharacter) { StopInput(); return; }
            active = this;
            TraceInput();
            if (firstMovementTick) { Logger.Info("MOVEMENT component is receiving simulation ticks"); firstMovementTick = false; }
            bool keyboardOnly = InputRouter.KeyboardMouse;
            if (!Main.VrActive || !InputRouter.Gameplay && !keyboardOnly || Main.MenuOpen || MySandboxGame.IsPaused || Character.IsDead || !RemoteView.Live(MySession.Static.ControlledEntity) || ThirdPersonView.Manipulating && !ThirdPersonView.FlightWhileManipulating)
            {
                StopInput();
                // The body keeps following the headset while menus and radial wheels own input.
                if(Main.VrActive && (Main.MenuOpen || InputRouter.Mode==InputMode.Radial) && Main.WorldAvailable && !MySandboxGame.IsPaused && !SpectatorView.Active && !RemoteView.Immersive) BodyLocomotion.Update(Character);
                return;
            }
            try
            {
                if(SpectatorView.Active) { StopInput(); SpectatorView.Move(); return; }
                if (!ReferenceEquals(inputOwner, MySession.Static.ControlledEntity)) StopInput();
                inputOwner = MySession.Static.ControlledEntity;
                DriveInput.Stop();
                if(!keyboardOnly && !RemoteView.Immersive) WheelJump();
                // A standing character watching the flat feed still moves with the player.
                if(!RemoteView.Immersive && (!RemoteView.Active || RemoteView.CharacterAnchor)) BodyLocomotion.Update(Character);

                if(RemoteView.Immersive)
                {
                    if(RemoteView.ImmersiveCamera && MySession.Static.ControlledEntity is MyShipController) ControlShip();
                    else if(RemoteView.ImmersiveCamera && MySession.Static.ControlledEntity is MyTurretControlBlock) RemoteView.ControlTurret(RotationSpeed);
                    else RemoteView.ControlImmersive();
                    hadControllerMovement=true;
                }
                else if(RemoteView.PanningCamera!=null) { RemoteView.ControlCamera(RotationSpeed,keyboardOnly); hadControllerMovement=true; }
                else if(keyboardOnly) ApplyMoveAndRotation(Vector3.Zero,Vector2.Zero,0);
                else if(RemoteView.Turret)
                {
                    // Head-aimed, the sticks fly the ship as they do while viewing a camera.
                    if(TurretHeadAim.Active && RemoteView.Previous is MyShipController home) ControlShip(home);
                    else RemoteView.ControlTurret(RotationSpeed);
                    hadControllerMovement=true;
                }
                else if(FloatingWindows.OwnsInput) ApplyMoveAndRotation(Vector3.Zero,Vector2.Zero,0);
                else if(PlacementControls.Adjusting) ApplyMoveAndRotation(Vector3.Zero,Vector2.Zero,0);
                else if (MySession.Static.ControlledEntity is MyShipController)
                {
                    ControlShip();
                }

                else if (((IMyCharacter)Character).EnabledThrusts)
                {
                    ControlFlight();
                }
                else
                {
                    ControlWalk();
                }
                bool immersiveWeapon=RemoteView.Immersive && (RemoteView.Turret || MySession.Static.ControlledEntity is MyShipController);
                if(keyboardOnly || RemoteView.Immersive && !immersiveWeapon || ThirdPersonView.Manipulating) StopTools(inputOwner);
                else ControlCommonFunctions();
                if(RemoteView.Immersive && !immersiveWeapon) GameActions.HandleImmersiveExit();
            }
            catch (System.Exception ex) { StopInput(); Main.FailToMenu(ex, "VR input stopped"); }
        }

        private static readonly int[] lastBegin=new int[2];
        // A second press within half a second sets the gameplay screen's double-click flag, which EndShoot reads to keep a tool running.
        private static void DoubleTap(MyShootActionEnum action,bool pressed,bool onFoot)
        {
            var detected=Sandbox.Game.Gui.MyGuiScreenGamePlay.DoubleClickDetected;
            if(detected==null || (int)action>=detected.Length) return;
            if(!pressed) { detected[(int)action]=false; return; }
            int now=MySandboxGame.TotalGamePlayTimeInMilliseconds;
            if(onFoot && now-lastBegin[(int)action]<500) detected[(int)action]=true;
            else { detected[(int)action]=false; lastBegin[(int)action]=now; }
        }
        public override void UpdateAfterSimulation()
        {
            if(SpectatorView.Active) { SpectatorView.Publish(); return; }
            if (SeatFit.Eligible(SeatFit.Seat) && SeatFit.Seat.Pilot==Character)
            {
                TrackedArms.Update(Character);
                CockpitControls.RefreshVisuals();
                RemoteView.Refresh();
                SpatialUi.Publish();
                return;
            }
            if(!Main.VrActive || !CameraRig.Owns(Character) || (MySession.Static?.ControlledEntity!=Character && !RemoteView.CharacterAnchor) || Character.IsDead) return;
            try
            {
                // Refresh after physics to prevent a one-tick camera lag.
                CameraRig.RefreshAfterSimulation(Character);
                RemoteView.Refresh();
                Patches.MotionToolPatch.Refresh(Character);
                TrackedArms.Update(Character);
                if(WeaponHandling.ToolEquipped) HandInteraction.Update();
                SpatialUi.Publish();
                if(firstCameraAfterTick) { Logger.Info("VR camera receives post-physics character updates"); firstCameraAfterTick=false; }
            }
            catch(System.Exception ex) { Main.FailToMenu(ex,"Post-physics VR camera update failed"); }
        }

        internal static void StopActive() => active?.StopInput();
        internal static void StopOwner(Sandbox.Game.Entities.IMyControllableEntity owner)
        { if(owner!=null && ReferenceEquals(active?.inputOwner,owner)) active.StopInput(); }
        private void TraceInput()
        {
            var c=Controls.Static;
            if(System.DateTime.UtcNow<nextInputTrace || !(c.Primary.RawPressed || c.LeftGripPressure.RawPosition.X>.55f || c.RightGripPressure.RawPosition.X>.55f || c.ThrustRotate.RawPosition.LengthSquared()>.1f)) return;
            nextInputTrace=System.DateTime.UtcNow.AddSeconds(5);
            var ship=MySession.Static?.ControlledEntity as MyShipController;
            Logger.Info("INPUT ownership: mode="+InputRouter.Mode+"; trigger="+c.Primary.RawPressed+"/"+c.Primary.IsPressed+
                "; flightActive="+c.ThrustRotate.Active+"; clipboard="+PlacementControls.ClipboardActive+"; adjust="+PlacementControls.Adjusting+
                "; screen="+(TouchScreenBridge.OwnsInput || ArthurLcdBridge.OwnsInput)+"; arthur="+ArthurLcdBridge.Status+"; feed="+RemoteView.OwnsInput+"; viewGrab="+ThirdPersonView.Manipulating+
                "; physicalOnly="+Common.Config.PhysicalShipControlsOnly+"; ship="+ship?.EntityId+"; control="+ship?.EnableShipControl+
                "; triggerThrottle="+traceGas.ToString("F2")+"; moveZ="+traceMoveZ.ToString("F2")+"; fromTurret="+traceFromTurret+
                "; sticks="+CockpitControls.Status);
        }

        public override void OnCharacterDead() => StopInput();

        public override void OnBeforeRemovedFromContainer()
        {
            StopInput();
            if (active == this) active = null;
            base.OnBeforeRemovedFromContainer();
        }

        private void StopInput()
        {
            turnInput.Reset();
            jumpOwner?.WheelJumpFromOtherBlock(false); jumpOwner=null; stickSecondary.Block(); DriveInput.Stop();
            var controlled = inputOwner;
            if (hadControllerMovement)
            {
                // Native ship stop can return after the pilot/control owner has detached.
                controlled?.MoveAndRotate(Vector3.Zero,Vector2.Zero,0);
                controlled?.MoveAndRotateStopped();
            }
            StopTools(controlled);
            hadControllerMovement = wasShooting = wasSecondary = secondaryShooting = lockChordWas = virtualStickHeld = handTranslationHeld = false;
            VirtualFeedback(Player.HandL,false,Vector3.Zero,virtualTranslationDetent,virtualTranslationMotion,ref virtualTranslationPulse,virtualTranslationGrab);
            VirtualFeedback(Player.HandR,false,Vector3.Zero,virtualSteeringDetent,virtualSteeringMotion,ref virtualSteeringPulse,virtualSteeringGrab);
            inputOwner = null;
        }

        private void StopTools(Sandbox.Game.Entities.IMyControllableEntity controlled)
        {
            EndPrimary(controlled);
            if(secondaryShooting) controlled?.EndShoot(MyShootActionEnum.SecondaryAction);
            wasShooting=wasSecondary=secondaryShooting=false;
            PaintGun.Firing=PaintGun.Deep=false;
            stickSecondary.Block();
            ClearTerrain.Shown=false;
        }

        private bool BeginPrimary(Sandbox.Game.Entities.IMyControllableEntity controlled,MyCharacter walker,bool emptyHand)
        {
            bool idlePlacer=emptyHand && walker.CurrentWeapon!=null;
            if(HandInteraction.RequiresUseRay(walker) && !HandInteraction.TryRefreshTarget())
            {
                Controls.Static.Fire.BlockUntilRelease();
                return false;
            }
            if(emptyHand) ModApi.Use(HandInteraction.UseHand);
            if(idlePlacer)
            {
                placerUseOwner=walker;
                walker.Use();
            }
            else
            {
                DoubleTap(MyShootActionEnum.PrimaryAction,true,walker!=null);
                controlled?.BeginShoot(MyShootActionEnum.PrimaryAction);
            }
            return true;
        }

        private void EndPrimary(Sandbox.Game.Entities.IMyControllableEntity controlled)
        {
            var user=placerUseOwner;
            bool shooting=wasShooting;
            wasShooting=false;
            placerUseOwner=null;
            if(user!=null)
            {
                if(!user.Closed && user.GetDetectorComponent()!=null) user.UseFinished();
            }
            else if(shooting) controlled?.EndShoot(MyShootActionEnum.PrimaryAction);
        }

        // MyShipController.WheelJump does nothing while a turret holds the seat's controller; WheelJumpFromOtherBlock works for both.
        private void WheelJump()
        {
            var ship=NativeActions.WheelJumpAllowed ? NativeActions.WheelShip:null;
            if(jumpOwner!=null && jumpOwner!=ship) { jumpOwner.WheelJumpFromOtherBlock(false); jumpOwner=null; }
            if(ship==null) return;
            jumpOwner=ship;
            ship.WheelJumpFromOtherBlock(NativeActions.Read(Sandbox.Game.MyControlsSpace.WHEEL_JUMP,VRage.Input.MyControlStateType.PRESSED));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ControlShip(MyShipController home=null)
        {
            var controls = Controls.Static;
            var ship=home ?? (MyShipController)MySession.Static.ControlledEntity;

            Vector3 move=Vector3.Zero; Vector2 rotate=Vector2.Zero; float roll=0;
            bool controllerFlight=FlightAxes.ControllerInputAllowed(true,ThirdPersonView.Active || RemoteView.ImmersiveCamera || RemoteView.RemoteGrid && RemoteView.HomeSeat==null,Common.Config.PhysicalShipControlsOnly);
            handMoveGrip=controllerFlight && !ThirdPersonView.Active && !CockpitControls.TranslationOwned && !CockpitControls.IsSteering && Common.Config.HandRelativeShipTranslation;
            bool wasHandTranslationHeld=handTranslationHeld;
            handTranslationHeld=handMoveGrip && controls.GripClick(Player.HandL).IsPressed && Player.HandL.pose.isTracked;
            if(controllerFlight || CockpitControls.NeedsControllerTranslation || CockpitControls.NeedsControllerRotation)
            {
                ReadFlightInput(true,out move,out rotate,out roll);
                FlightAxes.MissingStickAxes(controllerFlight,CockpitControls.NeedsControllerTranslation,CockpitControls.NeedsControllerRotation,ref move,ref rotate,ref roll);
            }

            Vector3 handMove=Vector3.Zero;
            if (handTranslationHeld)
            {
                Vector3 position = Player.HandL.deviceToPlayer.Translation;
                if (!wasHandTranslationHeld) handTranslationOrigin = position;
                handMove=CockpitStickMath.HandTranslation(handTranslationOrigin, position, SeatTuning);
                move = Vector3.Clamp(move + handMove, -Vector3.One, Vector3.One);
            }
            FeedbackVirtualGrip(Player.HandL,handTranslationHeld,wasHandTranslationHeld,handMove,virtualTranslationDetent,virtualTranslationMotion,ref virtualTranslationPulse,ref virtualTranslationGrab);

            bool wasVirtualStickHeld=virtualStickHeld;
            Vector3 steering=Vector3.Zero;
            if (controllerFlight && !ThirdPersonView.Active && !CockpitControls.RotationOwned && !CockpitControls.IsSteering && Common.Config.HandRelativeShipSteering && controls.ThrustRoll.IsPressed && Player.HandR.pose.isTracked)
            {
                Matrix hand = Player.HandR.deviceToPlayer;
                hand.Translation = Vector3.Zero;
                if (!wasVirtualStickHeld) virtualStickOrigin = hand;
                var command = CockpitStickMath.HandSteering(virtualStickOrigin, hand, SeatTuning, Common.Config.InvertShipPitch);
                rotate = new Vector2(command.X, command.Y) * RotationSpeed;
                roll = FlightAxes.Roll(command.Z, true, RotationSpeed, Common.Config.ShipRollSensitivity);
                steering=new Vector3(command.X,command.Z,command.Y);
                virtualStickHeld = true;
            }
            else virtualStickHeld = false;
            FeedbackVirtualGrip(Player.HandR,virtualStickHeld,wasVirtualStickHeld,steering,virtualSteeringDetent,virtualSteeringMotion,ref virtualSteeringPulse,ref virtualSteeringGrab);

            CockpitControls.ApplyFlight(RotationSpeed,ref move,ref rotate,ref roll);
            // With nothing selected the trigger is the throttle, except on WeaponCore grids, where it fires without a selection.
            bool gas=home==null && !ThirdPersonView.Manipulating && PrimaryPressed && SeatTuning.RightTrigger==RightTrigger.Forward && TargetLock.ShooterGrid()==null;
            float throttle=gas ? MathHelper.Clamp(controls.FirePressure.Position.X,0,1):0;
            if(CockpitControls.VehicleFlight)
            {
                if(gas && ship.Toolbar?.SelectedItem==null)
                    move.Z=-System.Math.Max(-move.Z,throttle);
            }
            else move=DriveInput.Update(ship,move,throttle,ThirdPersonView.Manipulating || CockpitControls.Adjusting ? 0:CockpitControls.Throttle);
            traceGas=throttle; traceMoveZ=move.Z; traceFromTurret=home!=null;
            if(home!=null) RemoteView.ControlHeadTurret(Vector3.Clamp(move,-Vector3.One,Vector3.One),rotate,roll);
            else
            {
                // From a turret the engine resets the ship's thrust every update itself.
                ClearStuckThrust(ship,move);
                ApplyMoveAndRotation(move, rotate, roll);
            }
        }

        private static void FeedbackVirtualGrip(Controller hand,bool held,bool wasHeld,Vector3 axes,CockpitFeedback.StickPulse detent,
            CockpitFeedback.MotionPulse motion,ref System.DateTime nextPulse,ref System.DateTime grabbed)
        {
            var now=System.DateTime.UtcNow;
            if(held && !wasHeld) { grabbed=now; CockpitFeedback.StickGrab(hand); }
            VirtualFeedback(hand,held,axes,detent,motion,ref nextPulse,grabbed);
            if(!held && wasHeld) CockpitFeedback.StickRelease(hand);
        }

        private static void VirtualFeedback(Controller hand,bool held,Vector3 axes,CockpitFeedback.StickPulse detent,
            CockpitFeedback.MotionPulse motion,ref System.DateTime nextPulse,System.DateTime grabbed)
        {
            var now=System.DateTime.UtcNow;
            int pulse=detent.Sample(held,axes,now);
            if(pulse!=0) CockpitFeedback.Stick(hand,pulse,ref nextPulse);
            CockpitFeedback.Motion(hand,motion,held,axes,now<nextPulse || (now-grabbed).TotalSeconds<.08);
        }

        // The engine clears thrust only with move, rotation and roll all zero, so a held rotation stick can keep an old command alive.
        private static void ClearStuckThrust(MyShipController ship,Vector3 move)
        {
            var thrust=ship.CubeGrid.Components.Get<Sandbox.Game.GameSystems.MyEntityThrustComponent>();
            var control=thrust?.ControlThrust ?? Vector3.Zero;
            if(control.LengthSquared()<.01f || thrust.AutopilotEnabled) { zeroMoveTicks=0; return; }
            var controller=ship.CubeGrid.GridSystems.ControlSystem?.GetShipController();
            // Another registered controller or a non-zero native indicator (analog input plugins) is still driving.
            if(move.LengthSquared()>1e-6f || ((Sandbox.ModAPI.Ingame.IMyShipController)ship).MoveIndicator!=Vector3.Zero ||
                controller!=null && controller.ControllableEntity!=ship) { zeroMoveTicks=0; return; }
            if(++zeroMoveTicks<30) return;
            var now=System.DateTime.UtcNow;
            if(now>=nextStuckThrustReport)
            {
                nextStuckThrustReport=now.AddSeconds(10);
                Logger.Info("STUCK THRUST cleared: no movement commanded for "+zeroMoveTicks+" ticks while the ship held "+control+
                    "; speed="+(ship.CubeGrid.Physics?.LinearVelocity.Length() ?? 0).ToString("F1")+"; server="+Sandbox.Game.Multiplayer.Sync.IsServer+
                    "; sticks="+CockpitControls.Status);
            }
            thrust.ControlThrust=Vector3.Zero;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ControlWalk()
        {
            var controls = Controls.Static;
            // Ladder climbing moves the native ladder offset directly; native moves would start animated steps.
            LadderClimb.Update(Character,controls.WalkLongitudinal.Position.Y);
            if (Character.IsOnLadder)
            {
                if (controls.JumpOrClimbUp.HasPressed)
                    ((VRage.Game.ModAPI.Interfaces.IMyControllableEntity)Character).Jump(Vector3.Up);
                ApplyMoveAndRotation(Vector3.Zero,Vector2.Zero,0);
                return;
            }

            var move = Vector3.Zero;
            var rotate = Vector2.Zero;

            move.X += controls.WalkLongitudinal.Position.X;
            move.Z -= controls.WalkLongitudinal.Position.Y;

            if (controls.WalkRotate.Active)
            {
                var v = controls.WalkRotate.Position;

                rotate.Y = turnInput.Read(v.X,Common.Config.SnapTurn,RotationSpeed*Common.Config.TurnSensitivity,
                    Common.Config.SnapTurnAngle,Character.RotationSpeed,System.DateTime.UtcNow);
                // Keep walking pitch controlled by the headset, not the thumbstick.
            }

            // The interface call also sends the jump to the server; MyCharacter.Jump alone only predicts it locally.
            if (controls.JumpOrClimbUp.HasPressed)
                ((VRage.Game.ModAPI.Interfaces.IMyControllableEntity)Character).Jump(Vector3.Up);

            bool onFoot=(InputRouter.Mode==InputMode.Walking || InputRouter.Mode==InputMode.Building) && !TouchScreenBridge.OwnsInput && !ArthurLcdBridge.Owns(Player.HandR);
            bool physical=onFoot && !Common.Config.SeatedPlay && !ThirdPersonView.Character && !Character.IsOnLadder && Player.Headset.pose.isTracked;
            if (Crouch.Update(controls.WalkRotate.Active ? controls.WalkRotate.Position : Vector2.Zero,onFoot && controls.WalkRotate.Active,physical,
                HeadDrop,BodyFit.CrouchDepth(Character),Character.IsCrouching,System.DateTime.UtcNow))
                Character.Crouch();
            else if (Crouch.Jump && Common.Config.StickJump)
                ((VRage.Game.ModAPI.Interfaces.IMyControllableEntity)Character).Jump(Vector3.Up);

            if (controls.JumpOrClimbUp.IsPressed)
                move.Y = 1f;


            ApplyMoveAndRotation(move, rotate, 0f);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ControlFlight()
        {
            // Gripping a rung while flying mounts the ladder.
            LadderClimb.Update(Character,0);

            ReadFlightInput(false, out Vector3 move, out Vector2 rotate, out float roll);



            ApplyMoveAndRotation(move, rotate, roll);
        }

        private static bool RollModifier(bool ship) => Controls.Static.ThrustRoll.IsPressed && !(ship && CockpitControls.IsSteering && CockpitControls.Held(Player.HandR)) && !TouchScreenBridge.OwnsInput &&
            !ArthurLcdBridge.Owns(Handedness.ActionHand) && !(WeaponHandling.ToolModifier && Controls.Static.Fire.IsPressed) && !(ship && ShipChord);
        private void ReadFlightInput(bool ship, out Vector3 move, out Vector2 rotate, out float roll)
        {
            var controls = Controls.Static;
            float up=ship && !CockpitControls.IsSteering && (CockpitControls.Held(Player.HandL) || handTranslationHeld) ? 0 : controls.ThrustUp.Position.X,back=controls.ThrustBackward.Position.X;
            if(ship) FlightAxes.ApplyLeftTrigger(SeatTuning.LeftTrigger,ref up,ref back);
            move = FlightAxes.Translation(controls.ThrustLRUD.Position, controls.ThrustLRFB.Position,
                up, WeaponHandling.ConsumesSupportGrip || ship && handMoveGrip || ship && CockpitControls.IsSteering && CockpitControls.Held(Player.HandL) ? 0 : ThirdPersonView.Descent(controls.ThrustDown.Position.X), controls.ThrustForward.Position.X, back);
            float rollSensitivity = ship ? Common.Config.ShipRollSensitivity : Common.Config.JetpackRoll;
            bool rollModifier=RollModifier(ship);
            FlightAxes.Rotation(controls.ThrustRotate.Position, rollModifier, ship, RotationSpeed, rollSensitivity, out rotate, out roll,ship ? Common.Config.InvertShipPitch : Common.Config.InvertJetpackPitch);
            // On a camera or turret screen, the roll grip turns the stick's pitch into zoom.
            if(ship && rollModifier && RemoteView.Current!=null && !CockpitControls.OwnsRightThumb) { RemoteView.Zoom(RemoteView.StickZoom(controls.ThrustRotate.Position.Y)); rotate.X=0; }
            if(!ship) rotate.Y=turnInput.Read(rotate.Y/RotationSpeed,Common.Config.SnapTurn,RotationSpeed*Common.Config.TurnSensitivity,
                Common.Config.SnapTurnAngle,Character.RotationSpeed,System.DateTime.UtcNow);
        }

        void ApplyMoveAndRotation(Vector3 move, Vector2 rotate, float roll)
        {
            var controlled = MySession.Static.ControlledEntity;
            if (!(controlled is MyShipController)) move=BodyLocomotion.RelativeMove(move);
            // Added after RelativeMove so keyboard movement stays body-relative, as in the base game.
            KeyboardMouseInput.Add(controlled, ref move, ref rotate, ref roll);
            move = Vector3.Clamp(move, -Vector3.One, Vector3.One);

            bool moving = move != Vector3.Zero || rotate != Vector2.Zero || roll != 0f;
            // Ships get zero updates too, as natively; HOTAS plugins add to the last indicators.
            if (moving || controlled is MyShipController)
                controlled?.MoveAndRotate(move, rotate, roll);
            else if (hadControllerMovement)
                controlled?.MoveAndRotateStopped();
            hadControllerMovement = moving;
        }

        private static FlightTuning SeatTuning => FlightSettings.For(MySession.Static?.ControlledEntity as MyCockpit ?? RemoteView.HomeSeat);
        private static bool PrimaryPressed => !HelmetHud.ProtectsFire && !FloatingWindows.OwnsInput && !InputRouter.RadialOpen && Controls.Static.Fire.IsPressed &&
            !ClearTerrain.Active && !PlacementControls.OwnsTools && !CockpitControls.Adjusting && !TouchScreenBridge.OwnsInput && !ArthurLcdBridge.Owns(Handedness.ActionHand) &&
            FlightAxes.StickTriggerAllowed(MySession.Static?.ControlledEntity is MyShipController,Common.Config.PhysicalShipControlsOnly && !RemoteView.Immersive,
                CockpitControls.SticksAvailable,CockpitControls.AnyHeld);
        private static bool ShipChord => Controls.Static.Fire.IsPressed && Controls.Static.ActionGripClick.IsPressed && !CockpitControls.Held(Handedness.ActionHand) && active?.virtualStickHeld!=true;
        internal static bool PrimaryFire => PrimaryPressed && !TriggerArm.AnyArmed && !((MySession.Static?.ControlledEntity is MyShipController || RemoteView.Turret) && ShipChord);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        void ControlCommonFunctions()
        {
            var controls = Controls.Static;

            var controlledEntity = MySession.Static.ControlledEntity;
            bool turret=RemoteView.Turret;
            bool stickAction=(controlledEntity is MyShipController || turret) && InputRouter.CockpitInteraction && !CockpitControls.IsSteering && (CockpitControls.Held(Player.HandL) || handTranslationHeld) &&
                !CockpitControls.Adjusting && !PlacementControls.OwnsTools && !BlockInspection.ConsumesSecondary && !HelmetHud.ProtectsRight &&
                !TouchScreenBridge.OwnsInput && !ArthurLcdBridge.Owns(Player.HandL) && !FloatingWindows.OwnsInput && Player.HandL.pose.isTracked;
            stickSecondary.Update(stickAction && controls.LeftTriggerPressure.Active && controls.LeftTriggerPressure.CanPress,
                controls.LeftTriggerPressure.RawPosition.X>.55f);
            bool primaryPressed=PrimaryPressed && !TriggerArm.AnyArmed;
            bool ship=controlledEntity is MyShipController;
            var action=Handedness.ActionHand;
            var grip=controls.ActionGripClick;
            bool gripSecondary=FlightAxes.SecondaryGrip(InputRouter.Flying,ship,CockpitControls.RotationOwned || virtualStickHeld,CockpitControls.NearGrip(action),controls.ThrustRotate.RawPosition);
            bool uiOwnsAction=SpatialUi.Owns(action) || CockpitTouch.Owns(action) || HandInteraction.Consumes(action) || FloatingWindows.OwnsInput || TouchScreenBridge.OwnsInput || ArthurLcdBridge.Owns(action);
            bool chord=(ship || turret) && ShipChord && !uiOwnsAction;
            if(chord) primaryPressed=false;
            // On WeaponCore grids grip + trigger aims a lock with a pointer and its release locks.
            bool lockChord=ship && chord && TargetLock.ShooterGrid()!=null;
            bool secondaryAllowed=!HelmetHud.ProtectsFire && !InputRouter.RadialOpen && (!turret || ShipTargeting.CanLock(controlledEntity)) && !FloatingWindows.OwnsInput && !BlockInspection.ConsumesSecondary &&
                !PlacementControls.OwnsTools && !CockpitControls.Adjusting && !TouchScreenBridge.OwnsInput && !ArthurLcdBridge.Owns(action);
            // The action grip is also the roll modifier, so in ships a tap toggles only with the right stick centred.
            ClearTerrain.Update(Common.Config.ClearTerrainToggle && secondaryAllowed && !turret,WeaponHandling.GripModifier,controls.GripPressed(Handedness.ActionHand,.5f),
                controls.Fire.IsPressed || uiOwnsAction || ship && !gripSecondary);
            bool secondaryPressed=secondaryAllowed && (stickSecondary.Held || chord && !lockChord || !(ship || turret) && grip.IsPressed && gripSecondary ||
                controls.Fire.IsPressed && ClearTerrain.Active);
            TargetLock.Aim(lockChord && secondaryAllowed);
            if(lockChordWas && !lockChord)
            {
                if(secondaryAllowed) TargetLock.OnLockPress(false);
                // The trigger may outlast the grip; the release must not become a shot.
                controls.Fire.BlockUntilRelease();
            }
            lockChordWas=lockChord;
            var walker=controlledEntity as MyCharacter;
            bool emptyHand=WeaponHandling.EmptyHand(walker);
            if(emptyHand)
                secondaryPressed=false;

            bool paintGun=PaintGun.Equipped;
            if(WeaponHandling.ToolEquipped || paintGun)
            {
                bool trigger=controls.Fire.IsPressed && !HelmetHud.ProtectsFire && !uiOwnsAction && !PlacementControls.OwnsTools && !TriggerArm.AnyArmed;
                // The Paint Gun reads the grip as deep paint, never ironsight.
                bool alternate=WeaponHandling.ToolModifier || ClearTerrain.Active;
                primaryPressed=trigger && (paintGun || !alternate);
                secondaryPressed=trigger && !paintGun && alternate;
            }
            // The shoot calls bypass the control blacklist, so a blocked fire control must not start the vanilla weapon.
            if(NativeActions.Blocked(Sandbox.Game.MyControlsSpace.PRIMARY_TOOL_ACTION)) primaryPressed=false;
            PaintGun.Firing=paintGun && primaryPressed;
            PaintGun.Deep=paintGun && WeaponHandling.GripModifier;
            bool secondaryShoot=secondaryPressed && !turret && !NativeActions.Blocked(Sandbox.Game.MyControlsSpace.SECONDARY_TOOL_ACTION);
            // Release the previous action before starting the other half of a tool chord.
            if(!primaryPressed && wasShooting) { EndPrimary(controlledEntity); DoubleTap(MyShootActionEnum.PrimaryAction,false,false); }
            if(!secondaryShoot && secondaryShooting) { controlledEntity?.EndShoot(MyShootActionEnum.SecondaryAction); secondaryShooting=false; }
            if(!secondaryPressed && wasSecondary && !turret) DoubleTap(MyShootActionEnum.SecondaryAction,false,false);
            bool onFoot=walker!=null;
            if(primaryPressed && !wasShooting) primaryPressed=BeginPrimary(controlledEntity,walker,emptyHand);
            // BeginShoot reads the double-click flag, so it is set first.
            if(secondaryPressed && !wasSecondary) DoubleTap(MyShootActionEnum.SecondaryAction,true,onFoot);
            if(secondaryShoot && !secondaryShooting) { controlledEntity?.BeginShoot(MyShootActionEnum.SecondaryAction); secondaryShooting=true; }
            // Lock-on follows the press even when the fire control is blocked.
            if(secondaryPressed && !wasSecondary) ShipTargeting.SecondaryPressed(controlledEntity,stickSecondary.Held || CockpitControls.Held(action));

            bool primaryUseHeld=primaryPressed && wasShooting && emptyHand && (walker.CurrentWeapon==null || placerUseOwner==walker);
            wasShooting = primaryPressed;
            wasSecondary = secondaryPressed;

            GameActions.HandleButtons(primaryUseHeld);
        }

        public override string ComponentTypeDebugString => "VR Movement Component";

    }
}
