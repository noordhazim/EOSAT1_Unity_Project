# EOSAT-1 | Satellite Attitude Visualization

An interactive desktop and virtual reality (VR) satellite simulator developed by two engineering students at the University of Ottawa to visualize spacecraft attitude, orbital motion, astronomical environments and operational telemetry.

## Project Overview

Spacecraft attitude data, including quaternion-based orientation, can be difficult to interpret directly. This project presents that information in an interactive 3D environment, allowing users to explore satellite orientation, reference frames, orbital behaviour and operational information from multiple perspectives.

The simulator integrates original client telemetry with an interactive astronomical environment, providing an accessible visualization platform for spacecraft operations.

## Key Features

- Interactive desktop and virtual reality interfaces
- Earth-facing, Sun-facing, payload-facing, solar-panel-facing and free camera views
- Interactive spacecraft and Earth reference-frame vectors
- Original client telemetry replay and optional live telemetry monitoring
- Adjustable playback speeds of 1×, 20× and 40×
- Interactive simulation timeline and geographical flight path
- Solar panel deployment and antenna status visualization
- Date-dependent Earth, Sun and Moon positioning
- Astronomical day/night visualization
- Adjustable Earth size and transparency
- Simulated warning system with visual, audio and VR haptic feedback
- Colorblind modes and adjustable text size
- Stationary eye-level VR interface with controller interaction
- Standalone Windows application with offline telemetry playback

## Download and Run

The standalone Windows application is available through the [GitHub Releases page](https://github.com/noordhazim/EOSAT1_Unity_Project/releases).

1. Download the Windows application or follow the download instructions provided in the release.
2. Extract the complete application folder.
3. Launch `EOSAT1_VR_Prototype.exe`.

Unity and Python are not required for recorded telemetry playback.

### Virtual Reality

For VR operation:

1. Connect a compatible VR headset to your computer.
2. Configure the active OpenXR runtime.
3. For Meta Quest devices, connect using Quest Link or Air Link.
4. Launch the Windows application.

A Meta Quest headset connected to a compatible PC was used during development.

## Technologies

- Unity Editor 6000.6.3f1
- C#
- Python
- OpenXR
- XR Interaction Toolkit
- Universal Render Pipeline (URP)
- Shader Graph
- Git and GitHub
- Quaternion-based spacecraft attitude representation

## Development Setup

1. Install Unity Hub and Unity Editor version `6000.6.3f1`.
2. Clone the repository and check out the `main` branch.
3. In Unity Hub, add the cloned project folder containing `Assets`, `Packages` and `ProjectSettings`.
4. Open the project and allow Unity to import assets and resolve dependencies.
5. Navigate to `Assets/Scenes/` and open `EOSAT1_MainScene 4..unity`.
6. Press Play to launch the simulator.

The scene filename intentionally contains two periods before `unity`.

## Simulation and Telemetry

The simulator supports two astronomical environment configurations:

- **Mission date:** Displays the original mission environment.
- **Today:** Calculates Earth orientation and Sun and Moon positioning using the current date and simulation time.

Both configurations preserve the original client satellite telemetry and geographical trajectory. Calculated environmental conditions may differ from recorded sunlight and eclipse measurements.

Astronomical display distances are visually compressed to improve usability.

Recorded telemetry can be replayed independently of the Python server. Optional live telemetry monitoring requires a compatible telemetry server.

## Repository Structure

| Directory | Purpose |
|---|---|
| `Assets/` | Unity scenes, scripts, models, shaders and project assets |
| `Packages/` | Project package dependencies |
| `ProjectSettings/` | Unity project and build configuration |
| `Telemetry/` | Client telemetry resources and supporting tools |

## Project Developers

This project was jointly designed, developed, integrated and tested by two engineering students at the University of Ottawa, with shared responsibility for the engineering development and delivery of the final product.

| Developer | Role |
|---|---|
| [Al-Hassan Moalla](https://github.com/amoal293) | Co-Developer |
| [Noor](https://github.com/noordhazim) | Co-Developer |

Both developers contributed to engineering design, software development, system integration, debugging, testing and final product delivery.

## Academic Project

**Institution:** University of Ottawa

**Faculty:** Faculty of Engineering

**Course:** GNG1103 – Engineering Design

## Release Information

- `main` — Final integrated project
- `release-v1.0` — Original v1.0 release version

The original development history is preserved for transparency and contribution tracking.

## Usage and Redistribution

This repository is publicly accessible for project demonstration and academic portfolio purposes.

Redistribution or reuse of source code, third-party assets, client telemetry or compiled applications is subject to applicable licensing requirements and permission from the relevant rights holders.
