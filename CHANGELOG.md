# Changelog

## [1.0.0] - 2026-12-11
- Extracted `GraspKit` into a standalone Unity Package Manager (`com.ram.grasp-kit`) package.
- Zero-dependency `Runtime/` assembly with `GraspLibrary`, `GraspTool`, `GraspRecorder`, `GraspSolver`, and `GraspMath`.
- Automatic mesh-symmetry-plane mirroring across hands (including GPU vertex buffer fallback when Read/Write is disabled).
- Optional `Adapters/Meta` and `Adapters/Meta/Editor` assemblies gated by `versionDefines` (`com.meta.xr.sdk.interaction` and `com.meta.xr.sdk.core`), skipped automatically when Meta SDK is absent.
- Editor tools for library creation, headset `.grasps.json` import, mirror-plane measurement, one-click Meta scene wiring, and `.unitypackage` export.
