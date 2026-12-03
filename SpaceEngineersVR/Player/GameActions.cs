using System;
using System.Linq;
using System.Collections.Generic;
using Sandbox;
using Sandbox.Game;
using Sandbox.Game.Entities;
using Sandbox.Game.Entities.Character;
using Sandbox.Game.Gui;
using Sandbox.Game.Screens.Helpers;
using Sandbox.Game.Screens.Helpers.RadialMenuActions;
using Sandbox.Game.World;
using Sandbox.Graphics.GUI;
using SpaceEngineersVR.Player.Components;
using SpaceEngineersVR.Plugin;
using VRage.Game.ModAPI;
using VRage.Utils;

namespace SpaceEngineersVR.Player
{
    internal sealed class ActionChoice
    {
        private readonly string label;
        private readonly Func<string> labelProvider;
        public readonly string HistoryKey;
        public string Label => labelProvider?.Invoke() ?? label;
        public readonly Action Run;
        public readonly bool OpensMenu;
        private readonly string icon;
        private readonly Func<bool> enabled;
        public readonly string SearchTerms;
        public readonly bool BuildCategory;
        public bool Enabled => enabled?.Invoke() ?? true;
        private readonly Func<string> iconProvider,subIcon;
        public string Icon => icon ?? iconProvider?.Invoke() ?? NativeSprites.Hud(IconName());
        public string SubIcon => subIcon?.Invoke();
        public ActionChoice(string label, Action run, bool opensMenu = false,string icon=null,Func<bool> enabled=null,string searchTerms=null,bool buildCategory=false) { HistoryKey=label; SearchTerms=searchTerms; BuildCategory=buildCategory; this.label=label; Run=run; OpensMenu=opensMenu; this.icon=icon; this.enabled=enabled; }
        public ActionChoice(Func<string> label,Action run,Func<bool> enabled=null,string historyKey=null,bool opensMenu=false,Func<string> icon=null,Func<string> subIcon=null)
        { HistoryKey=historyKey; labelProvider=label; Run=run; this.enabled=enabled; OpensMenu=opensMenu; iconProvider=icon; this.subIcon=subIcon; }
        private string IconName()
        {
            if (Label.StartsWith("Yaw") || Label.StartsWith("Pitch") || Label.StartsWith("Roll") || Label.StartsWith("Camera:")) return "BlockRotate";
            if (Label.StartsWith("Offset:")) return "SwitchSymmetryAxis";
            if (Label.StartsWith("Build shape:")) return "MultiBlockBuilding";
            if (Label.StartsWith("Remove terrain:") || Label.StartsWith("Remove concrete:")) return "CutGrid";
            if (Label.StartsWith("Snap to voxel:")) return "GridSize";
            if (Label.StartsWith("Project to surface:")) return "MoveFurther";
            if (Label.StartsWith("Left stick:")) return Label.EndsWith("size") ? "ScaleUp":"MoveFurther";
            switch (Label)
            {
                case "Chat": return "Chat";
                case "Blueprints": return "BlueprintsScreen";
                case "HUD": return "SignalMode";
                case "Inventory": case "Planner / deposit UI": return "OpenInventory";
                case "Terminal": return "ToggleConnectedGrid";
                case "G menu / toolbar": return "RadialMenu";
                case "Reload": return "ReloadGame";
                case "Lights": return "Light";
                case "Helmet": return "PlayerHelmetOn";
                case "Dampeners": return "Dampeners";
                case "Auto dampeners": return "DampenersAuto";
                case "Jetpack": return "Jetpack";
                case "Pause": case "Pause / save / exit": return "PauseIcon";
                case "VR options": return "AdminMenu";
                case "Controller help": return "HelpScreen";
                case "Add missing components": return "MultiBlockBuilding";
                case "Withdraw planner": return "Backpack";
                case "Landing gear / park": return "Handbrake";
                case "Power": return "GridPowerOn";
                case "Broadcast": return "ToggleBroadcasting";
                case "Detach boots": return "Magboot";
                case "Signal visibility": return "SignalMode";
                case "Closer": return "MoveCloser";
                case "Further": return "MoveFurther";
                case "Large / small": return "GridSize";
                case "Previous variant": return "ValueDecrease";
                case "Next variant": return "ValueIncrease";
                case "Color / skin palette": case "Paint tool": case "Pick color": case "Pick block": return "ColorPicker";
                case "Symmetry on / off": return "Symmetry";
                case "Symmetry planes": return "SymmetrySetup";
                case "Cycle plane": return "SwitchSymmetryAxis";
                case "Exit symmetry setup": return "CloseSymmetrySetup";
                case "Spectator": case "Free spectator": case "Fixed spectator": return "CameraSpectator";
                case "Move character here": return "MoveCloser";
                case "Return to character": return "PlayerHelmetOn";
                case "Follow character": return "CameraSpectator";
                case "Bring view to character": return "SwitchCamera";
                case "Next player": return "ValueIncrease";
                case "Previous player": return "ValueDecrease";
                case "Select follow target": case "Unlock target": case "Tracking mode": return "SignalMode";
                case "Save tracked view 1": case "Recall tracked view 1": return "CameraSpectator";
                case "Placement mode": return "PlacementMode";
                case "Align mount point": case "Align": return "Autorotate";
                case "Brush settings": return "SetupVoxelHand";
                case "Larger brush": case "Larger box": return "ScaleUp";
                case "Smaller brush": case "Smaller box": return "ScaleDown";
                case "Revert terrain": return "RotateCounterClockWise";
                case "Snap mode": return "PlacementMode";
                case "Snap lock": return "SwitchSymmetryAxis";
                case "Tool help": return "HelpScreen";
                case "Lock target": case "Cancel lock": case "Lock target ahead": case "Toggle focus lock": return "SignalMode";
                case "Release target": case "Clear paint": return "RotateCounterClockWise";
                case "Next target": return "ValueIncrease";
                case "Previous target": return "ValueDecrease";
                case "Paint target": return "ColorPicker";
                default: return "RadialMenu";
            }
        }
    }

    internal static class GameActions
    {
        private static ActionChoice pending;
        private static object pendingOwner;
        private static Controller pendingHand;
        private static bool pendingSearch;
        internal static Controller InvocationHand { get; set; }
        private static DateTime pendingUntil;
        internal static ActionChoice[] Search(string query) => ActionCatalog.Search(query);
        public static readonly ActionChoice UnequipAction=new ActionChoice("Unequip / cancel preview",Unequip);
        public static readonly ActionChoice RecenterAction=new ActionChoice("Recenter",()=>Player.Headset.RequestRecenter(),searchTerms:"Ctrl Alt R hotkey");
        public static readonly ActionChoice AllActions=new ActionChoice("All actions",()=>MyGuiSandbox.AddScreen(new GUI.ActionBrowser()),true);
        public static readonly ActionChoice RelativeDampeners=new ActionChoice("Auto dampeners",DampenerTargeting.Activate);
        public static readonly ActionChoice Dampeners=new ActionChoice("Dampeners",() => ShipActionTarget?.SwitchDamping());
        public static readonly ActionChoice ResetFeed=new ActionChoice(()=>RemoteView.Immersive ? "Reset view" : "Reset camera screen",
            ()=> { if(RemoteView.Immersive) RemoteView.ResetImmersiveView(); else RemoteView.Recenter(); },enabled:()=>RemoteView.Current!=null);
        public static readonly ActionChoice ResetScreens=new ActionChoice("Reset screens",WindowSpots.ResetAll,searchTerms:"recenter menu window position default");
        public static readonly ActionChoice ExitFeed=new ActionChoice(()=>RemoteView.RemoteGrid ? "Exit remote control":RemoteView.Turret ? "Exit turret":"Exit camera control",
            RemoteView.Exit,historyKey:"Exit feed");
        // Native camera cycling only answers while a camera block is the active camera (MyGridCameraSystem.Update).
        private static bool CameraFeed => MySession.Static?.CameraController is MyCameraBlock;
        public static readonly ActionChoice PreviousCamera=Native("Previous camera",MyControlsSpace.SWITCH_LEFT,()=>CameraFeed);
        public static readonly ActionChoice NextCamera=Native("Next camera",MyControlsSpace.SWITCH_RIGHT,()=>CameraFeed);
        public static readonly ActionChoice Inspect=new ActionChoice(()=>Common.Config?.InspectWithoutGrip==true ? "Block info: automatic" : "Block info: hold grip",()=>Common.Config.InspectWithoutGrip=!Common.Config.InspectWithoutGrip,historyKey:"Block info");
        public static readonly ActionChoice PlayPosture=new ActionChoice(()=>Common.Config?.SeatedPlay==true ? "Switch to standing play":"Switch to seated play",()=>BodyFit.SetSeated(!Common.Config.SeatedPlay),historyKey:"Play posture");
        public static readonly ActionChoice Tablet=new ActionChoice("Tablet",SpatialUi.Expand);
        public static readonly ActionChoice DesktopFloating=new ActionChoice("Desktop floating",DesktopWindow.Open,searchTerms:"monitor screen mirror video window");
        public static readonly ActionChoice DesktopWrist=new ActionChoice("Desktop wrist",WristPanel.OpenDesktop,searchTerms:"monitor screen mirror video tablet");
        public static readonly ActionChoice Options=new ActionChoice("VR options",()=>Common.Plugin.OpenConfigDialog(),true);
        public static void Schedule(ActionChoice action,Controller hand=null,bool fromSearch=false)
        {
            foreach(var screen in MyScreenManager.Screens.ToArray())
                if(screen.GetType().Namespace=="SpaceEngineersVR.GUI") screen.CloseScreenNow();
            pending=action; pendingHand=hand; pendingSearch=fromSearch; pendingOwner=MySession.Static?.ControlledEntity; pendingUntil=DateTime.UtcNow.AddSeconds(2);
        }
        public static void RunScheduled()
        {
            if(pending==null) return;
            if(DateTime.UtcNow>pendingUntil || !ReferenceEquals(pendingOwner,MySession.Static?.ControlledEntity))
            { pending=null; pendingOwner=null; pendingHand=null; pendingSearch=false; return; }
            if(!InputRouter.Gameplay || Main.MenuOpen) return;
            var action=pending; var hand=pendingHand; var fromSearch=pendingSearch;
            pending=null; pendingOwner=null; pendingHand=null; pendingSearch=false;
            Execute(action,hand,fromSearch);
        }
        public static readonly ActionChoice CockpitBuild=new ActionChoice(()=>CockpitBuilding.Label,CockpitBuilding.Toggle,enabled:()=>!RemoteView.Active,historyKey:"Cockpit building");
        internal static readonly ActionChoice SnapHeldGrid=new ActionChoice(()=>HandGrab.SnapLabel,HandGrab.ToggleSnap,historyKey:"Snap held grid to center");
        public static ActionChoice[] WheelActions(bool building,bool seated,bool thirdPerson,bool jetpack=false)
        {
            if(SpectatorView.Active) return PlacementControls.ClipboardActive ? ClipboardActions(PlacementControls.GridClipboardActive):SpectatorView.Actions();
            if(RemoteView.Active) return FeedQuickActions(RemoteView.ShipController!=null,thirdPerson);
            if(building && seated) return CockpitBuildActions();
            if(building && PlacementControls.ClipboardActive) return ClipboardActions(PlacementControls.GridClipboardActive);
            if(building) return VoxelTools.Current?.Actions() ?? BuildingWheelActions();
            if(seated) return CockpitWheelActions(thirdPerson);
            if(jetpack) return new[] { PauseAction,BlueprintsAction,TerminalAction,RelativeDampeners,Dampeners,JetpackAction,LightsAction,HelmetAction,HandGrab.Active ? SnapHeldGrid:BroadcastAction };
            return new[] { PauseAction,BlueprintsAction,TerminalAction,JetpackAction,LightsAction,HelmetAction,BroadcastAction,Quick[11],HandGrab.Active ? SnapHeldGrid:Quick[12] };
        }
        private static ActionChoice[] CockpitWheelActions(bool thirdPerson) => thirdPerson
            ? new[] { PauseAction,TerminalAction,Quick[22],LightsAction,Dampeners,PowerAction,ParkAction,BroadcastAction,CockpitBuild }
            : new[] { PauseAction,TerminalAction,LightsAction,Dampeners,PowerAction,ParkAction,HelmetAction,BroadcastAction,CockpitBuild };
        internal static ActionChoice[] FeedQuickActions(bool ship,bool thirdPerson) =>
            ship ? CockpitWheelActions(thirdPerson) : new[] { PauseAction,TerminalAction };
        // Its own Actions wheel page while a WeaponCore hand weapon is out.
        internal static ActionChoice[] WeaponCoreWheelActions()
        {
            var actions=new List<ActionChoice>();
            if(HandLock.Shooter()!=null) { actions.Add(HandLock.Action); actions.Add(TargetLock.ReleaseTargetAction); }
            if(Patches.WeaponCoreReload.Ready) actions.Add(CycleAmmoAction);
            return actions.ToArray();
        }
        internal static ActionChoice[] BuildingWheelActions(bool? symmetrySetup=null)
        {
            bool setup=symmetrySetup ?? (MySession.Static!=null && MyCubeBuilder.Static?.IsSymmetrySetupMode()==true);
            if(setup) return SymmetrySetupControls.Actions();
            return new[] {Building[17],PlacementAction,Building[8],PaletteAction,SymmetryAction,SymmetrySetupAction,BuildShapeAction,Building[9],Building[10]};
        }
        internal static ActionChoice[] CockpitBuildActions() => new[] { PauseAction,TerminalAction,CockpitBuild,ConfigureToolbarAction,PaletteAction,Building[17],Building[8],PlacementAction,BuildShapeAction };
        public static readonly ActionChoice FeedSignals=new ActionChoice(()=>RemoteView.SignalsLabel,RemoteView.CycleSignals,enabled:()=>RemoteView.Current!=null,historyKey:"Screen signals");
        public static readonly ActionChoice FeedView=new ActionChoice(()=>RemoteView.Immersive ? "Return to feed" : "Next view",RemoteView.CycleView,
            enabled:()=>RemoteView.Current!=null && RemoteView.CameraSource,historyKey:"Camera view");
        // One step of the screen frame's zoom buttons.
        public static readonly ActionChoice ZoomIn=new ActionChoice("Zoom in",()=>RemoteView.Zoom(-.12f),enabled:()=>RemoteView.Current!=null);
        public static readonly ActionChoice ZoomOut=new ActionChoice("Zoom out",()=>RemoteView.Zoom(.12f),enabled:()=>RemoteView.Current!=null);
        public static readonly ActionChoice TurretAimAction=new ActionChoice(()=>TurretHeadAim.Label,()=> { RemoteView.CycleAim(); RemoteView.ReleaseInput(); },enabled:()=>TurretHeadAim.Available && !RemoteView.Immersive,historyKey:"Turret aim");
        internal static string RemoteWheelTitle => CameraFeed ? "Camera" : RemoteView.Turret ? "Turret" : "Remote control";
        internal static ActionChoice[] RemoteWheelActions() => RemoteWheelActions(TurretHeadAim.Available && !RemoteView.Immersive,RemoteView.Current!=null,CameraFeed);
        internal static ActionChoice[] RemoteWheelActions(bool aim,bool screen,bool camera)
        {
            var actions=new List<ActionChoice> { ExitFeed };
            if(screen) actions.Add(FeedView);
            if(aim && !camera) actions.Add(TurretAimAction);
            if(screen && !RemoteView.Immersive) actions.Add(FeedSignals);
            if(screen) actions.AddRange(new[] { ZoomIn,ZoomOut });
            if(camera) actions.AddRange(new[] { PreviousCamera,NextCamera });
            if(screen) actions.Add(ResetFeed);
            return actions.ToArray();
        }
        internal static ActionChoice[] ClipboardActions(bool grid=true) => grid ?
            new[] { PauseAction,TerminalAction,AlignGravity,Building[21],Building[20],Building[6],Building[7],BlueprintsAction } :
            new[] { PauseAction,TerminalAction,Building[20],Building[6],Building[7],BlueprintsAction };
        public static readonly ActionChoice DoNotDisturb=new ActionChoice("Do not disturb",()=>Common.Config.DoNotDisturb=!Common.Config.DoNotDisturb,searchTerms:"notifications quiet dnd");
        public static readonly ActionChoice BuffsAction=new ActionChoice("Buffs",()=>MyGuiSandbox.AddScreen(MyGuiScreenGamePlay.ActiveGameplayScreen=MyGuiSandbox.CreateScreen(typeof(Sandbox.Game.Screens.MyGuiScreenBuffs))),true,
            NativeSprites.Hud("ActiveBuff"),()=>MySession.Static!=null && SpaceEngineers.Game.EntityComponents.GameLogic.Buffs.MySurvivalBuffsProgression.BuffsEnabled,"survival buffs");
        public static readonly ActionChoice HudOptions=new ActionChoice("HUD",()=>MyGuiSandbox.AddScreen(new GUI.MyPluginConfigDialog(3)),true);
        private static ActionChoice Native(string label, MyStringId control,Func<bool> enabled=null) => new ActionChoice(label, () => NativeActions.Pulse(control),enabled:enabled);
        internal static readonly ActionChoice CycleAmmoAction=new ActionChoice("Cycle ammo",Patches.WeaponCoreReload.Cycle,icon:@"Textures\GUI\Icons\buttons\Ammo.dds",
            enabled:()=>Patches.WeaponCoreReload.Ready,searchTerms:"weaponcore wc ammo cycle switch magazine type");
        // WeaponCore hand weapons ignore the Reload control and react only to its raw key.
        private static void Reload()
        {
            if(Patches.WeaponCoreReload.Ready) Patches.WeaponCoreReload.Tap();
            else NativeActions.Pulse(MyControlsSpace.RELOAD);
        }
        public static readonly ActionChoice InventoryAction = new ActionChoice("Inventory", ShowInventoryOrTerminal, true);
        // Blocks such as the custom turret controller leave ShowInventory empty; their terminal still reaches every inventory.
        // The character path always answers, and asking it twice would repeat a refusal on a block the player cannot open.
        private static void ShowInventoryOrTerminal()
        {
            var controlled=MySession.Static?.ControlledEntity;
            if(controlled==null) return;
            controlled.ShowInventory();
            if(!ReferenceEquals(controlled,MySession.Static.LocalCharacter) && !MyGuiScreenTerminal.IsOpen && MyGuiScreenGamePlay.ActiveGameplayScreen==null)
                controlled.ShowTerminal();
        }
        public static readonly ActionChoice TerminalAction = new ActionChoice("Terminal", () => MySession.Static.ControlledEntity?.ShowTerminal(), true);
        public static readonly ActionChoice ConfigureToolbarAction = new ActionChoice("G menu / toolbar", ToolbarConfig, true);
        private static Sandbox.Game.Entities.IMyControllableEntity ShipActionTarget =>
            RemoteView.ShipController ?? MySession.Static?.ControlledEntity;
        public static readonly ActionChoice LightsAction = new ActionChoice("Lights", () => ShipActionTarget?.SwitchLights());
        public static readonly ActionChoice HelmetAction = new ActionChoice("Helmet", () => ((IMyControllableEntity)MySession.Static?.LocalCharacter)?.SwitchHelmet());
        public static readonly ActionChoice AlignGravity = new ActionChoice("Align to gravity",PlacementControls.AlignGravity);
        public static readonly ActionChoice JetpackAction = new ActionChoice("Jetpack", () => { if (MySession.Static.ControlledEntity == MySession.Static.LocalCharacter) ((IMyCharacter)MySession.Static.LocalCharacter).SwitchThrusts(); });
        public static readonly ActionChoice PauseAction = new ActionChoice("Pause", PauseMenu, true);
        public static readonly ActionChoice ParkAction = new ActionChoice("Landing gear / park", () => {
            var controlled=ShipActionTarget;
            if(controlled?.CanSwitchLandingGears==true) controlled.SwitchLandingGears();
        });
        public static readonly ActionChoice PowerAction = new ActionChoice("Power", () => ShipActionTarget?.SwitchReactors());
        public static readonly ActionChoice BroadcastAction = new ActionChoice("Broadcast", () => ShipActionTarget?.SwitchBroadcasting());
        public static readonly ActionChoice DetachBootsAction = new ActionChoice("Detach boots", () => {
            var character=MySession.Static?.LocalCharacter;
            if(character!=null && MySession.Static.ControlledEntity==character && character.IsMagneticBootsActive)
                ((VRage.Game.ModAPI.Interfaces.IMyControllableEntity)character).Jump(VRageMath.Vector3.Zero);
        });
        public static readonly ActionChoice PaletteAction = new ActionChoice("Color / skin palette", () => new MyActionColorPicker().ExecuteAction(), true);
        public static readonly ActionChoice PaintAction = new ActionChoice("Paint tool", () => new MyActionColorTool().ExecuteAction());
        private static bool SymmetryAllowed => MySession.Static!=null && (MySession.Static.CreativeMode || MySession.Static.CreativeToolsEnabled(Sandbox.Game.Multiplayer.Sync.MyId));
        private static bool SymmetrySetup => MySession.Static!=null && MyCubeBuilder.Static?.IsSymmetrySetupMode()==true;
        public static readonly ActionChoice SymmetryAction = new ActionChoice("Symmetry on / off", () => new MyActionToggleSymmetry().ExecuteAction(),enabled:()=>SymmetryAllowed);
        public static readonly ActionChoice CycleSymmetryAction=new ActionChoice("Cycle plane",()=>NativeActions.Pulse(MyControlsSpace.SYMMETRY_SWITCH),enabled:()=>SymmetryAllowed && SymmetrySetup);
        public static readonly ActionChoice ExitSymmetryAction=new ActionChoice("Exit symmetry setup",()=>NativeActions.Pulse(MyControlsSpace.SYMMETRY_SETUP_CANCEL),enabled:()=>SymmetrySetup);
        public static readonly ActionChoice SymmetrySetupAction = new ActionChoice("Symmetry planes", () => new MyActionSymmetrySetup().ExecuteAction(),enabled:()=>SymmetryAllowed);
        public static readonly ActionChoice PlacementAction = new ActionChoice("Placement mode", () => new MyActionPlacementMode().ExecuteAction());
        public static readonly ActionChoice BuildShapeAction = new ActionChoice(()=>PlacementControls.ShapeLabel,PlacementControls.CycleShape,
            ()=>PlacementControls.Creative && MyCubeBuilder.Static?.IsActivated==true && MyCubeBuilder.Static.IsBuildToolActive(),historyKey:"Build shape");
        public static readonly ActionChoice BlueprintsAction = new ActionChoice("Blueprints", () => new MyActionBlueprintScreen().ExecuteAction(), true);
        internal static readonly ActionChoice PickBlockAction=new ActionChoice(GridSelection.PickBlock,()=>GridSelection.Arm(GridSelection.PickBlock),enabled:()=>BlockPicker.Available,searchTerms:"block picker equip select copy");

        public static readonly ActionChoice[] Quick = {
            InventoryAction,
            TerminalAction,
            ConfigureToolbarAction,
            new ActionChoice("Reload",Reload),
            LightsAction,
            HelmetAction,
            Dampeners,
            JetpackAction,
            PauseAction,
            new ActionChoice("VR options", () => Common.Plugin.OpenConfigDialog(), true),
            new ActionChoice("Controller help", () => MyGuiSandbox.AddScreen(new GUI.BindingHelp()), true),
            new ActionChoice("Add missing components", AddToPlanner,searchTerms:"add build planner unfinished block"),
            BuildPlannerActions.Shortcuts[0],
            new ActionChoice("Planner / deposit UI", ShowInventoryOrTerminal, true),
            ParkAction,
            ParkAction,
            PowerAction,
            new ActionChoice("Clear terrain mode",ClearTerrain.Toggle,icon:NativeSprites.Hud("DrillIcon"),enabled:()=>ClearTerrain.Available,searchTerms:"drill dig tunnel alternate secondary toggle"),
            new ActionChoice("Signal visibility", CycleSignals),
            BlueprintsAction,
            new ActionChoice("Switch view",RemoteView.CycleView),
            new ActionChoice("Reset view",ThirdPersonView.ResetView),
            new ActionChoice(()=>ThirdPersonView.ModeLabel,ThirdPersonView.CycleMode,historyKey:"Camera mode"),
            BroadcastAction,
            DetachBootsAction,
            RelativeDampeners,
            Tablet,
            Inspect,ResetFeed,ExitFeed,PlayPosture,
            new ActionChoice("Turrets and cameras",()=>MyGuiSandbox.AddScreen(new GUI.SettingsPage("Turrets and cameras")),true),
            new ActionChoice("Body and seated play",()=>MyGuiSandbox.AddScreen(new GUI.BodyOptions()),true),
            new ActionChoice("Performance",()=>MyGuiSandbox.AddScreen(new GUI.PerformanceOptions()),true),
            new ActionChoice("Chat",WristChat.Open),
            new ActionChoice("Hotkey keyboard",MenuKeyboard.OpenHotkeys),
            SnapHeldGrid,
            PickBlockAction
        };
        public static readonly ActionChoice[] Developer = {
            new ActionChoice("Developer options", () => MyGuiSandbox.AddScreen(new GUI.DeveloperOptions()), true),
            new ActionChoice("Capture arm pose", Diagnostics.ArmPoseCapture.Request),
            new ActionChoice(()=>PerformanceHud.Enabled ? "Hide performance" : "Show performance", PerformanceHud.Toggle,historyKey:"Performance HUD")
        };
        public static readonly ActionChoice[] Building = {
            Native("Yaw +", MyControlsSpace.CUBE_ROTATE_VERTICAL_POSITIVE),
            Native("Yaw -", MyControlsSpace.CUBE_ROTATE_VERTICAL_NEGATIVE),
            Native("Pitch +", MyControlsSpace.CUBE_ROTATE_HORISONTAL_POSITIVE),
            Native("Pitch -", MyControlsSpace.CUBE_ROTATE_HORISONTAL_NEGATIVE),
            Native("Roll +", MyControlsSpace.CUBE_ROTATE_ROLL_POSITIVE),
            Native("Roll -", MyControlsSpace.CUBE_ROTATE_ROLL_NEGATIVE),
            Native("Closer", MyControlsSpace.MOVE_CLOSER),
            Native("Further", MyControlsSpace.MOVE_FURTHER),
            Native("Large / small", MyControlsSpace.CUBE_BUILDER_CUBESIZE_MODE),
            Native("Previous variant", MyControlsSpace.PREV_BLOCK_STAGE),
            Native("Next variant", MyControlsSpace.NEXT_BLOCK_STAGE),
            PaletteAction,
            PaintAction,
            Native("Pick color", MyControlsSpace.QUICK_PICK_COLOR),
            SymmetryAction,
            SymmetrySetupAction,
            PlacementAction,
            Native("Align mount point", MyControlsSpace.CUBE_DEFAULT_MOUNTPOINT),
            BlueprintsAction,
            new ActionChoice("Preview clipboard", PlacementControls.PreviewClipboard),
            new ActionChoice("Cancel preview", PlacementControls.Cancel),
            new ActionChoice("Preview free rotation", PlacementControls.FreeRotation),
            AlignGravity,
            BuildShapeAction
        };

        public static void Execute(ActionChoice choice,Controller hand=null,bool fromSearch=false)
        {
            if(!choice.Enabled) return;
            if(MenuKeyboard.Standalone) MenuKeyboard.Close();
            var previousHand=InvocationHand; InvocationHand=hand ?? previousHand;
            try { choice.Run(); } finally { InvocationHand=previousHand; }
            if(fromSearch) ActionCatalog.Record(choice);
            if (choice.OpensMenu || VRGUIManager.IsAnyDialogOpen()) Main.MenuOpen = true;
            InputRouter.Update();
        }
        public static void Unequip()
        {
            if (PlacementControls.ClipboardActive) { PlacementControls.Cancel(); return; }
            // Native unequip only clears a held weapon; the voxel hand turns off when the toolbar selection clears.
            if (VoxelTools.Hand.Active) { MyToolbarComponent.CurrentToolbar?.Unselect(); return; }
            new MyActionUnequip().ExecuteAction();
        }
        private static readonly Control.JumpHold jumpHold=new Control.JumpHold();
        private static readonly Control.JumpHold dampenerHold=new Control.JumpHold(),inventoryHold=new Control.JumpHold();
        private static readonly Control.DoubleTap dampenerTap=new Control.DoubleTap();
        internal static void ResetJumpHold() { jumpHold.Reset(); dampenerTap.Reset(); dampenerHold.Reset(); inventoryHold.Reset(); }
        // Separate from the desktop signal mode (H).
        private static void CycleSignals() => Common.Config.WaypointMode=(Common.Config.WaypointMode+1)%3;
        public static void Reset() { ClearTerrain.Reset(); ResetJumpHold(); GridSelection.Clear(); DampenerTargeting.Cancel(); }
        public static void ToolbarConfig() => ToolbarConfig(-1);
        public static void AssignToolbarSlot(int slot)
        {
            ToolbarConfig(slot);
            // AddScreen can queue the screen until the next native UI update.
            // Claim menu ownership immediately, as other menu actions do.
            Main.MenuOpen=true;
            InputRouter.Update();
        }
        private static void ToolbarConfig(int slot)
        {
            if (MyGuiScreenToolbarConfigBase.Static != null) return;
            var toolbar=MyToolbarComponent.CurrentToolbar;
            var screen=(MyGuiScreenToolbarConfigBase)MyGuiSandbox.CreateScreen(MyPerGameSettings.GUI.ToolbarConfigScreen,0,toolbar?.Owner as MyCubeBlock,null);
            if(toolbar!=null)
                new GUI.CockpitAssignment(screen,toolbar,null,toolbar.SlotCount*toolbar.PageCount,
                    slot>=0 ? toolbar.SlotToIndex(slot) : -1,switches:false).Update();
            MyGuiSandbox.AddScreen(MyGuiScreenGamePlay.ActiveGameplayScreen=screen);
        }
        public static void PauseMenu()
        {
            MyGuiSandbox.AddScreen(MyGuiSandbox.CreateScreen(MyPerGameSettings.GUI.MainMenu, !MySandboxGame.IsPaused));
        }
        public static void AddToPlanner()
        {
            var action=BuildPlannerActions.CaptureMissing(MySession.Static?.LocalCharacter);
            if(action==null) EssentialHud.Notify("Point at an unfinished block");
            else Execute(action);
        }

        // Game exceptions from native use, such as leaving a seat, must not stop VR input.
        private static void UseControlled()
        {
            try { MySession.Static.ControlledEntity?.Use(); }
            catch (Exception ex) { Logger.Warning(ex,"Native use failed; VR input continues"); }
        }

        private static bool RefreshForInteract(MyCharacter character,Control.Button button)
        {
            if(HandInteraction.TryRefreshTarget(true) || !HandInteraction.RequiresUseRay(character)) return true;
            button.BlockUntilRelease();
            return false;
        }

        internal static void HandleImmersiveExit()
        {
            var c=Controls.Static;
            if(!RemoteView.Active || !c.Interact.HasPressed || c.Unequip.RawPressed || c.ToolbarWheel.RawPressed || ArthurLcdBridge.Owns(Player.HandR)) return;
            RemoteView.Exit();
            InputRouter.Update();
        }

        public static void HandleButtons(bool primaryUseHeld)
        {
            var c = Controls.Static;
            var jump=InputRouter.Flying ? c.FlightJump:c.JumpOrClimbUp;
            bool character=InputRouter.Gameplay && InputRouter.Mode!=InputMode.Piloting &&
                MySession.Static?.ControlledEntity==MySession.Static?.LocalCharacter;
            // MyLargeTurretBase.EnabledDamping is always false, so auto dampeners from a turret would toggle the seat's dampeners.
            bool turret=RemoteView.Turret;
            bool flight=InputRouter.Flying && InputRouter.Gameplay && (!turret || RemoteView.Previous is MyShipController);
            bool alternate=character && InputRouter.Flying &&
                !ArthurLcdBridge.Owns(Handedness.ActionHand) && (c.ThrustRoll.RawPressed || c.GripPressed(Handedness.ActionHand,.55f));
            var now=DateTime.UtcNow;
            if(jumpHold.Update(character || flight,jump.HasPressed,jump.IsPressed,now,character,alternate)) { dampenerTap.Reset(); Execute(JetpackAction); }
            else if(flight && jumpHold.Tapped && jumpHold.Alternate) { dampenerTap.Reset(); Execute(RelativeDampeners); }
            else
            {
                int taps=dampenerTap.Update(flight,jump.HasPressed,jump.IsPressed,flight && jumpHold.Tapped,now);
                if(taps==1) Execute(Dampeners);
                else if(taps==2 && !turret) Execute(RelativeDampeners);
            }
            if(dampenerHold.Update(InputRouter.Gameplay,c.Dampener.HasPressed,c.Dampener.IsPressed,now)) { if(!turret) Execute(RelativeDampeners); }
            else if(dampenerHold.Tapped) Execute(Dampeners);
            HandInteraction.UpdateSupportUse();
            bool interact=c.Interact.HasPressed && !c.Unequip.RawPressed && !c.ToolbarWheel.RawPressed && !ArthurLcdBridge.Owns(Player.HandR);
            var self=MySession.Static?.LocalCharacter;
            if(interact && !PlacementControls.Painting && !RemoteView.Active)
                interact=RefreshForInteract(character ? self:null,c.Interact);
            else if(c.Terminal.HasPressed || c.Inventory.HasPressed) HandInteraction.RefreshTarget();
            if (c.Reload.HasPressed) NativeActions.Pulse(MyControlsSpace.RELOAD);
            if (interact && RemoteView.Active) { RemoteView.Exit(); InputRouter.Update(); return; }
            if (interact && !PlacementControls.Painting)
            {
                ModApi.Use(HandInteraction.UseHand);
                if (!HandInteraction.TryInteract()) { UseControlled(); HandInteraction.Feedback(); }
                InputRouter.Update();
                if (!InputRouter.Gameplay) return;
            }
            // Native held use repeats only on ContinuousUsage targets: life support refill and floating object pickup.
            // An empty-handed primary press is a native Use, which the game continues only while its own mouse binding is held.
            bool holdingUse=c.Interact.IsPressed && !c.Interact.HasPressed && !ArthurLcdBridge.Owns(Player.HandR) && !PlacementControls.Painting;
            if (character && self!=null && (holdingUse || HandInteraction.SupportUseHeld || primaryUseHeld) &&
                (!HandInteraction.RequiresUseRay(self) ||
                 self.GetDetectorComponent()?.UseObject?.ContinuousUsage==true && HandInteraction.TryRefreshTarget()))
                self.UseContinues();
            if (c.Helmet.HasPressed) Execute(HelmetAction);
            if (c.Jetpack.HasPressed && !ToolbarWheel.QuickPending)
            {
                if(InputRouter.Mode==InputMode.Building && PlacementControls.Adjusting) { if(PlacementControls.BlockTool) Building[8].Run(); }
                else Execute(JetpackAction);
            }
            if (c.Lights.HasPressed) Execute(LightsAction);
            if (c.Park.HasPressed) Execute(ParkAction);
            if (c.Power.HasPressed) Execute(PowerAction);
            if (c.Broadcasting.HasPressed) BroadcastAction.Run();
            if (c.Terminal.HasPressed) { Execute(TerminalAction); return; }
            if (inventoryHold.Update(InputRouter.Gameplay,c.Inventory.HasPressed,c.Inventory.IsPressed,now)) { Execute(TerminalAction); return; }
            if (inventoryHold.Tapped) { Execute(InventoryAction); return; }
            if (c.ToolbarConfig.HasPressed || c.BlockSelector.HasPressed) { Execute(ConfigureToolbarAction); return; }
            if (c.Pause.HasPressed) { Execute(PauseAction); return; }
            if (c.CubeSize.HasPressed) NativeActions.Pulse(MyControlsSpace.CUBE_BUILDER_CUBESIZE_MODE);
            if (c.BuildPlanner.HasPressed) AddToPlanner();
            if (c.ColorSelector.HasPressed) Execute(PaintAction);
            if (c.ColorPicker.HasPressed) Execute(PaletteAction);
            if (c.ToggleSymmetry.HasPressed) Execute(SymmetryAction);
            if (c.SymmetrySetup.HasPressed) Execute(SymmetrySetupAction);
            if (c.PlacementMode.HasPressed) Execute(PlacementAction);
            if (c.ToggleSignals.HasPressed) CycleSignals();
            if (c.ToggleView.HasPressed && !SpectatorView.Active) RemoteView.CycleView();
            if(c.SpectatorMode.HasPressed && !SpectatorView.Active) SpectatorView.Enter();
            if (c.CutGrid.HasPressed) new MyActionCutGrid().ExecuteAction();
            if (c.CopyGrid.HasPressed) new MyActionCopyGrid().ExecuteAction();
            if (c.PasteGrid.HasPressed) new MyActionPasteGrid().ExecuteAction();
            if (c.Chat.HasPressed) WristChat.Open();
            if (c.Contract.HasPressed) new MyActionTradeLedgerScreen().ExecuteAction();
            if (c.Respawn.HasPressed) MySession.Static.ControlledEntity?.Die();
        }
    }
}
