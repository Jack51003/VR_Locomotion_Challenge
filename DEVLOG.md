# Dev Log: Tilt-Board Mini-Map Locomotion

Running record of every iteration of the VR locomotion project: what changed, why, what was tested,
and what is still open. Newest iteration at the bottom. Add a new section for every change set
(template at the end of this file).

- **Repo:** https://github.com/Jack51003/VR_Locomotion_Challenge (branch `main`)
- **Base project:** https://github.com/teamdarmstadt/VR-locomotion-parkour
- **Engine:** Unity 6000.6.6f1, built-in render pipeline, Meta XR SDK 209, OpenXR 1.19
- **Target:** Meta Quest 3S (Android, IL2CPP, ARM64, min API 32 / target API 34)
- **Scene:** `Assets/Scenes/ParkourChallenge.unity`
- **Setup and tuning guide:** [`Assets/MiniMapLocomotion/SETUP.md`](Assets/MiniMapLocomotion/SETUP.md)

---

## Iteration 0: Project setup (2026-11)

**Goal:** get the course project running on a Quest 3S with Unity 6000.6.6f1.

**Changes**
- Upgraded from Unity 6000.0.60f1 to 6000.6.6f1.
- Meta XR SDK 78 → **209** (78 doesn't compile on Unity 6.6). Removed the deprecated Oculus XR Plugin and the
  Meta XR Simulator (version not downloadable / incompatible).
- Switched XR Plug-in Management to **OpenXR** with Meta Quest support, Meta XR feature and Touch / Touch Plus
  controller profiles.
- Android target API **34** (Gradle failed on API 32 licence).
- Added `Assets/Editor/QuestOpenXRSetup.cs`: menu **Tools → Quest Setup** (*Use OpenXR for Quest + Link*,
  *Build APK* → `Builds/VRParkour.apk`).
- `.gitignore`, README.

**Tested:** APK built, installed and ran on the Quest 3S.

---

## Iteration 1: Tilt-board mini-map locomotion (2026-12-12)

**Goal (from the pitch):** Super Monkey Ball-style locomotion. A diegetic mini-map board in your hands shows
a scaled copy of the course; tilting it rolls a ball, and the player follows the ball. The world and horizon
stay level. Near obstacles the board's sliders and knobs move/rotate them into a ghost target. Speedrun timer
and coin counter.

**Key design decision: physics at full scale.** At 1:40 the mini ball would be ~2 cm across and tunnel through
the floor (Unity's contact offset is 1 cm). Instead a full-size invisible ball (r = 0.4 m) rolls on the real
course colliders, the rig follows it, and the mini-map is only a visual mirror. Slopes, gaps and falls match
the real course exactly, and the mini-map needs no physics.

**New: `Assets/MiniMapLocomotion/`** (namespace `MiniMapLocomotion`)

| File | Job |
|---|---|
| `Scripts/MiniMapBoardController.cs` | Board held on the left controller; neutral-grip calibration; tilt → roll direction (deadzone, max tilt, response curve, sensitivity, smoothing); levels out while stabilized |
| `Scripts/MiniMapBallLocomotion.cs` | Rolling physics: acceleration, max speed, reverse boost, air control, idle braking, trigger brake, jump with coyote time and input buffer, freeze/unfreeze |
| `Scripts/PlayerWorldSynchronizer.cs` | Moves the rig root with the ball (position only); fall detection (kill height, max air time) → respawn at `ParkourCounter`'s checkpoint |
| `Scripts/MiniMapReplica.cs` | Builds the mini course at runtime from the course meshes, clips it to the board, mirrors coins/banners/movable objects/ghosts live |
| `Shaders/MiniMapClippedLit.shader`, `Shaders/MiniMapGhost.shader` | Clipped replica material; see-through ghost |
| `Scripts/InteractableCourseObject.cs` | Movable obstacle: per-control ranges (X, Y/Z, yaw, pitch/roll), ghost target, alignment tolerance, snap and lock |
| `Scripts/Controls/MiniMapControl.cs`, `MiniMapSliderControl.cs`, `MiniMapKnobControl.cs` | Grabbable sliders/knobs on the frame with highlight and haptic ticks |
| `Scripts/MiniMapInteractionController.cs` | Picks the nearest obstacle, stabilizes the board (level + freeze ball), routes controls to the obstacle, hint text |
| `Scripts/SpeedrunCourseManager.cs` | Timer, coins, splits, falls, saved best time, HUD; mirrors `ParkourCounter` |
| `Scripts/CourseTrigger.cs` | Drop-in trigger: Start / Checkpoint / Finish / Coin / KillZone / BoostPad |
| `Scripts/MiniMapInput.cs`, `HapticPulser.cs`, `MiniMapExclude.cs` | OVRInput wrapper, timed haptics, "keep off the map" marker |
| `Editor/MiniMapSetupMenu.cs` | **Tools → Mini-Map Locomotion**: 1. layers & physics, 2. create rig in scene, 3. demo T-bridge |
| `Editor/MiniMapBatchBuild.cs` | Headless: setup + save scene + build APK |
| `SETUP.md` | Setup, controls, tuning tables, level-design notes, troubleshooting |

**Changed**
- `Assets/Scripts/LocomotionTechnique.cs`: new `miniMapSync` field. When set, the old two-trigger locomotion is
  skipped and B/Y respawn goes through the ball. Empty = original behaviour.
- `Assets/Editor/QuestOpenXRSetup.cs`: *Build APK* now fixes two OpenXR validation errors first (Hand Tracking
  Subsystem required by Meta Hand Tracking Data Source; Optimize Buffer Discards is Vulkan-only, the project
  uses OpenGL ES).
- Project settings: layers `PlayerBall` (8) and `MiniMap` (9); PlayerBall collides only with the course; MiniMap
  collides with nothing; fixed timestep 1/72 s.
- `ParkourChallenge.unity`: `MiniMapSystem` rig + demo T-bridge (~8 m ahead of the start).

**Controls (iteration 1):** board in the left hand; tilt = roll, left trigger = brake, X = jump, left thumbstick
click = recalibrate, B/Y = respawn; near an obstacle the right hand touches the board to stabilize, right grip
grabs sliders/knobs.

**Tested**
- Offline C# compile: 0 errors. APK built and installed; on the Quest 3S the game reached the focused VR state,
  the replica built (413 pieces, 2 moving proxies), steady 72/72 fps, no script exceptions.

**Found in playtest**
- Coins didn't register (fixed in iteration 2).
- Board stuck to one hand; wanted a grabbable, two-handed board (done in iteration 2).

**Known issues / design notes**
- The course was built for a flying technique: some coins float 2–9 m up, the last checkpoint is 13 m up.
  Needs jumps, boost pads or movable platforms.
- Roads have no edges; rails or kill zones would make falls fairer.
- If the replica gets slow, add `MiniMapExclude` to `Environment/decorations`.

---

## Iteration 2: Coin fix + grabbable two-handed board (2026-12-12)

**Playtest feedback:** coins aren't collected; the board should be a grabbable object you hold and tilt with
both hands, not something glued to one hand.

### Coin pickup fix
- **Cause:** coins (`ForestCoinParkour` prefab) sit 1.8 m above their spawn point, scaled 1.5×, so their trigger
  box spans roughly 1.0–2.6 m up. Pickups go through the rig's trigger capsule on `LocomotionTechnique`, which is
  centred on the rig origin (your feet) and only reached ~0.85 m up. The old flying locomotion moved you
  through the air so it touched them; the ball keeps your feet on the road, so it never did.
- **Fix:** `PlayerWorldSynchronizer` now stretches that capsule over the whole body at start
  (*Fit Rig Trigger To Body*, *Body Trigger Height* 2.1 m, *Body Trigger Radius* 0.6 m). This also helps banners
  and the object-interaction triggers.

### Grabbable board
- `MiniMapBoardController` rewritten:
  - The board lives in the rig's tracking space (travels with you) and **docks in front of your chest** until
    you grab it.
  - **Grip** at the board grabs it. **One hand:** follows that hand. **Two hands:** position between the
    hands; the line between them sets roll; the average of the controllers' up sets pitch.
  - **Every grab starts level** (your grip at that moment = flat), so the ball never launches on pickup.
    Switching between one and two hands doesn't jump either.
  - Released: no tilt input, the board levels out and floats where you left it; farther than 1.2 m from your
    head it flies back to the dock.
  - Thumbstick click: re-level while holding, return to dock while not holding.
  - New Inspector groups **Grabbing** (zone size, margin, grab/release thresholds, haptic) and **Dock** (offset,
    follow speed, return on release, max float distance, level speed); *One Hand Tilt Scale*.
  - Removed: holding hand, hold offset, auto-calibrate delay (each grab calibrates).
- `MiniMapControl`: sliders/knobs can be grabbed by **either hand that isn't holding the board**. A control
  within reach takes priority over grabbing the board (only while an obstacle is in range, since controls are
  disabled otherwise).
- `MiniMapInteractionController`: stabilize = obstacle in range **and** board held with one hand while the other
  hand rests on it (or a control is grabbed). Two grips on the board is always roll mode.
- `MiniMapBallLocomotion`: jump on **A or X**, brake on **either** index trigger.
- `SETUP.md`: controls and troubleshooting updated.

**Controls (iteration 2)**

| Input | Action |
|---|---|
| Grip at the board (one or both hands) | Grab it |
| Tilt while holding | Roll |
| Release both grips | Coast; board floats and levels |
| Either index trigger | Brake |
| A / X | Jump |
| Thumbstick click | Re-level (holding) / return board to dock (not holding) |
| B / Y | Respawn at checkpoint |
| Near obstacle: hold with one hand, rest the other on the board | Stabilize |
| Grip on slider / knob with a free hand | Move the obstacle |

**Tested**
- Offline C# compile: 0 errors.
- APK built, installed and launched on the Quest 3S: focused VR state, pickup capsule fitted (2.10 m × 0.60 m),
  replica built (413 pieces), 72/72 fps, no script exceptions.
- Not yet playtested: coin pickups, two-handed feel, controls with the new grab rules.

**Open questions for next playtest**
- Is the two-hand pitch (from controller "up") natural, or should pitch come from the hands' forward direction?
- Should one-handed tilting be weaker (*One Hand Tilt Scale* < 1)?
- Dock height/distance comfortable (*Dock Offset* 0, -0.45, 0.42)?

---

## Iteration 3: Trigger grab instead of hand grab (2026-12-12)

**Playtest feedback:** grabbing the board by reaching for it with the hands/grips felt bad. Use the
controllers' buttons, specifically the triggers, to grab the map.

**Changes**
- `MiniMapBoardController`: new **Grab Button** (default *Index Trigger*) and **Grab From Anywhere**
  (default on). Pressing a trigger grabs the board wherever the controller is: the board keeps its distance
  and follows that controller's movement and rotation. Both triggers = two-handed hold (same roll/pitch frame
  as iteration 2). Turn *Grab From Anywhere* off to require the controller to be at the board again.
- `MiniMapBallLocomotion`: brake moved from the index triggers to a firm squeeze of **either grip**
  (new **Brake Button**, default *Grip*, threshold 0.8 so resting fingers don't brake). The threshold field was
  renamed `brakeButtonThreshold` so the scene picks up the new default.
- Sliders/knobs still grab with the **grip** of a controller that isn't holding the board, so they no longer
  compete with the board's button.
- Hint text and `SETUP.md` updated.

**Controls (iteration 3)**

| Input | Action |
|---|---|
| Hold one or both index triggers | Grab the board (from anywhere) |
| Tilt while holding | Roll |
| Release both triggers | Coast; board floats and levels |
| Squeeze either grip | Brake |
| A / X | Jump |
| Thumbstick click | Re-level (holding) / return board to dock (not holding) |
| B / Y | Respawn at checkpoint |
| Near obstacle: hold one trigger, touch the board with the other controller | Stabilize |
| Grip on slider / knob with the free controller | Move the obstacle |

**Tested**
- Offline C# compile: 0 errors.
- APK built, installed and launched on the Quest 3S: focused VR state, replica built, 72/72 fps, no script
  exceptions. Trigger grab and grip brake not yet playtested.

**Open questions**
- If the hand models themselves look wrong: the Meta hand-tracking features are enabled in OpenXR, so the
  headset may switch to hand tracking when controllers are put down. Disable them if controllers-only is wanted.
- Is braking on the grip comfortable while holding the triggers?

---

## Iteration 4: Tutorial, checkpoint T tasks on the board, whole-course 2D map (2026-12-12)

**Playtest feedback:** the demo T-bridge works. It wasn't clear that sliders/knobs only react to the grip (side
button), so a visual tutorial is needed. The T task at every checkpoint should also work with the board. The
mini-map should show the entire course in 2D.

**Changes**
- **Tutorial** (`Scripts/MiniMapTutorial.cs`, new):
  - A panel above the board walks through 6 steps: grab with triggers → tilt to roll → grip to brake →
    A/X jump → thumbstick click → using sliders/knobs. Each step finishes when you do it.
  - Labels on the controllers point (with a line) at the button the current step needs, e.g.
    "GRIP (side) – brake / sliders".
  - Afterwards: when a movable object is in range, the grip/trigger labels come back on the free controller,
    and every usable slider/knob shows what it does ("slide: left / right", "twist: turn", ...). At a T task
    the A/X label shows "start / done".
  - Options: run tutorial, only first launch (PlayerPrefs), always show controller labels, show control labels.
- **Sliders/knobs** now grab with **grip or trigger** (`GripOrTrigger`); a control under the controller wins
  over grabbing the board.
- **Checkpoint T task** (`Scripts/SelectionTaskBoardBridge.cs`, new): the original `SelectionTaskMeasure` task
  (line up a T with a target, 5 rounds per checkpoint) now works with the board.
  - A/X starts a round and finishes it; jumping is blocked in the task area.
  - The spawned T gets a runtime `InteractableCourseObject`: bottom slider = left/right, right slider =
    up/down, top-left knob = turn, bottom-left knob = tip. Axes are as seen from the task panel.
  - The board is stabilized automatically while a round runs.
  - The target T is re-posed to a random pose the 4 controls can reach exactly (a free T has 6 DOF).
  - Time and error are still measured and recorded by the original scripts.
  - Hand grabbing (MyGrab) and the physical start/done buttons still work.
- `InteractableCourseObject`: `ConfigureRuntime` (for objects spawned at runtime), an axis frame for
  sliders/tilt, `Rebase`, `PoseForOffsets`, optional ghost, ghost cleaned up on destroy.
- `MiniMapInteractionController`: `PreferredTarget`, `ForceStabilize`, `OverrideHint` (used by the bridge);
  hint mentions grip/trigger.
- `MiniMapBallLocomotion`: `JumpBlocked`.
- **Whole-course 2D map** (`MiniMapReplica`):
  - *WholeCourse* mode now auto-fits the entire route on the board: bounds of the banners, coins and task
    areas plus padding (*Fit To Route*, *Route Tags*, *Route Padding*), sized so no corner is cut off as the
    world-aligned map turns.
  - Heights are squashed (*Height Flatten* 0.08) for a flat, top-down map look. The ball marker moves across it.
  - The scene's replica was switched to WholeCourse.
- Editor: **Tools → Mini-Map Locomotion → 4. Upgrade Existing Rig** (adds tutorial + bridge, WholeCourse,
  grip-or-trigger controls; idempotent). `CreateRig` and the batch build call it.
- `SETUP.md`: T task section, upgrade section, new tuning rows.

**Controls (changes only)**

| Input | Action |
|---|---|
| Grip **or trigger** on a slider / knob (free controller) | Move the object |
| At a checkpoint T task: A / X | Start round / finish round |

**Tested**
- Offline C# compile: 0 errors.
- APK built, installed and launched on the Quest 3S: upgrade applied, 72/72 fps, no script exceptions.
- First build fitted the map to every mesh: 559 x 534 m (background scenery), so the route was tiny. Changed to
  fit the **route** instead (objects tagged banner / coin / objectInteractionTask + the ball, 12 m padding):
  **117 x 207 m, scale 1:1253**.
- Not yet playtested: tutorial steps, controller label positions, T task with the board, map readability.

**Open questions**
- Is the whole course readable at this size, or is a zoom toggle (whole course ↔ follow ball) needed?
- Are the controller label positions right on the Touch Plus controllers? (They're estimated offsets.)
- Is the 4-DOF T task fair compared to the original 6-DOF hand version? The recorded errors aren't directly
  comparable.

---

## Template for the next iteration

```markdown
## Iteration N: <short title> (YYYY-MM-DD)

**Goal / feedback:** what we wanted to change and why.

**Changes**
- `path/to/File.cs`: what changed.

**Controls** (only if they changed)

**Tested**
- What was checked (compile, build, headset, playtest) and the result.

**Known issues / open questions**
- ...
```
