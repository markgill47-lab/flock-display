using System;
using System.IO;
using UnityEngine;

namespace FlockDisplay
{
    /// <summary>
    /// What the options panel can change while a run is going. The counts say how many points of each
    /// kind are active (taken from the front of the pools the launch roll made). Every other value is a
    /// multiplier on what the roll gave, so the points keep their different sizes and strengths.
    /// Stored in settings.json under Application.persistentDataPath. While that file exists it applies to
    /// every run. Without it, a run starts with the rolled counts and the optionDefaults of ranges.json.
    /// </summary>
    [Serializable]
    public sealed class LiveSettings
    {
        public const float MinRadius = 0.25f, MaxRadius = 3f;
        public const float MinStrength = 0f, MaxStrength = 3f;
        public const float MinSpeed = 0f, MaxSpeed = 5f;
        public const float MinBoidSpeed = 0.25f, MaxBoidSpeed = 3f;
        public const float MinBoidSize = 0.25f, MaxBoidSize = 4f;

        public int attractorCount;
        public float attractorRadius = 1f;
        public float attractorStrength = 1f;
        public float attractorSpeed = 1f;

        public int repellerCount;
        public float repellerRadius = 1f;
        public float repellerStrength = 1f;
        public float repellerSpeed = 1f;

        public int breakerCount;
        public float breakerRadius = 1f;
        public float breakerStrength = 1f;
        public float breakerSpeed = 1f;

        public float boidSpeed = 1f;
        /// <summary>Each boid draws at a fixed size between these two multipliers of the base size.</summary>
        public float boidSizeMin = 1.16f;
        public float boidSizeMax = 3.09f;

        /// <summary>Bloom intensity of the HDRP volume, 0 to 1. Not a multiplier.</summary>
        public float bloom = 0.3f;

        public static string FilePath => Path.Combine(Application.persistentDataPath, "settings.json");

        /// <summary>The settings a run has when nobody has touched the panel.</summary>
        public static LiveSettings FromRules(FlockRules rules)
        {
            var settings = new LiveSettings();
            settings.ResetTo(rules);
            return settings;
        }

        public void ResetTo(FlockRules rules)
        {
            attractorCount = rules.attractorCount;
            repellerCount = rules.repellerCount;
            breakerCount = rules.breakerCount;
            // The multipliers start from optionDefaults in ranges.json. Its counts are not used.
            LiveSettings d = rules.optionDefaults ?? new LiveSettings();
            attractorRadius = d.attractorRadius; attractorStrength = d.attractorStrength; attractorSpeed = d.attractorSpeed;
            repellerRadius = d.repellerRadius; repellerStrength = d.repellerStrength; repellerSpeed = d.repellerSpeed;
            breakerRadius = d.breakerRadius; breakerStrength = d.breakerStrength; breakerSpeed = d.breakerSpeed;
            boidSpeed = d.boidSpeed;
            boidSizeMin = d.boidSizeMin;
            boidSizeMax = d.boidSizeMax;
            bloom = d.bloom;
            Clamp();
        }

        public void Clamp()
        {
            attractorCount = Mathf.Clamp(attractorCount, 0, FlockSim.MaxAttractors);
            repellerCount = Mathf.Clamp(repellerCount, 0, FlockSim.MaxRepellers);
            breakerCount = Mathf.Clamp(breakerCount, 0, FlockSim.MaxBreakers);
            attractorRadius = Mathf.Clamp(attractorRadius, MinRadius, MaxRadius);
            repellerRadius = Mathf.Clamp(repellerRadius, MinRadius, MaxRadius);
            breakerRadius = Mathf.Clamp(breakerRadius, MinRadius, MaxRadius);
            attractorStrength = Mathf.Clamp(attractorStrength, MinStrength, MaxStrength);
            repellerStrength = Mathf.Clamp(repellerStrength, MinStrength, MaxStrength);
            breakerStrength = Mathf.Clamp(breakerStrength, MinStrength, MaxStrength);
            attractorSpeed = Mathf.Clamp(attractorSpeed, MinSpeed, MaxSpeed);
            repellerSpeed = Mathf.Clamp(repellerSpeed, MinSpeed, MaxSpeed);
            breakerSpeed = Mathf.Clamp(breakerSpeed, MinSpeed, MaxSpeed);
            boidSpeed = Mathf.Clamp(boidSpeed, MinBoidSpeed, MaxBoidSpeed);
            boidSizeMin = Mathf.Clamp(boidSizeMin, MinBoidSize, MaxBoidSize);
            boidSizeMax = Mathf.Clamp(boidSizeMax, MinBoidSize, MaxBoidSize);
            bloom = Mathf.Clamp01(bloom);
        }

        /// <summary>Null when there is no saved file or it cannot be read.</summary>
        public static LiveSettings TryLoad()
        {
            try
            {
                if (!File.Exists(FilePath)) return null;
                var settings = JsonUtility.FromJson<LiveSettings>(File.ReadAllText(FilePath));
                if (settings == null) return null;
                settings.Clamp();
                return settings;
            }
            catch (Exception e)
            {
                Debug.LogWarning("Flock Display: ignoring unreadable settings.json. " + e.Message);
                return null;
            }
        }

        public void Save()
        {
            try
            {
                string temp = FilePath + ".tmp";
                File.WriteAllText(temp, JsonUtility.ToJson(this, true));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(temp, FilePath);
            }
            catch (Exception e)
            {
                Debug.LogWarning("Flock Display: could not save settings.json. " + e.Message);
            }
        }

        public static void DeleteSaved()
        {
            try { if (File.Exists(FilePath)) File.Delete(FilePath); }
            catch (Exception e) { Debug.LogWarning("Flock Display: could not delete settings.json. " + e.Message); }
        }
    }
}
