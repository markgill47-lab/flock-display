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

    /// <summary>
    /// An invisible point that acts on every boid within its reach: an attractor, a repeller or a breaker.
    /// It swings along each axis on its own sine.
    /// </summary>
    [Serializable]
    public sealed class FieldPoint
    {
        /// <summary>Peak acceleration, always positive. The kind of point decides the direction.</summary>
        public float strength;
        /// <summary>Reach as a fraction of the smallest world radius.</summary>
        public float radius;
        /// <summary>Seconds per full swing, per axis.</summary>
        public Vector3 period;
        /// <summary>Starting phase per axis, in turns (0 to 1).</summary>
        public Vector3 phase;
        /// <summary>Breakers only: seconds to travel from one waypoint to the next.</summary>
        public float legSeconds;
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
        // The pools always hold the most points of each kind the options panel can switch on.
        // The counts say how many of each a run starts with. All may be null or zero in old run records.
        public FieldPoint[] attractors;
        public FieldPoint[] repellers;
        public FieldPoint[] breakers;
        public int attractorCount;
        public int repellerCount;
        public int breakerCount;
        public float fieldPointTravel;
        public float fieldPointShell;
        /// <summary>The options panel multipliers this run started from. Null in old run records.</summary>
        public LiveSettings optionDefaults;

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
        ///  3. one rotation of the hue wheel. It is always drawn, and only used when ranges.speciesHues is empty
        ///     (base hues are then evenly spaced and rotated). Otherwise the hues come from that list.
        ///  4. for each species in order: perceptionRadius, separationRadius, minSpeed, maxSpeed, maxForce,
        ///     visionCosine, separationWeight, cohesionWeight, alignmentWeight
        ///  5. the affinity matrix, row by row (a outer, b inner). A same-species entry is one draw.
        ///     A cross-species entry is two draws: the magnitude, then the sign.
        ///  6. the alignment matrix, row by row
        ///  7. the starting counts: attractors, repellers, breakers
        ///  8. the attractor pool, then the repeller pool, each point: radius, strength,
        ///     the period on x, y, z, the phase on x, y, z
        ///  9. the breaker pool, each point: radius, strength, leg seconds, the period on x, y, z, the phase on x, y, z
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
                    baseHue = ranges.speciesHues != null && ranges.speciesHues.Length > 0
                        ? Mathf.Repeat(ranges.speciesHues[i % ranges.speciesHues.Length], 1f)
                        : Mathf.Repeat(hueRotation + (float)i / n, 1f),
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
            // A cross-species pair draws a magnitude, then a sign.
            for (int a = 0; a < n; a++)
            {
                for (int b = 0; b < n; b++)
                {
                    if (a == b)
                    {
                        rules.affinity[a * n + b] = rng.Range(ranges.affinitySame);
                    }
                    else
                    {
                        float magnitude = rng.Range(ranges.affinityOtherMagnitude);
                        bool attract = rng.NextFloat() < ranges.affinityOtherAttractChance;
                        rules.affinity[a * n + b] = attract ? magnitude : -magnitude;
                    }
                }
            }

            // 6
            for (int a = 0; a < n; a++)
                for (int b = 0; b < n; b++)
                    rules.alignment[a * n + b] = rng.Range(a == b ? ranges.alignmentSame : ranges.alignmentOther);

            // 7
            rules.attractorCount = rng.Range(ranges.attractorCount);
            rules.repellerCount = rng.Range(ranges.repellerCount);
            rules.breakerCount = rng.Range(ranges.breakerCount);
            rules.fieldPointTravel = ranges.fieldPointTravel;
            rules.fieldPointShell = ranges.fieldPointShell;
            rules.optionDefaults = ranges.optionDefaults;

            // 8
            rules.attractors = RollPool(ref rng, ranges, FlockSim.MaxAttractors, false);
            rules.repellers = RollPool(ref rng, ranges, FlockSim.MaxRepellers, false);

            // 9
            rules.breakers = RollPool(ref rng, ranges, FlockSim.MaxBreakers, true);

            return rules;
        }

        static FieldPoint[] RollPool(ref SeededRandom rng, Ranges ranges, int size, bool breaker)
        {
            var pool = new FieldPoint[size];
            for (int i = 0; i < size; i++)
            {
                var point = new FieldPoint();
                point.radius = rng.Range(breaker ? ranges.breakerRadius : ranges.fieldPointRadius);
                point.strength = rng.Range(breaker ? ranges.breakerStrength : ranges.fieldPointStrength);
                if (breaker) point.legSeconds = rng.Range(ranges.breakerLegSeconds);
                point.period.x = rng.Range(ranges.fieldPointPeriodSeconds);
                point.period.y = rng.Range(ranges.fieldPointPeriodSeconds);
                point.period.z = rng.Range(ranges.fieldPointPeriodSeconds);
                point.phase.x = rng.NextFloat();
                point.phase.y = rng.NextFloat();
                point.phase.z = rng.NextFloat();
                pool[i] = point;
            }
            return pool;
        }
    }
}
