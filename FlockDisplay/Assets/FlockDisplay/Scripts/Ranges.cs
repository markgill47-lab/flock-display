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
        public FloatRange affinityOther = new FloatRange(-1f, 1f);
        public FloatRange alignmentSame = new FloatRange(0.5f, 1f);
        public FloatRange alignmentOther = new FloatRange(0f, 0.5f);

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
            ranges.density = Mathf.Max(ranges.density, 1e-4f);
            return ranges;
        }
    }
}
