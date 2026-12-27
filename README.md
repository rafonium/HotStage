<div align="center">

<h1>HotStage</h1>

<p>Five vented hot-staging interstage decouplers from 1.875 m to 7.5 m for Kerbal Space Program 1.12.5 with switchable structural styles, ReStock finishes, volumetric radial exhaust plumes, and active exhaust heat shielding.</p>

<p>
  <img src="https://img.shields.io/badge/KSP-1.12.5-0f172a?style=flat-square" alt="KSP 1.12.5">
  <img src="https://img.shields.io/badge/version-1.0.0-0284c7?style=flat-square" alt="Version 1.0.0">
  <img src="https://img.shields.io/badge/.NET-4.7.2-1e293b?style=flat-square" alt=".NET 4.7.2">
  <img src="https://img.shields.io/badge/B9PartSwitch-required-334155?style=flat-square" alt="B9PartSwitch required">
  <img src="https://img.shields.io/badge/license-MIT-15803d?style=flat-square" alt="License MIT">
</p>

<p>
  <a href="#overview">Overview</a> |
  <a href="#part-catalog">Parts</a> |
  <a href="#styles-and-finishes">Styles and finishes</a> |
  <a href="#volumetric-plume-and-blast-shielding">Plume and shielding</a> |
  <a href="#installation">Installation</a> |
  <a href="#building-from-source">Build</a>
</p>

<img src="docs/renders/01-Styles-Overview.png" alt="HotStage four structural interstage styles overview" width="900">

</div>

## Overview

Hot-staging ignites an upper stage while the booster is still attached, maintaining positive ullage acceleration during stage separation. Stock KSP decouplers block exhaust, overheat booster tanks instantly, and display no vented radial plume.

HotStage adds five dedicated vented interstage rings covering diameters from `1.875 m` to `7.5 m`. Each interstage combines four switchable structural architectures, five ReStock-matched paint finishes, an interactive upper-stage mount height slider that shifts attached stacks without gaps in the editor, a four-layer GPU radial exhaust plume synced to upper-stage engine thrust and propellant chemistry, blackbody blast-dome glow, and targeted exhaust heat immunity that protects the ring and lower booster without disabling reentry heating.

<table>
  <tr>
    <td align="center" width="33%">
      <img src="docs/renders/02-Color-Variants.png" alt="HotStage five ReStock paint finishes" width="100%">
      <br><sub>Five paint finishes matched to ReStock</sub>
    </td>
    <td align="center" width="33%">
      <img src="docs/renders/03-Starship-Detail.png" alt="Starship hot-stage ring structural detail" width="100%">
      <br><sub>Starship ring truss and blast dome detail</sub>
    </td>
    <td align="center" width="33%">
      <img src="docs/renders/04-Size-Scale-Lineup.png" alt="Diameter scale lineup from 1.875 m to 7.5 m" width="100%">
      <br><sub>Scale lineup from 1.875 m to 7.5 m</sub>
    </td>
  </tr>
</table>

| Property | Value |
|---|---|
| Target game | Kerbal Space Program 1.12.5 |
| Runtime framework | .NET Framework 4.7.2 |
| Required dependency | `B9PartSwitch` for style and finish switching |
| Recommended integrations | `000_Harmony` for exact exhaust-flux blocking, `Waterfall` for additive and alpha-directional plume shaders |
| Texture memory | Seven shared DDS textures totaling `8.17 MiB` VRAM across all five sizes |
| Colliders per active style | One 16-sided convex base collider plus six hollow collar box colliders |

## Part catalog

All five decouplers sit under `Coupling`, disable crossfeed by default with an editor and flight `ModuleToggleCrossfeed`, and have `3000 K` internal and `3400 K` skin temperature ratings with `thermalMassModifier = 2.0` and `emissiveConstant = 0.90`.

| Part ID | Display name | Diameter | Bulkhead profile | Base mass | Base cost | Tech node | Ejection force | Crash and breaking |
|---|---|---:|---|---:|---:|---|---:|---|
| `hs-decoupler-1875` | HS-18 Hot-Stage Interstage | `1.875 m` | `size1p5` | `0.14 t` | `750` | `advConstruction` | `125` | `12 m/s`, `180` |
| `hs-decoupler-25` | HS-25 Hot-Stage Interstage | `2.500 m` | `size2` | `0.26 t` | `1,200` | `specializedConstruction` | `180` | `12 m/s`, `260` |
| `hs-decoupler-375` | HS-37 Hot-Stage Interstage | `3.750 m` | `size3` | `0.58 t` | `2,100` | `metaMaterials` | `260` | `14 m/s`, `420` |
| `hs-decoupler-5` | HS-50 Hot-Stage Interstage | `5.000 m` | `size4` | `1.10 t` | `3,400` | `highPerformanceFuelSystems` | `340` | `14 m/s`, `600` |
| `hs-decoupler-75` | HS-75 Hot-Stage Interstage | `7.500 m` | `size6` | `2.45 t` | `5,800` | `highPerformanceFuelSystems` | `480` | `15 m/s`, `900` |

## Styles and finishes

### Four structural styles

Heights scale proportionally with part diameter `D`. In the VAB and SPH, dragging the `Mount Height` slider stretches `TrussBay`, translates `TopRing`, moves `node_stack_top`, shifts attached upper-stage parts without gaps, and synchronizes symmetry counterparts.

| Style | Default height | Adjustable range | Dome apex | Vent bays from 1.875 m to 7.5 m | Mass delta | Cost delta |
|---|---|---|---|---|---|---|
| `Starship` | `0.44 D` | `0.34 D` to `0.85 D` | `0.28 D` | `10, 12, 14, 16, 20` | `0 t` | `0` |
| `Soyuz` | `0.56 D` | `0.42 D` to `1.25 D` | `0.37 D` | `8, 10, 12, 14, 16` | `-0.012 t` to `-0.195 t` | `0` |
| `N1` | `0.68 D` | `0.48 D` to `1.35 D` | `0.40 D` | `10, 12, 14, 16, 18` | `+0.025 t` to `+0.440 t` | `+90` to `+695` |
| `Lattice` | `0.36 D` | Fixed height | `0.20 D` | `14, 16, 18, 20, 24` | `-0.020 t` to `-0.370 t` | `-60` to `-465` |

### Five paint finishes

All finishes swap diffuse textures through `ModuleB9PartSwitch` with `moduleID = hotstageColor`. Available subtypes are `White` for Black and White, `Metal` for Bare Stainless, `Soyuz` for Olive and Orange, `Dark` for Dark Graphite, and `Classic` for Classic Yellow.

## Volumetric plume and blast shielding

```mermaid
flowchart LR
    A[Upper-stage ModuleEngines thrustTransforms] --> B[HotStageEngineDetector impingement raycast]
    B --> C[Auto propellant chemistry classification]
    B --> D[HotStagePlumeFx 4 GPU revolution meshes plus dome light]
    B --> E[BlastDome thermal inertia blackbody glow]
    A --> F[HotStageHeatShield Harmony hook on EngineExhaustDamage]
    F --> G[Blocks positive exhaust flux on ring, lower booster, and splashback]
```

### Engine impingement and chemistry detection

`HotStageEngineDetector` caches `ModuleEngines` per vessel on vessel events and reads live `thrustTransforms`, supporting multi-nozzle engine clusters as well as post-separation upper stages within `3.6 D + 45 m`. An engine contributes impingement whenever its exhaust points downward at `localExhaustDir.y <= -0.35` and projects onto `y = domeApexY` within an expanding capture radius. Total power saturates against `max(45 kN, 38 * D^2 kN)`, snaps up on ignition with an overpressure surge pulse, and decays after separation.

In `Auto` color mode, each engine's propellants classify once on cache build. Methane selects `Methalox`, Hydrogen, Xenon, Argon, or Lithium selects `Cryo`, SolidFuel selects bright gold-white, MonoPropellant, Hydrazine, Aerozine, or UDMH selects hypergolic amber-red, and kerolox or stock LiquidFuel selects `Fire`.

### Four-layer GPU radial plume and dome glow

`HotStageMeshFactory` builds four static non-readable revolution meshes once with baked vertex-color fade to zero at the outer rim, named `HotStage_VentBurst`, `HotStage_FlameArch`, `HotStage_BillowWake`, and `HotStage_VaporHaze`. `HotStagePlumeFx` renders three additive layers on `Waterfall/Additive` plus one daylight-contrast layer on `Waterfall/Alpha Directional` using Waterfall noise textures, with automatic fallback to stock particle shaders and a procedural `128 x 128` noise texture if Waterfall is absent. Radial flare, downward sweep, and a short-range no-shadow point light scale with thrust power, atmospheric density, separation distance, and ignition surge. When idle, both `fxRoot` and the light disable for zero draw calls.

`BlastDome` drives an independent blackbody thermal inertia curve into `_EmissiveColor` through `MaterialPropertyBlock` so the dome heats up rapidly during ignition and cools gradually after staging.

### Targeted exhaust heat shielding

When `000_Harmony` is present, `HotStageHarmonyBootstrap` installs a prefix and finalizer on `ModuleEngines.EngineExhaustDamage` and a prefix on `Part.AddSkinThermalFlux(double)`. Only positive exhaust heat flux emitted inside `EngineExhaustDamage` is blocked across an event-cached set of protected parts, including the HotStage ring, surface-attached children on the ring, the lower booster part on the bottom stack node, its children, its stacked parent, and false bounce splashback onto the firing upper-stage engine itself. Reentry heating, solar heating, and radiators stay normal. If Harmony is not installed, `HotStage.dll` loads without errors and falls back to a `FixedUpdate` skin-temperature clamp at `35%` of `maxTemp` during active impingement.

### Part Action Window controls

| Control | Context | Options or behavior |
|---|---|---|
| `Mount Height` | Editor | Adjusts truss height between active style limits and shifts attached upper parts without gaps. |
| `Preview Hot-Stage FX` | Editor | Plays a live synthetic ignition and radial exhaust preview inside the VAB or SPH. |
| `Hot-Stage FX` | Editor and Flight | Toggles volumetric radial plumes and dome lighting. |
| `Plume Color` | Editor and Flight | Selects `Auto`, `Fire`, `Methalox`, or `Cryo`. |
| `Blast Shielding` | Editor and Flight | Toggles exhaust heat immunity for the ring and lower booster stack. |
| `Hot-Stage Status` | Flight | Displays live impingement and shielding state. |

## Installation

1. Install [B9PartSwitch](https://github.com/blowfishpro/B9PartSwitch).
2. Install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP) and [Waterfall](https://github.com/post-kerbin-mining-corporation/Waterfall) for exact exhaust-flux blocking and volumetric plume shaders.
3. Download the latest release archive from [GitHub Releases](https://github.com/rafonium/HotStage/releases) and extract `HotStage` into `GameData/`.

```text
GameData/
└── HotStage/
    ├── Assets/
    │   ├── hs-decoupler-{1875,25,375,5,75}.mu
    │   └── HotStage_{White,Metal,Soyuz,Dark,Classic,NRM,E}.dds
    ├── Localization/
    │   └── en-us.cfg
    ├── Parts/
    │   └── hs-decoupler-{1875,25,375,5,75}.cfg
    ├── Plugins/
    │   └── HotStage.dll
    └── HotStage.version
```

## Building from source

Targets `.NET Framework 4.7.2` against KSP 1.12.5 core assemblies and `0Harmony.dll`.

From the `ksp-mod-dev` workspace root:

```powershell
.\ksp-dev.cmd build HotStage -Configuration Release
```

## License

Released under the [MIT License](LICENSE). Copyright 2026 rafonium.
