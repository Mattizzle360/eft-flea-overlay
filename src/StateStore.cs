using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace TarkovOverlay
{
    public static class StateStore
    {
        private static string GetStatePath()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string dir = Path.Combine(appData, "TarkovFleaOverlay");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return Path.Combine(dir, "state.json");
        }

        public static OverlayState Load()
        {
            try
            {
                string path = GetStatePath();
                if (File.Exists(path))
                {
                    string json = File.ReadAllText(path);
                    JavaScriptSerializer serializer = new JavaScriptSerializer();
                    OverlayState loaded = serializer.Deserialize<OverlayState>(json);
                    if (loaded != null)
                    {
                        if (loaded.Opacity < 0.30 || loaded.Opacity > 1.0) loaded.Opacity = 0.92;
                        if (loaded.Width < 320) loaded.Width = 400;
                        if (loaded.Height < 260) loaded.Height = 460;
                        if (loaded.GameMode != "regular" && loaded.GameMode != "pve") loaded.GameMode = "regular";
                        if (loaded.HighlightPerSlotThreshold < 1000) loaded.HighlightPerSlotThreshold = 20000;
                        if (loaded.RecentSearches == null) loaded.RecentSearches = new List<string>();
                        return loaded;
                    }
                }
            }
            catch
            {
                // Fallback to default state
            }

            return new OverlayState();
        }

        public static void Save(OverlayState state)
        {
            try
            {
                string path = GetStatePath();
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                string json = serializer.Serialize(state);
                File.WriteAllText(path, json);
            }
            catch
            {
                // Ignore transient I/O errors
            }
        }
    }
}
