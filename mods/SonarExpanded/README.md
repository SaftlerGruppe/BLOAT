# Sonar Expanded

**Status: in development (milestones M1 and M2: extended zoom, 2x directional ping reach and wall memory; the listening panel is still empty). Not playable yet.**

A planned sonar mod for the nav terminal. Passive listening becomes a real tool: hydrophones with a waterfall display,
noise signatures you name yourself, and walls that stay on screen by dead reckoning. Active sonar stays close to vanilla.
It is meant to run alongside Real Sonar.

See [`docs/DESIGN.md`](docs/DESIGN.md) for the decisions so far, [`docs/mockups/`](docs/mockups/) for mockups,
[`docs/PLAN.md`](docs/PLAN.md) for the technical plan and [`docs/research/`](docs/research/) for the research behind it.

## Building

Official C# plugin based on the BLOAT plugin template (.NET 8). Copy `UserBuildData.props.example` to
`UserBuildData.props` and point `ModDeployDir` at your Barotrauma `LocalMods` folder, then build
`WindowsSolution.sln` (or the Linux/Mac solution). Builds use the publicized Barotrauma reference assemblies.
