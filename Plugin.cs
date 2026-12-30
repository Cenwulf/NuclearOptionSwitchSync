using System;
using System.Collections.Generic;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using Rewired;
using Rewired.Data;
using Rewired.UI.ControlMapper;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace NOSS
{
    public enum SwitchMode
    {
        Toggle,     // Standard momentary pushbutton behavior
        Hold,       // 2-way switch: Button Held = ON (Gear Down), Released = OFF (Gear Up)
        HoldInvert, // 2-way switch inverted: Button Held = OFF (Gear Up), Released = ON (Gear Down)
        Chord       // Dual-switch safety: Requires 2+ bound controller buttons held simultaneously
    }

    [BepInPlugin("com.noss.nuclearoption", "NOSS", "1.1.0")]
    public class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static Plugin Instance;

        public const int ACTION_FLIGHT_ASSIST = 9001;
        public const int ACTION_AUTO_HOVER = 9002;
        public const string NAME_FLIGHT_ASSIST = "Flight Assist (NOSS)";
        public const string NAME_AUTO_HOVER = "Auto-Hover (NOSS)";

        internal static readonly Dictionary<string, ConfigEntry<SwitchMode>> ActionModes = new Dictionary<string, ConfigEntry<SwitchMode>>();

        // Actions that natively behave as continuous Hold inputs (default to Hold instead of Toggle)
        internal static readonly HashSet<string> NativeHoldActions = new HashSet<string>
        {
            "Brake",
            "Axis Modifier"
        };

        // Latched states for native Hold actions when switched to Toggle or Chord mode
        internal static readonly Dictionary<string, bool> LatchedHoldStates = new Dictionary<string, bool>
        {
            { "Brake", false },
            { "Axis Modifier", false }
        };

        internal static readonly string[] SupportedActions = new string[]
        {
            "Gear",
            "Radar",
            "Night Vis",
            "Toggle Engine",
            "Nav Lights",
            "Link Guns",
            "Turret Control",
            "Brake",
            "Axis Modifier",
            "Eject",
            NAME_FLIGHT_ASSIST,
            NAME_AUTO_HOVER
        };


        // Delayed transition state polling for Landing Gear
        internal static bool? DesiredGearDown = null;
        internal static float GearRetryTimer = 0f;
        internal static float RadarRetryTimer = 0f;
        internal static float IgnitionRetryTimer = 0f;

        // Prevent Chord actions from firing repeatedly every frame while switches stay held
        private static readonly HashSet<string> _chordTriggeredLock = new HashSet<string>();

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            foreach (string actionName in SupportedActions)
            {
                string safeKey = actionName.Replace(" ", "_").Replace("(", "").Replace(")", "");
                SwitchMode defaultMode = NativeHoldActions.Contains(actionName) ? SwitchMode.Hold : SwitchMode.Toggle;
                ActionModes[actionName] = Config.Bind(
                    "SwitchModes",
                    safeKey,
                    defaultMode,
                    $"Input behavior for '{actionName}': Toggle, Hold, HoldInvert, or Chord."
                );
            }

            var harmony = new Harmony("com.noss.nuclearoption");
            harmony.PatchAll();
            Log.LogInfo("NOSS 1.1.0 loaded!");
        }

        internal static bool IsCustomMode(string actionName, out SwitchMode mode)
        {
            mode = SwitchMode.Toggle;
            if (ActionModes.TryGetValue(actionName, out var entry) && entry.Value != SwitchMode.Toggle)
            {
                mode = entry.Value;
                return true;
            }
            return false;
        }

        internal static SwitchMode CycleMode(string actionName)
        {
            if (!ActionModes.TryGetValue(actionName, out var entry))
                return SwitchMode.Toggle;

            entry.Value = entry.Value switch
            {
                SwitchMode.Toggle => SwitchMode.Hold,
                SwitchMode.Hold => SwitchMode.HoldInvert,
                SwitchMode.HoldInvert => SwitchMode.Chord,
                _ => SwitchMode.Toggle
            };

            if (LatchedHoldStates.ContainsKey(actionName))
            {
                LatchedHoldStates[actionName] = false;
            }

            Instance.Config.Save();
            return entry.Value;
        }

        internal static string GetModeLabel(SwitchMode mode)
        {
            return mode switch
            {
                SwitchMode.Toggle => "Toggle",
                SwitchMode.Hold => "Hold",
                SwitchMode.HoldInvert => "Hold (Inv)",
                SwitchMode.Chord => "Chord",
                _ => "Toggle"
            };
        }

        // Evaluates Toggle, Hold, HoldInvert, or Chord state for a boolean system
        internal static bool EvaluateSwitchState(Player player, string actionName, int actionId, SwitchMode mode, out bool desiredState)
        {
            desiredState = false;

            if (mode == SwitchMode.Chord)
            {
                bool chordActive = IsChordSatisfied(player, actionName, actionId);
                if (chordActive && !_chordTriggeredLock.Contains(actionName))
                {
                    _chordTriggeredLock.Add(actionName);
                    desiredState = true;
                    return true;
                }
                if (!chordActive)
                {
                    _chordTriggeredLock.Remove(actionName);
                }
                return false;
            }

            bool pressed = actionId >= 0 ? player.GetButton(actionId) : player.GetButton(actionName);
            desiredState = (mode == SwitchMode.HoldInvert) ? !pressed : pressed;
            return true;
        }

        // Checks if 2 or more bound controller buttons for an action are held simultaneously
        internal static bool IsChordSatisfied(Player player, string actionName, int explicitActionId = -1)
        {
            if (player == null) return false;

            int targetActionId = explicitActionId;
            if (targetActionId < 0)
            {
                var action = ReInput.mapping.GetAction(actionName);
                if (action == null) return false;
                targetActionId = action.id;
            }

            int heldCount = 0;
            foreach (Joystick joy in player.controllers.Joysticks)
            {
                foreach (ControllerMap map in player.controllers.maps.GetMaps(ControllerType.Joystick, joy.id))
                {
                    foreach (ActionElementMap aem in map.ElementMapsWithAction(targetActionId))
                    {
                        if (aem.elementType == ControllerElementType.Button)
                        {
                            if (joy.GetButtonById(aem.elementIdentifierId))
                            {
                                heldCount++;
                            }
                        }
                        else if (aem.elementType == ControllerElementType.Axis)
                        {
                            float val = joy.GetAxisById(aem.elementIdentifierId);
                            if ((aem.axisContribution == Pole.Positive && val > 0.5f) ||
                                (aem.axisContribution == Pole.Negative && val < -0.5f))
                            {
                                heldCount++;
                            }
                        }
                    }
                }
            }

            return heldCount >= 2;
        }
        private static readonly HashSet<string> _toggleEdgeLock = new HashSet<string>();

        internal static bool EvaluateNativeHoldAction(Player player, string actionName)
        {
            var action = ReInput.mapping.GetAction(actionName);
            if (action == null) return false;

            if (!HasAnyBinding(player, action.id))
            {
                LatchedHoldStates[actionName] = false;
                _toggleEdgeLock.Remove(actionName);
                _chordTriggeredLock.Remove(actionName);
                return false;
            }

            SwitchMode mode = ActionModes.TryGetValue(actionName, out var entry) ? entry.Value : SwitchMode.Hold;
            bool rawHeld = player.GetButton(action.id);

            switch (mode)
            {
                case SwitchMode.Hold:
                    return rawHeld;
                case SwitchMode.HoldInvert:
                    return !rawHeld;
                case SwitchMode.Toggle:
                    if (rawHeld && !_toggleEdgeLock.Contains(actionName))
                    {
                        _toggleEdgeLock.Add(actionName);
                        LatchedHoldStates[actionName] = !LatchedHoldStates[actionName];
                    }
                    else if (!rawHeld)
                    {
                        _toggleEdgeLock.Remove(actionName);
                    }
                    return LatchedHoldStates[actionName];
                case SwitchMode.Chord:
                    bool chordActive = IsChordSatisfied(player, actionName, action.id);
                    if (chordActive && !_chordTriggeredLock.Contains(actionName))
                    {
                        _chordTriggeredLock.Add(actionName);
                        LatchedHoldStates[actionName] = !LatchedHoldStates[actionName];
                    }
                    else if (!chordActive)
                    {
                        _chordTriggeredLock.Remove(actionName);
                    }
                    return LatchedHoldStates[actionName];
                default:
                    return rawHeld;
            }
        }
        internal static bool HasAnyBinding(Player player, int actionId)
        {
            if (player == null) return false;
            foreach (ControllerMap map in player.controllers.maps.GetAllMaps())
            {
                if (!map.enabled) continue;
                foreach (ActionElementMap _ in map.ElementMapsWithAction(actionId))
                {
                    return true;
                }
            }
            return false;
        }
    }

    // =========================================================================
    // 1A. REGISTER SEPARATED FLIGHT ASSIST & AUTO-HOVER ACTIONS AT STARTUP
    // =========================================================================
    [HarmonyPatch(typeof(InputManager_Base), "Awake")]
    public static class RewiredStartupInjectPatch
    {
        static void Prefix(InputManager_Base __instance)
        {
            UserData userData = __instance.userData;
            if (userData == null) return;

            var actions = Traverse.Create(userData).Field("actions").GetValue<List<InputAction>>();
            var gearAction = actions?.Find(a => a.name == "Gear");
            int categoryId = gearAction != null ? gearAction.categoryId : 1;

            RegisterButtonAction(userData, actions, Plugin.ACTION_FLIGHT_ASSIST, "Flight Assist (NOSS)", categoryId);
            RegisterButtonAction(userData, actions, Plugin.ACTION_AUTO_HOVER, "Auto-Hover (NOSS)", categoryId);
        }

        private static void RegisterButtonAction(UserData userData, List<InputAction> actions, int id, string name, int categoryId)
        {
            if (actions != null && actions.Exists(a => a.id == id)) return;

            userData.AddAction(categoryId);
            var updatedActions = Traverse.Create(userData).Field("actions").GetValue<List<InputAction>>();
            InputAction action = updatedActions[updatedActions.Count - 1];

            Traverse.Create(action).Field("_id").SetValue(id);
            Traverse.Create(action).Field("_name").SetValue(name);
            Traverse.Create(action).Field("_descriptiveName").SetValue(name);
            Traverse.Create(action).Field("_type").SetValue(InputActionType.Button);
            Traverse.Create(action).Field("_userAssignable").SetValue(true);

            var categoryMap = Traverse.Create(userData).Field("actionCategoryMap").GetValue<object>();
            if (categoryMap != null)
            {
                Traverse.Create(categoryMap).Method("AddAction", new Type[] { typeof(int), typeof(int) })
                    .GetValue(categoryId, id);
            }
        }
    }

    // =========================================================================
    // 1B. ADD SEPARATED ACTIONS TO CONTROLMAPPER WHEN OPENING CONTROLS MENU
    // =========================================================================
    [HarmonyPatch(typeof(ControlMapper), "Open", new Type[0])]
    public static class ControlMapperOpenPatch
    {
        static void Prefix(ControlMapper __instance)
        {
            var mappingSets = Traverse.Create(__instance)
                .Field("_mappingSets")
                .GetValue<ControlMapper.MappingSet[]>();

            if (mappingSets == null) return;

            for (int i = 0; i < mappingSets.Length; i++)
            {
                var traverseSet = Traverse.Create(mappingSets[i]);
                var mode = traverseSet.Field("_actionListMode")
                    .GetValue<ControlMapper.MappingSet.ActionListMode>();

                if (mode == ControlMapper.MappingSet.ActionListMode.Action)
                {
                    int[] currentIds = traverseSet.Field("_actionIds").GetValue<int[]>() ?? new int[0];
                    var idList = new List<int>(currentIds);

                    var gearAction = ReInput.mapping.GetAction("Gear");
                    if (gearAction != null && idList.Contains(gearAction.id))
                    {
                        if (!idList.Contains(Plugin.ACTION_FLIGHT_ASSIST)) idList.Add(Plugin.ACTION_FLIGHT_ASSIST);
                        if (!idList.Contains(Plugin.ACTION_AUTO_HOVER)) idList.Add(Plugin.ACTION_AUTO_HOVER);

                        traverseSet.Field("_actionIds").SetValue(idList.ToArray());
                        traverseSet.Field("_actionIdsReadOnly").SetValue(null);
                    }
                }
            }
        }
    }

    // =========================================================================
    // 2. ENABLE 2 CONTROLLER SLOTS & SCALE ENTIRE MENU BY VERTICAL HEIGHT
    // =========================================================================
    [HarmonyPatch(typeof(ControlMapper), "Initialize")]
    public static class ControlMapperInitializePatch
    {
        static void Prefix(ControlMapper __instance)
        {
            var tr = Traverse.Create(__instance);

            // Enable 2 side-by-side Controller binding slots for every action
            tr.Field("_controllerInputFieldCount").SetValue(2);

            // Keep spacious default column widths (only widen Controller slightly for 2 slots)
            tr.Field("_controllerColMaxWidth").SetValue(320);

            // Scale the entire Controls UI by vertical screen height on ultrawide monitors
            float aspect = Screen.width / (float)Mathf.Max(1, Screen.height);
            if (aspect > 1.85f)
            {
                CanvasScaler[] scalers = __instance.GetComponentsInParent<CanvasScaler>(true);
                foreach (var scaler in scalers)
                {
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
                    scaler.matchWidthOrHeight = 1f;
                }
            }
        }
    }

    // =========================================================================
    // 3. INJECT NATIVE [Toggle] / [Hold] / [Chord] COLUMN INTO CONTROLMAPPER UI
    // =========================================================================
    [HarmonyPatch(typeof(ControlMapper))]
    public static class ControlMapperModeColumnPatch
    {
        private class ModeButtonEntry
        {
            public int mapCategoryId;
            public GameObject rowObject;
        }

        private static readonly List<ModeButtonEntry> _modeButtons = new List<ModeButtonEntry>();
        private static Transform _modeColumn;
        private const int MODE_COL_WIDTH = 115;

        [HarmonyPatch("CreateHeaderLabels")]
        [HarmonyPostfix]
        static void PostfixCreateHeaders(ControlMapper __instance)
        {
            var refs = Traverse.Create(__instance).Field("references").GetValue<object>();
            var headersGroup = Traverse.Create(refs).Property("inputGridHeadersGroup").GetValue<Transform>();
            if (headersGroup == null) return;

            GameObject headerCol = Traverse.Create(__instance)
                .Method("CreateNewColumnGroup", new Type[] { typeof(string), typeof(Transform), typeof(int) })
                .GetValue<GameObject>("ModeHeader", headersGroup, MODE_COL_WIDTH);

            var prefabs = Traverse.Create(__instance).Field("prefabs").GetValue<object>();
            GameObject headerPrefab = Traverse.Create(prefabs).Property("inputGridHeaderLabel").GetValue<GameObject>();

            object guiLabel = Traverse.Create(__instance)
                .Method("CreateLabel", new Type[] { typeof(GameObject), typeof(string), typeof(Transform), typeof(Vector2) })
                .GetValue<object>(headerPrefab, "Mode", headerCol.transform, Vector2.zero);

            Traverse.Create(guiLabel).Method("SetTextAlignment", new Type[] { typeof(TextAlignmentOptions) })
                .GetValue(TextAlignmentOptions.Center);
        }

        [HarmonyPatch("CreateInputFields", new Type[0])]
        [HarmonyPostfix]
        static void PostfixCreateInputFields(ControlMapper __instance)
        {
            _modeButtons.Clear();

            var refs = Traverse.Create(__instance).Field("references").GetValue<object>();
            var innerGroup = Traverse.Create(refs).Property("inputGridInnerGroup").GetValue<Transform>();
            var layoutElem = Traverse.Create(refs).Property("inputGridLayoutElement").GetValue<LayoutElement>();
            int colSpacing = Traverse.Create(__instance).Field("_inputColumnSpacing").GetValue<int>();
            int rowHeight = Traverse.Create(__instance).Field("_inputRowHeight").GetValue<int>();
            int catSpacing = Traverse.Create(__instance).Field("_inputRowCategorySpacing").GetValue<int>();
            bool showCatLabels = Traverse.Create(__instance).Field("_showActionCategoryLabels").GetValue<bool>();
            bool showFullAxis = Traverse.Create(__instance).Field("_showFullAxisInputFields").GetValue<bool>();
            bool showSplitAxis = Traverse.Create(__instance).Field("_showSplitAxisInputFields").GetValue<bool>();

            if (innerGroup == null) return;

            if (layoutElem != null)
            {
                layoutElem.preferredWidth += MODE_COL_WIDTH + colSpacing;
            }

            GameObject modeColObj = Traverse.Create(__instance)
                .Method("CreateNewColumnGroup", new Type[] { typeof(string), typeof(Transform), typeof(int) })
                .GetValue<GameObject>("ModeColumn", innerGroup, MODE_COL_WIDTH);
            _modeColumn = modeColObj.transform;

            var prefabs = Traverse.Create(__instance).Field("prefabs").GetValue<object>();
            GameObject buttonPrefab = Traverse.Create(prefabs).Property("button").GetValue<GameObject>();

            var mappingSets = Traverse.Create(__instance)
                .Field("_mappingSets")
                .GetValue<ControlMapper.MappingSet[]>();

            if (mappingSets == null || buttonPrefab == null) return;

            for (int i = 0; i < mappingSets.Length; i++)
            {
                var set = mappingSets[i];
                if (set == null || !set.isValid) continue;

                int yPos = 0;
                int catIndex = 0;

                if (set.actionListMode == ControlMapper.MappingSet.ActionListMode.ActionCategory)
                {
                    foreach (int catId in set.actionCategoryIds)
                    {
                        var cat = ReInput.mapping.GetActionCategory(catId);
                        if (cat == null || !cat.userAssignable) continue;

                        var catActions = new List<InputAction>(ReInput.mapping.UserAssignableActionsInCategory(cat.id, sort: true));
                        if (catActions.Count == 0) continue;

                        if (showCatLabels)
                        {
                            yPos -= (catIndex > 0) ? (rowHeight + catSpacing) : rowHeight;
                        }

                        foreach (var action in catActions)
                        {
                            ProcessActionRow(set.mapCategoryId, action, buttonPrefab, rowHeight, showFullAxis, showSplitAxis, ref yPos);
                            catIndex++;
                        }
                    }
                }
                else
                {
                    foreach (int actionId in set.actionIds)
                    {
                        var action = ReInput.mapping.GetAction(actionId);
                        if (action == null || !action.userAssignable) continue;

                        var cat = ReInput.mapping.GetActionCategory(action.categoryId);
                        if (cat == null || !cat.userAssignable) continue;

                        ProcessActionRow(set.mapCategoryId, action, buttonPrefab, rowHeight, showFullAxis, showSplitAxis, ref yPos);
                    }
                }
            }
        }

        private static void ProcessActionRow(int mapCategoryId, InputAction action, GameObject buttonPrefab, int rowHeight, bool showFullAxis, bool showSplitAxis, ref int yPos)
        {
            if (action.type == InputActionType.Axis)
            {
                if (Plugin.ActionModes.TryGetValue(action.name, out var axisConfigEntry))
                {
                    // Place the Mode button 1 row down directly on the "Apply Brakes" row
                    CreateModeButton(mapCategoryId, action.name, axisConfigEntry, buttonPrefab, rowHeight, yPos - rowHeight);
                }

                if (showFullAxis) yPos -= rowHeight;
                if (showSplitAxis) yPos -= rowHeight * 2;
                return;
            }

            if (action.type == InputActionType.Button)
            {
                if (Plugin.ActionModes.TryGetValue(action.name, out var configEntry))
                {
                    CreateModeButton(mapCategoryId, action.name, configEntry, buttonPrefab, rowHeight, yPos);
                }
                yPos -= rowHeight;
            }
        }

        private static void CreateModeButton(int categoryId, string actionName, ConfigEntry<SwitchMode> configEntry, GameObject buttonPrefab, int rowHeight, int yPos)
        {
            GameObject btnObj = UnityEngine.Object.Instantiate(buttonPrefab, _modeColumn, false);
            btnObj.name = $"ModeBtn_{actionName}";

            RectTransform rt = btnObj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, yPos - 2f);
            rt.sizeDelta = new Vector2(-4f, rowHeight - 4f);

            var le = btnObj.GetComponent<LayoutElement>();
            if (le != null)
            {
                le.minWidth = 0f;
                le.preferredWidth = MODE_COL_WIDTH - 4f;
            }

            TMP_Text label = btnObj.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.gameObject.SetActive(true);
                label.text = Plugin.GetModeLabel(configEntry.Value);
            }

            Button btn = btnObj.GetComponent<Button>();
            if (btn != null)
            {
                btn.interactable = true;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() =>
                {
                    SwitchMode next = Plugin.CycleMode(actionName);
                    if (label != null) label.text = Plugin.GetModeLabel(next);
                });
            }

            _modeButtons.Add(new ModeButtonEntry
            {
                mapCategoryId = categoryId,
                rowObject = btnObj
            });
        }

        [HarmonyPatch("RefreshInputGridStructure")]
        [HarmonyPostfix]
        static void PostfixRefreshGrid(ControlMapper __instance)
        {
            int currentCatId = Traverse.Create(__instance).Field("currentMapCategoryId").GetValue<int>();
            foreach (var entry in _modeButtons)
            {
                if (entry.rowObject != null)
                {
                    entry.rowObject.SetActive(entry.mapCategoryId == currentCatId);
                }
            }

            if (_modeColumn != null)
            {
                var refs = Traverse.Create(__instance).Field("references").GetValue<object>();
                var innerGroup = Traverse.Create(refs).Property("inputGridInnerGroup").GetValue<Transform>();
                if (innerGroup != null)
                {
                    float height = innerGroup.GetComponent<RectTransform>().rect.height;
                    _modeColumn.GetComponent<RectTransform>().SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height);
                }
            }
        }
    }

    // =========================================================================
    // 4. INTERCEPT NATIVE GETBUTTONDOWN & GETBUTTON FOR HOLD / CHORD / LATCHING
    // =========================================================================
    [HarmonyPatch(typeof(Player), "GetButtonDown", new Type[] { typeof(string) })]
    public static class SuppressNativeButtonDownPatch
    {
        static bool Prefix(string actionName, ref bool __result)
        {
            if (Plugin.NativeHoldActions.Contains(actionName))
                return true;

            if (Plugin.IsCustomMode(actionName, out _))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Player), "GetButton", new Type[] { typeof(string) })]
    public static class OverrideNativeHoldGetButtonPatch
    {
        static bool Prefix(Player __instance, string actionName, ref bool __result)
        {
            if (Plugin.NativeHoldActions.Contains(actionName))
            {
                __result = Plugin.EvaluateNativeHoldAction(__instance, actionName);
                return false;
            }
            return true;
        }
    }

    // =========================================================================
    // 5. NIGHT VISION STATE-SYNC (INDEPENDENT OF AIRCRAFT SPAWN)
    // =========================================================================
    [HarmonyPatch(typeof(NightVision), "Update")]
    public static class NightVisionHoldPatch
    {
        static void Postfix(NightVision __instance)
        {
            if (!Plugin.IsCustomMode("Night Vis", out SwitchMode mode))
                return;

            bool blocked = Traverse.Create(__instance).Method("BlockToggle").GetValue<bool>();
            if (blocked) return;

            Volume postProc = Traverse.Create(__instance).Field("postProcessing").GetValue<Volume>();
            if (postProc == null) return;

            if (mode == SwitchMode.Chord)
            {
                if (Plugin.EvaluateSwitchState(GameManager.playerInput, "Night Vis", -1, mode, out _))
                {
                    Traverse.Create(__instance).Method("SetActive", new Type[] { typeof(bool) })
                        .GetValue(!postProc.enabled);
                }
                return;
            }

            if (Plugin.EvaluateSwitchState(GameManager.playerInput, "Night Vis", -1, mode, out bool desiredActive))
            {
                if (postProc.enabled != desiredActive)
                {
                    Traverse.Create(__instance).Method("SetActive", new Type[] { typeof(bool) })
                        .GetValue(desiredActive);
                }
            }
        }
    }

    // =========================================================================
    // 6. AIRCRAFT SYSTEMS STATE-SYNC IN PILOTPLAYERSTATE.PLAYERCONTROLS
    // =========================================================================
    [HarmonyPatch(typeof(PilotPlayerState), "PlayerControls")]
    public static class PilotControlsHoldSyncPatch
    {
        private static int _lastAircraftId = -1;

        static void Postfix(PilotPlayerState __instance)
        {
            Player player = Traverse.Create(__instance).Field("player").GetValue<Player>();
            Pilot pilot = Traverse.Create(__instance).Field("pilot").GetValue<Pilot>();

            if (player == null || pilot == null || pilot.aircraft == null)
                return;

            Aircraft ac = pilot.aircraft;

            if (ac.GetInstanceID() != _lastAircraftId)
            {
                _lastAircraftId = ac.GetInstanceID();
                Plugin.LatchedHoldStates["Brake"] = false;
                Plugin.LatchedHoldStates["Axis Modifier"] = false;
            }

            // --- A. LANDING GEAR ---
            if (Plugin.IsCustomMode("Gear", out SwitchMode gearMode))
            {
                if (gearMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, "Gear", -1, gearMode, out _) && ac.radarAlt > 0.2f)
                    {
                        if (ac.gearState == LandingGear.GearState.LockedExtended)
                            ac.SetGear(deployed: false);
                        else if (ac.gearState == LandingGear.GearState.LockedRetracted)
                            ac.SetGear(deployed: true);
                    }
                }
                else if (Plugin.EvaluateSwitchState(player, "Gear", -1, gearMode, out bool desiredDown))
                {
                    Plugin.DesiredGearDown = desiredDown;
                    if (ac.radarAlt > 0.2f && Plugin.DesiredGearDown.HasValue)
                    {
                        LandingGear.GearState state = ac.gearState;
                        bool alreadySynced = (Plugin.DesiredGearDown.Value && state == LandingGear.GearState.LockedExtended)
                                          || (!Plugin.DesiredGearDown.Value && state == LandingGear.GearState.LockedRetracted);

                        if (!alreadySynced)
                        {
                            Plugin.GearRetryTimer -= Time.deltaTime;
                            if (Plugin.GearRetryTimer <= 0f)
                            {
                                if (Plugin.DesiredGearDown.Value && state == LandingGear.GearState.LockedRetracted)
                                {
                                    ac.SetGear(deployed: true);
                                    Plugin.GearRetryTimer = 0.25f;
                                }
                                else if (!Plugin.DesiredGearDown.Value && state == LandingGear.GearState.LockedExtended)
                                {
                                    ac.SetGear(deployed: false);
                                    Plugin.GearRetryTimer = 0.25f;
                                }
                            }
                        }
                    }
                }
            }

            // Decrement ServerRpc rate-limit timers
            if (Plugin.RadarRetryTimer > 0f) Plugin.RadarRetryTimer -= Time.deltaTime;
            if (Plugin.IgnitionRetryTimer > 0f) Plugin.IgnitionRetryTimer -= Time.deltaTime;

            // --- B. RADAR (With 0.25s ServerRpc rate-limit protection) ---
            if (Plugin.IsCustomMode("Radar", out SwitchMode radarMode) && ac.radar != null)
            {
                if (radarMode == SwitchMode.Chord)
                {
                    if (Plugin.RadarRetryTimer <= 0f && Plugin.EvaluateSwitchState(player, "Radar", -1, radarMode, out _))
                    {
                        ac.CmdToggleRadar();
                        Plugin.RadarRetryTimer = 0.25f;
                    }
                }
                else if (Plugin.EvaluateSwitchState(player, "Radar", -1, radarMode, out bool desiredRadar))
                {
                    if (ac.radar.activated != desiredRadar && Plugin.RadarRetryTimer <= 0f)
                    {
                        ac.CmdToggleRadar();
                        Plugin.RadarRetryTimer = 0.25f;
                    }
                }
            }

            // --- C. ENGINE IGNITION (With 0.25s ServerRpc rate-limit protection) ---
            if (Plugin.IsCustomMode("Toggle Engine", out SwitchMode engMode))
            {
                if (engMode == SwitchMode.Chord)
                {
                    if (Plugin.IgnitionRetryTimer <= 0f && Plugin.EvaluateSwitchState(player, "Toggle Engine", -1, engMode, out _))
                    {
                        ac.CmdToggleIgnition();
                        Plugin.IgnitionRetryTimer = 0.25f;
                    }
                }
                else if (Plugin.EvaluateSwitchState(player, "Toggle Engine", -1, engMode, out bool desiredIgnition))
                {
                    if (ac.Ignition != desiredIgnition && Plugin.IgnitionRetryTimer <= 0f)
                    {
                        ac.CmdToggleIgnition();
                        Plugin.IgnitionRetryTimer = 0.25f;
                    }
                }
            }

            // --- D. NAVIGATION LIGHTS ---
            if (Plugin.IsCustomMode("Nav Lights", out SwitchMode lightsMode))
            {
                if (lightsMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, "Nav Lights", -1, lightsMode, out _))
                        ac.ToggleNavLights();
                }
                else if (Plugin.EvaluateSwitchState(player, "Nav Lights", -1, lightsMode, out bool desiredLights))
                {
                    NavLights navLights = Traverse.Create(ac).Field("navLights").GetValue<NavLights>()
                                       ?? ac.GetComponentInChildren<NavLights>();

                    if (navLights != null)
                    {
                        bool currentlyOn = Traverse.Create(navLights).Field("isOn").GetValue<bool>();
                        if (currentlyOn != desiredLights)
                            ac.ToggleNavLights();
                    }
                }
            }

            // --- E. LINK GUNS ---
            if (Plugin.IsCustomMode("Link Guns", out SwitchMode gunsMode) && ac.weaponManager != null)
            {
                if (gunsMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, "Link Guns", -1, gunsMode, out _))
                        ac.weaponManager.ToggleGunsLinked();
                }
                else if (Plugin.EvaluateSwitchState(player, "Link Guns", -1, gunsMode, out bool desiredLinked))
                {
                    bool currentlyLinked = Traverse.Create(ac.weaponManager).Field("gunsLinked").GetValue<bool>();
                    if (currentlyLinked != desiredLinked)
                        ac.weaponManager.ToggleGunsLinked();
                }
            }

            // --- F. TURRET CONTROL ---
            if (Plugin.IsCustomMode("Turret Control", out SwitchMode turretMode)
                && SceneSingleton<CombatHUD>.i != null)
            {
                if (turretMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, "Turret Control", -1, turretMode, out _))
                    {
                        SceneSingleton<CombatHUD>.i.ToggleAutoControl();
                    }
                }
                else if (Plugin.EvaluateSwitchState(player, "Turret Control", -1, turretMode, out bool desiredTurretAuto))
                {
                    if (SceneSingleton<CombatHUD>.i.turretAutoControl != desiredTurretAuto)
                    {
                        SceneSingleton<CombatHUD>.i.ToggleAutoControl();
                    }
                }
            }

            // --- G. EJECT (CHORD SAFETY FOR DUAL SWITCHES) ---
            if (Plugin.IsCustomMode("Eject", out SwitchMode ejectMode))
            {
                if (ejectMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, "Eject", -1, ejectMode, out _))
                    {
                        ac.StartEjectionSequence();
                        if (ac.IsLanded())
                        {
                            pilot.SwitchState(pilot.parkedState);
                        }
                    }
                }
                else if (Plugin.EvaluateSwitchState(player, "Eject", -1, ejectMode, out bool desiredEject) && desiredEject)
                {
                    ac.StartEjectionSequence();
                    if (ac.IsLanded())
                    {
                        pilot.SwitchState(pilot.parkedState);
                    }
                }
            }

            // --- H. SEPARATED FLIGHT ASSIST (PITCH LIMITER) ---
            if (Plugin.IsCustomMode(Plugin.NAME_FLIGHT_ASSIST, out SwitchMode faMode))
            {
                if (faMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, Plugin.NAME_FLIGHT_ASSIST, Plugin.ACTION_FLIGHT_ASSIST, faMode, out _))
                        ac.TogglePitchLimiter();
                }
                else if (Plugin.EvaluateSwitchState(player, Plugin.NAME_FLIGHT_ASSIST, Plugin.ACTION_FLIGHT_ASSIST, faMode, out bool desiredFA))
                {
                    if (ac.flightAssist != desiredFA)
                        ac.SetFlightAssist(desiredFA);
                }
            }
            else if (player.GetButtonDown(Plugin.ACTION_FLIGHT_ASSIST))
            {
                ac.TogglePitchLimiter();
            }

            // --- I. SEPARATED AUTO-HOVER ---
            if (Plugin.IsCustomMode(Plugin.NAME_AUTO_HOVER, out SwitchMode hoverMode))
            {
                if (hoverMode == SwitchMode.Chord)
                {
                    if (Plugin.EvaluateSwitchState(player, Plugin.NAME_AUTO_HOVER, Plugin.ACTION_AUTO_HOVER, hoverMode, out _))
                        ac.GetControlsFilter().ToggleAutoHover();
                }
                else if (Plugin.EvaluateSwitchState(player, Plugin.NAME_AUTO_HOVER, Plugin.ACTION_AUTO_HOVER, hoverMode, out bool desiredHover))
                {
                    if (ac.IsAutoHoverEnabled() != desiredHover)
                        ac.GetControlsFilter().ToggleAutoHover();
                }
            }
            else if (player.GetButtonDown(Plugin.ACTION_AUTO_HOVER))
            {
                ac.GetControlsFilter().ToggleAutoHover();
            }
        }
    }
}
