// Modified by Specter242 for the Mapify Continued community fork. See CHANGES.md.
using System;
using Mapify.Map;
using UnityEngine;
using UnityModManagerNet;

namespace Mapify
{
    [Serializable]
    public class Settings : UnityModManager.ModSettings
    {
        public bool ShowHiddenSettings;
        public bool VerboseLogging;
        public bool ExtremelyVerboseLogging;
        public bool DisableDetourChecks;

        [NonSerialized]
        private string bookletSpawnStatus;

        public void Draw(UnityModManager.ModEntry modEntry)
        {
            if (CustomBookletItems.UseSeparateItems)
            {
                GUILayout.Label("Custom Map Booklets: stock Route Map & Station Booklet use the Interactive SwitchBook; the illustrated Route & Freight Map and Station & Industry Guide are separate books.");
                if (GUILayout.Button("Spawn Route & Freight Map + Station Guide in Front of Player", GUILayout.ExpandWidth(false)))
                    bookletSpawnStatus = CustomBookletItems.GiveToPlayer();
                if (!string.IsNullOrEmpty(bookletSpawnStatus))
                    GUILayout.Label("  " + bookletSpawnStatus);
            }

            #region Hidden Settings

            ShowHiddenSettings = GUILayout.Toggle(ShowHiddenSettings, "Show Hidden Settings");

            #region Verbose Logging

            if (ShowHiddenSettings)
            {
                VerboseLogging = GUILayout.Toggle(VerboseLogging, "Verbose Logging");
                ExtremelyVerboseLogging = GUILayout.Toggle(ExtremelyVerboseLogging, "Extremely Verbose Logging");
                DisableDetourChecks = GUILayout.Toggle(DisableDetourChecks, "Disable Harmony Detour Checks");
            }

            #endregion

            #endregion
        }

        public void OnChange()
        {
            // yup
        }

        public override void Save(UnityModManager.ModEntry modEntry)
        {
            Save(this, modEntry);
        }
    }
}
