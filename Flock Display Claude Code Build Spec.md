# Flock Display: Claude Code Build Spec

Nov 24, 2026 · @Mark Gill

## TL;DR

- Flock Display is a Unity 6 HDRP application. Flock Display runs a multi-species 3D Boids simulation on the GPU, full screen and unattended, for weeks.
- A seed rolls every rule at launch. No rule changes during a run. Emergence must come from the rules alone.
- Simulation and drawing stay on the GPU: compute shaders plus a uniform spatial grid. Do not use ECS. Do not do per-boid work on the CPU.
- Flock Display calibrates the boid count one time at launch to fit the installed GPU. The minimum target GPU is an RTX 3070.
- The look is additive glowing points on black, a fixed camera, one base hue per species, and a hue shift with speed.

Instruction to Claude Code: verify every Unity API named in this spec against the installed Unity 6 and HDRP package versions before use. Where the installed API differs, follow the installed API and record the difference in the README.

## Decisions

Mark confirmed eight decisions. Five more are defaults that Mark can overrule.

| Decision | Value | Source |
| --- | --- | --- |
| Simulation family | Boids with multiple species | Mark |
| Rules | Random within fixed ranges, rolled at launch | Mark |
| Space | 3D, fixed camera, black background | Mark |
| Look | Additive glow, hue shifts with speed | Mark |
| Engine | Unity 6, HDRP | Mark |
| Audience interaction | None | Mark |
| Hardware | RTX 3070 minimum, boid count scales with the GPU | Mark |
| Trails | Out of scope | Mark |
| Simulation technology | Compute shaders, not ECS | Default |
| World bounds | Soft ellipsoid with radii in ratio 1.6 : 1 : 1 | Default |
| Species count | Rolled, 3 to 6 | Default |
| Caption | Dim seed number and day count in one corner | Default |
| Checkpoint | Save state every 10 minutes, resume after a restart | Default |

## Simulation rules

Each boid holds a position, a velocity, and a species index. Each species holds its own parameters. Two matrices hold how each species responds to each other species.

For boid `i` of species `a`, the Steer kernel visits each neighbor `j` of species `b` that is closer than `perceptionRadius[a]` and inside the vision cone of boid `i`. The Steer kernel accumulates three terms:

- **Separation.** If the distance `d` is less than `separationRadius[a]`, add `(p_i - p_j) / d * (1 - d / separationRadius[a])`. Separation applies to every species pair.
- **Affinity.** Add `affinity[a][b] * (p_j - p_i) / d`. Add `abs(affinity[a][b])` to the affinity weight sum. A positive affinity attracts. A negative affinity repels.
- **Alignment.** Add `alignment[a][b] * v_j`. Add `alignment[a][b]` to the alignment weight sum.

The affinity matrix must be asymmetric. `affinity[a][b]` and `affinity[b][a]` are rolled independently. Species A can chase species B while species B flees species A. The asymmetry keeps the system from settling.

```
accel = separationWeight[a] * separationSum
      + cohesionWeight[a]   * affinitySum / max(affinityWeightSum, EPS)
      + alignmentWeight[a]  * (alignSum / max(alignWeightSum, EPS) - v_i)   // skip when alignWeightSum < EPS
      + boundsForce(p_i)
      + noiseAmplitude * randomUnitVector(i, frameIndex, seed)

accel = clampMagnitude(accel, maxForce[a])
v_i   = v_i + accel * DT
v_i   = clampSpeed(v_i, minSpeed[a], maxSpeed[a])
p_i   = p_i + v_i * DT
```

**Vision cone.** Neighbor `j` is visible when `dot(normalize(v_i), (p_j - p_i) / d) >= visionCosine[a]`. A value of -1 gives full spherical vision.

**Bounds.** The world is an ellipsoid with radii `(rx, ry, rz)`. Compute `q = p_i / radii`. If `length(q) > 1`, `boundsForce = -normalize(p_i) * boundsStrength * (length(q) - 1)`. Otherwise `boundsForce` is zero. Boids can overshoot the ellipsoid and curve back.

**Time step.** `DT` is fixed at 1/60 second. Run one simulation step per rendered frame. If the frame rate drops, the simulation slows down. The simulation must not take larger steps.

**Frozen rules.** After launch, no code path can change a rule parameter, a matrix value, or the boid count.

## Launch roll

One 32-bit seed determines every rolled value. Read the seed from the command line argument `-seed <n>`. If the argument is absent, generate the seed from system entropy.

Use one seeded random generator and roll the values in a fixed, documented order. The same seed and the same ranges file must produce the same rules.

Store the ranges in `StreamingAssets/ranges.json` so that Mark can edit the ranges without a rebuild. The values below are starting values for tuning.

| Value | Scope | Range |
| --- | --- | --- |
| speciesCount | Global | 3 to 6 |
| Population share | Per species | Random, minimum 8 percent each, sum 100 percent |
| baseHue | Per species | Even spacing around the hue wheel, plus one random rotation of the wheel |
| perceptionRadius | Per species | 2.0 to 5.0 units |
| separationRadius | Per species | 0.5 to 1.5 units |
| minSpeed | Per species | 3 to 6 units per second |
| maxSpeed | Per species | 8 to 14 units per second |
| maxForce | Per species | 10 to 30 units per second squared |
| visionCosine | Per species | -1.0 to 0.0 |
| separationWeight | Per species | 1.0 to 3.0 |
| cohesionWeight | Per species | 0.5 to 2.0 |
| alignmentWeight | Per species | 0.5 to 2.0 |
| affinity, same species | Per species | 0.4 to 1.0 |
| affinity, other species | Per ordered pair | -1.0 to 1.0 |
| alignment, same species | Per species | 0.5 to 1.0 |
| alignment, other species | Per ordered pair | 0.0 to 0.5 |

Three global values are fixed in `ranges.json` and are not rolled: `noiseAmplitude` 0.5, `boundsStrength` 20, and `density` 0.05 boids per cubic unit.

**Initial state.** Place each boid at a uniform random point inside the ellipsoid. Give each boid a random direction at the `minSpeed` of its species. Derive both from the seed with the GPU hash function.

**Run record.** At launch, write `runs/<timestamp>_<seed>.json` under `Application.persistentDataPath`. The run record must contain the seed, every rolled value, a hash of `ranges.json`, the boid count, the GPU name, and the application version.

**Reproducibility limit.** The seed reproduces the rules and the initial state. The seed does not reproduce the exact motion, because the GPU scatter order varies between runs. Two runs with one seed are the same ecosystem with different histories.

## GPU pipeline

One compute shader file holds every simulation kernel. The CPU sets a few uniforms, dispatches the kernels, and issues one draw call per frame.

**Buffers.** Allocate every buffer one time at launch as a structured `GraphicsBuffer`.

| Buffer | Element | Purpose |
| --- | --- | --- |
| boidsA | `Boid`, 32 bytes | Current state. The renderer reads boidsA. |
| boidsB | `Boid`, 32 bytes | Boids sorted by grid cell |
| cellCounts | uint per cell | Number of boids in each cell |
| cellOffsets | uint per cell | Start index of each cell in boidsB |
| scanScratch | uint per cell | Ping-pong target for the prefix sum |
| speciesParams | struct per species | Rolled per-species values, maximum 8 species |
| affinity, alignment | float, 8 x 8 | Rolled matrices, flat arrays |

```
struct Boid {
    float3 position;
    uint   species;
    float3 velocity;
    uint   pad;
};
```

**Grid.** The cell size equals the largest rolled `perceptionRadius`. The grid covers the bounding box of the ellipsoid plus one cell of padding on each side. Clamp positions into the grid for indexing only.

**Kernels.** Run the kernels in the order below for each simulation step.

1. **ClearCounts.** Set every element of cellCounts to zero.
2. **CountBoids.** Compute the cell index of each boid in boidsA. Increment cellCounts with `InterlockedAdd`.
3. **PrefixSum.** Write the exclusive prefix sum of cellCounts into cellOffsets. Use a parallel scan on the GPU. Do not read data back to the CPU.
4. **Scatter.** Copy each boid from boidsA into boidsB at `cellOffsets[cell]` plus a per-cell slot claimed with `InterlockedAdd`.
5. **Steer.** For each boid in boidsB, visit the 27 surrounding cells, apply the simulation rules, integrate, and write the result to boidsA.

**Neighbor cap.** In each visited cell, the Steer kernel reads at most `maxSamplesPerCell` boids. The default is 24. When a cell holds more boids, start at a hashed offset that changes each frame and wrap around the cell. The neighbor cap bounds the cost of a dense cluster at 648 neighbor tests per boid.

**Non-finite guard.** At the end of the Steer kernel, test the new position and velocity with `isfinite`. If any component fails, replace the boid with a new random boid of the same species. One non-finite value will otherwise spread through neighbor averages and destroy the run.

**Random numbers.** Use an integer hash of the boid index, the `uint` frame index, and the seed. No shader can take time as a float. A float loses the precision that a hash needs after several days of run time.

## Rendering

Each boid draws as one camera-facing quad with additive blending. HDRP bloom supplies the glow.

**Draw call.** Issue one procedural draw with 6 vertices per boid. The vertex shader reads boidsA by `SV_VertexID / 6` and builds the quad in view space. The preferred route is an HDRP Custom Pass at the Before Post Process injection point that calls `DrawProcedural`, so that bloom applies to the boids. If the Custom Pass route fails on the installed HDRP version, use VFX Graph with boidsA as a `GraphicsBuffer` input.

**Blend state.** Use `Blend One One`, `ZWrite Off`, `ZTest Always`, and `Cull Off`. Additive blending is independent of draw order, so no sorting is necessary.

**Color.** The hue of a boid shifts with its speed.

```
t     = saturate((speed - minSpeed[a]) / (maxSpeed[a] - minSpeed[a]))
hue   = frac(baseHue[a] + hueShift * (t - 0.5))
color = hsvToRgb(hue, 0.85, 1.0) * intensity
```

The default `hueShift` is 0.12 of the hue wheel, about 43 degrees. The default keeps each species recognizable while fast and slow boids differ. Output HDR color values above 1.0 so that dense clusters bloom toward white.

**Point shape.** The fragment shader applies a soft radial falloff, for example `exp(-4 * r * r)`. The default quad size is 0.35 world units. Clamp the quad to a minimum of 1.5 pixels on screen to stop flicker. When the clamp enlarges a quad, reduce `intensity` by the same area ratio.

**Volume settings.**

- Background: solid black. No sky, no fog, no lights.
- Exposure: Fixed mode. Automatic exposure must stay off, because automatic exposure pumps the brightness when flocks cluster.
- Bloom: on. Start at intensity 0.3 and threshold 1.0.
- Tonemapping: ACES or Neutral. Mark will select one by eye.
- Off: motion blur, depth of field, film grain, vignette, and temporal anti-aliasing. Temporal anti-aliasing smears small points.

**Camera.** Use a fixed perspective camera with a 40 degree vertical field of view. Place the camera on the negative Z axis, aimed at the origin. Set the distance at launch so that the ellipsoid fills 90 percent of the frame. The camera never moves.

**Caption.** Draw one line of text in the bottom-left corner at 25 percent white, for example `Seed 48213 | Day 12`. Move the caption by a few pixels each hour to protect the panel. The F1 key toggles the caption.

## Hardware scaling

Flock Display measures the GPU one time at launch and selects the largest boid count that holds 60 frames per second.

**Calibration.** Run the steps below behind a black screen with vertical sync off.

1. Test the boid counts 125,000, 250,000, 500,000, 1,000,000, 2,000,000, and 4,000,000 in ascending order.
2. For each count, run 180 frames with a throwaway roll. Discard the first 60 frames. Record the median frame time of the remaining 120 frames.
3. Stop at the first count with a median above 12 milliseconds. Select the previous count.
4. Release the calibration buffers. Allocate the final buffers. Start the run with vertical sync on.

The 12 millisecond budget leaves headroom under the 16.7 millisecond frame. Calibration uses a uniform spread of boids, and flocking raises local density later. The neighbor cap bounds the extra cost.

**World size.** The world grows with the boid count so that `density` stays constant.

```
volume = boidCount / density
ry     = cbrt(3 * volume / (4 * PI * 1.6))
rz     = ry
rx     = 1.6 * ry
```

At 1,000,000 boids and a density of 0.05, the radii are about 230 by 144 by 144 units.

**Cache and overrides.** Save the calibration result to a JSON file keyed by GPU name. Later launches on the same GPU skip calibration. The command line argument `-boids <n>` sets the boid count directly. The argument `-recalibrate` forces a new calibration.

## Unattended operation

Flock Display must run for weeks with no operator. The requirements below protect a long run from the usual causes of failure.

**Window.** Run full screen and borderless at the native resolution of the display. Hide the cursor. Set `Application.runInBackground` to true.

**Sleep.** On Windows, call `SetThreadExecutionState` at launch so that the display and the system stay awake. The README must list the operating system settings that Mark sets by hand: screen saver off, automatic login on, and Windows Update active hours.

**Memory.** After launch, the steady state must make zero managed allocations per frame. Allocate GPU buffers one time. Confirm both with the Unity Profiler.

**Time.** Count frames in a `uint`. Compute the day count for the caption from the launch timestamp in the run record. Do not accumulate time in a float.

**Checkpoint.** Every 10 minutes, copy boidsA to disk with `AsyncGPUReadback`. Write to a temporary file, then rename the temporary file, so that a power loss cannot leave a half-written checkpoint. Keep the two newest checkpoints. Each checkpoint stores the seed, the frame index, the boid count, and the launch timestamp.

**Resume.** At launch, if a valid checkpoint exists, load the run record and the checkpoint and continue the run. Use the boid count from the checkpoint and skip calibration. The argument `-new` ignores the checkpoint and starts a new run.

**Launcher.** Supply `run.bat`. The launcher restarts Flock Display when the process exits with a non-zero code. The launcher stops when the process exits with code 0. The README must explain how to start the launcher at login with Task Scheduler.

**Log.** Write one line per hour: day count, frame index, and median frame time. Rotate the log file at 5 MB.

**Operator keys.** Three keys exist for the operator. Escape exits with code 0. F1 toggles the caption. F5, held for 2 seconds, deletes the checkpoints and starts a new run with a new seed.

## Milestones and acceptance tests

Build Flock Display in three milestones. Each milestone must pass its acceptance tests before the next milestone starts.

**Milestone 1: Core flock.** One species, the full GPU pipeline with the spatial grid, HDRP additive rendering, and the fixed camera.

- 500,000 boids hold 60 frames per second on an RTX 3070 at the native resolution of the display.
- Flocks form within 60 seconds and stay inside the ellipsoid.
- The Profiler shows zero managed allocations per frame.

**Milestone 2: Species and launch roll.** The ranges file, the seeded roll, both matrices, the hue shift, the run record, and calibration.

- Two launches with one seed write identical rolled values to the run record.
- Two launches with different seeds show different species counts, colors, or behavior.
- Calibration selects a boid count, and the run holds 60 frames per second for 30 minutes.

**Milestone 3: Unattended operation.** Checkpoint and resume, the launcher, sleep prevention, the caption, the log, and the operator keys.

- A 72 hour soak test finishes with no crash. The median frame time at hour 72 is within 10 percent of the median at hour 1. Process memory is flat.
- After a forced kill of the process, the launcher restarts Flock Display and the run resumes from a checkpoint less than 10 minutes old.
- A debug-build key writes non-finite values into 1,000 boids. The simulation recovers on the next frame.

**Out of scope.** Trails, audience interaction, audio, and rule changes during a run.

## Open decisions for Mark

Three decisions are open. The spec builds the stated default for each decision until Mark changes the default.

- [ ] **Checkpoint and resume.** The default is on, so that a power loss in week three does not erase the run. Turn the checkpoint off if every restart should be a new roll.
- [ ] **Caption and time-lapse.** The default caption is on. An hourly screenshot for a time-lapse video is not in the spec and can be added to Milestone 3.
- [ ] **Display.** The resolution and panel type of the lab monitor are unknown. A 4K panel raises the fill cost of the additive quads. An OLED panel makes the caption position shift more important.
