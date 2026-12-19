using System;
using BepInEx.Logging;
using UnityEngine;

namespace InventoryWalker
{
    /// <summary>
    /// Closes a loot view once the player walks out of range of what they are looting.
    ///
    /// Vanilla never needed this: nobody could move with the screen open. Walking makes it
    /// possible to open a bag and wander off with its grid still on screen, so this puts the
    /// distance back.
    ///
    /// A loot session starts in a prefix on <c>EftGamePlayerOwner.ShowInventoryScreenLoot</c>,
    /// the one method every raid loot source opens through, and it ends when the game calls that
    /// method's own <c>callback</c>. The game calls it on every way the screen closes: Tab, Escape,
    /// death, and the early exit when another screen is up. So nothing here polls to find out
    /// whether the screen is still open. The plain Tab inventory never goes through that method,
    /// so it is never range limited.
    ///
    /// The distance is measured from two places at once: the world object whose loot it is (a bag
    /// or loose item, a body, a container) and where the player stood when they opened it. It
    /// takes being out of range of both to close, because the object's anchor can be wrong and the
    /// opening position cannot -- see <see cref="AxisGate.ShouldCloseLoot"/>. If no object can be
    /// matched at all, the opening position is used for both.
    /// </summary>
    internal sealed class LootRange : InventoryWalkerTargetPatch
    {
        /// <summary>SPT 5: a ModulePatch, one instance per target.</summary>
        internal LootRange(System.Reflection.MethodBase target) : base(target)
        {
        }

        private static ManualLogSource _log;

        /// <summary>Bumped per session, so a stale close callback cannot end a newer one.</summary>
        private static int _session;

        private static bool _active;
        private static Component _player;
        private static Transform _anchor;
        private static Vector3 _anchorPosition;

        /// <summary>
        /// Where the player stood when the game opened this loot. The pivot that cannot be wrong:
        /// the game opens loot on an interaction, so it is within arm's reach of the loot.
        /// </summary>
        private static Vector3 _openedAt;

        internal static void SetLogger(ManualLogSource log)
        {
            _log = log;
        }

        /// <summary>
        /// Starts a session and wraps <paramref name="callback"/> to end it. Never blocks the
        /// original.
        /// </summary>
        [SPTushonka.Reflection.Patching.PatchPrefix]
        internal static void Prefix(object __instance, object loot, ref Il2CppSystem.Action callback)
        {
            try
            {
                if (GameTypes.IsHideoutOwner(__instance))
                {
                    return;
                }

                Component player = GameTypes.OwnerPlayer(__instance);
                if (!GameTypes.IsRaidPlayer(player))
                {
                    return;
                }

                int session = ++_session;
                _active = true;
                _player = player;
                _openedAt = player.transform.position;
                _anchor = GameTypes.FindLootAnchor(player, loot);
                _anchorPosition = _anchor != null ? _anchor.position : _openedAt;

                if (_log != null)
                {
                    // The distance at opening is in the line on purpose: it is the number that
                    // says whether the anchor is the loot or something metres away from it, and
                    // issue #1 was diagnosed from not having it.
                    _log.LogInfo(_anchor != null
                        ? "Loot opened; measuring the range from " + _anchor.name + ", "
                          + UMath.Distance(_openedAt, _anchorPosition).ToString("0.0")
                          + " m away, and from where it was opened."
                        : "Loot opened; no world object matched it, measuring the range from where it was opened.");
                }

                Il2CppSystem.Action original = callback;
                // IL2CPP: the game's Action is an Il2CppSystem delegate; a lambda converts to it only
                // through System.Action.
                callback = (System.Action)(() =>
                {
                    End(session);
                    original?.Invoke();
                });
            }
            catch (Exception e)
            {
                _active = false;
                if (_log != null)
                {
                    _log.LogError("Loot range prefix failed, so this loot has no range: " + e);
                }
            }
        }

        /// <summary>Called every frame from the plugin's Update.</summary>
        internal static void Tick(float range)
        {
            if (!_active)
            {
                return;
            }

            try
            {
                if (_player == null)
                {
                    _active = false;
                    return;
                }

                // Only while this mod is what is letting the player move. With a dialog on top,
                // or the mod turned off, the player cannot be walking away, and the close below
                // should not fire from underneath something else.
                if (!InventoryAxisPatch.PassedRecently() || InventoryAxisPatch.LastScreen == null)
                {
                    return;
                }

                // Follow the object while it exists; keep the last place it was if it goes away,
                // as a bag does when it is picked up.
                if (_anchor != null)
                {
                    _anchorPosition = _anchor.position;
                }

                Vector3 here = _player.transform.position;
                float distance = UMath.Distance(here, _anchorPosition);
                float fromOpening = UMath.Distance(here, _openedAt);
                if (!AxisGate.ShouldCloseLoot(distance, fromOpening, range))
                {
                    return;
                }

                _active = false;
                if (_log != null)
                {
                    _log.LogInfo("Walked " + distance.ToString("0.0") + " m from the loot and "
                                 + fromOpening.ToString("0.0") + " m from where it was opened (range "
                                 + range.ToString("0.0") + " m); closing it.");
                }

                GameTypes.CloseInventoryScreen(InventoryAxisPatch.LastScreen);
            }
            catch (Exception e)
            {
                _active = false;
                if (_log != null)
                {
                    _log.LogError("Loot range check failed, so this loot has no range: " + e);
                }
            }
        }

        private static void End(int session)
        {
            if (session == _session)
            {
                _active = false;
                _player = null;
                _anchor = null;
            }
        }
    }
}
