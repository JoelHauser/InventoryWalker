using System;
using BepInEx;
using SPTushonka.Reflection.Il2Cpp;
using BepInEx.Unity.IL2CPP;
using BepInEx.Configuration;
using HarmonyLib;

namespace InventoryWalker
{
    /// <summary>
    /// Lets the player walk with WASD while the in raid inventory is open.
    ///
    /// Two Harmony patches, both resolved by name, one for each of the two gates that stop the
    /// player with a screen open. See <see cref="InventoryAxisPatch"/> and
    /// <see cref="OwnerAxesPatch"/>. They go on together or not at all: either alone leaves the
    /// player standing still. A third, <see cref="LootRange"/>, closes a loot view once the
    /// player walks out of range; it is optional, and walking works without it.
    /// </summary>
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    public class InventoryWalkerPlugin : BasePlugin
    {
        /// <summary>Set when the plugin could not start: its runner then does nothing.</summary>
        internal static bool Disabled;

        internal static BepInEx.Logging.ManualLogSource Logger;

        public const string PluginGuid = "com.mybutthasarash.inventorywalker";
        public const string PluginName = "Inventory Walker";

        /// <summary>Must match the csproj's Version. Two places, and they have to agree.</summary>
        public const string PluginVersion = "0.4.0";

        /// <summary>
        /// Exposed so the patch can read it without a singleton lookup on every frame. Null until
        /// Awake has run, which the patch checks, because Harmony patches and BepInEx config
        /// binding are ordered by BepInEx and not by us.
        /// </summary>
        internal static ConfigEntry<bool> MoveWhileInventoryOpen;

        internal static ConfigEntry<float> LootRangeMetres;

        /// <summary>Whether the loot range resolved and patched; Update does nothing otherwise.</summary>
        private static bool _lootRangeOn;

        public override void Load()
        {
            Logger = Log;

            // IL2CPP: BasePlugin is not a MonoBehaviour, so Unity callbacks run on an injected component.
            Il2CppInjection.RegisterAll(typeof(InventoryWalkerPlugin).Assembly, Log);
            AddComponent<InventoryWalkerPluginRunner>();
            MoveWhileInventoryOpen = Config.Bind(
                "General",
                "Move while the inventory is open",
                true,
                "Walk with WASD while the in raid inventory is open. Mouse look, leaning and "
                + "sprinting stay blocked, as they are in vanilla. Turning this off restores "
                + "vanilla behaviour immediately, without a restart.");

            LootRangeMetres = Config.Bind(
                "General",
                "Loot range in metres",
                3f,
                new ConfigDescription(
                    "When looting a bag, a body or a container, walking further than this from it "
                    + "closes the loot view. 0 turns the limit off. The plain Tab inventory is never "
                    + "limited.",
                    new AcceptableValueRange<float>(0f, 50f)));

            if (!GameTypes.Resolve(Logger))
            {
                Logger.LogError(PluginName + " " + PluginVersion
                                + " could not resolve the client members it needs, so it is doing "
                                + "nothing. The game is unmodified.");
                return;
            }

            InventoryAxisPatch.SetLogger(Logger);
            OwnerAxesPatch.SetLogger(Logger);

            Harmony harmony = new Harmony(PluginGuid);
            try
            {
                new InventoryAxisPatch(GameTypes.TranslateAxes).Enable();
                new OwnerAxesPatch(GameTypes.OwnerTranslateAxes).Enable();
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                Logger.LogError("Could not apply the patches, so the game is unmodified: " + e);
                return;
            }

            if (GameTypes.ResolveLootRange(Logger))
            {
                LootRange.SetLogger(Logger);
                try
                {
                    new LootRange(GameTypes.ShowInventoryScreenLoot).Enable();
                    _lootRangeOn = true;
                }
                catch (Exception e)
                {
                    Logger.LogError("Could not patch the loot view, so walking works but the loot range is off: " + e);
                }
            }

            Logger.LogInfo(PluginName + " " + PluginVersion + " loaded"
                           + (_lootRangeOn ? ", with the loot range." : ", without the loot range."));
        }

        internal static void PluginUpdate()
        {
            if (_lootRangeOn)
            {
                LootRange.Tick(LootRangeMetres.Value);
            }
        }
    }

    /// <summary>Runs the plugin's Unity callbacks (BasePlugin itself is not a MonoBehaviour on IL2CPP).</summary>
    public class InventoryWalkerPluginRunner : UnityEngine.MonoBehaviour
    {
        public InventoryWalkerPluginRunner(System.IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            if (InventoryWalkerPlugin.Disabled) return;
            InventoryWalkerPlugin.PluginUpdate();
        }
    }
}
