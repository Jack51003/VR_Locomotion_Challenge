# Mini-Map Tilt Locomotion: Setup & Tuning

A board with a small copy of the course floats in front of you. Hold one or both index triggers to grab it
(from wherever your controllers are) and tilt it: a ball rolls and you move with it. Near a movable obstacle,
release one trigger and touch the board with that controller: the board levels out, the ball freezes, and the sliders and knobs on the frame move or rotate the obstacle.

Change history: see [DEVLOG.md](../../DEVLOG.md) in the project root.

---

## How it works (read this once)

```
 Controllers ─(trigger)─► MiniMapBoard ──(tilt)──► MiniMapBallLocomotion ──(position)──► PlayerWorldSynchronizer ──► OVR rig root
                        │                     full-size invisible ball,              feet = bottom of ball,
                        │                     rolls on the REAL course colliders     position only (horizon stays level)
                        ▼
                     MiniMapReplica  ◄── mirrors ball / coins / banners / movable objects every frame (visual only)
```

**Why the physics runs on the real course, not on the mini-map:** at 1:40 the mini ball would be about
2 cm across, sitting on 1 cm contact offsets. It would tunnel through the floor and jitter. Running the
physics on a full-size ball makes slopes, gaps, collisions and falls match the real course exactly. The
mini-map ball is a picture of it, so you don't need any physics layers for the mini-map at all.

| Script | Lives on | Job |
|---|---|---|
| `MiniMapBoardController` | MiniMapBoard | Grabbable with one or both index triggers (from anywhere), docks in front of you when not held, turns tilt into a roll direction, levels the board while stabilized |
| `MiniMapBallLocomotion` | PlayerBall | Rolling, max speed, braking, jump, freezing |
| `PlayerWorldSynchronizer` | MiniMapSystem | Moves the rig with the ball; falls → respawn at the current checkpoint |
| `MiniMapReplica` | ReplicaRoot | Builds the mini course at runtime and keeps it in sync; clips it to the board |
| `InteractableCourseObject` | any movable obstacle | Ranges per control, ghost target, alignment, snapping |
| `MiniMapSliderControl` / `MiniMapKnobControl` | board frame | Grabbable controls (base class `MiniMapControl`) |
| `MiniMapInteractionController` | MiniMapSystem | Picks the nearest obstacle, stabilizes the board, wires controls → obstacle |
| `SpeedrunCourseManager` | MiniMapSystem | Timer, coins, splits, falls, saved personal best, HUD on the board |
| `CourseTrigger` | trigger volumes you add | Start / Checkpoint / Finish / Coin / KillZone / BoostPad |
| `SelectionTaskBoardBridge` | MiniMapSystem | Makes the checkpoint T task playable with the board: A / X start/finish, sliders/knobs move the T |
| `MiniMapTutorial` | MiniMapSystem | Step-by-step tutorial panel, button labels on the controllers, labels on usable sliders/knobs |
| `MiniMapExclude` | anything | Keeps that object off the mini-map |

It plugs into what's already in `ParkourChallenge`:
- `LocomotionTechnique` (on the rig root) still detects banners, coins and object-interaction triggers through its
  trigger capsule. Its new **Mini Map Sync** field turns off the old two-trigger locomotion and routes the
  B/Y respawn button through the ball.
- `ParkourCounter` still runs stages, coins and respawn points. The speedrun manager mirrors it.

---

## Step-by-step setup

### 0. Let Unity import the new files
Switch to the Unity window. It imports `Assets/MiniMapLocomotion` and recompiles. The Console should show no
red errors. You should now see a **Tools → Mini-Map Locomotion** menu.

### 1. Layers and physics: `Tools → Mini-Map Locomotion → 1. Configure Layers and Physics`
This:
- adds the layers **PlayerBall** and **MiniMap** (first free user slots, usually 8 and 9),
- sets the collision matrix:

  | | Default (course) | UI | locomotion | PlayerBall | MiniMap |
  |---|---|---|---|---|---|
  | **PlayerBall** | ✅ | ❌ | ❌ | ❌ | ❌ |
  | **MiniMap** | ❌ | ❌ | ❌ | ❌ | ❌ |

- sets **Project Settings → Time → Fixed Timestep** to `0.013889` (1/72 s, the Quest 3S refresh rate), so the
  ball moves smoothly every frame.

Check the result in **Project Settings → Physics → Layer Collision Matrix**. To do it by hand instead, untick the
boxes marked ❌ above.

### 2. Build the rig: open `ParkourChallenge`, then `Tools → Mini-Map Locomotion → 2. Create Mini-Map Rig In Scene`
This creates and wires up:

```
MiniMapSystem              PlayerWorldSynchronizer, SpeedrunCourseManager, MiniMapInteractionController
├─ PlayerBall              Rigidbody, SphereCollider (r = 0.4 m), MiniMapBallLocomotion  [layer PlayerBall, renderer off]
└─ MiniMapBoard            MiniMapBoardController   (moves into the rig's tracking space at runtime, docks in front of your chest)
   └─ MapPivot
      ├─ Base, Frame_*     the board (0.36 × 0.28 m, map area 0.28 × 0.20 m)
      ├─ YawCompensation
      │  └─ ReplicaRoot    MiniMapReplica  (Source Roots = Environment)
      ├─ Controls
      │  ├─ Slider_X (bottom)            → X position
      │  ├─ Slider_Vertical (right)      → Y (or Z) position
      │  ├─ Knob_Yaw (top-left)          → yaw
      │  └─ Knob_Tilt (bottom-left)      → pitch / roll
      ├─ HUD               timer · coins · falls · best
      └─ Hint              "Bridge nearby – touch the map…"
```

It also sets **LocomotionTechnique → Mini Map Sync** on the rig root.

Then check these fields:
1. **MiniMapSystem → PlayerWorldSynchronizer**: *Player Rig* = `OVRCameraRigInteraction` root (the object with
   `LocomotionTechnique`), *Ball* = PlayerBall, *Parkour Counter* = ParkourControl.
2. **ReplicaRoot → MiniMapReplica → Source Roots**: `Environment`. To make the replica cheaper, add a
   **MiniMapExclude** component to `Environment/decorations` (trees and buildings) or anything else you don't
   need on the map.
3. **Save the scene.**

### 3. Try it
- **Headset (recommended):** Quest Link on, press Play. Or build with **Tools → Quest Setup → Build APK**.
- **No headset:** press Play and use **WASD / arrow keys** to roll and **Space** to jump. That's enough to tune
  rolling feel. The board itself won't track.

**Controls:**

| Input | Action |
|---|---|
| Hold one or both index triggers (controller can be anywhere) | Grab the board (two controllers = most precise) |
| Tilt the controllers while holding | Roll. Each grab starts level, so the ball never jumps on pickup |
| Release both triggers | Ball coasts and slows down; the board levels out and floats where you left it |
| Squeeze either grip firmly | Brake |
| A or X | Jump |
| Thumbstick click (either) | While holding: re-level (current grip = flat). Not holding: board returns to the dock in front of you |
| B / Y | Respawn at the checkpoint (existing course behaviour) |
| Near an obstacle: hold with one trigger, touch the board with the other controller | Stabilize (board levels, ball freezes) |
| Grip or trigger on a slider / knob (controller not holding the board) | Grab and move it (a control under the controller wins over grabbing the board) |
| At a checkpoint's T task: A / X | Start a round / finish it (jump is off there) |

> The board waits in front of your chest until you first grab it. To grab it only when the controller is at
> the board, or with a different button, change **MiniMapBoard → Grab Button / Grab From Anywhere**. A released board that ends up more than
> 1.2 m from your head flies back to the dock. Tune all of this under **MiniMapBoard → Grabbing / Dock**.

### Upgrading a rig from an older version
`Tools → Mini-Map Locomotion → 4. Upgrade Existing Rig` (safe to run again): switches the map to the whole-course
2D view, adds the tutorial and the T-task bridge, and lets sliders/knobs be grabbed with grip or trigger. The
headless build (`MiniMapBatchBuild`) runs it automatically.

### Checkpoint T task with the board
At each checkpoint the course's original task (line up a T with a target T, 5 rounds) now works with the board:
1. Roll into the task area; the board shows *T task: press A / X to start*.
2. A / X spawns the T. The board levels and the ball freezes automatically.
3. Bottom slider = left/right, right slider = up/down, top-left knob = turn, bottom-left knob = tip forward/back
   (axes as seen from the task panel).
4. When the hint says *Aligned!*, press A / X to finish. Time and error are recorded by `SelectionTaskMeasure`
   exactly as before. Touching the original start/done buttons and grabbing the T by hand still work too.

Because the board has 4 controls and a free T has 6 degrees of freedom, the bridge re-poses the target T to a random
pose those 4 controls can reach exactly. Ranges and target randomness are on **MiniMapSystem → Selection Task Board Bridge**.

### 4. Add a movable obstacle
**Quick test:** put the Scene view pivot over a gap, then `Tools → Mini-Map Locomotion → 3. Create Demo T-Bridge`.
That creates `DemoTBridge` (with `InteractableCourseObject` and a kinematic Rigidbody) and `DemoTBridge_Target`
(where it should go; a ghost appears there in Play mode).

**Your own object:**
1. Select the object's root. It needs colliders so the ball can roll on it. Add **InteractableCourseObject**.
2. Create an empty GameObject at the pose the object should end up in. Drag it into **Target Pose**.
3. Set **Ghost Material** = `Assets/MiniMapLocomotion/Materials/MM_Ghost` (this material is created by step 2 or 3 of the menu).
4. Turn on the controls you want and set their ranges. Ranges are offsets from the starting pose, in world axes:
   - *X Range* (bottom slider), *Vertical Range* (right slider, Y or Z), *Yaw Range* (top-left knob),
     *Tilt Range* (bottom-left knob, pitch or roll).
5. *Interaction Radius* = how close the ball must be (the yellow gizmo sphere).
6. *Position / Angle Tolerance* = how close counts as "aligned" (the ghost turns green). With *Snap When Aligned*,
   letting go snaps it exactly into place. *Lock After Snap* makes it permanent.
7. Hook **On Snapped** up to anything you like: open a gate, play a sound, show a coin.

The obstacle and its ghost appear and move on the mini-map automatically.

### 5. (Optional) Course triggers for new sections
Add a Box Collider with **Is Trigger** on, and a **CourseTrigger** component:
- **Start / Checkpoint / Finish**: timer and splits (only used when `ParkourCounter` isn't assigned).
  Checkpoints also set the respawn point.
- **Coin**: counts and hides itself.
- **KillZone**: water, pits, out of bounds. Instant respawn.
- **BoostPad**: launches the ball along the object's blue (forward) axis. Tilt it upward for a ramp jump to
  elevated coins.

---

## Tuning "game feel" (all in the Inspector, all live-editable in Play mode)

> Unity forgets changes made in Play mode. Right-click the component header → **Copy Component**, stop Play, then
> **Paste Component Values**.

**MiniMapBoardController (input feel)**

| Field | Effect | Try |
|---|---|---|
| Tilt Deadzone Degrees | Ignores small hand wobble | 2–5 |
| Max Tilt Degrees | Tilt for full input. Lower = twitchy, higher = precise | 18–30 |
| Tilt Response (curve) | Flat start = fine control at small tilts | ease-in curve |
| Tilt Sensitivity | Overall multiplier | 0.8–1.3 |
| Input Smoothing | Hides jitter; adds a little lag | 0–0.08 |
| Stabilize Blend Speed / Resume Ramp Time | How fast the board levels / how gently rolling resumes | 12 / 0.6 |
| Orientation | *WorldAligned* (map matches the world, recommended) or *BoardRelative* | — |
| Hold Local Position / Euler | Where the board sits relative to the controller | — |

**MiniMapBallLocomotion (physics feel)**

| Field | Effect | Snappy speedrun | Floaty / beginner |
|---|---|---|---|
| Acceleration | Push at full tilt (m/s²) | 20–28 | 10–14 |
| Max Roll Speed | Top speed from tilting (m/s) | 14–18 | 8–10 |
| Reverse Boost | Extra push when turning around | 2–2.5 | 1.2 |
| Air Control | Steering in the air | 0.4–0.6 | 0.2 |
| Idle Braking | Slow-down when the board is level | 2–3 | 6 |
| Brake Deceleration | Trigger brake strength | 25–35 | 15 |
| Friction / Bounciness | Grip / bounce | 0.7 / 0 | 0.5 / 0.1 |
| Jump Impulse | 5 ≈ 1.3 m, 7 ≈ 2.5 m high | 6–7 | 5 |
| Coyote Time / Jump Buffer | Forgiving jump timing | 0.12 / 0.12 | 0.15 / 0.15 |

**MiniMapReplica (map readability)**

| Field | Effect |
|---|---|
| World To Mini Map Scale | 0.025 = 1:40 (about 11 × 8 m visible). Smaller numbers show more of the course |
| Mode | *WholeCourse* (default since iteration 4: the whole course as a flat 2D map, auto-fitted) or *FollowBall* (zoomed window around the ball) |
| Fit To Route / Route Padding | WholeCourse: fit the map to banners, coins and task areas (not the background scenery), with extra margin |
| Height Flatten | WholeCourse: vertical squash (0.08 = flat map look, 1 = true heights) |
| Fit For Any Heading | WholeCourse: shrink so no corner is cut off as the map turns with the world |
| Ball Marker Diameter | Size of the ball on the board |
| Clip Below / Clip Above | How deep / tall replica geometry is shown |

**PlayerWorldSynchronizer**: *Eye Height Offset* (seated play ≈ 0.6), *Kill Height*, *Max Air Time* (make it longer
than your biggest intentional jump).

---

## Level-design notes for this course
The original course was built for the two-trigger technique, which can fly. A rolling ball can't:
- **Elevated coins**: `SecondCoins/CoinSets (6–9)` float at 2.2–8.8 m. Use jumps, **BoostPad** ramps or
  movable platforms, as planned in your pitch.
- **Final section**: the `Second2FinalRespawn` point is at 13.4 m. Check there's ground under it, or move it.
- **No walls on the roads**: add low rails, or **KillZone** triggers over water and drops, so falls are quick
  and fair.
- The ball is a full 0.8 m sphere. Gaps narrower than that can't be fallen into; bumps taller than ~0.4 m
  need a jump.

## Performance (Quest 3S)
- The Console logs `[MiniMap] Replica built: N pieces…`. Keep N in the low hundreds. Use **MiniMapExclude** on
  decorations you don't need.
- In FollowBall mode only pieces near the ball are drawn. The replica shader is unlit-cheap (Lambert, no shadows).
- Keep the fixed timestep at 1/72 s. A lower rate makes the rig stutter; a higher one costs CPU.

## Troubleshooting

| Problem | Fix |
|---|---|
| Replica is pink | Shaders didn't import: check `Assets/MiniMapLocomotion/Shaders` compiled without errors; re-run menu step 2 so *Clipped Shader* is assigned |
| Replica spills past the board | *Board* field on MiniMapReplica must be set (it provides the clip box) |
| Ball doesn't move | You must hold the board (index trigger). Check *Board* on PlayerBall's MiniMapBallLocomotion; thumbstick click to re-level |
| Ball falls through the course | That geometry has no collider, or its layer is unticked in *Ground Layers* / the collision matrix |
| Old locomotion still moves me | Rig root → LocomotionTechnique → *Mini Map Sync* must be set |
| Rolling direction feels rotated | Use *WorldAligned* orientation; re-level with a thumbstick click |
| Board stabilizes by accident | Lower *Touch Distance* or enable *Require Button To Touch* on MiniMapInteractionController |
