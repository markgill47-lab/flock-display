using System;
using UnityEngine;

namespace FlockDisplay
{
    [Serializable]
    public sealed class SpeciesRules
    {
        public float populationShare;
        public float baseHue;
        public float perceptionRadius;
        public float separationRadius;
        public float minSpeed;
        public float maxSpeed;
        public float maxForce;
        public float visionCosine;
        public float separationWeight;
        public float cohesionWeight;
        public float alignmentWeight;
    }

    /// <summary>Every rule of one run. Rolled once at launch and never changed afterwards.</summary>
    [Serializable]
    public sealed class FlockRules
    {
        public int speciesCount;
        public SpeciesRules[] species;
        /// <summary>Row-major, speciesCount x speciesCount: affinity[a * speciesCount + b] is how a responds to b.</summary>
        public float[] affinity;
        public float[] alignment;
        public float noiseAmplitude;
        public float boundsStrength;
        public float density;

        public float MaxPerceptionRadius
        {
            get
            {
                float max = 0f;
                for (int i = 0; i < speciesCount; i++) max = Mathf.Max(max, species[i].perceptionRadius);
                return max;
            }
        }
    }

    /// <summary>
    /// Small deterministic generator (a 32-bit Weyl sequence through the murmur3 finalizer).
    /// Self-contained so the same seed gives the same sequence on every runtime and platform.
    /// </summary>
    public struct SeededRandom
    {
        uint state;

        public SeededRandom(uint seed) { state = seed; }

        public uint NextUInt()
        {
            state += 0x9E3779B9u;
            uint z = state;
            z ^= z >> 16; z *= 0x85EBCA6Bu;
            z ^= z >> 13; z *= 0xC2B2AE35u;
            z ^= z >> 16;
            return z;
        }

        /// <summary>Uniform in [0, 1).</summary>
        public float NextFloat() => (NextUInt() >> 8) * (1f / 16777216f);

        public float Range(FloatRange r) => r.min + (r.max - r.min) * NextFloat();

        /// <summary>Uniform integer, both ends inclusive.</summary>
        public int Range(IntRange r)
        {
            int span = r.max - r.min + 1;
            return r.min + Mathf.Min((int)(NextFloat() * span), span - 1);
        }
    }

    public static class LaunchRoll
    {
        /// <summary>
        /// Rolls every rule from one seed. The draw order below is fixed. Changing it changes every existing seed.
        ///
        ///  1. speciesCount
        ///  2. one population weight per species (shares = minimum share + the rest in proportion to the weights)
        ///  3. one rotation of the hue wheel (base hues are evenly spaced, then rotated)
        ///  4. for each species in order: perceptionRadius, separationRadius, minSpeed, maxSpeed, maxForce,
        ///     visionCosine, separationWeight, cohesionWeight, alignmentWeight
        ///  5. the affinity matrix, row by row (a outer, b inner)
        ///  6. the alignment matrix, row by row
        /// </summary>
        public static FlockRules Roll(uint seed, Ranges ranges)
        {
            var rng = new SeededRandom(seed);

            // 1
            int n = rng.Range(ranges.speciesCount);

            var rules = new FlockRules
            {
                speciesCount = n,
                species = new SpeciesRules[n],
                affinity = new float[n * n],
                alignment = new float[n * n],
                noiseAmplitude = ranges.noiseAmplitude,
                boundsStrength = ranges.boundsStrength,
                density = ranges.density,
            };

            // 2
            var weights = new float[n];
            float weightSum = 0f;
            for (int i = 0; i < n; i++)
            {
                weights[i] = rng.NextFloat() + 1e-6f;
                weightSum += weights[i];
            }
            float minShare = Mathf.Clamp(ranges.minPopulationShare, 0f, 1f / n);
            float free = 1f - n * minShare;

            // 3
            float hueRotation = rng.NextFloat();

            // 4
            for (int i = 0; i < n; i++)
            {
                rules.species[i] = new SpeciesRules
                {
                    populationShare = minShare + free * weights[i] / weightSum,
                    baseHue = Mathf.Repeat(hueRotation + (float)i / n, 1f),
                    perceptionRadius = rng.Range(ranges.perceptionRadius),
                    separationRadius = rng.Range(ranges.separationRadius),
                    minSpeed = rng.Range(ranges.minSpeed),
                    maxSpeed = rng.Range(ranges.maxSpeed),
                    maxForce = rng.Range(ranges.maxForce),
                    visionCosine = rng.Range(ranges.visionCosine),
                    separationWeight = rng.Range(ranges.separationWeight),
                    cohesionWeight = rng.Range(ranges.cohesionWeight),
                    alignmentWeight = rng.Range(ranges.alignmentWeight),
                };
            }

            // 5: asymmetric, every ordered pair is rolled independently.
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    rules.affinity[a * n + b] = rng.Range(a == b ? ranges.affinitySame : ranges.affinityOther);

            // 6
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    rules.alignment[a * n + b] = rng.Range(a == b ? ranges.alignmentSame : ranges.alignmentOther);

            return rules;
        }
    }
}
