using System;
using System.Reflection;
using BepInEx.Logging;
using EFT;
using EFT.InputSystem;
using EFT.Interactive;
using EFT.UI;
using EFT.UI.Screens;
using HarmonyLib;

namespace InventoryWalker
{
    /// <summary>
    /// Every game member this mod touches, in one place.
    ///
    /// SPT 5 (EFT 1.3.5, IL2CPP) is compiled against the interop assemblies BepInEx generates, which
    /// carry BSG's real names, so this version uses the types directly and the compiler checks every
    /// name. The 4.1 version resolved everything by string because the Mono assembly on disk could be
    /// the unpatched, obfuscated one.
    ///
    /// 1.3.5 also replaced the old ignore-input bool with <c>GamePlayerOwner._ignoreInputSource</c>
    /// (None, Common, TutorialIntro). Screens set Common; the tutorial intro sets its own source.
    /// Only Common is ever lifted, so scripted and tutorial input locks stay in charge.
    /// </summary>
    internal static class GameTypes
    {
        /// <summary>
        /// <c>EftGamePlayerOwner.ShowInventoryScreenLoot(CompoundItem loot, Action callback, bool)</c>.
        /// Every raid loot source opens through it: loose items and bags, bodies (a
        /// <c>Corpse</c> is a <c>LootItem</c>), and lootable containers. So does the hideout
        /// stash, because <c>HideoutPlayerOwner</c> derives from it; that one is filtered out.
        /// </summary>
        internal static MethodInfo ShowInventoryScreenLoot { get; private set; }

        /// <summary>
        /// <c>UIScreen.TranslateAxes(ref float[])</c>. The method that nulls the axes. The first
        /// of the two gates.
        /// </summary>
        internal static MethodInfo TranslateAxes { get; private set; }

        /// <summary>
        /// <c>GamePlayerOwner.TranslateAxes(ref float[])</c>, the override declared on the owner
        /// itself. It returns on its first line while input is ignored, which every screen opening
        /// sets by default. The second gate.
        /// </summary>
        internal static MethodInfo OwnerTranslateAxes { get; private set; }

        /// <summary>Whether input is currently ignored because a screen is open (and only that).</summary>
        internal static bool ScreenIgnoresInput => GamePlayerOwner._ignoreInputSource == EIgnoreInputSource.Common;

        /// <summary>Lifts the screen's input lock. Returns what to put back.</summary>
        internal static EIgnoreInputSource LiftScreenLock()
        {
            EIgnoreInputSource before = GamePlayerOwner._ignoreInputSource;
            GamePlayerOwner._ignoreInputSource = EIgnoreInputSource.None;
            return before;
        }

        /// <summary>Puts the lock back exactly as it was.</summary>
        internal static void Restore(EIgnoreInputSource before)
        {
            GamePlayerOwner._ignoreInputSource = before;
        }

        /// <summary>
        /// Resolves the patch targets, logging exactly which failed if one does. Returns false
        /// rather than throwing, so a client update that renames something leaves the player with
        /// a vanilla game and a clear line in the log.
        /// </summary>
        internal static bool Resolve(ManualLogSource log)
        {
            TranslateAxes = AccessTools.DeclaredMethod(typeof(UIScreen), nameof(UIScreen.TranslateAxes));
            OwnerTranslateAxes = AccessTools.DeclaredMethod(typeof(GamePlayerOwner), nameof(GamePlayerOwner.TranslateAxes));
            if (TranslateAxes == null || OwnerTranslateAxes == null)
            {
                log.LogError("Could not find UIScreen.TranslateAxes or GamePlayerOwner.TranslateAxes. Not patching anything.");
                return false;
            }

            log.LogInfo("Resolved UIScreen.TranslateAxes, GamePlayerOwner.TranslateAxes and the input lock (_ignoreInputSource).");
            return true;
        }

        /// <summary>
        /// Resolves what the loot range needs. Separate from <see cref="Resolve"/> because the
        /// range is a guard on top of walking rather than part of it.
        /// </summary>
        internal static bool ResolveLootRange(ManualLogSource log)
        {
            ShowInventoryScreenLoot = AccessTools.DeclaredMethod(typeof(EftGamePlayerOwner), nameof(EftGamePlayerOwner.ShowInventoryScreenLoot));
            if (ShowInventoryScreenLoot == null)
            {
                log.LogError("Could not find EftGamePlayerOwner.ShowInventoryScreenLoot. Walking still works, but the loot range is off.");
                return false;
            }
            return true;
        }

        /// <summary>Whether this owner is the hideout's, whose stash has no place in the world.</summary>
        internal static bool IsHideoutOwner(object owner)
        {
            return owner is Il2CppSystem.Object o && o.TryCast<HideoutPlayerOwner>() != null;
        }

        /// <summary><c>PlayerOwner.Player</c>.</summary>
        internal static UnityEngine.Component OwnerPlayer(object owner)
        {
            return (owner as Il2CppSystem.Object)?.TryCast<PlayerOwner>()?.Player;
        }

        /// <summary>Whether this player is the raid's own player, by Unity's equality.</summary>
        internal static bool IsRaidPlayer(UnityEngine.Component player)
        {
            Player mine = GamePlayerOwner.MyPlayer;
            return player != null && mine != null && mine == player;
        }

        /// <summary>
        /// The world object whose loot this is, or null. Reads what the player is interacting
        /// with and accepts it only if its item owner's root item is the very item being shown,
        /// so a player who looked away while a networked interaction was in flight does not get
        /// measured against the wrong thing.
        /// </summary>
        internal static UnityEngine.Transform FindLootAnchor(UnityEngine.Component player, object loot)
        {
            InteractableObject interactive = player?.TryCast<Player>()?.InteractableObject;
            if (interactive == null)
            {
                return null;
            }

            EFT.InventoryLogic.ItemController itemOwner =
                interactive.TryCast<LootItem>()?.ItemOwner ?? interactive.TryCast<LootableContainer>()?.ItemOwner;
            EFT.InventoryLogic.Item root = itemOwner?.RootItem;

            // IL2CPP equality is by native pointer, so this is the same identity test as before.
            return root != null && loot is EFT.InventoryLogic.Item shown && root == shown ? TrackedTransformOf(interactive) : null;
        }

        /// <summary>
        /// The transform the game itself tracks this object by, falling back to its root (0.3.1, issue #1).
        /// <c>InteractableObject.TrackableTransform</c> is virtual: <c>Corpse</c> answers with the ragdoll's pelvis, which is where
        /// the body is; its root transform stays where it died while the ragdoll simulates away from it. The interop call
        /// dispatches virtually. Unity's comparison, so a destroyed transform falls back.
        /// </summary>
        private static UnityEngine.Transform TrackedTransformOf(InteractableObject interactive)
        {
            UnityEngine.Transform tracked = null;
            try
            {
                tracked = interactive.TrackableTransform;
            }
            catch (System.Exception)
            {
                // a native failure costs accuracy on bodies, not the feature
            }

            return tracked != null ? tracked : interactive.transform;
        }

        /// <summary>Closes the inventory screen exactly as pressing Tab would.</summary>
        internal static void CloseInventoryScreen(object screen)
        {
            (screen as Il2CppSystem.Object)?.TryCast<InventoryScreen>()?.TranslateCommand(ECommand.ToggleInventory);
        }

        /// <summary>Whether this screen instance is the inventory screen.</summary>
        internal static bool IsInventoryScreen(object screen)
        {
            return screen is Il2CppSystem.Object o && o.TryCast<InventoryScreen>() != null;
        }

        /// <summary>
        /// Whether there is a raid player to move. Unity's equality, on purpose: a Player whose
        /// GameObject has been destroyed at the end of a raid compares equal to null, which is
        /// what keeps this from engaging on the out of raid character screen (the same
        /// InventoryScreen type).
        /// </summary>
        internal static bool RaidPlayerPresent()
        {
            Player player = GamePlayerOwner.MyPlayer;
            return player != null;
        }
    }
}
