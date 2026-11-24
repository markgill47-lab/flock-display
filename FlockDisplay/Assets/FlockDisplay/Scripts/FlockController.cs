using System;
using System.Globalization;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace FlockDisplay
{
    /// <summary>
    /// Launch sequence and frame loop. At launch: resume from a checkpoint, or roll the rules from a seed and
    /// pick the boid count (command line, calibration cache or calibration). Then one simulation step per rendered frame.
    /// Nothing changes a rule or the boid count after the run starts. Update makes no managed allocations,
    /// apart from the hourly log line and the checkpoint every 10 minutes.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public sealed class FlockController : MonoBehaviour
    {
        public enum Phase { Starting, Calibrating, Running }

        const int FrameWindow = 120;
        const float NewRunHoldSeconds = 2f;
        const int DebugInjectCount = 1000;

        // Calibration (spec: Hardware scaling).
        static readonly int[] CalibrationCounts = { 125000, 250000, 500000, 1000000, 2000000, 4000000 };
        const int CalibrationFrames = 180;
        const int CalibrationDiscard = 60;
        const float CalibrationBudgetMs = 12f;
        const uint CalibrationSeed = 0xCA11B8A7u;   // the throwaway roll

        // Set by the F5 key before the scene reloads: the next launch ignores -seed and takes a new seed.
        static bool relaunchWithNewSeed;

        [Header("References")]
        [SerializeField] ComputeShader simShader;
        [SerializeField] Shader pointShader;
        [SerializeField] Camera targetCamera;

        [Header("Overrides for testing (0 = off). The command line wins.")]
        [SerializeField] uint seedOverride;
        [SerializeField] int boidCountOverride;
        [Tooltip("In the Editor a launch starts a new run unless this is on. A player always resumes.")]
        [SerializeField] bool resumeInEditor;

        [Header("Launch values")]
        [SerializeField] int maxSamplesPerCell = 24;
        [SerializeField] bool vSync = true;
        [SerializeField] float checkpointIntervalSeconds = 600f;

        [Header("Look")]
        [SerializeField] float quadSize = 0.35f;
        [SerializeField] float intensity = 1.5f;
        [SerializeField] float hueShift = 0.12f;
        [SerializeField] float minPixels = 1.5f;
        [SerializeField] float frameFill = 0.9f;

        public static FlockController Instance { get; private set; }

        public Phase CurrentPhase { get; private set; }
        public uint Seed { get; private set; }
        public FlockRules Rules { get; private set; }
        public int BoidCount { get; private set; }
        public uint FrameIndex { get; private set; }
        public Material DrawMaterial { get; private set; }
        public Vector3 Radii { get; private set; }
        public string RunRecordPath { get; private set; }
        public string BoidCountSource { get; private set; }
        public DateTime LaunchUtc { get; private set; }
        public float[] CalibrationMedians { get; private set; }
        public int CheckpointsWritten => writer != null ? writer.Written : 0;

        /// <summary>Number of boids the draw pass should draw this frame. Zero when there is nothing to draw.</summary>
        public int DrawCount => sim != null ? sim.BoidCount : 0;

        static readonly int IdIntensity = Shader.PropertyToID("_Intensity");

        Ranges ranges;
        string rangesHash;
        FlockSim sim;
        CheckpointWriter writer;
        Caption caption;
        float aspect;
        int screenHeight;
        int lastHour;
        DateTime lastCheckpointUtc;
        float newRunHold;

        // Calibration state.
        FlockRules calibrationRules;
        int calibrationIndex;
        int calibrationFrame;
        readonly float[] calibrationSamples = new float[CalibrationFrames - CalibrationDiscard];

        readonly float[] frameTimes = new float[FrameWindow];
        readonly float[] frameSort = new float[FrameWindow];
        int frameCursor;

        void Awake()
        {
            Instance = this;
        }

        void Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = -1;

            uint? argSeed = null;
            int argBoids = 0;
            bool recalibrate = false, argNew = false, windowed = false;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length; i++)
            {
                bool hasValue = i + 1 < args.Length;
                if (args[i] == "-recalibrate") recalibrate = true;
                else if (args[i] == "-new") argNew = true;
                else if (args[i] == "-windowed") windowed = true;
                else if (hasValue && args[i] == "-seed" &&
                         uint.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint s)) argSeed = s;
                else if (hasValue && args[i] == "-boids" &&
                         int.TryParse(args[i + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) argBoids = n;
                else if (hasValue && args[i] == "-checkpointSeconds" &&
                         float.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float c)) checkpointIntervalSeconds = Mathf.Max(5f, c);
            }

            // Window: full screen, borderless, native resolution, no cursor. The display and system stay awake.
            int screenWidth = Screen.width;
            screenHeight = Screen.height;
            if (!Application.isEditor)
            {
                SleepGuard.Acquire();
                if (!windowed)
                {
                    screenWidth = Display.main.systemWidth;
                    screenHeight = Display.main.systemHeight;
                    Screen.SetResolution(screenWidth, screenHeight, FullScreenMode.FullScreenWindow);
                    Cursor.visible = false;
                }
            }
            aspect = (float)screenWidth / Mathf.Max(1, screenHeight);

            ranges = Ranges.Load(out rangesHash);

            DrawMaterial = new Material(pointShader) { hideFlags = HideFlags.HideAndDontSave };
            DrawMaterial.SetFloat("_Size", quadSize);
            DrawMaterial.SetFloat("_HueShift", hueShift);
            DrawMaterial.SetFloat("_MinPixels", minPixels);

            bool newSeed = relaunchWithNewSeed;
            relaunchWithNewSeed = false;

            bool fresh = argNew || newSeed || seedOverride != 0 || boidCountOverride > 0 ||
                         (Application.isEditor && !resumeInEditor);
            if (!fresh && TryResume()) return;

            LaunchUtc = DateTime.UtcNow;
            if (!newSeed && argSeed.HasValue) Seed = argSeed.Value;
            else if (!newSeed && seedOverride != 0) Seed = seedOverride;
            else Seed = EntropySeed();
            Rules = LaunchRoll.Roll(Seed, ranges);

            if (argBoids > 0)
            {
                BeginRun(argBoids, "command line");
            }
            else if (boidCountOverride > 0)
            {
                BeginRun(boidCountOverride, "inspector override");
            }
            else
            {
                CalibrationEntry cached = recalibrate ? null : CalibrationCache.Load().Find(SystemInfo.graphicsDeviceName);
                if (cached != null) BeginRun(cached.boidCount, "calibration cache");
                else BeginCalibration();
            }
        }

        static uint EntropySeed()
        {
            var bytes = new byte[4];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return BitConverter.ToUInt32(bytes, 0);
        }

        // ------------------------------------------------------------ resume

        // Continues the run of the newest valid checkpoint: same seed, rules, boid count, frame index and launch time.
        bool TryResume()
        {
            if (!Checkpoint.TryFindLatest(out string path, out Checkpoint.Header header)) return false;
            try
            {
                LaunchUtc = new DateTime(header.launchTicksUtc, DateTimeKind.Utc);
                Seed = header.seed;

                RunRecord record = RunRecord.TryLoad(LaunchUtc, Seed, out string recordPath);
                if (record != null && record.rules != null && record.rules.speciesCount > 0)
                {
                    Rules = record.rules;
                    RunRecordPath = recordPath;
                }
                else
                {
                    Debug.LogWarning("Flock Display: run record for the checkpoint is missing, rolling the rules again from the seed.");
                    Rules = LaunchRoll.Roll(Seed, ranges);
                }

                writer = new CheckpointWriter(header.boidCount);
                Checkpoint.ReadPayload(path, writer.Data);
                BeginRun(header.boidCount, "checkpoint", true, header.frameIndex);
                return true;
            }
            catch (Exception e)
            {
                Debug.LogError("Flock Display: could not resume from " + path + ". " + e.Message);
                writer?.Dispose();
                writer = null;
                sim?.Dispose();
                sim = null;
                RunRecordPath = null;
                return false;
            }
        }

        // ------------------------------------------------------------ calibration

        // Runs behind a black screen: the boids are drawn at zero intensity, so the fill cost is still measured.
        void BeginCalibration()
        {
            CurrentPhase = Phase.Calibrating;
            QualitySettings.vSyncCount = 0;
            DrawMaterial.SetFloat(IdIntensity, 0f);
            calibrationRules = LaunchRoll.Roll(CalibrationSeed, ranges);
            CalibrationMedians = new float[CalibrationCounts.Length];
            calibrationIndex = 0;
            StartCalibrationCount();
        }

        void StartCalibrationCount()
        {
            sim?.Dispose();
            sim = new FlockSim(simShader, calibrationRules, CalibrationCounts[calibrationIndex], CalibrationSeed, maxSamplesPerCell);
            sim.Bind(DrawMaterial);
            PlaceCamera(sim.Radii);
            calibrationFrame = 0;
        }

        void UpdateCalibration()
        {
            // unscaledDeltaTime is the duration of the previous frame: frames 60..179 are recorded.
            if (calibrationFrame > CalibrationDiscard)
                calibrationSamples[calibrationFrame - CalibrationDiscard - 1] = Time.unscaledDeltaTime * 1000f;

            if (calibrationFrame < CalibrationFrames)
            {
                sim.Step((uint)calibrationFrame);
                calibrationFrame++;
                return;
            }

            Array.Sort(calibrationSamples);
            float median = calibrationSamples[calibrationSamples.Length / 2];
            CalibrationMedians[calibrationIndex] = median;

            int selected = -1;
            if (median > CalibrationBudgetMs) selected = CalibrationCounts[Mathf.Max(calibrationIndex - 1, 0)];
            else if (calibrationIndex == CalibrationCounts.Length - 1) selected = CalibrationCounts[calibrationIndex];

            if (selected < 0)
            {
                calibrationIndex++;
                StartCalibrationCount();
                return;
            }

            sim.Dispose();
            sim = null;

            int tested = calibrationIndex + 1;
            var entry = new CalibrationEntry
            {
                gpuName = SystemInfo.graphicsDeviceName,
                boidCount = selected,
                timestampUtc = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
                resolution = Screen.width + "x" + Screen.height,
                testedCounts = new int[tested],
                medianMs = new float[tested],
            };
            Array.Copy(CalibrationCounts, entry.testedCounts, tested);
            Array.Copy(CalibrationMedians, entry.medianMs, tested);
            try { CalibrationCache.Load().Store(entry); }
            catch (Exception e) { Debug.LogError("Flock Display: could not save the calibration cache. " + e.Message); }

            Debug.Log($"Flock Display: calibration selected {selected} boids. Medians (ms): {string.Join(", ", entry.medianMs)}");
            BeginRun(selected, "calibration");
        }

        // ------------------------------------------------------------ run

        void BeginRun(int count, string source, bool resumed = false, uint startFrame = 0)
        {
            BoidCount = resumed ? count : Mathf.Clamp(count, 1024, 16000000);
            BoidCountSource = source;

            QualitySettings.vSyncCount = vSync ? 1 : 0;
            DrawMaterial.SetFloat(IdIntensity, intensity);

            if (!resumed)
            {
                // A new run owns the checkpoint folder.
                Checkpoint.DeleteAll();
                writer = new CheckpointWriter(BoidCount);
            }

            sim = new FlockSim(simShader, Rules, BoidCount, Seed, maxSamplesPerCell, resumed ? writer.Data : default);
            sim.Bind(DrawMaterial);
            Radii = sim.Radii;
            PlaceCamera(Radii);

            if (!resumed)
            {
                var record = new RunRecord
                {
                    seed = Seed,
                    launchTimestampUtc = LaunchUtc.ToString("o", CultureInfo.InvariantCulture),
                    applicationVersion = Application.version,
                    unityVersion = Application.unityVersion,
                    gpuName = SystemInfo.graphicsDeviceName,
                    boidCount = BoidCount,
                    boidCountSource = source,
                    rangesHash = rangesHash,
                    worldRadii = Radii,
                    population = sim.Population,
                    rules = Rules,
                };
                try { RunRecordPath = record.Write(); }
                catch (Exception e) { Debug.LogError("Flock Display: could not write the run record. " + e.Message); }
            }

            FrameIndex = startFrame;
            DateTime now = DateTime.UtcNow;
            lastCheckpointUtc = now;
            lastHour = ElapsedHours(now);

            caption = new Caption(screenHeight);
            caption.Set(Seed, DayCount(now), lastHour);

            CurrentPhase = Phase.Running;
            string line = $"{(resumed ? "resume" : "launch")} seed={Seed} species={Rules.speciesCount} boids={BoidCount} " +
                          $"source=\"{source}\" frame={FrameIndex} day={DayCount(now)} gpu=\"{SystemInfo.graphicsDeviceName}\"";
            RunLog.Line(line);
            Debug.Log($"Flock Display: {line}. Radii {Radii}, {sim.CellCount} cells. Run record: {RunRecordPath}");
        }

        // Elapsed time comes from the launch timestamp, never from an accumulated float.
        int ElapsedHours(DateTime nowUtc) => Mathf.Max(0, (int)(nowUtc - LaunchUtc).TotalHours);

        int DayCount(DateTime nowUtc) => Mathf.Max(0, (int)(nowUtc - LaunchUtc).TotalDays) + 1;

        // Fixed camera on -Z, aimed at the origin, distance chosen so the ellipsoid fills frameFill of the frame.
        void PlaceCamera(Vector3 radii)
        {
            if (targetCamera == null) return;

            const float verticalFov = 40f;
            float tv = frameFill * Mathf.Tan(0.5f * verticalFov * Mathf.Deg2Rad);
            float th = tv * aspect;
            // A line through the camera with slope t is tangent to an ellipse (a across, b along the view axis)
            // when d^2 = a^2 / t^2 + b^2.
            float dv = Mathf.Sqrt(radii.y * radii.y / (tv * tv) + radii.z * radii.z);
            float dh = Mathf.Sqrt(radii.x * radii.x / (th * th) + radii.z * radii.z);
            float distance = Mathf.Max(dv, dh);

            targetCamera.orthographic = false;
            targetCamera.fieldOfView = verticalFov;
            targetCamera.transform.SetPositionAndRotation(new Vector3(0f, 0f, -distance), Quaternion.identity);
            targetCamera.nearClipPlane = Mathf.Max(0.1f, distance - 4f * radii.z);
            targetCamera.farClipPlane = distance + 4f * radii.z;
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                Application.Quit(0);
                return;
            }

            if (CurrentPhase == Phase.Calibrating)
            {
                UpdateCalibration();
                return;
            }
            if (CurrentPhase != Phase.Running) return;

            if (keyboard != null)
            {
                if (keyboard.f1Key.wasPressedThisFrame) caption.Visible = !caption.Visible;

                // F5 held for 2 seconds: delete the checkpoints and start a new run with a new seed.
                if (keyboard.f5Key.isPressed)
                {
                    newRunHold += Time.unscaledDeltaTime;
                    if (newRunHold >= NewRunHoldSeconds)
                    {
                        StartNewRun();
                        return;
                    }
                }
                else
                {
                    newRunHold = 0f;
                }

                if (Debug.isDebugBuild && keyboard.f9Key.wasPressedThisFrame) DebugInjectNonFinite();
            }

            frameTimes[frameCursor] = Time.unscaledDeltaTime * 1000f;
            frameCursor = (frameCursor + 1) % FrameWindow;

            sim.Step(FrameIndex);
            FrameIndex++;

            if ((FrameIndex & 63u) == 0u) Housekeeping();
        }

        // About once a second: hourly caption move and log line, and the checkpoint timer.
        void Housekeeping()
        {
            DateTime now = DateTime.UtcNow;

            int hour = ElapsedHours(now);
            if (hour != lastHour)
            {
                lastHour = hour;
                int day = DayCount(now);
                caption.Set(Seed, day, hour);
                RunLog.Line($"day={day} frame={FrameIndex} medianMs={MedianFrameMs().ToString("F2", CultureInfo.InvariantCulture)}");
            }

            double sinceCheckpoint = (now - lastCheckpointUtc).TotalSeconds;
            if ((sinceCheckpoint >= checkpointIntervalSeconds || sinceCheckpoint < 0) && !writer.Busy)
            {
                lastCheckpointUtc = now;
                var header = new Checkpoint.Header
                {
                    seed = Seed,
                    frameIndex = FrameIndex,
                    boidCount = BoidCount,
                    launchTicksUtc = LaunchUtc.Ticks,
                };
                writer.Request(sim.BoidsBuffer, header);
            }
        }

        // A new run is a new launch: the scene reloads and the whole launch sequence runs again.
        void StartNewRun()
        {
            RunLog.Line($"new run requested by operator at frame={FrameIndex}");
            CurrentPhase = Phase.Starting;
            writer?.Dispose();   // waits for a checkpoint that is being written
            writer = null;
            Checkpoint.DeleteAll();
            relaunchWithNewSeed = true;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        /// <summary>Debug builds only (F9): writes non-finite values into 1,000 boids before the next step.</summary>
        public void DebugInjectNonFinite()
        {
            if (!Debug.isDebugBuild || sim == null) return;
            sim.InjectNonFinite(DebugInjectCount, FrameIndex);
            Debug.Log($"Flock Display: injected non-finite values into {DebugInjectCount} boids at frame {FrameIndex}.");
        }

        /// <summary>Debug builds only. Counts boids with a non-finite component. Reads the buffer back and allocates.</summary>
        public int DebugCountNonFinite()
        {
            return Debug.isDebugBuild && sim != null ? sim.CountNonFinite() : -1;
        }

        /// <summary>Median frame time in milliseconds over the last 120 frames.</summary>
        public float MedianFrameMs()
        {
            Array.Copy(frameTimes, frameSort, FrameWindow);
            Array.Sort(frameSort);
            return frameSort[FrameWindow / 2];
        }

        void OnDestroy()
        {
            CurrentPhase = Phase.Starting;
            if (Instance == this) Instance = null;
            writer?.Dispose();
            writer = null;
            sim?.Dispose();
            sim = null;
            caption?.Destroy();
            if (DrawMaterial != null) Destroy(DrawMaterial);
        }

        void OnApplicationQuit()
        {
            SleepGuard.Release();
        }
    }
}
