using BepInEx.Configuration;
using HarmonyLib;
using Rewired;
using UnityEngine;

namespace VanillaIconsPLUS;

// ============================================================
// AA-ONLY TARGET SELECT (hold modifier)
//
// While the modifier is held, HUD target selection (tap and paint) only
// picks up anti-air units and radars. The MFD target filters are not touched,
// so releasing the modifier gives normal selection again.
// ============================================================

public static class AAOnlySelect
{
    private const string Section = "AA-Only Select";

    private static ConfigEntry<KeyboardShortcut> _key;
    private static ConfigEntry<string> _joystickName;
    private static ConfigEntry<int> _joystickButton;
    private static ConfigEntry<bool> _captureJoystick;
    private static ConfigEntry<bool> _includeRadarUnits;
    private static ConfigEntry<bool> _enemiesOnly;

    // True only while CombatHUD.TargetSelect is running with the modifier held
    internal static bool Filtering;

    internal static void Init(ConfigFile config)
    {
        _key = config.Bind(Section, "Modifier Key", new KeyboardShortcut(KeyCode.None),
            "Keyboard key to hold while selecting targets to only select anti-air units and radars.");

        _captureJoystick = config.Bind(Section, "Bind Joystick Button", false,
            "Tick this, then press the joystick/HOTAS button you want to use as the modifier. " +
            "It unticks itself once a button has been captured.");

        _joystickName = config.Bind(Section, "Joystick Name", "",
            "Device the modifier button is on (filled in by 'Bind Joystick Button'). Empty = any joystick.");

        _joystickButton = config.Bind(Section, "Joystick Button", -1,
            "Button index of the modifier on that device (filled in by 'Bind Joystick Button'). -1 = not bound.");

        _includeRadarUnits = config.Bind(Section, "Include Any Radar Unit", true,
            "Also allow any ground or naval unit that carries a radar, even if it is not in the AA whitelist file.");

        _enemiesOnly = config.Bind(Section, "Ignore Friendly Units", true,
            "While the modifier is held, never select units of your own faction.");
    }

    // Called from Plugin.Update
    internal static void Tick()
    {
        if (_captureJoystick == null || !_captureJoystick.Value || !ReInput.isReady)
            return;

        var joysticks = ReInput.controllers.Joysticks;
        for (int j = 0; j < joysticks.Count; j++)
        {
            Joystick joystick = joysticks[j];
            if (joystick == null || !joystick.GetAnyButtonDown())
                continue;

            for (int b = 0; b < joystick.buttonCount; b++)
            {
                if (!joystick.GetButtonDown(b))
                    continue;

                _joystickName.Value = joystick.hardwareName ?? joystick.name ?? "";
                _joystickButton.Value = b;
                _captureJoystick.Value = false;

                string message = $"AA-only select modifier bound to {_joystickName.Value} button {b + 1}";
                Plugin.LogInfo(message);
                if (SceneSingleton<GameplayUI>.i != null)
                    SceneSingleton<GameplayUI>.i.GameMessage(message);
                return;
            }
        }
    }

    internal static bool IsModifierHeld()
    {
        if (_key == null)
            return false;

        KeyCode key = _key.Value.MainKey;
        if (key != KeyCode.None && Input.GetKey(key))
            return true;

        int button = _joystickButton.Value;
        if (button < 0 || !ReInput.isReady)
            return false;

        string name = _joystickName.Value;
        var joysticks = ReInput.controllers.Joysticks;
        for (int j = 0; j < joysticks.Count; j++)
        {
            Joystick joystick = joysticks[j];
            if (joystick == null || button >= joystick.buttonCount)
                continue;

            if (!string.IsNullOrEmpty(name) && joystick.hardwareName != name && joystick.name != name)
                continue;

            if (joystick.GetButton(button))
                return true;
        }

        return false;
    }

    internal static bool IsAllowed(Unit unit)
    {
        if (unit == null)
            return false;

        if (_enemiesOnly.Value)
        {
            var hud = SceneSingleton<CombatHUD>.i;
            if (hud != null && hud.aircraft != null && unit.NetworkHQ != null &&
                unit.NetworkHQ == hud.aircraft.NetworkHQ)
                return false;
        }

        if (AAUnitHelper.IsAA(unit) || AAUnitHelper.IsSpecialAA(unit))
            return true;

        return _includeRadarUnits.Value && !(unit is Aircraft) && !(unit is Missile) && unit.radar is Radar;
    }
}

[HarmonyPatch(typeof(CombatHUD), "TargetSelect")]
public static class Patch_CombatHUD_TargetSelect
{
    private static void Prefix()
    {
        AAOnlySelect.Filtering = AAOnlySelect.IsModifierHeld();
    }

    // Finalizer so the flag is cleared even if the original throws
    private static void Finalizer()
    {
        AAOnlySelect.Filtering = false;
    }
}

// TargetSelect asks the MFD filter whether each candidate is excluded; add our own exclusion on top
// without changing the filter state itself.
[HarmonyPatch(typeof(TargetListSelector), nameof(TargetListSelector.CheckExclusions))]
public static class Patch_TargetListSelector_CheckExclusions
{
    private static void Postfix(Unit u, ref bool __result)
    {
        if (!__result && AAOnlySelect.Filtering && !AAOnlySelect.IsAllowed(u))
            __result = true;
    }
}
