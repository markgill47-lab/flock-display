using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace FlockDisplay
{
    /// <summary>
    /// One GPU simulation: the buffers for a fixed boid count and a fixed set of rules.
    /// Everything is allocated in the constructor. Step makes no managed allocations.
    /// Only one FlockSim may be live at a time, because the uniforms sit on the shared ComputeShader.
    /// </summary>
    public sealed class FlockSim : IDisposable
    {
        public const int MaxSpecies = 8;
        public const int MaxAttractors = 4;
        public const int MaxRepellers = 4;
        public const int MaxBreakers = 2;
        const int MaxFieldSlots = MaxAttractors + MaxRepellers + MaxBreakers;
        const double StepSeconds = 1.0 / 60.0;
        const int ScanBlock = 64;
        const int ScanTopMax = 2048;

        [StructLayout(LayoutKind.Sequential)]
        struct Boid
        {
            public Vector3 position;
            public uint species;
            public Vector3 velocity;
            public uint pad;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SpeciesParams
        {
            public float perceptionRadius;
            public float separationRadius;
            public float minSpeed;
            public float maxSpeed;
            public float maxForce;
            public float visionCosine;
            public float separationWeight;
            public float cohesionWeight;
            public float alignmentWeight;
            public float baseHue;
            public uint populationEnd;
            public uint pad;
        }

        public int BoidCount { get; }
        public int CellCount { get; }
        public Vector3 Radii { get; }
        public int[] Population { get; }

        readonly ComputeShader cs;
        // Field slots, rebuilt every step from the settings: attractors first, then repellers, then breakers.
        readonly FieldPoint[] attractors, repellers, breakers;
        readonly float fieldTravel, minRadius;
        // xyz = position, w = reach. Refilled every step, never reallocated.
        readonly Vector4[] fieldPositions = new Vector4[MaxFieldSlots];
        readonly Vector4[] fieldStrengths = new Vector4[MaxFieldSlots];
        int fieldSlots, activeAttractors, activeRepellers;
        // Each kind of point moves on its own clock, so its speed can change without a jump.
        double attractorClock, repellerClock, breakerClock;
        bool clocksStarted;

        /// <summary>Read every step. The options panel changes this object in place.</summary>
        public LiveSettings Settings;

        GraphicsBuffer boidsA, boidsB, cellCounts, cellOffsets, scanScratch, speciesBuffer, affinityBuffer, alignmentBuffer;

        readonly int kInit, kClear, kCount, kScanCells, kScanLevel, kScanTop, kAddOffsets, kScatter, kSteer;
        readonly int boidGroups, cellGroups, scanCellGroups;

        // Prefix sum hierarchy: level l holds the block sums of level l-1 (level -1 is the cells).
        readonly int levelCount;
        readonly int[] levelOffset = new int[4];
        readonly int[] levelSize = new int[4];

        static readonly int IdBoidsA = Shader.PropertyToID("_BoidsA");
        static readonly int IdBoidsB = Shader.PropertyToID("_BoidsB");
        static readonly int IdCellCounts = Shader.PropertyToID("_CellCounts");
        static readonly int IdCellOffsets = Shader.PropertyToID("_CellOffsets");
        static readonly int IdScanScratch = Shader.PropertyToID("_ScanScratch");
        static readonly int IdSpecies = Shader.PropertyToID("_Species");
        static readonly int IdAffinity = Shader.PropertyToID("_Affinity");
        static readonly int IdAlignment = Shader.PropertyToID("_Alignment");
        static readonly int IdBoids = Shader.PropertyToID("_Boids");
        static readonly int IdFrameIndex = Shader.PropertyToID("_FrameIndex");
        static readonly int IdFieldPositions = Shader.PropertyToID("_FieldPositions");
        static readonly int IdFieldStrengths = Shader.PropertyToID("_FieldStrengths");
        static readonly int IdFieldCount = Shader.PropertyToID("_FieldCount");
        static readonly int IdSpeedScale = Shader.PropertyToID("_SpeedScale");
        static readonly int IdAffinitySame = Shader.PropertyToID("_AffinitySame");
        static readonly int IdAffinityOther = Shader.PropertyToID("_AffinityOther");
        static readonly int IdScanSrcOffset = Shader.PropertyToID("_ScanSrcOffset");
        static readonly int IdScanSrcCount = Shader.PropertyToID("_ScanSrcCount");
        static readonly int IdScanDstOffset = Shader.PropertyToID("_ScanDstOffset");

        /// <summary>World radii for a boid count at constant density, in the ratio 1.6 : 1 : 1.</summary>
        public static Vector3 WorldRadii(int boidCount, float density)
        {
            double volume = boidCount / (double)density;
            float ry = (float)Math.Pow(3.0 * volume / (4.0 * Math.PI * 1.6), 1.0 / 3.0);
            return new Vector3(1.6f * ry, ry, ry);
        }

        /// <summary>The current boid state, for the renderer and for checkpoints.</summary>
        public GraphicsBuffer BoidsBuffer => boidsA;

        /// <param name="initialState">Raw boid data from a checkpoint. When absent, the state is derived from the seed.</param>
        public FlockSim(ComputeShader shader, FlockRules rules, int boidCount, uint seed, int maxSamplesPerCell,
                        Unity.Collections.NativeArray<byte> initialState = default)
        {
            cs = shader;
            BoidCount = boidCount;
            int n = rules.speciesCount;

            // Population: shares to whole boids, the last species takes the rounding remainder.
            Population = new int[n];
            var species = new SpeciesParams[MaxSpecies];
            int assigned = 0;
            for (int i = 0; i < n; i++)
            {
                SpeciesRules r = rules.species[i];
                int count = i == n - 1 ? boidCount - assigned : Mathf.FloorToInt(r.populationShare * boidCount);
                Population[i] = count;
                assigned += count;
                species[i] = new SpeciesParams
                {
                    perceptionRadius = r.perceptionRadius,
                    separationRadius = r.separationRadius,
                    minSpeed = r.minSpeed,
                    maxSpeed = r.maxSpeed,
                    maxForce = r.maxForce,
                    visionCosine = r.visionCosine,
                    separationWeight = r.separationWeight,
                    cohesionWeight = r.cohesionWeight,
                    alignmentWeight = r.alignmentWeight,
                    baseHue = r.baseHue,
                    populationEnd = (uint)assigned,
                };
            }

            // The GPU matrices are always 8 x 8.
            var affinity = new float[MaxSpecies * MaxSpecies];
            var alignment = new float[MaxSpecies * MaxSpecies];
            for (int a = 0; a < n; a++)
            {
                for (int b = 0; b < n; b++)
                {
                    affinity[a * MaxSpecies + b] = rules.affinity[a * n + b];
                    alignment[a * MaxSpecies + b] = rules.alignment[a * n + b];
                }
            }

            Radii = WorldRadii(boidCount, rules.density);

            attractors = Pool(rules.attractors, MaxAttractors);
            repellers = Pool(rules.repellers, MaxRepellers);
            breakers = Pool(rules.breakers, MaxBreakers);
            fieldTravel = rules.fieldPointTravel;
            minRadius = Mathf.Min(Radii.x, Radii.y, Radii.z);
            Settings = LiveSettings.FromRules(rules);

            // Grid: cell size is the largest perception radius. Bounding box of the ellipsoid plus one cell of padding.
            float cellSize = rules.MaxPerceptionRadius;
            int gx = Mathf.CeilToInt(2f * Radii.x / cellSize) + 2;
            int gy = Mathf.CeilToInt(2f * Radii.y / cellSize) + 2;
            int gz = Mathf.CeilToInt(2f * Radii.z / cellSize) + 2;
            CellCount = gx * gy * gz;
            Vector3 gridMin = -0.5f * cellSize * new Vector3(gx, gy, gz);

            int size = CellCount, offset = 0;
            do
            {
                size = (size + ScanBlock - 1) / ScanBlock;
                levelOffset[levelCount] = offset;
                levelSize[levelCount] = size;
                offset += size;
                levelCount++;
            } while (size > ScanTopMax && levelCount < 4);
            if (size > ScanTopMax)
                throw new InvalidOperationException("Grid is too large for the prefix sum hierarchy.");

            boidsA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, boidCount, Marshal.SizeOf<Boid>());
            boidsB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, boidCount, Marshal.SizeOf<Boid>());
            cellCounts = new GraphicsBuffer(GraphicsBuffer.Target.Structured, CellCount, sizeof(uint));
            cellOffsets = new GraphicsBuffer(GraphicsBuffer.Target.Structured, CellCount, sizeof(uint));
            scanScratch = new GraphicsBuffer(GraphicsBuffer.Target.Structured, offset, sizeof(uint));
            speciesBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxSpecies, Marshal.SizeOf<SpeciesParams>());
            affinityBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxSpecies * MaxSpecies, sizeof(float));
            alignmentBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, MaxSpecies * MaxSpecies, sizeof(float));
            speciesBuffer.SetData(species);
            affinityBuffer.SetData(affinity);
            alignmentBuffer.SetData(alignment);

            kInit = cs.FindKernel("InitBoids");
            kClear = cs.FindKernel("ClearCounts");
            kCount = cs.FindKernel("CountBoids");
            kScanCells = cs.FindKernel("ScanCells");
            kScanLevel = cs.FindKernel("ScanLevel");
            kScanTop = cs.FindKernel("ScanTop");
            kAddOffsets = cs.FindKernel("AddOffsets");
            kScatter = cs.FindKernel("Scatter");
            kSteer = cs.FindKernel("Steer");

            // Uniforms that never change for the life of this simulation.
            cs.SetInt("_BoidCount", boidCount);
            cs.SetInt("_CellCount", CellCount);
            cs.SetInt("_SpeciesCount", n);
            cs.SetInt("_Seed", unchecked((int)seed));
            cs.SetInt("_MaxSamplesPerCell", maxSamplesPerCell);
            cs.SetInts("_GridDims", gx, gy, gz);
            cs.SetVector("_GridMin", gridMin);
            cs.SetFloat("_InvCellSize", 1f / cellSize);
            cs.SetVector("_Radii", Radii);
            cs.SetFloat("_BoundsStrength", rules.boundsStrength);
            cs.SetFloat("_NoiseAmplitude", rules.noiseAmplitude);
            cs.SetInts("_LevelOffsets", levelOffset);
            cs.SetInt("_LevelCount", levelCount);
            FieldShell = Mathf.Clamp(rules.fieldPointShell, 0f, 0.9f);
            cs.SetFloat("_FieldShell", FieldShell);
            cs.SetInt(IdFieldCount, 0);
            cs.SetFloat(IdSpeedScale, 1f);
            cs.SetFloat(IdAffinitySame, 1f);
            cs.SetFloat(IdAffinityOther, 1f);

            // Buffer bindings persist per kernel.
            cs.SetBuffer(kInit, IdBoidsA, boidsA);
            cs.SetBuffer(kInit, IdSpecies, speciesBuffer);
            cs.SetBuffer(kClear, IdCellCounts, cellCounts);
            cs.SetBuffer(kCount, IdBoidsA, boidsA);
            cs.SetBuffer(kCount, IdCellCounts, cellCounts);
            cs.SetBuffer(kScanCells, IdCellCounts, cellCounts);
            cs.SetBuffer(kScanCells, IdCellOffsets, cellOffsets);
            cs.SetBuffer(kScanCells, IdScanScratch, scanScratch);
            cs.SetBuffer(kScanLevel, IdScanScratch, scanScratch);
            cs.SetBuffer(kScanTop, IdScanScratch, scanScratch);
            cs.SetBuffer(kAddOffsets, IdCellOffsets, cellOffsets);
            cs.SetBuffer(kAddOffsets, IdScanScratch, scanScratch);
            cs.SetBuffer(kScatter, IdBoidsA, boidsA);
            cs.SetBuffer(kScatter, IdBoidsB, boidsB);
            cs.SetBuffer(kScatter, IdCellCounts, cellCounts);
            cs.SetBuffer(kScatter, IdCellOffsets, cellOffsets);
            cs.SetBuffer(kSteer, IdBoidsA, boidsA);
            cs.SetBuffer(kSteer, IdBoidsB, boidsB);
            cs.SetBuffer(kSteer, IdCellOffsets, cellOffsets);
            cs.SetBuffer(kSteer, IdSpecies, speciesBuffer);
            cs.SetBuffer(kSteer, IdAffinity, affinityBuffer);
            cs.SetBuffer(kSteer, IdAlignment, alignmentBuffer);

            boidGroups = (boidCount + 255) / 256;
            cellGroups = (CellCount + 1023) / 1024;
            scanCellGroups = (levelSize[0] + 63) / 64;

            // Initial state: from a checkpoint, or derived from the seed with the GPU hash.
            if (initialState.IsCreated) boidsA.SetData(initialState);
            else cs.Dispatch(kInit, boidGroups, 1, 1);
        }

        /// <summary>Debug only. Writes non-finite values into <paramref name="count"/> boids.</summary>
        public void InjectNonFinite(int count, uint frameIndex)
        {
            int kernel = cs.FindKernel("InjectNonFinite");
            cs.SetInt(IdFrameIndex, unchecked((int)frameIndex));
            cs.SetInt("_InjectCount", count);
            cs.SetBuffer(kernel, IdBoidsA, boidsA);
            cs.Dispatch(kernel, (count + 63) / 64, 1, 1);
        }

        /// <summary>Debug only. Reads the whole buffer back and counts boids with a non-finite component. Allocates.</summary>
        public int CountNonFinite()
        {
            var data = new float[BoidCount * 8];
            boidsA.GetData(data);
            int bad = 0;
            for (int i = 0; i < BoidCount; i++)
            {
                int o = i * 8;
                bool ok = float.IsFinite(data[o]) && float.IsFinite(data[o + 1]) && float.IsFinite(data[o + 2]) &&
                          float.IsFinite(data[o + 4]) && float.IsFinite(data[o + 5]) && float.IsFinite(data[o + 6]);
                if (!ok) bad++;
            }
            return bad;
        }

        /// <summary>Points the draw material at this simulation's buffers.</summary>
        public void Bind(Material material)
        {
            material.SetBuffer(IdBoids, boidsA);
            material.SetBuffer(IdSpecies, speciesBuffer);
        }

        // A pool from an old run record may be missing or short. Missing points are left out.
        static FieldPoint[] Pool(FieldPoint[] source, int max)
        {
            int count = source == null ? 0 : Mathf.Min(source.Length, max);
            var pool = new FieldPoint[count];
            for (int i = 0; i < count; i++) pool[i] = source[i];
            return pool;
        }

        /// <summary>Inner radius of every attractor as a fraction of its reach.</summary>
        public float FieldShell { get; }

        /// <summary>The active points as of the most recent step: attractors, then repellers, then breakers.</summary>
        public int FieldSlotCount => fieldSlots;
        public bool FieldSlotIsBreaker(int slot) => slot >= activeAttractors + activeRepellers;
        public Vector3 FieldSlotPosition(int slot) => fieldPositions[slot];
        public float FieldSlotReach(int slot) => fieldPositions[slot].w;
        /// <summary>Positive attracts, negative repels.</summary>
        public float FieldSlotStrength(int slot) => fieldStrengths[slot].x;

        Vector3 SinePath(FieldPoint point, double seconds)
        {
            return new Vector3(
                fieldTravel * Radii.x * (float)Math.Sin(2.0 * Math.PI * (seconds / point.period.x + point.phase.x)),
                fieldTravel * Radii.y * (float)Math.Sin(2.0 * Math.PI * (seconds / point.period.y + point.phase.y)),
                fieldTravel * Radii.z * (float)Math.Sin(2.0 * Math.PI * (seconds / point.period.z + point.phase.z)));
        }

        void SetSlot(int slot, Vector3 position, float reach, float strength)
        {
            fieldPositions[slot] = new Vector4(position.x, position.y, position.z, Mathf.Max(reach, 1e-3f));
            fieldStrengths[slot].x = strength;
        }

        /// <summary>
        /// A breaker's waypoints are every active attractor in order, then a point on its own sine path.
        /// It sweeps through them on a Catmull-Rom curve at an even pace and never stops on one.
        /// The waypoints keep moving while it travels. A second breaker starts half a lap away.
        /// </summary>
        Vector3 BreakerPosition(int index)
        {
            FieldPoint breaker = breakers[index];
            int stops = activeAttractors + 1;
            double legs = breakerClock / Math.Max(breaker.legSeconds, 1f) + index * stops * 0.5;
            long leg = (long)Math.Floor(legs);
            float u = (float)(legs - leg);
            Vector3 p0 = BreakerStop(breaker, (int)((leg + stops - 1) % stops));
            Vector3 p1 = BreakerStop(breaker, (int)(leg % stops));
            Vector3 p2 = BreakerStop(breaker, (int)((leg + 1) % stops));
            Vector3 p3 = BreakerStop(breaker, (int)((leg + 2) % stops));
            float u2 = u * u, u3 = u2 * u;
            return 0.5f * (2f * p1 + (p2 - p0) * u + (2f * p0 - 5f * p1 + 4f * p2 - p3) * u2 + (3f * p1 - p0 - 3f * p2 + p3) * u3);
        }

        // The attractors fill the first slots, so a waypoint index below their count is a slot index.
        Vector3 BreakerStop(FieldPoint breaker, int stop) =>
            stop < activeAttractors ? (Vector3)fieldPositions[stop] : SinePath(breaker, breakerClock);

        void UpdateFieldPoints(uint frameIndex)
        {
            LiveSettings s = Settings;

            // After a resume the clocks start where they would be had the current speeds applied all along.
            if (!clocksStarted)
            {
                clocksStarted = true;
                double elapsed = frameIndex * StepSeconds;
                attractorClock = elapsed * s.attractorSpeed;
                repellerClock = elapsed * s.repellerSpeed;
                breakerClock = elapsed * s.breakerSpeed;
            }
            else
            {
                attractorClock += StepSeconds * s.attractorSpeed;
                repellerClock += StepSeconds * s.repellerSpeed;
                breakerClock += StepSeconds * s.breakerSpeed;
            }

            activeAttractors = Mathf.Clamp(s.attractorCount, 0, attractors.Length);
            activeRepellers = Mathf.Clamp(s.repellerCount, 0, repellers.Length);
            int activeBreakers = Mathf.Clamp(s.breakerCount, 0, breakers.Length);

            int slot = 0;
            for (int i = 0; i < activeAttractors; i++, slot++)
                SetSlot(slot, SinePath(attractors[i], attractorClock),
                        attractors[i].radius * s.attractorRadius * minRadius, attractors[i].strength * s.attractorStrength);
            for (int i = 0; i < activeRepellers; i++, slot++)
                SetSlot(slot, SinePath(repellers[i], repellerClock),
                        repellers[i].radius * s.repellerRadius * minRadius, -repellers[i].strength * s.repellerStrength);
            for (int i = 0; i < activeBreakers; i++, slot++)
                SetSlot(slot, BreakerPosition(i),
                        breakers[i].radius * s.breakerRadius * minRadius, -breakers[i].strength * s.breakerStrength);
            fieldSlots = slot;

            cs.SetInt(IdFieldCount, fieldSlots);
            cs.SetVectorArray(IdFieldPositions, fieldPositions);
            cs.SetVectorArray(IdFieldStrengths, fieldStrengths);
            cs.SetFloat(IdSpeedScale, s.boidSpeed);
            cs.SetFloat(IdAffinitySame, s.affinitySame);
            cs.SetFloat(IdAffinityOther, s.affinityOther);
        }

        /// <summary>One fixed simulation step (DT = 1/60 in the shader).</summary>
        public void Step(uint frameIndex)
        {
            cs.SetInt(IdFrameIndex, unchecked((int)frameIndex));
            UpdateFieldPoints(frameIndex);

            cs.Dispatch(kClear, cellGroups, 1, 1);
            cs.Dispatch(kCount, boidGroups, 1, 1);

            cs.Dispatch(kScanCells, scanCellGroups, 1, 1);
            for (int l = 0; l < levelCount - 1; l++)
            {
                cs.SetInt(IdScanSrcOffset, levelOffset[l]);
                cs.SetInt(IdScanSrcCount, levelSize[l]);
                cs.SetInt(IdScanDstOffset, levelOffset[l + 1]);
                cs.Dispatch(kScanLevel, (levelSize[l + 1] + 63) / 64, 1, 1);
            }
            cs.SetInt(IdScanSrcOffset, levelOffset[levelCount - 1]);
            cs.SetInt(IdScanSrcCount, levelSize[levelCount - 1]);
            cs.Dispatch(kScanTop, 1, 1, 1);
            cs.Dispatch(kAddOffsets, cellGroups, 1, 1);

            cs.Dispatch(kScatter, boidGroups, 1, 1);
            cs.Dispatch(kSteer, boidGroups, 1, 1);
        }

        public void Dispose()
        {
            boidsA?.Dispose(); boidsA = null;
            boidsB?.Dispose(); boidsB = null;
            cellCounts?.Dispose(); cellCounts = null;
            cellOffsets?.Dispose(); cellOffsets = null;
            scanScratch?.Dispose(); scanScratch = null;
            speciesBuffer?.Dispose(); speciesBuffer = null;
            affinityBuffer?.Dispose(); affinityBuffer = null;
            alignmentBuffer?.Dispose(); alignmentBuffer = null;
        }
    }
}
