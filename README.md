# HotStage

HotStage adds five vented hot-staging interstage decouplers from 1.875 m to 7.5 m for Kerbal Space Program 1.12.5. Each interstage includes four switchable truss styles, five ReStock-matched finishes, adjustable upper-stage mount height, GPU volumetric radial exhaust plumes, and active hot-stage exhaust heat shielding.

![HotStage structural styles overview](docs/renders/01-Styles-Overview.png)
![HotStage five ReStock paint finishes](docs/renders/02-Color-Variants.png)
![Starship ring structural detail](docs/renders/03-Starship-Detail.png)
![Diameter scale lineup from 1.875 m to 7.5 m](docs/renders/04-Size-Scale-Lineup.png)

## Parts included

All five parts appear in the `Coupling` category:

| Part name | Display name | Diameter | Bulkhead profile |
|---|---|---:|---|
| `hs-decoupler-1875` | HS-18 Hot-Stage Interstage | 1.875 m | `size1p5` |
| `hs-decoupler-25` | HS-25 Hot-Stage Interstage | 2.500 m | `size2` |
| `hs-decoupler-375` | HS-37 Hot-Stage Interstage | 3.750 m | `size3` |
| `hs-decoupler-5` | HS-50 Hot-Stage Interstage | 5.000 m | `size4` |
| `hs-decoupler-75` | HS-75 Hot-Stage Interstage | 7.500 m | `size6` |

## Truss styles, mount height, and finishes

Four structural styles switch via `B9PartSwitch` (`Truss Style`):

- **Starship Ring.** Open tubular V-truss ring, forged lower clevis lugs, heavy upper flange, and flared blast dome. Adjustable mount height from 0.34D to 0.85D.
- **Soyuz Truss.** Open tubular space-frame truss with a conical exhaust deflector and external umbilical raceway. Adjustable mount height from 0.42D to 1.25D.
- **N1 Double-Lattice.** Tall two-tier diamond Warren lattice with a mid-height stiffening hoop and curved tank-head dome. Adjustable mount height from 0.48D to 1.35D.
- **Compact Grid.** Low-profile criss-cross diamond lattice ring with a shallow bell deflector at a fixed 0.36D height.

Adjusting `Mount Height` in the VAB or SPH translates the upper mounting ring, hollow upper ring colliders, `node_stack_top`, and attached upper-stage parts without distorting the flanges.

Five texture-switched paint finishes are available via `B9PartSwitch` (`Paint Finish`) with zero duplicated meshes: Black and White, Bare Stainless, Olive and Orange, Dark Graphite, and Classic Yellow.

## Radial plume VFX and blast shielding

- **Attached and separated engine detection.** The plugin detects upper-stage engines firing onto the blast dome during pre-decouple spin-up and during post-separation climb. It scales radial vent flare with separation distance, ambient pressure, and thrust. Use `Preview Hot-Stage FX` in the VAB to inspect vent flow directly.
- **GPU volumetric plume shells.** Four static GPU shells uploaded once (`markNoLongerReadable: true`) render with `Waterfall/Additive` and a `Waterfall/Alpha Directional` daylight-contrast layer, with a fallback shader when Waterfall is absent. Idle interstages disable the FX root and rim light for zero draw calls and zero GC allocation.
- **Exhaust heat immunity and dome glow.** A Harmony patch on `ModuleEngines.EngineExhaustDamage` and `Part.AddSkinThermalFlux` blocks hot-stage exhaust heating on the interstage, shielded lower booster parts, and upper-engine splashback while driving blackbody red-to-orange emissive glow on `BlastDome`. If `000_Harmony` is absent, the plugin falls back to sub-gauge thermal clamping.

## Requirements and installation

Required:

- Kerbal Space Program 1.12.5
- B9PartSwitch

Recommended:

- HarmonyKSP (`000_Harmony`) for zero-flux engine exhaust heat immunity
- Waterfall for volumetric plume shaders

Installation:

1. Download `HotStage.zip` from [GitHub Releases](https://github.com/rafonium/HotStage/releases).
2. Extract `GameData/HotStage/` into `<KSP>/GameData/`.

## Building from source

Compile `src/HotStage.csproj` targeting `.NET Framework 4.7.2` against KSP 1.12.5 managed assemblies with `<Private>false</Private>` on all KSP, Unity, and Harmony references.

## License

MIT License. See [LICENSE](LICENSE).
