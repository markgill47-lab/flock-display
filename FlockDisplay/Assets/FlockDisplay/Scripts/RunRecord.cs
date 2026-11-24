using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace FlockDisplay
{
    /// <summary>Written once at launch to runs/&lt;timestamp&gt;_&lt;seed&gt;.json under Application.persistentDataPath.</summary>
    [Serializable]
    public sealed class RunRecord
    {
        public uint seed;
        public string launchTimestampUtc;
        public string applicationVersion;
        public string unityVersion;
        public string gpuName;
        public int boidCount;
        /// <summary>"command line", "calibration", "calibration cache" or "editor".</summary>
        public string boidCountSource;
        public string rangesHash;
        public Vector3 worldRadii;
        public int[] population;
        public FlockRules rules;

        public static string Directory => Path.Combine(Application.persistentDataPath, "runs");

        public static string PathFor(DateTime launchUtc, uint seed) =>
            Path.Combine(Directory, launchUtc.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + seed + ".json");

        /// <summary>Loads the record of an earlier launch, or returns null.</summary>
        public static RunRecord TryLoad(DateTime launchUtc, uint seed, out string path)
        {
            path = PathFor(launchUtc, seed);
            try
            {
                if (!File.Exists(path)) return null;
                var record = JsonUtility.FromJson<RunRecord>(File.ReadAllText(path));
                return record != null && record.seed == seed ? record : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public string Write()
        {
            System.IO.Directory.CreateDirectory(Directory);
            DateTime launch = DateTime.Parse(launchTimestampUtc, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            string path = PathFor(launch, seed);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonUtility.ToJson(this, true));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
            return path;
        }
    }
}
