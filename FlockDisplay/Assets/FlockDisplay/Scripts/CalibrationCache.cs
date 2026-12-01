using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FlockDisplay
{
    [Serializable]
    public sealed class CalibrationEntry
    {
        public string gpuName;
        public string rangesHash;
        public int boidCount;
        public string timestampUtc;
        public string resolution;
        public int[] testedCounts;
        public float[] medianMs;
    }

    /// <summary>Calibration results keyed by GPU name, stored in calibration.json under Application.persistentDataPath.</summary>
    [Serializable]
    public sealed class CalibrationCache
    {
        public List<CalibrationEntry> entries = new List<CalibrationEntry>();

        public static string FilePath => Path.Combine(Application.persistentDataPath, "calibration.json");

        public static CalibrationCache Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    var cache = JsonUtility.FromJson<CalibrationCache>(File.ReadAllText(FilePath));
                    if (cache != null && cache.entries != null) return cache;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("Flock Display: ignoring unreadable calibration cache. " + e.Message);
            }
            return new CalibrationCache();
        }

        /// <summary>
        /// The ranges change the cost of a step (a larger perception radius means more neighbors),
        /// so an entry measured with a different ranges.json does not count.
        /// </summary>
        public CalibrationEntry Find(string gpuName, string rangesHash)
        {
            foreach (CalibrationEntry entry in entries)
                if (entry.gpuName == gpuName && entry.rangesHash == rangesHash && entry.boidCount > 0) return entry;
            return null;
        }

        public void Store(CalibrationEntry entry)
        {
            entries.RemoveAll(e => e.gpuName == entry.gpuName);
            entries.Add(entry);
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(this, true));
            if (File.Exists(FilePath)) File.Delete(FilePath);
            File.Move(temp, FilePath);
        }
    }
}
