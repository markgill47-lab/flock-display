using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace FlockDisplay
{
    [Serializable]
    public struct FloatRange
    {
        public float min;
        public float max;
        public FloatRange(float min, float max) { this.min = min; this.max = max; }
    }

    [Serializable]
    public struct IntRange
    {
        public int min;
        public int max;
        public IntRange(int min, int max) { this.min = min; this.max = max; }
    }

    /// <summary>
    /// The ranges the launch roll draws from, read from StreamingAssets/ranges.json.
    /// The field initializers are the fallback when the file is missing or omits a value.
    /// </summary>
    [Serializable]
    public sealed class Ranges
    {
        public const string FileName = "ranges.json";

        public IntRange speciesCount = new IntRange(3, 6);
        public float minPopulationShare = 0.08f;
        /// <summary>
        /// Base hue of each species, 0 to 1 around the color wheel (0 red, 0.333 green, 0.667 blue).
        /// Species beyond the end of the list reuse it from the start. An empty list spreads the species
        /// evenly around the wheel from a rolled starting hue.
        /// </summary>
        public float[] speciesHues = { 0f, 0.667f, 0.333f };

        public FloatRange perceptionRadius = new FloatRange(2f, 5f);
        public FloatRange separationRadius = new FloatRange(0.5f, 1.5f);
        public FloatRange minSpeed = new FloatRange(3f, 6f);
        public FloatRange maxSpeed = new FloatRange(8f, 14f);
        public FloatRange maxForce = new FloatRange(10f, 30f);
        public FloatRange visionCosine = new FloatRange(-1f, 0f);
        public FloatRange separationWeight = new FloatRange(1f, 3f);
        public FloatRange cohesionWeight = new FloatRange(0.5f, 2f);
        public FloatRange alignmentWeight = new FloatRange(0.5f, 2f);

        public FloatRange affinitySame = new FloatRange(0.4f, 1f);
        // Cross-species affinity is a magnitude with a random sign, so no pair rolls near zero:
        // every ordered pair is clearly an attraction or a repulsion.
        public FloatRange affinityOtherMagnitude = new FloatRange(0.5f, 1f);
        public float affinityOtherAttractChance = 0.5f;
        public FloatRange alignmentSame = new FloatRange(0.5f, 1f);
        public FloatRange alignmentOther = new FloatRange(0f, 0.5f);

        // Field points: invisible attractors and repellers that drift slowly through the world.
        // These are the counts a run starts with. The options panel can change them while it runs.
        public IntRange attractorCount = new IntRange(1, 3);
        public IntRange repellerCount = new IntRange(1, 2);
        public IntRange breakerCount = new IntRange(1, 1);
        /// <summary>Reach of a point, as a fraction of the smallest world radius.</summary>
        public FloatRange fieldPointRadius = new FloatRange(0.08f, 0.45f);
        /// <summary>Peak acceleration. It competes with the flocking forces under the maxForce of each species.</summary>
        public FloatRange fieldPointStrength = new FloatRange(8f, 20f);
        /// <summary>
        /// Inner radius of an attractor as a fraction of its reach. Boids are pulled onto a shell at this
        /// radius and pushed out from inside it. 0 pulls them all the way to the center.
        /// </summary>
        public float fieldPointShell = 0f;
        /// <summary>Seconds for one full swing along an axis. Each axis rolls its own.</summary>
        public FloatRange fieldPointPeriodSeconds = new FloatRange(600f, 1800f);
        /// <summary>How far a point swings from the center, as a fraction of each world radius.</summary>
        public float fieldPointTravel = 0.55f;

        // A breaker is a strong repeller that sweeps through the attractors without stopping and scatters
        // whatever has collected there.
        public FloatRange breakerRadius = new FloatRange(0.35f, 0.5f);
        public FloatRange breakerStrength = new FloatRange(60f, 100f);
        /// <summary>Seconds the breaker takes to travel from one stop to the next.</summary>
        public FloatRange breakerLegSeconds = new FloatRange(30f, 75f);

        /// <summary>
        /// The multipliers the options panel starts from and resets to. The counts in here are not used:
        /// the starting counts come from attractorCount, repellerCount and breakerCount above.
        /// </summary>
        public LiveSettings optionDefaults = new LiveSettings();

        // Fixed, not rolled.
        public float noiseAmplitude = 0.5f;
        public float boundsStrength = 20f;
        public float density = 0.05f;

        /// <summary>Loads ranges.json. <paramref name="hash"/> is the SHA-256 of the file bytes, or "missing".</summary>
        public static Ranges Load(out string hash)
        {
            var ranges = new Ranges();
            string path = Path.Combine(Application.streamingAssetsPath, FileName);
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                using (var sha = SHA256.Create())
                {
                    byte[] digest = sha.ComputeHash(bytes);
                    var sb = new StringBuilder(digest.Length * 2);
                    foreach (byte b in digest) sb.Append(b.ToString("x2"));
                    hash = sb.ToString();
                }
                JsonUtility.FromJsonOverwrite(Encoding.UTF8.GetString(bytes), ranges);
            }
            catch (Exception e)
            {
                hash = "missing";
                Debug.LogError($"Flock Display: could not read {path}, using built-in ranges. {e.Message}");
            }

            ranges.speciesCount.min = Mathf.Clamp(ranges.speciesCount.min, 1, FlockSim.MaxSpecies);
            ranges.speciesCount.max = Mathf.Clamp(ranges.speciesCount.max, ranges.speciesCount.min, FlockSim.MaxSpecies);
            ClampCount(ref ranges.attractorCount, FlockSim.MaxAttractors);
            ClampCount(ref ranges.repellerCount, FlockSim.MaxRepellers);
            ClampCount(ref ranges.breakerCount, FlockSim.MaxBreakers);
            ranges.fieldPointPeriodSeconds.min = Mathf.Max(ranges.fieldPointPeriodSeconds.min, 1f);
            ranges.fieldPointPeriodSeconds.max = Mathf.Max(ranges.fieldPointPeriodSeconds.max, ranges.fieldPointPeriodSeconds.min);
            ranges.breakerLegSeconds.min = Mathf.Max(ranges.breakerLegSeconds.min, 1f);
            ranges.breakerLegSeconds.max = Mathf.Max(ranges.breakerLegSeconds.max, ranges.breakerLegSeconds.min);
            ranges.fieldPointShell = Mathf.Clamp(ranges.fieldPointShell, 0f, 0.9f);
            if (ranges.optionDefaults == null) ranges.optionDefaults = new LiveSettings();
            ranges.optionDefaults.Clamp();
            ranges.density = Mathf.Max(ranges.density, 1e-4f);
            return ranges;
        }

        static void ClampCount(ref IntRange range, int max)
        {
            range.min = Mathf.Clamp(range.min, 0, max);
            range.max = Mathf.Clamp(range.max, range.min, max);
        }
    }
}
