using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using NuclearOption.Networking;
using NuclearOption.PhysicalHUD;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace VanillaIconsPLUS;

[BepInPlugin("com.hellcat92.vanillaiconsplus", "Vanilla Icons PLUS", PluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    // HUD name tints
    public ConfigEntry<Color> FriendlyNameHUD;
    public ConfigEntry<Color> EnemyNameHUD;

    // HUD icon tints
    private ConfigEntry<Color> _friendlyUnitsHUD;
    private ConfigEntry<Color> _enemyUnitsHUD;
    private ConfigEntry<Color> _neutralUnitsHUD;
    private ConfigEntry<bool> _overrideUnitColours;

    // AA unit tint (HUD + MAP, enemy only)
    public ConfigEntry<Color> AAUnitsHUD;
    public ConfigEntry<Color> SpecialAAUnitsHUD;

    // MAP name tints
    public ConfigEntry<Color> FriendlyNameMap;
    public ConfigEntry<Color> EnemyNameMap;

    // Toggles
    public ConfigEntry<bool> ShowHUDNames;
    public ConfigEntry<bool> ShowMapNames;
    public static ConfigEntry<bool> DisableAllyInfoHover;

    // Name label customization
    public ConfigEntry<int> HUDNameFontSize;
    public ConfigEntry<float> HUDNameOffset;
    public ConfigEntry<int> MapNameFontSize;
    public ConfigEntry<float> MapNameOffset;

    private static ManualLogSource _log;
    private Harmony _harmony;
    internal static Plugin Instance;

    private void Awake()
    {
        Instance = this;
        _log = Logger;

        // ============================================================
        // CONFIG
        // ============================================================

        ShowHUDNames = Config.Bind("Settings", "Show Player Names", true, "Toggle HUD player names");

        FriendlyNameHUD = Config.Bind("Settings", "Friendly Player Names", new Color(0.19f, 0.58f, 1f, 1f),
            "Friendly HUD player names");

        DisableAllyInfoHover = Config.Bind("Settings", "Disable Vanilla Friendly Hover Names",
            true, "Disable the vanilla feature showing the name of a friendly player you hover over.");

        EnemyNameHUD = Config.Bind("Settings", "Enemy Player Names", new Color(1f, 0.13f, 0.05f, 1f),
            "Enemy HUD player names");

        _overrideUnitColours = Config.Bind("Settings", "Override Theme Unit Colours", true,
            "Use the Friendly/Enemy/Neutral unit colours below instead of the colours of the active game theme " +
            "(0.35+ has its own colour themes). Turn off to keep the theme colours; AA recolouring still applies.");

        _friendlyUnitsHUD = Config.Bind("Settings", "Friendly Units", new Color(0.19f, 0.58f, 1f, 1f),
            "Friendly HUD unit icons");

        _enemyUnitsHUD = Config.Bind("Settings", "Enemy Units", new Color(1f, 0.13f, 0.05f, 1f),
            "Enemy HUD unit icons");

        _neutralUnitsHUD = Config.Bind("Settings", "Neutral Units", new Color(0.6f, 0.6f, 0.6f, 1f),
            "Neutral HUD unit icons");

        AAUnitsHUD = Config.Bind("Settings", "Enemy AA Units", new Color(1f, 0.369f, 1f, 1f),
            "Tint for enemy AA/SAM/CIWS units on HUD & Map");

        SpecialAAUnitsHUD = Config.Bind("Settings", "Enemy AA (Special) Units", new Color(0f, 1f, 1f, 1f),
            "Tint for enemy Special AA units on HUD & Map (CRAM/LADS/HEL/Radar/Boltstrike)");

        ShowMapNames = Config.Bind("Settings", "Show Map Player Names", true, "Toggle map player names");

        FriendlyNameMap = Config.Bind("Settings", "Friendly Player Names (MAP)", new Color(0.19f, 0.58f, 1f, 1f),
            "Friendly map player names");

        EnemyNameMap = Config.Bind("Settings", "Enemy Player Names (MAP)", new Color(1f, 0.13f, 0.05f, 1f),
            "Enemy map player names");

        HUDNameFontSize = Config.Bind("Settings", "HUD Player Name Font Size", 14, "Font size for HUD player names");

        HUDNameOffset = Config.Bind("Settings", "HUD Player Name Vertical Offset", 25f,
            "Vertical offset above HUD icons");

        MapNameFontSize = Config.Bind("Settings", "MAP Player Name Font Size", 14, "Font size for MAP player names");

        MapNameOffset = Config.Bind("Settings", "MAP Player Name Vertical Offset", 5f,
            "Vertical offset above MAP icons");

        var aaWhiteList = new AAConfigReadWrite(Path.Combine(Paths.ConfigPath,
            "com.hellcat92.vanillaiconsplus_AA_Whitelist.cfg"), Logger);

        aaWhiteList.ReadAAList();
        
        AAOnlySelect.Init(Config);

        // ============================================================
        // PATCHING
        // ============================================================

        _harmony = new Harmony("com.hellcat92.vanillaiconsplus");
        _harmony.PatchAll();

        // Unit colours → HUD + map refresh
        // (the 0.35 physical HUD re-reads colours every frame, so only the legacy HUD and the map need a push)
        EventHandler refresh = delegate
        {
            RefreshHUDIcons();
            RefreshMapIcons();
        };
        _overrideUnitColours.SettingChanged += refresh;
        _friendlyUnitsHUD.SettingChanged += refresh;
        _enemyUnitsHUD.SettingChanged += refresh;
        _neutralUnitsHUD.SettingChanged += refresh;
        AAUnitsHUD.SettingChanged += refresh;
        SpecialAAUnitsHUD.SettingChanged += refresh;

        _log.LogInfo($"{Info.Metadata.Name} v{Info.Metadata.Version} loaded.");
    }

    /// <summary>
    /// Colour this mod wants for a unit's HUD/map icon, or false to leave the game's theme colour alone.
    /// </summary>
    internal static bool TryGetUnitColor(Unit unit, FactionMode mode, out Color color)
    {
        color = default;
        var plugin = Instance;
        if (plugin == null || unit == null)
            return false;

        bool overrideTheme = plugin._overrideUnitColours.Value;

        switch (mode)
        {
            case FactionMode.Enemy:
                if (AAUnitHelper.IsAA(unit))
                {
                    color = plugin.AAUnitsHUD.Value;
                    return true;
                }

                if (AAUnitHelper.IsSpecialAA(unit))
                {
                    color = plugin.SpecialAAUnitsHUD.Value;
                    return true;
                }

                color = plugin._enemyUnitsHUD.Value;
                return overrideTheme;

            case FactionMode.Friendly:
                color = plugin._friendlyUnitsHUD.Value;
                return overrideTheme;

            case FactionMode.NoFaction:
                color = plugin._neutralUnitsHUD.Value;
                return overrideTheme;

            default:
                // Spectator: keep the faction colours the game uses
                return false;
        }
    }

    /// <summary>Same condition the vanilla HUD uses to hide its own ally name text.</summary>
    internal static bool IsPlayerJammed()
    {
        var hud = SceneSingleton<CombatHUD>.i;
        return hud != null && hud.jamAccumulation > 0f;
    }

    internal static void LogError(string message) => _log?.LogError(message);
    
    internal static void LogInfo(string message) => _log?.LogInfo(message);
    
    private void Update()
    {
        AAOnlySelect.Tick();
    }

    // Legacy (canvas) HUD markers cache their colour, so re-evaluate it
    internal static void RefreshHUDIcons()
    {
        var hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || hud.aircraft == null || hud.markers == null)
            return;

        foreach (var marker in hud.markers)
        {
            if (marker?.unit == null || marker.image == null)
                continue;

            marker.SetFactionColor();
            marker.UpdateColor();
        }
    }

    internal static void RefreshMapIcons()
    {
        var map = SceneSingleton<DynamicMap>.i;
        if (map == null || map.iconLookup == null) return;

        foreach (var kvp in map.iconLookup)
        {
            if (kvp.Value != null)
                kvp.Value.UpdateColor();
        }
    }
}

// ============================================================
// 0.35 PHYSICAL HUD — UNIT COLOURS + PLAYER NAMES
//
// Since 0.35 the in-cockpit HUD no longer uses HUDUnitMarker images. Unit icons are
// drawn by PhysicalHUDMarkerManager, which builds one MarkerInput per visible unit
// every frame, taking its colours from the active theme.
// ============================================================

[HarmonyPatch(typeof(PhysicalHUDMarkerManager), "SetupMarkerForUnit")]
public static class Patch_PhysicalHUD_SetupMarker
{
    private static void Postfix(ref PhysicalHUDMarkerManager.MarkerInput __result, Unit unit, FactionMode mode)
    {
        if (unit == null)
            return;

        bool selected = __result.isSelected != 0;

        // Preserve selection colour
        if (!selected && Plugin.TryGetUnitColor(unit, mode, out var color))
        {
            // The marker shader works in linear space (the game feeds it theme colours via .linear).
            // Keep the alpha the game computed (unobserved contacts are drawn half transparent).
            Color linear = color.linear;
            __result.color = new Vector4(linear.r, linear.g, linear.b, __result.color.w);
        }

        if (unit is Aircraft ac && ac.Player != null)
            PhysicalNameLabels.Register(unit.persistentID.Id, ac, mode == FactionMode.Friendly, selected);
    }
}

[HarmonyPatch(typeof(PhysicalHUDMarkerManager), "LateUpdate")]
public static class Patch_PhysicalHUD_LateUpdate
{
    private static void Prefix()
    {
        PhysicalNameLabels.BeginFrame();
    }

    private static void Postfix(PhysicalHUDMarkerManager __instance)
    {
        PhysicalNameLabels.Update(__instance);
    }
}

[HarmonyPatch(typeof(PhysicalHUDMarkerManager), "OnDisable")]
public static class Patch_PhysicalHUD_OnDisable
{
    private static void Postfix()
    {
        PhysicalNameLabels.HideAll();
    }
}

public static class PhysicalNameLabels
{
    private struct PlayerMarker
    {
        public Aircraft aircraft;
        public bool friendly;
        public bool selected;
    }

    private class Label
    {
        public GameObject go;
        public Transform transform;
        public TextMeshPro text;
        public bool used;
    }

    // Player aircraft that got a marker this frame, by Unit.persistentID
    private static readonly Dictionary<uint, PlayerMarker> FramePlayers = new();

    private static readonly Dictionary<uint, Label> Active = new();
    private static readonly Stack<Label> Free = new();
    private static readonly List<uint> Stale = new();

    private static TextMeshPro _template;
    private static Transform _parent;
    private static float _nextTemplateSearch;
    private static bool _errorLogged;

    // The legacy HUD option was a canvas font size with 14 as default; treat 14 as "same size as vanilla HUD text"
    private const float ReferenceFontSize = 14f;
    private const float ReferenceScreenHeight = 1080f;

    internal static void BeginFrame()
    {
        FramePlayers.Clear();
    }

    internal static void Register(uint id, Aircraft aircraft, bool friendly, bool selected)
    {
        FramePlayers[id] = new PlayerMarker { aircraft = aircraft, friendly = friendly, selected = selected };
    }

    internal static void HideAll()
    {
        if (Active.Count == 0)
            return;

        foreach (var label in Active.Values)
            Release(label);
        Active.Clear();
    }

    internal static void Update(PhysicalHUDMarkerManager manager)
    {
        try
        {
            UpdateInternal(manager);
        }
        catch (Exception e)
        {
            HideAll();
            if (!_errorLogged)
            {
                _errorLogged = true;
                Plugin.LogError($"HUD player names failed: {e}");
            }
        }
    }

    private static void UpdateInternal(PhysicalHUDMarkerManager manager)
    {
        var plugin = Plugin.Instance;

        if (plugin == null || manager == null || !manager.markersDrawn || FramePlayers.Count == 0 ||
            !plugin.ShowHUDNames.Value || Plugin.IsPlayerJammed())
        {
            HideAll();
            return;
        }

        var root = SceneSingleton<PhysicalHUDRoot>.i;
        var cameraState = SceneSingleton<CameraStateManager>.i;
        var template = GetTemplate();
        if (root == null || cameraState == null || cameraState.mainCamera == null || template == null)
        {
            HideAll();
            return;
        }

        Camera camera = cameraState.mainCamera;
        float collimationDistance = root.CollimationDistance;
        float fontSize = template.fontSize * (plugin.HUDNameFontSize.Value / ReferenceFontSize);
        Vector2 screenOffset = new Vector2(0f,
            plugin.HUDNameOffset.Value * (camera.pixelHeight / ReferenceScreenHeight));
        bool canUpdateText = PhysicalHUDRoot.CanUpdateText;
        Color friendlyColor = plugin.FriendlyNameHUD.Value;
        Color enemyColor = plugin.EnemyNameHUD.Value;

        foreach (var label in Active.Values)
            label.used = false;

        var markers = manager.activeMarkers;
        int count = markers.IsCreated ? markers.Length : 0;

        for (int i = 0; i < count; i++)
        {
            PhysicalHUDMarkerManager.MarkerData marker = markers[i];

            if (!FramePlayers.TryGetValue(marker.persistentId, out var player))
                continue;

            // Selected targets already get the vanilla target info text (which includes the player name)
            if (player.selected || player.aircraft == null || player.aircraft.Player == null)
                continue;

            bool isNew = false;
            if (!Active.TryGetValue(marker.persistentId, out var label) || label.go == null)
            {
                label = GetLabel(template);
                Active[marker.persistentId] = label;
                isNew = true;
            }

            label.used = true;

            if (isNew || canUpdateText)
                label.text.text = player.aircraft.Player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard);

            label.text.fontSize = fontSize;
            label.text.color = player.friendly ? friendlyColor : enemyColor;
            label.transform.localPosition =
                camera.ScreenToCollimatedLocal(marker.screenPos + screenOffset, collimationDistance);

            if (!label.go.activeSelf)
                label.go.SetActive(true);
        }

        foreach (var kvp in Active)
        {
            if (!kvp.Value.used)
                Stale.Add(kvp.Key);
        }

        if (Stale.Count > 0)
        {
            foreach (uint id in Stale)
            {
                Release(Active[id]);
                Active.Remove(id);
            }
            Stale.Clear();
        }
    }

    // A vanilla HUD text that lives in the same collimated space as the unit markers.
    // Used as the template for font / material / layer / scale.
    private static TextMeshPro GetTemplate()
    {
        if (_template != null)
            return _template;

        if (Time.unscaledTime < _nextTemplateSearch)
            return null;
        _nextTemplateSearch = Time.unscaledTime + 1f;

        // Old labels were children of the old HUD and died with it
        Active.Clear();
        Free.Clear();

        var hmd = SceneSingleton<PhysicalHMDCenter>.i;
        if (hmd != null && hmd.targetInfo != null)
        {
            _template = hmd.targetInfo;
            _parent = _template.transform.parent;
        }
        else
        {
            var allyInfo = Object.FindAnyObjectByType<PhysicalAllyInfo>(FindObjectsInactive.Include);
            if (allyInfo != null)
            {
                _template = allyInfo.hoveredAllyInfo;
                _parent = _template != null ? _template.transform.parent : null;
            }
        }

        return _template;
    }

    private static Label GetLabel(TextMeshPro template)
    {
        while (Free.Count > 0)
        {
            var pooled = Free.Pop();
            if (pooled.go != null)
                return pooled;
        }

        var go = new GameObject("VanillaIconsPLUS_PlayerName");
        go.layer = template.gameObject.layer;

        var transform = go.transform;
        transform.SetParent(_parent, false);
        transform.localRotation = template.transform.localRotation;
        transform.localScale = template.transform.localScale;

        var text = go.AddComponent<TextMeshPro>();
        text.font = template.font;
        text.fontSharedMaterial = template.fontSharedMaterial;
        text.fontStyle = template.fontStyle;
        text.fontSize = template.fontSize;
        text.sortingLayerID = template.sortingLayerID;
        text.sortingOrder = template.sortingOrder;
        text.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        text.rectTransform.sizeDelta = template.rectTransform.sizeDelta;
        text.alignment = TextAlignmentOptions.Center;
        text.overflowMode = TextOverflowModes.Overflow;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.enableAutoSizing = false;
        text.raycastTarget = false;
        text.text = string.Empty;

        return new Label { go = go, transform = transform, text = text };
    }

    private static void Release(Label label)
    {
        if (label.go == null)
            return;

        label.go.SetActive(false);
        Free.Push(label);
    }
}

// ============================================================
// LEGACY (CANVAS) HUD — UNIT COLOURS
// Only drawn when the game runs its HUD in LegacyCanvas mode.
// ============================================================

[HarmonyPatch(typeof(HUDUnitMarker), "SetFactionColor")]
public static class Patch_HUD_SetFactionColor
{
    private static void Postfix(HUDUnitMarker __instance)
    {
        if (__instance == null || __instance.unit == null)
            return;

        var mode = DynamicMap.GetFactionMode(__instance.unit.NetworkHQ);
        if (Plugin.TryGetUnitColor(__instance.unit, mode, out var color))
            __instance.color = color;
    }
}

// ============================================================
// LEGACY (CANVAS) HUD — PLAYER NAME LABEL SYSTEM
// ============================================================

public static class HUDUnitMarkerExtensions
{
    public class NameHolder
    {
        public TextMeshProUGUI label;
        public float spawnTime;
        public TMP_FontAsset font;
    }

    public static readonly ConditionalWeakTable<HUDUnitMarker, NameHolder> table
        = new ConditionalWeakTable<HUDUnitMarker, NameHolder>();

    public static NameHolder GetHolder(this HUDUnitMarker marker)
        => table.GetOrCreateValue(marker);

    public static TextMeshProUGUI GetLabel(this HUDUnitMarker marker)
        => marker.GetHolder().label;

    public static void SetLabel(this HUDUnitMarker marker, TextMeshProUGUI label)
        => marker.GetHolder().label = label;
}

[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdateVisibility))]
public static class Patch_HUD_UpdateVisibility
{
    private static void Postfix(HUDUnitMarker __instance)
    {
        if (__instance == null || __instance.unit == null)
            return;

        var hud = SceneSingleton<CombatHUD>.i;
        if (hud == null)
            return;

        var holder = __instance.GetHolder();
        TextMeshProUGUI label = holder.label;

        // Markers still exist while the physical HUD is active, they just aren't drawn.
        // Don't leave canvas labels floating around for them.
        if (!hud.drawUnitMarkers)
        {
            if (label != null)
                label.enabled = false;
            return;
        }

        Aircraft ac = __instance.unit as Aircraft;
        if (ac == null || ac.Player == null)
            return;

        var plugin = Plugin.Instance;

        if (label == null)
        {
            GameObject go = new GameObject("HUD_PlayerName");
            go.transform.SetParent(hud.iconLayer, false);

            label = go.AddComponent<TextMeshProUGUI>();

            label.overflowMode = TextOverflowModes.Overflow;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = false;

            if (holder.font == null)
            {
                TextMeshProUGUI hudText = hud.GetComponentInChildren<TextMeshProUGUI>(true);
                holder.font = hudText != null ? hudText.font : TMP_Settings.defaultFontAsset;
            }

            label.font = holder.font;
            label.fontSize = plugin.HUDNameFontSize.Value;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;

            __instance.SetLabel(label);
            holder.spawnTime = Time.timeSinceLevelLoad;
        }

        label.text = ac.Player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard);

        if (Time.timeSinceLevelLoad - holder.spawnTime < 0.01f)
        {
            label.enabled = false;
            return;
        }
    }
}

[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.UpdatePosition))]
public static class Patch_HUD_UpdatePosition
{
    private static void Postfix(HUDUnitMarker __instance)
    {
        var plugin = Plugin.Instance;
        TextMeshProUGUI label = __instance.GetLabel();

        if (label == null)
            return;

        var hud = SceneSingleton<CombatHUD>.i;
        if (hud == null || hud.aircraft == null || !hud.drawUnitMarkers || __instance.unit == null)
        {
            label.enabled = false;
            return;
        }

        bool hideBySelection = __instance.selected;
        bool hideByToggle = !plugin.ShowHUDNames.Value;

        label.fontSize = plugin.HUDNameFontSize.Value;
        float offset = plugin.HUDNameOffset.Value;
        label.transform.position = __instance.image.transform.position + new Vector3(0f, offset, 0f);

        bool friendly = __instance.unit.NetworkHQ == hud.aircraft.NetworkHQ;

        label.color = friendly
            ? plugin.FriendlyNameHUD.Value
            : plugin.EnemyNameHUD.Value;

        // Name hiding only when the *player's aircraft* is actively being jammed
        bool visible =
            __instance.image.enabled &&
            !Plugin.IsPlayerJammed() &&
            !hideBySelection &&
            !hideByToggle;

        label.enabled = visible;
    }
}

[HarmonyPatch(typeof(HUDUnitMarker), nameof(HUDUnitMarker.RemoveIcon))]
public static class Patch_HUD_RemoveIcon
{
    static void Prefix(HUDUnitMarker __instance)
    {
        TextMeshProUGUI label = __instance.GetLabel();
        if (label != null)
        {
            Object.Destroy(label.gameObject);
            __instance.SetLabel(null);
        }
    }
}

// ============================================================
// MAP — UNIT COLOURS (incl. enemy AA recolour)
// Map icons ask GetColor() for their colour, which reads the active theme since 0.35.
// ============================================================

[HarmonyPatch(typeof(UnitMapIcon), "GetColor")]
public static class Patch_Map_GetColor
{
    private static void Postfix(UnitMapIcon __instance, ref Color __result)
    {
        // Preserve selection colour
        if (__instance == null || __instance.isSelected || __instance.unit == null)
            return;

        var mode = DynamicMap.GetFactionMode(__instance.unit.NetworkHQ, true);
        if (Plugin.TryGetUnitColor(__instance.unit, mode, out var color))
            __result = color;
    }
}

// ============================================================
// MAP PLAYER NAME LABEL SYSTEM
// ============================================================

public static class MapIconExtensions
{
    public class NameHolder
    {
        public TextMeshProUGUI label;
        public TMP_FontAsset font;
    }

    public static readonly ConditionalWeakTable<UnitMapIcon, NameHolder> table
        = new ConditionalWeakTable<UnitMapIcon, NameHolder>();

    public static NameHolder GetHolder(this UnitMapIcon icon)
        => table.GetOrCreateValue(icon);

    public static TextMeshProUGUI GetLabel(this UnitMapIcon icon)
        => icon.GetHolder().label;

    public static void SetLabel(this UnitMapIcon icon, TextMeshProUGUI label)
        => icon.GetHolder().label = label;
}

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.UpdateIcon))]
public static class Patch_Map_UpdateIcon
{
    private static void Postfix(UnitMapIcon __instance, float mapDisplayFactor, float mapInverseScale, Transform mapTransform, bool mapMaximized)
    {
        if (__instance == null || __instance.unit == null)
            return;

        var plugin = Plugin.Instance;

        Aircraft ac = __instance.unit as Aircraft;
        if (ac == null || ac.Player == null)
            return;

        Image img = __instance.iconImage;
        if (img == null)
            return;

        var holder = __instance.GetHolder();
        TextMeshProUGUI label = holder.label;

        if (label == null)
        {
            GameObject go = new GameObject("MAP_PlayerName");
            go.transform.SetParent(img.transform.parent, false);

            label = go.AddComponent<TextMeshProUGUI>();

            label.overflowMode = TextOverflowModes.Overflow;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.enableAutoSizing = false;

            if (holder.font == null)
            {
                // Prefer a font already used by the map itself, then the legacy HUD canvas
                TextMeshProUGUI source = null;
                var map = SceneSingleton<DynamicMap>.i;
                if (map != null)
                    source = map.GetComponentInChildren<TextMeshProUGUI>(true);
                if (source == null && SceneSingleton<CombatHUD>.i != null)
                    source = SceneSingleton<CombatHUD>.i.GetComponentInChildren<TextMeshProUGUI>(true);

                holder.font = source != null ? source.font : TMP_Settings.defaultFontAsset;
            }

            label.font = holder.font;
            label.fontSize = plugin.MapNameFontSize.Value;
            label.alignment = TextAlignmentOptions.Center;
            label.raycastTarget = false;

            __instance.SetLabel(label);
        }

        label.text = ac.Player.GetDisplayName(PlayerNameContext.ChatOrLeaderboard);

        bool hideByToggle = !plugin.ShowMapNames.Value;

        label.fontSize = plugin.MapNameFontSize.Value;
        float offset = plugin.MapNameOffset.Value;
        label.transform.localPosition = img.transform.localPosition + new Vector3(0f, offset, 0f);
        label.transform.localScale = Vector3.one * mapInverseScale;

        bool friendly = false;
        var hq = __instance.unit.NetworkHQ;
        if (hq != null)
        {
            var mode = DynamicMap.GetFactionMode(hq, true);
            friendly = mode == FactionMode.Friendly;
        }

        label.color = friendly
            ? plugin.FriendlyNameMap.Value
            : plugin.EnemyNameMap.Value;

        // Name hiding only when the *player's aircraft* is actively being jammed
        bool visible =
            mapMaximized &&
            __instance.gameObject.activeInHierarchy &&
            !Plugin.IsPlayerJammed() &&
            !hideByToggle;

        label.enabled = visible;
    }
}

[HarmonyPatch(typeof(UnitMapIcon), nameof(UnitMapIcon.OnRemoveIcon))]
public static class Patch_Map_RemoveIcon
{
    private static void Prefix(UnitMapIcon __instance)
    {
        TextMeshProUGUI label = __instance.GetLabel();
        if (label != null)
        {
            Object.Destroy(label.gameObject);
            __instance.SetLabel(null);
        }
    }
}

// ============================================================
// MAP FIX — Reapply tints after SetFaction()
// ============================================================

[HarmonyPatch(typeof(DynamicMap), nameof(DynamicMap.SetFaction))]
public static class Patch_Map_SetFaction
{
    static void Postfix(DynamicMap __instance)
    {
        Plugin.Instance.StartCoroutine(Delayed());
    }

    private static IEnumerator Delayed()
    {
        yield return null;
        Plugin.RefreshHUDIcons();
        Plugin.RefreshMapIcons();
    }
}

// ============================================================
// Disable overlapping vanilla ally-name hover text based on config
// (PhysicalAllyInfo = 0.35 physical HUD, AllyInfo = legacy canvas HUD)
// ============================================================

[HarmonyPatch(typeof(PhysicalAllyInfo), "UpdateAllyInfoOnHover")]
[HarmonyPriority(Priority.First)]
public static class Patch_PhysicalAllyInfoHover
{
    private static bool Prefix(PhysicalAllyInfo __instance)
    {
        if (!Plugin.DisableAllyInfoHover.Value)
            return true;

        __instance.hoverIconExists = false;
        __instance.hoveredAlly = null;
        if (__instance.hoveredAllyInfo != null)
            __instance.hoveredAllyInfo.enabled = false;
        return false;
    }
}

[HarmonyPatch(typeof(AllyInfo), nameof(AllyInfo.UpdateAllyInfoOnHover))]
[HarmonyPriority(Priority.First)]
public static class Patch_AllyInfoHover
{
    private static bool Prefix(AllyInfo __instance)
    {
        if (!Plugin.DisableAllyInfoHover.Value)
            return true;

        __instance.hoveredAllyInfo.enabled = false;
        return false;
    }
}
