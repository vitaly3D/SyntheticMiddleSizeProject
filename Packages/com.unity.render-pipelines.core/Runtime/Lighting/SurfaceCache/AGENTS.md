# Surface Cache

- The lighting rules in `../AGENTS.md` apply here. Surface Cache is the reference for them. Its `.hlsl` files declare no globals, and every pass in `SurfaceCache.cs` disables the keywords it enabled.
- Transparency mode is always one of two keywords, `OpaquesOnly` or `Cutouts`.
- Runtime tests live in `Tests/SRPTests/Packages/com.unity.testing.surface-cache.core/` and `Tests/SRPTests/Packages/com.unity.testing.surface-cache.urp/`. The URP_GI jobs run them through `Tests/SRPTests/Projects/UniversalGraphicsTest_Lighting`. Do not add runtime tests under `Packages/com.unity.render-pipelines.core/Tests/`.

Testing: When you change code here or review a change to it, read and follow the state-seam-testing skill (`.claude/skills/state-seam-testing/SKILL.md`). Use it to suggest the tests the change should have, also when the code has no tests yet. For a bug fix, at least one test must fail without the fix; derive the tests from the corrected analysis rather than writing a test of the reported case or naming a test after the bug.
