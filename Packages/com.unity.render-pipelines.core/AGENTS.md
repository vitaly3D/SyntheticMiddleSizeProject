Do not modify `./CHANGELOG.md`. This file is auto-generated and should never be modified by normal commits.

Package code must not get engine/editor internals through `InternalsVisibleTo` in engine modules. Add a forwarding wrapper to the SRP Core bridge (`Packages/com.unity.render-pipelines.core/{Runtime,Editor}/InternalBridge/`) instead. `InternalsVisibleTo` within the same package is allowed.
