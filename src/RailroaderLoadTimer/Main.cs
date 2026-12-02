using System;
using UnityEngine;
using UnityModManagerNet;

namespace RailroaderLoadTimer
{
    public static class Main
    {
        private const string CompatibleVersion = "2025.1";
        private static LoadTimerOverlay? _overlay;

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            var gameVersion = Application.version ?? string.Empty;
            if (!IsCompatibleGameVersion(gameVersion))
            {
                modEntry.Logger.Log(string.Format(
                    "Railroader Load Timer disabled: game version {0} is not supported. Expected Railroader 2025.1.x.",
                    string.IsNullOrEmpty(gameVersion) ? "<unknown>" : gameVersion));
                return false;
            }

            modEntry.OnToggle = OnToggle;
            modEntry.Logger.Log("Railroader Load Timer loaded for Railroader " + gameVersion + ".");
            return true;
        }

        private static bool IsCompatibleGameVersion(string version)
        {
            return string.Equals(version, CompatibleVersion, StringComparison.OrdinalIgnoreCase) ||
                version.StartsWith(CompatibleVersion + ".", StringComparison.OrdinalIgnoreCase) ||
                version.StartsWith(CompatibleVersion + "-", StringComparison.OrdinalIgnoreCase);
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
                        _overlay.Initialize(message => modEntry.Logger.Log(message));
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
