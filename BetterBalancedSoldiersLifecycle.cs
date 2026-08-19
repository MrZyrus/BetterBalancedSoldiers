using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Artitas.Utils;
using Common.Content;
using Common.Modding;
using HarmonyLib;
using log4net;

namespace BetterBalancedSoldiers
{
    public class BetterBalancedSoldiersLifecycle : IModLifecycle
    {
        private static readonly ILog Log = ArtitasLogger.GetLogger(MethodBase.GetCurrentMethod()!.DeclaringType);

        public void Create(Mod mod, Harmony patcher)
        {
            // Harmony patches are applied automatically by the Xenonauts 2 mod loader
            Log.Info("[BetterBalancedSoldiers] Mod created and loaded successfully!");
        }

        public void Destroy()
        {
            Log.Info("[BetterBalancedSoldiers] Mod unloaded.");
        }

        public void OnWorldCreate(IModLifecycle.Section section, WeakReference<Artitas.World> worldRef)
        {
        }

        public void OnWorldDispose(IModLifecycle.Section section, WeakReference<Artitas.World> worldRef)
        {
        }

        public IEnumerable<Descriptor> GetRequiredAssets(IModLifecycle.Section section)
        {
            return Enumerable.Empty<Descriptor>();
        }
    }
}