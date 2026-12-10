Do not modify `./CHANGELOG.md`. This file is auto-generated and should never be modified by normal commits.

Package code must not get engine/editor internals through `InternalsVisibleTo` in engine modules. Add a forwarding wrapper to the SRP Core bridge (`Packages/com.unity.render-pipelines.core/{Runtime,Editor}/InternalBridge/`) instead. `InternalsVisibleTo` within the same package is allowed.

## Tests

- Runtime (playmode/player) tests must not build or reconfigure the pipeline at runtime: no `ScriptableObject.CreateInstance` of
  `UniversalRenderPipelineAsset`, `UniversalRendererData` or renderer features, no assigning such assets to
  `QualitySettings.renderPipeline` / `GraphicsSettings.defaultRenderPipeline`, and no toggling renderer features or
  asset/renderer settings (rendering mode, depth priming, decals, shadows, ...) to reach the configuration under test.
- A player only contains the shader variants that build-time stripping kept for the URP assets in the build. A pipeline
  created or changed at runtime can need variants that were stripped. Such a test passes in the editor, where variants
  compile on demand, and can pass on CI only because another asset in the project happens to keep the variants. It breaks
  later when those assets change.
- If a test needs a specific renderer, quality level or feature setup, prefer a graphics test scene with reference images
  in a test project under `Tests/SRPTests/Projects/`, using a URP asset checked into that project. At a minimum, reference
  static assets so stripping sees them.
- Editor tests, and runtime tests that never render with the pipeline, are not affected.
