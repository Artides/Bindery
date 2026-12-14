# Bindery repository guidance

Read [CLAUDE.md](CLAUDE.md) for the build environment, packaging, architecture, and test commands shared by coding agents. Use the [README](README.md) and [Bindery skill](skills/bindery/SKILL.md) for current consumer workflows. Milestone outcome notes in `docs/` record historical verification.

`Bindery.xml` is the integration's native configuration. Make generation changes in the C# contracts or generators and preserve user-owned Swift and Kotlin handlers. Build integration libraries through MSBuild. The `Clover.Bindery` NuGet contains the build-time engine.

Bootstrap the local sample feed with `samples/PackageConsumer/pack.sh` before building samples against a version that the feed lacks. Run the test suite with `dotnet test --solution Bindery.Tests.slnf`.
