# Grasp Kit

[![Unity 6](https://img.shields.io/badge/Unity-6000.0-000000?logo=unity&logoColor=white)](https://unity.com/releases/editor/archive)
[![UPM](https://img.shields.io/badge/UPM-com.ram.grasp--kit-2563eb)](package.json)
[![License: MIT](https://img.shields.io/badge/License-MIT-22c55e.svg)](LICENSE.md)
[![GitHub release](https://img.shields.io/github/v/release/ramalingamthangamani/unity-pose-capture?label=release)](https://github.com/ramalingamthangamani/unity-pose-capture/releases)

> **Pose Capture (Grasp Kit)** — record how a hand holds a tool inside VR, mirror the grasp across hands, and replay it on every grab interactor. Unity 6.

**Record how a hand holds a tool, once, from inside the headset — and have every hand hold it
that way from then on.** A recording is two things: where the tool sits in the hand, and how the
fingers close round it.

It is a standalone Unity package (`com.ram.grasp-kit`). Nothing under `Runtime/` names a grab
framework, a UI package, the editor, or any project-specific code.

## Install

Package Manager ▸ **Add package from git URL** (or **Add package from disk…** pointing at `package.json`), or add to `Packages/manifest.json`:

```json
"com.ram.grasp-kit": "https://github.com/ramalingamthangamani/unity-pose-capture.git#v1.0.0"
```

You can also copy the package folder into `Assets/` or export a `.unitypackage` via **Tools ▸ Grasp Kit ▸ Export Package…**.

```
Assets/GraspKit/
  Runtime/                the package: library, maths, tool, recorder          (no references)
  Adapters/Meta/          Meta Interaction SDK bridge                           (deletable)
  Adapters/Meta/Editor/   one-click scene wiring for Meta grabbables            (deletable)
  Editor/                 library inspector, autosave, menu, export
  Tests/                  EditMode tests, including the package boundary
```

---

## Set up a project (once)

1. Open the scene that holds your tools.
2. **`Tools ▸ Grasp Kit ▸ Meta ▸ Wire Scene Grabbables`**. Every `Grabbable` gets a `Grasp Tool`
   and a `Meta Grasp Transformer`, and a library asset is created at
   `Assets/ScriptableObjects/GraspKit/GraspLibrary.asset`.
3. Open the FIRST scene your application loads and run
   **`Tools ▸ Grasp Kit ▸ Meta ▸ Add Recorder To Scene`**.
4. Save both scenes.

Nothing about how a tool is held changes until you record a grasp for it.

⚠ The rig must **draw hands**. The kit places a tool from the wrist of the hand you see, and a
rig that draws controllers has no wrist. Hands driven by controllers are fine, and are what the
kit was built for.

---

## Record a grasp (in the headset)

| Step | Do this |
|---|---|
| 1 | **Click both thumbsticks in together and hold for a second.** Both controllers buzz and a prompt appears. Recording is on. |
| 2 | **Pick the tool up in one hand, anywhere on it.** That chooses the tool. While recording is on it is held loosely, wherever you took it, even if that hand has a grasp recorded, so it stays out of the other hand's way. Your OTHER hand is now the one being recorded, and it cannot grab. |
| 3 | **Put your other hand on the tool** the way it should hold it. Close its fingers with its own **trigger** (index finger) and **grip** (the other three). Squeeze part way to close them part way. |
| 4 | **Press B** if the tool is in your right hand, **Y** if it is in your left. Both controllers buzz: recorded. |
| 5 | **You are now in CHECK.** Let go of the tool and pick it up with either hand to see the grasp. |
| 6 | **Press B or Y to go back to RECORD** and take another. |
| 7 | Click both thumbsticks again to finish. |

**To clear a grasp**, do steps 1–3 and HOLD B / Y for a second and a half instead of pressing it.

### RECORD and CHECK

While recording is on the kit is in one of two modes, and the prompt says which.

| Mode | Tools are held | You get there by |
|---|---|---|
| **RECORD** | loosely, wherever you took them | switching recording on, or pressing B / Y in CHECK |
| **CHECK** | in their recorded grasp | recording a take, or pressing B / Y with empty hands |

They cannot be one mode. A tool snapped into the holding hand's grasp sits exactly where the
other hand has to go, so recording needs replay off; a grasp cannot be judged without seeing
it, so checking needs replay on. With recording switched off, grasps are always replayed.

**You normally record one hand.** The other hand uses the same grasp mirrored, fingers and all,
with nothing to switch on: record the left, pick the tool up with the right, and it is there.
Record the second hand only for a tool that is genuinely held differently in it, or whose
mirrored grasp sits wrong.

The prompt names the tool and says whether it already has a grasp, before you press anything.
If a take is refused it says why, and the controller gives one long low buzz instead of a short
sharp one.

### What gets saved, and where

- **In the editor (Quest Link):** straight into the library asset, saved to disk on every take.
  Stopping Play loses nothing.
- **In a development build on the headset:** into a file,
  `<persistentDataPath>/<LibraryName>.grasps.json`, written on every take. Copy it off the
  headset and bring it in with **`Tools ▸ Grasp Kit ▸ Import Grasps Recorded On A Headset…`**.
- **In a release build** the recorder switches itself off.

---

## Fingers that should keep moving

A held tool freezes the fingers in their recorded shape. For a tool with a trigger that is
wrong for the index finger.

Select the library asset, find the tool, and tick the fingers to leave **free**. A free finger
keeps following the wearer's own input while the rest hold the recording.

---

## Why it is built this way

### The tool is placed from the WRIST

A rig has several interactors per hand — a controller grab, a hand grab, a distance grab — and
each anchors a grab on a point of its own. A grasp measured from one of those replays wrong under
every other one, by the distance between them, and nothing logs.

The wrist is the one frame they share, and it is the frame the fingers are posed from. So the
tool and the fingers keep the relationship they were recorded in, whichever interactor made the
grab.

### Holding the tool is what chooses it

The recorder never works out which tool you mean from where your hand is. A grasp recorded onto
the wrong tool is indistinguishable, in the library, from one somebody meant.

### Fingers are written in the hand visual's own update

The SDK poses every joint and then raises an event. The kit writes there: after every one of the
SDK's writes, before anything is drawn, with no execution order to get wrong. Only the DRAWN hand
is touched. The hand data that poke, ray and grab read is left exactly as tracked.

### Nothing is added to the rig

The hands are found at runtime. There is no component to put on a rig, no prefab to edit, and no
stand-in rig to re-copy.

### Mirroring is one linear map

A left hand is a mirror image of a right one, not a rotated copy, and every hand skeleton picks
its own axes. The kit reads both hands' anatomical axes from the rig — toward the fingers, out of
the back of the hand, toward the thumb — and stores them in the library, so the mirror is exact
on any skeleton.

A reflected tool is a mirror-image object, which a rigid instrument is not unless it is
symmetric. So a grasp is mirrored about the tool's own plane of symmetry.

**⚠ That plane goes through the tool's MESH, not its pivot.** A pivot is wherever the mesh was
exported from and is routinely nowhere near the tool — 23 cm away on the marker pen this was
found on. A mirror about the pivot puts the tool twice that distance from the hand, and nothing
logs, because the pose is a valid pose.

The plane is measured when a grasp is recorded: the plane the tool's geometry is most nearly
a **mirror image of itself** across. Every substantial mesh of the tool is reflected and the
distance its vertices land from the tool is scored; the three axes of the largest mesh are
the starting candidates, and the winner is then **tilted** toward the best plane, because a
tool's plane of symmetry is not always a mesh axis (an articulated jig's lay 25° off, and a
plane tilted by θ returns the mirrored tool rotated by 2θ).

⚠ The thinnest side is NOT the rule: a blade is thinnest across its plane of symmetry, but a
pair of pliers is thinnest across its flat and symmetric only BETWEEN its arms.

⚠ **A rod-shaped tool is nearly a mirror image across every plane through its length**, and
only a jaw or an edge on one side tells those planes apart — choose wrong and the other hand
holds it turned 180° about its length. A close call is re-scored at four times the
resolution; a dead heat after that is flagged **TWO PLANES TIE** on the take and in the
library report. If the mirrored grasp comes out turned, type the other axis as the normal in
the library, or record that hand.

A mesh with Read/Write disabled is read back from its GPU vertex buffer, so imported
instruments are measured without touching their import settings. The plane is stored on the
grasp and shown in the library, where it can be typed over. `Tools ▸ Grasp Kit ▸ Measure
Mirror Planes From Open Scenes` re-measures every recorded tool and prints its scores.

⚠ A tool that is not symmetric about any plane has no correct mirror. The take says so in
the console (asymmetry above 2 %). Record both hands for it.

### CHECK says what each grab applied

While recording is on, every grab is named on the CHECK card and in the console:
`Rongeur in RIGHT hand: MIRRORED from the Left hand's recording, with fingers`, or
`free grab — nothing recorded for either hand`, or `free grab — no drawn wrist to place
from`. A grasp that never ran and a grasp that sat wrong used to look the same.

### A finger shape belongs to one skeleton

A joint's rotation is measured in its parent's axes. Each shape is stamped with the skeleton it
was taken from and is only replayed onto that one. On a different skeleton the tool is still
placed, the fingers follow the wearer, and the console says so.

---

## Traps

- **⚠ Both transformer slots of a `Grabbable` must be filled.** `Grabbable.Start` makes its
  defaults only while BOTH are empty. With the one-grab slot alone filled, a two-handed grab has
  no transformer and the tool freezes in mid-air, still held. The wiring builder fills both.
- **⚠ A tool with authored `HandGrabPose`s is refused.** The SDK already owns how it sits in the
  hand.
- **⚠ Keep the library outside the package folder.** Exporting the kit would otherwise carry one
  project's grasps into the next.
- **⚠ An inactive tool does nothing.** The report names any wired tool that is inactive in the
  hierarchy.
- **⚠ The hand being recorded cannot grab, by design.** Its grip closes its fingers, and the same
  control would otherwise pull the tool out of your other hand.

---

## Taking it to another grab framework

Delete `Adapters/Meta/` and write two things:

1. **A rig adapter**: a component implementing `IGraspRig`. It answers where a hand's wrist is
   drawn and how its fingers are curled, reports two buttons, stops a hand grabbing, and buzzes a
   controller. Put it beside the `Grasp Recorder`.
2. **A grab adapter** beside each tool's `Grasp Tool`. When a hand takes the tool:

   ```csharp
   tool.SetHolders(left, right);                        // keep this true, always

   if (tool.TryResolve(hand, out GraspResolved grasp))
   {
       solver.Begin(wrist, toolPose, grasp.Local, settleSeconds);
       // each frame:  tool.Target pose = solver.Step(wrist, Time.deltaTime)
       // fingers:     Slerp each joint from live to grasp.Shape.Joints[i]
   }
   // else: leave the grab exactly as the framework does it
   ```

`GraspSolver`, `GraspFingerBlend` and `GraspMath` are plain classes with no scene in them.
`MetaGraspTransformer` and `MetaGraspHands` are the worked example.

---

## Menu

| Item | Does |
|---|---|
| `Tools ▸ Grasp Kit ▸ Create Grasp Library` | Finds the project's library, or creates one. |
| `… ▸ Import Grasps Recorded On A Headset…` | Merges a `.grasps.json` written by a build. |
| `… ▸ Measure Mirror Planes From Open Scenes` | Measures each recorded tool's plane of symmetry from its mesh. |
| `… ▸ Export Package…` | Writes the folder out as a `.unitypackage`, without dependencies. |
| `… ▸ Meta ▸ Report Scene Grasp Wiring` | Read-only audit, one line. |
| `… ▸ Meta ▸ Wire Scene Grabbables` | Wires every `Grabbable`. Safe to run again. |
| `… ▸ Meta ▸ Unwire Scene Grabbables` | Removes what Wire added. The library is untouched. |
| `… ▸ Meta ▸ Add Recorder To Scene` | Adds the recorder and its rig adapter. |
| `… ▸ Meta ▸ Replace GrabPoseKit Wiring In Open Scenes` | One-off migration from GrabPoseKit. |

## Assemblies

| Assembly | References | Guard |
|---|---|---|
| `GraspKit` | **nothing** | — |
| `GraspKit.Editor` | `GraspKit` | Editor only |
| `GraspKit.Adapters.Meta` | `GraspKit`, `Oculus.Interaction`, `Oculus.VR` | compiled only when both Meta packages are present |
| `GraspKit.Adapters.Meta.Editor` | the three above | same, Editor only |
| `GraspKit.Tests` | `GraspKit`, `GraspKit.Editor` | Editor only, `UNITY_INCLUDE_TESTS` |

---

## Requirements

- Unity **6000.0** (Unity 6) or newer
- An XR rig that renders hands
- Meta XR Interaction SDK is optional - only the included adapter needs it

## Documentation

- [Documentation~/index.md](Documentation~/index.md) - full package guide
- [CHANGELOG.md](CHANGELOG.md) - release history
- [LICENSE.md](LICENSE.md) - MIT license

## Contributing

Issues and pull requests are welcome. For larger changes, please open an issue first so the approach can be discussed.

## Contributors

Built and maintained with:

- [Charan B](https://github.com/Charanbtech)
- [Prabakaran R](https://github.com/praba-gits)
- [Surya](https://github.com/Surya507)

## License

MIT License — Copyright (c) 2026 VR Knee Surgery. See [LICENSE.md](LICENSE.md).
