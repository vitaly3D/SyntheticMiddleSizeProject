# Unified Ray Tracing library

- The lighting rules in `../Lighting/AGENTS.md` apply here.
- The exception is the backend support query in `RayTracingContext`, which reads the `SystemInfo` ray tracing and compute capabilities.

Testing: When you change code here or review a change to it, read and follow the state-seam-testing skill (`.claude/skills/state-seam-testing/SKILL.md`). Use it to suggest the tests the change should have, also when the code has no tests yet. For a bug fix, at least one test must fail without the fix; derive the tests from the corrected analysis rather than writing a test of the reported case or naming a test after the bug.
