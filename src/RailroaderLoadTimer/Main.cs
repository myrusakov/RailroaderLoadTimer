using System;
using UnityEngine;
using UnityModManagerNet;

namespace RailroaderLoadTimer
{
    public static class Main
    {
        private static LoadTimerOverlay? _overlay;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            modEntry.OnToggle = OnToggle;
            modEntry.Logger.Log("Railroader Load Timer loaded.");
            return true;
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool enabled)
        {
            try
            {
                if (enabled)
                {
                    if (_overlay == null)
                    {
                        var host = new GameObject("RailroaderLoadTimer");
                        UnityEngine.Object.DontDestroyOnLoad(host);
                        _overlay = host.AddComponent<LoadTimerOverlay>();
                    }

                    _overlay.enabled = true;
                }
                else if (_overlay != null)
                {
                    UnityEngine.Object.Destroy(_overlay.gameObject);
                    _overlay = null;
                }

                return true;
            }
            catch (Exception exception)
            {
                modEntry.Logger.LogException("Could not toggle Railroader Load Timer:", exception);
                return false;
            }
        }
    }
}
