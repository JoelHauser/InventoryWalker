using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using SPTushonka.Reflection.Patching;

namespace InventoryWalker
{
    /// <summary>Every Inventory Walker patch: SPT 5.0 requires patches to go through ModulePatch (its analyzer rule SPT0014: SPT will
    /// disable mods that patch with [HarmonyPatch], PatchAll or harmony.Patch). All of them share Inventory Walker's Harmony id, so the
    /// game log and Harmony's patch info still show them as Inventory Walker's.</summary>
    public abstract class InventoryWalkerPatch : ModulePatch
    {
        private static readonly List<InventoryWalkerPatch> Enabled = new List<InventoryWalkerPatch>();

        protected InventoryWalkerPatch() : base(InventoryWalkerPlugin.PluginGuid)
        {
        }

        /// <summary>Set by a patch whose target may legitimately be missing: logged as this warning and skipped, not as an
        /// error (Harmony's Prepare returning false, before).</summary>
        protected virtual string MissingTarget => null;

        /// <summary>Every patch with a target of its own, in the order PatchAll used before (the assembly's type order), which
        /// decides the order of two patches on one method. Listed by hand so SPT's analyzer sees each one enabled (SPT0013). One
        /// failing patch is logged and skipped, the rest go on.</summary>
        internal static void EnableAll()
        {
            var failed = 0;
            // (every patch here has a run-time target: none listed)
            if (failed > 0)
            {
                InventoryWalkerPlugin.Logger.LogError($"Inventory Walker: {failed} patch class(es) failed: see above");
            }
        }

        private static void Enable(InventoryWalkerPatch patch, ref int failed)
        {
            if (!patch.TryEnable())
            {
                failed++;
            }
        }

        /// <summary>Enables this patch; false (and logged) when it can't be. A missing target with MissingTarget set only warns
        /// and counts as done.</summary>
        internal bool TryEnable()
        {
            var name = GetType().Name;
            try
            {
                if (MissingTarget != null && GetTargetMethod() == null)
                {
                    InventoryWalkerPlugin.Logger.LogWarning(MissingTarget);
                    return true;
                }

                Enable();
                Enabled.Add(this);
                return true;
            }
            catch (Exception ex)
            {
                InventoryWalkerPlugin.Logger.LogError($"Inventory Walker: patch {name} failed, skipped (the rest go on): {ex.InnerException?.Message ?? ex.Message}");
                return false;
            }
        }

        /// <summary>Takes every enabled Inventory Walker patch off again (hot reload).</summary>
        internal static void DisableAll()
        {
            foreach (var patch in Enabled)
            {
                try
                {
                    patch.Disable();
                }
                catch (Exception ex)
                {
                    InventoryWalkerPlugin.Logger.LogWarning($"Inventory Walker: patch {patch.GetType().Name} couldn't be taken off: {ex.InnerException?.Message ?? ex.Message}");
                }
            }

            Enabled.Clear();
        }
    }

    /// <summary>A patch on a method found at run time (several targets, a generic instantiation, a class in a later assembly):
    /// one instance per target. Its patch methods are declared on the subclass, as ModulePatch requires.</summary>
    public abstract class InventoryWalkerTargetPatch : InventoryWalkerPatch
    {
        private readonly MethodBase _target;

        protected InventoryWalkerTargetPatch(MethodBase target)
        {
            _target = target;
        }

        protected override MethodBase GetTargetMethod() => _target;
    }
}
