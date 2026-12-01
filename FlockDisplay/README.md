# Flock Display

A multi-species 3D Boids simulation that runs on the GPU, built to the spec in
`../Flock Display Claude Code Build Spec.md`.

- Unity 6000.6.10f1 (Unity 6.6), HDRP 17.6.0, DX12.
- Scene: `Assets/FlockDisplay/Scenes/Flock.unity`. Rebuild it from code with the menu item
  **Flock Display > Build Scene** (`Assets/FlockDisplay/Editor/FlockSceneBuilder.cs`).

## Status

- Milestone 1 (core flock): built.
- Milestone 2 (species and launch roll): built.
- Milestone 3 (unattended operation): built. The 72 hour soak test has not been run.

## Layout

| File | Purpose |
| --- | --- |
| `Assets/StreamingAssets/ranges.json` | The ranges the launch roll draws from, editable without a rebuild |
| `Assets/FlockDisplay/Shaders/BoidSim.compute` | Every simulation kernel |
| `Assets/FlockDisplay/Shaders/BoidPoints.shader` | Additive camera-facing quads |
| `Assets/FlockDisplay/Shaders/BoidTypes.hlsl` | `Boid` and `SpeciesParams`, shared by both shaders |
| `Assets/FlockDisplay/Scripts/FlockController.cs` | Launch sequence, calibration, frame loop, camera |
| `Assets/FlockDisplay/Scripts/FlockSim.cs` | GPU buffers and kernel dispatch for one simulation |
| `Assets/FlockDisplay/Scripts/LaunchRoll.cs` | Seeded generator and the roll |
| `Assets/FlockDisplay/Scripts/Ranges.cs` | Loads and hashes `ranges.json` |
| `Assets/FlockDisplay/Scripts/RunRecord.cs` | The per-launch run record |
| `Assets/FlockDisplay/Scripts/CalibrationCache.cs` | Calibration results keyed by GPU name |
| `Assets/FlockDisplay/Scripts/BoidDrawPass.cs` | HDRP Custom Pass, one `DrawProcedural` |
| `Assets/FlockDisplay/Scripts/Checkpoint.cs` | Checkpoint file format, validation, and the asynchronous writer |
| `Assets/FlockDisplay/Scripts/Caption.cs` | The dim caption in the corner |
| `Assets/FlockDisplay/Scripts/RunLog.cs` | The hourly log with rotation |
| `Assets/FlockDisplay/Scripts/SleepGuard.cs` | `SetThreadExecutionState` on Windows |
| `Assets/FlockDisplay/Editor/FlockBuild.cs` | Builds the Windows and Linux players and copies the launcher |
| `Launcher/run.bat`, `Launcher/run.sh` | Restart the player after a crash or a forced kill (Windows, Linux) |

## Building

Use the menu **Flock Display > Build Player**. The player goes to `Builds/FlockDisplay/` with
`run.bat` beside `FlockDisplay.exe`. **Build Development Player** builds to `Builds/FlockDisplay-Dev/`
with the Profiler connection and the F9 debug key.

**Build Linux Player** builds to `Builds/FlockDisplay-Linux/` with `run.sh` beside
`FlockDisplay.x86_64`. It needs the Editor's Linux Build Support (Mono) module and uses Vulkan only.
The Linux player is built on Windows. It starts and draws correctly on Ubuntu 24.04 with an
RTX PRO 4000 Blackwell (driver 580.178.04); a long unattended run on Linux has not been done. It does not hold the
display awake, because `SleepGuard` only does that on Windows.

## Command line

| Argument | Effect |
| --- | --- |
| `-seed <n>` | Sets the 32-bit seed. Without it, the seed comes from system entropy. |
| `-boids <n>` | Sets the boid count directly and skips calibration |
| `-recalibrate` | Ignores the calibration cache and calibrates again |
| `-new` | Ignores the checkpoint and starts a new run. The old checkpoints are deleted. |
| `-windowed` | For testing: keeps the window as Unity opened it and leaves the cursor visible |
| `-checkpointSeconds <n>` | For testing: checkpoint interval in seconds (default 600, minimum 5) |

A valid checkpoint wins over `-seed` and `-boids`. Add `-new` to make them apply.

For testing in the Editor, the `Flock` object has `Seed Override` and `Boid Count Override` fields.
Zero means off, and the command line wins over both. In the Editor every launch is a new run unless
`Resume In Editor` is on.

## Operator keys

| Key | Effect |
| --- | --- |
| Escape | Exits with code 0, so the launcher stops |
| F1 | Shows or hides the caption |
| F2 | Opens or closes the options panel. Escape closes it when it is open |
| F5, held for 2 seconds | Deletes the checkpoints and starts a new run with a new seed |
| F9 (development builds and the Editor only) | Writes non-finite values into 1,000 boids |

## Unattended operation

- **Window.** The player runs full screen and borderless at the native resolution, hides the
  cursor, and keeps running in the background.
- **Sleep.** The player calls `SetThreadExecutionState` at launch so the display and the system
  stay awake. The Editor does not.
- **Checkpoint.** Every 10 minutes the boid buffer is copied with `AsyncGPUReadback` into one
  persistent array, and a worker thread writes it to `checkpoints/checkpoint_<frame>.bin`. The file
  is written under a temporary name, flushed, then renamed. The two newest are kept. The header
  stores the seed, the frame index, the boid count and the launch timestamp.
- **Resume.** At launch the newest checkpoint that passes validation (header and exact file size)
  is loaded together with its run record. The run continues with the same rules, boid count, frame
  index and day count, and calibration is skipped. The rules come from the run record, so editing
  `ranges.json` does not change a run in progress. If the run record is missing, the rules are
  rolled again from the seed.
- **Caption.** `Seed <n> | Day <n>` in the bottom-left corner at 25 percent white. It moves through
  a 5 x 5 grid of positions 3 pixels apart, one step each hour. The day count comes from the launch
  timestamp.
- **Log.** `flock.log` gets one line at launch or resume and one line each hour with the day count,
  the frame index and the median frame time. At 5 MB it is renamed to `flock.1.log`.
- **New run.** F5 reloads the scene, so the whole launch sequence runs again. No rule changes
  inside a run.

### Launcher

`run.bat` sits beside `FlockDisplay.exe`. It restarts the player 5 seconds after any non-zero exit
code and stops on exit code 0. Arguments go to the first launch only, so a restart always resumes
from the checkpoint. Each restart adds a line to `run.log` in the same folder. For testing, a
restart takes its arguments from the `FLOCK_RESTART_ARGS` environment variable, which is normally
not set.

To start the launcher at login with Task Scheduler:

1. Open Task Scheduler and choose **Create Task**.
2. On **General**, name it `Flock Display` and select **Run only when user is logged on**. The
   player needs the desktop session, so do not select the option to run without a logon.
3. On **Triggers**, add a trigger with **Begin the task: At log on** for the display account.
4. On **Actions**, add **Start a program**. Set **Program/script** to the full path of `run.bat`
   and **Start in** to the folder that holds it.
5. On **Conditions**, clear **Start the task only if the computer is on AC power**.
6. On **Settings**, clear **Stop the task if it runs longer than**, and set **If the task is
   already running** to **Do not start a new instance**.

### Operating system settings to set by hand

- **Screen saver:** off (Settings > Personalization > Lock screen > Screen saver).
- **Automatic login:** on for the display account, so the launcher starts after a power loss.
  Use `netplwiz` or Sysinternals Autologon.
- **Windows Update active hours:** set them to cover the hours the display is on (Settings >
  Windows Update > Advanced options > Active hours), so an update restart happens outside them.
- **Power plan:** set sleep and display-off to Never as a second line of defense.
- **BIOS:** set the machine to power on after AC loss, if it should come back after a power cut.

## Launch roll

One seed determines every rolled value. `LaunchRoll.Roll` uses its own small generator
(`SeededRandom`), so the same seed and the same `ranges.json` give the same rules on any machine.
The draw order is fixed:

1. `speciesCount`
2. One population weight per species. Each share is the minimum share plus a part of the remainder
   in proportion to the weight.
3. One rotation of the hue wheel. Base hues are evenly spaced, then rotated.
4. For each species in order: `perceptionRadius`, `separationRadius`, `minSpeed`, `maxSpeed`,
   `maxForce`, `visionCosine`, `separationWeight`, `cohesionWeight`, `alignmentWeight`.
5. The affinity matrix, row by row. Every ordered pair is rolled independently, so it is asymmetric.
   A same-species entry is one draw. A cross-species entry is two draws: a magnitude from
   `affinityOtherMagnitude`, then a sign (attract with probability `affinityOtherAttractChance`).
   No cross-species pair rolls near zero.
6. The alignment matrix, row by row.
7. The starting counts of attractors, repellers and breakers.
8. The attractor pool (4 points), then the repeller pool (4 points). Each point: reach, strength,
   the period on x, y and z, the phase on x, y and z.
9. The breaker pool (2 points). Each point: reach, strength, leg seconds, the period on x, y and
   z, the phase on x, y and z.

Steps 7 to 9 come last, so they do not change the species rules an older seed rolled. The pools
are always rolled in full, so a point switched on later in the options panel is the same point
on every run of that seed.

Changing this order, or adding a draw in the middle, changes the rules of every existing seed.

The shares do not depend on the boid count. `FlockSim` turns them into whole boids, and the last
species takes the rounding remainder.

## Files written at run time

All under `Application.persistentDataPath`
(`%USERPROFILE%\AppData\LocalLow\DefaultCompany\FlockDisplay` until the company name is set).

| File | Content |
| --- | --- |
| `runs/<timestamp>_<seed>.json` | Seed, every rolled value, SHA-256 of `ranges.json`, boid count and its source, population per species, GPU name, application and Unity versions |
| `calibration.json` | One entry per GPU name: the selected boid count and the median frame time of every count tested |
| `checkpoints/checkpoint_<frame>.bin` | The two newest checkpoints: a 32-byte header and the raw boid buffer (128 MB at 4,000,000 boids) |
| `settings.json` | The options panel values of the current run, so a run resumed from a checkpoint keeps them. A new run deletes it |
| `flock.log`, `flock.1.log` | The hourly log |

## Calibration

When there is no `-boids` argument and no cache entry for the GPU, the launch tests 125,000 to
4,000,000 boids in ascending order: 180 frames each, the first 60 discarded, the median of the
other 120 compared with a 12 ms budget. It stops at the first count over budget and selects the
previous one.

- Vertical sync is off during calibration and on for the run.
- The screen stays black because the boids are drawn at zero intensity. They are still drawn, so
  the measurement includes the fill cost of the quads.
- The throwaway roll uses the fixed seed `0xCA11B8A7`, so calibration is repeatable and the cached
  result does not depend on the run's seed.
- If even 125,000 boids is over budget, 125,000 is selected.
- A cache entry counts only for the same GPU name and the same `ranges.json` hash, because the
  ranges change the cost of a step. Editing `ranges.json` causes one new calibration.

## Differences from the spec

The spec asks for every difference between the spec and the installed versions to be recorded here.

- **Prefix sum.** The spec describes a ping-pong scan with `scanScratch` holding one uint per cell.
  The build uses a hierarchical scan instead: blocks of 64 cells are summed in parallel
  (`ScanCells`, `ScanLevel`), the small top level is scanned by one thread (`ScanTop`), and
  `AddOffsets` adds the block offsets back. It does the same job in O(cells) work instead of
  O(cells x log cells), and `scanScratch` needs only about 1/63 of the cell count. Nothing is read
  back to the CPU.
- **Scatter slot.** `Scatter` claims its per-cell slot by counting `cellCounts` back down to zero
  with `InterlockedAdd`. `Steer` gets each cell's size from two neighboring `cellOffsets` entries.
- **Non-finite guard.** The guard tests the float exponent bits instead of calling `isfinite`,
  because the shader compiler is allowed to optimize `isfinite` away.
- **Shader pragma.** `#pragma only_renderers d3d12` is not a recognized renderer name in Unity 6.6.
  `d3d11` covers both DX11 and DX12.
- **Exposure.** HDRP pre-exposes the color buffer, so the point shader multiplies its output by
  `GetCurrentExposureMultiplier()`. Fixed exposure is set to 0 EV.

- **Cross-species affinity.** The spec rolls it uniformly from -1.0 to 1.0. The build rolls a
  magnitude of 0.5 to 1.0 with a random sign, so every pair is a clear attraction or repulsion.
- **Field points (new, not in the spec).** Invisible attractors and repellers of varied size
  drift slowly through the world. A run starts with 3 attractors and 1 repeller. A
  repeller pushes boids away and clears a hollow. An attractor pulls boids to its center by
  default. `fieldPointShell` in `ranges.json` gives it an inner radius (a fraction of its reach):
  boids then collect on a shell at that radius instead of in a ball at the center. Each point
  swings on its own sine per axis. The `attractorCount`, `repellerCount` and `fieldPoint*` values
  in `ranges.json` set the starting counts, reach, strength, swing period and travel. The CPU
  work is a few sines per frame, with no per-boid work and no allocations.
- **Breakers (new, not in the spec).** Left alone, the attractors collect almost every boid
  within minutes. So a run also starts with two breakers. A breaker is a strong repeller that sweeps through
  every active attractor in turn, then a point on its own path, and starts over. It moves at an
  even pace on a smooth curve and never parks on an attractor (an earlier version did, and looked
  idle). It scatters whatever has collected and the attractor fills again after it leaves. A
  second breaker starts half a lap away from the first. The `breakerCount` and `breaker*` values
  in `ranges.json` set the starting count, reach, strength and travel time.
- **Options panel (new, not in the spec, and it breaks "rules are frozen during a run").** Moving
  the mouse shows a gear in the top-right corner for four seconds. Clicking it, or pressing F2,
  opens a panel of sliders. For attractors, repellers and breakers: the number active (0 to 4,
  0 to 4 and 0 to 2), and multipliers for radius (0.25 to 3), strength (0 to 3) and movement
  speed (0 to 5). For the boids: a multiplier for base speed (0.25 to 3) that scales every
  species' speed limits, and a smallest and a largest size (0.25 to 4 times the base size). Each
  boid keeps one size between the two for its whole life, with many small boids and few large
  ones. Size is drawing only and does not change the simulation. Under Look, a bloom slider sets the
  bloom intensity of the HDRP volume from 0 to 1 (0.3 as built). A multiplier of 1.00 is what the run rolled, so points keep their
  different sizes. The multipliers start from `optionDefaults` in `ranges.json`, which holds the
  values tuned by hand on 30 November 2026 (for example attractors 2.67 times larger and a third
  as strong, boids 2.41 times faster). Under Affinity, two multipliers (0 to 3)
  scale the rolled affinity within a color and between colors. The shader divides by the unscaled
  weights, so each slider changes how hard that pull or push is and not only the mix between them.
  Under Camera, four sliders place the camera, which always looks at the origin: distance (0.2 to 5
  world radii, where 1 is the surface of the ellipsoid), field of view (10 to 120 degrees), elevation
  (-89 to 89 degrees) and orbit (0 to 360 degrees). Changes apply at once. Closing the panel saves
  them to `settings.json` and writes them to the log. That file belongs to the run: a run resumed
  from a checkpoint loads it, and a new run (a launch with no checkpoint, `-new`, F5, or Play in the
  Editor) deletes it and starts from the rolled counts and `optionDefaults`. "Restart with current"
  begins a new run at frame 0 that keeps the panel's values and the boid count. Three checkboxes
  beside it choose the seed: the same seed, a new one, or a whole number typed into the field
  (0 to 4294967295). While the gear is hidden its canvas and event system are off. Each kind of
  point moves on its own clock, so a speed change does not make it jump. After a resume the
  clocks restart as if the current speeds had applied from the start, so points can be in a
  different place than before the restart.
- **Species colors.** The spec spreads the species evenly around the color wheel from a rolled
  starting hue. The build takes the base hues from `speciesHues` in `ranges.json`, which is red,
  blue, green, and rolls exactly three species so each color is one species. With more species
  than hues the colors repeat. An empty list brings back the wheel. Colors are
  fully saturated and the hue shift with speed is 0.03 (the spec's look used 0.12), so each
  species stays recognizably red, blue or green. Where species overlap the light adds, so red
  over blue reads as magenta.
- **Debug spheres.** In the Editor, gizmos draw a wire sphere at the reach of each attractor
  (green), repeller (red) and the breaker (yellow). `showFieldGizmos` on `FlockController` turns
  them off. They need the Gizmos button of the view to be on and do not exist in a built player.
- **Camera close to the mass.** The camera no longer frames the whole ellipsoid from outside. It
  starts just outside one end of the mass, above it, looking at the center, because the
  interactions between species only read up close. The spec's camera is fixed. This one can be moved
  from the options panel, and it starts from `cameraDistance`, `cameraFov`, `cameraElevation` and
  `cameraOrbit` in `optionDefaults` of `ranges.json`.
- **Tuned ranges.** `ranges.json` no longer holds the spec's starting values: `perceptionRadius` is
  3 to 6, `cohesionWeight` 1.0 to 2.5, `alignmentWeight` 0.5 to 1.5, `affinitySame` 0.15 to 0.4 and
  `alignmentOther` 0.0 to 0.2. These are a tuning experiment to make cross-species reactions
  stronger, not settled values.
- **Non-finite neighbors.** `Steer` also skips a neighbor whose position or velocity is
  non-finite. Without that, one bad boid would make every boid that sees it non-finite for a frame.
- **New run key.** F5 reloads the scene instead of swapping rules in place, so "no rule changes
  during a run" holds literally.

The Custom Pass route (`CustomPass.Execute(CustomPassContext)`, `BeforePostProcess`) works on
HDRP 17.6.0, so the VFX Graph fallback is not used.

## Test results

All measured in the Editor's Play mode on an RTX 5090 at 1920 x 1080. The Editor's Game view does
not apply vertical sync, and the Editor itself adds about 1.3 ms to every frame.

### Milestone 1

| Test | Result |
| --- | --- |
| 500,000 boids hold 60 fps on an RTX 3070 at native resolution | Not tested: no RTX 3070 here. Median frame time on the RTX 5090 was 1.4 ms. |
| Flocks form within 60 seconds and stay inside the ellipsoid | Pass (`Docs/milestone1.png`) |
| Profiler shows zero managed allocations per frame | `FlockController.Update` allocates 0 bytes over 200 frames. Not yet confirmed in a player build. |

### Milestone 2

| Test | Result |
| --- | --- |
| Two launches with one seed write identical rolled values | Pass: seed 111 twice, the rules, population and ranges hash are identical |
| Two launches with different seeds differ | Pass: seed 111 rolled 3 species, seed 222 rolled 6 (`Docs/milestone2_seed111.png`, `Docs/milestone2_seed222.png`) |
| Calibration selects a boid count, and the run holds 60 fps for 30 minutes | Pass in the Editor: calibration selected 4,000,000 boids, and over 30 minutes (355,000 frames) the median frame time stayed between 4.7 and 5.5 ms with no console errors. Not yet repeated in a player at native resolution. |

### Milestone 3

Player tests used the development build in a 1280 x 720 window with 500,000 boids and a 10 second
checkpoint interval.

| Test | Result |
| --- | --- |
| 72 hour soak: no crash, hour 72 median within 10 percent of hour 1, flat memory | Not run. Compare the hourly `medianMs` values in `flock.log`. |
| After a forced kill, the launcher restarts and the run resumes from a checkpoint less than 10 minutes old | Pass: `taskkill /F` at frame ~3,000, `run.bat` restarted the player 5 seconds later, and it resumed at frame 2,496 with the same seed and rules |
| A debug key writes non-finite values into 1,000 boids and the simulation recovers on the next frame | Pass in the Editor: 998 boids were non-finite after the injection (two hashed indices collided) and 0 after the next step |
| Zero managed allocations per frame (Milestone 1, player) | Pass: 302 Profiler frames from the player show 0 bytes of GC allocation in every frame |
| New run (the F5 action) | Pass in the Editor, called from code: checkpoints deleted, new seed rolled. The 2 second key hold itself was not pressed by hand. |

Not tested: full screen at native resolution, the hidden cursor, sleep prevention over a long
idle period, log rotation at 5 MB, and the caption's hourly move.

Calibration medians on the RTX 5090 (ms): 1.48, 1.47, 1.38, 1.40, 1.74, 2.80 for 125,000 to
4,000,000 boids. Every count passed, so the largest was selected.
