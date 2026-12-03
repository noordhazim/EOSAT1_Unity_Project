# EOSAT-1 | Satellite Attitude Visualization

An interactive desktop and virtual reality (VR) simulator developed as a University of Ottawa engineering team project to visualize spacecraft attitude, orbital motion and telemetry.

## Project Overview

Spacecraft attitude data, including quaternion-based orientation, can be difficult to interpret directly. This project presents that information in an interactive 3D environment, allowing users to explore satellite orientation, reference frames and operational information from multiple perspectives.

## Key Features

- Interactive desktop and VR interfaces
- Earth-facing, Sun-facing, camera-facing and solar-panel-facing spacecraft views
- Spacecraft and Earth reference-frame vector visualization
- Telemetry playback and adjustable simulation speed
- Solar panel deployment and antenna status visualization
- Simulated warning system with visual, audio and VR haptic feedback
- Accessibility options, including colorblind mode

## Technologies

- Unity Editor 6000.6.3f1
- C#
- OpenXR
- XR Interaction Toolkit
- Git and GitHub

## Getting Started

1. Install Unity Hub and Unity Editor version `6000.6.3f1`.
2. Clone the repository (requires repository access) and check out the `release-v1.0` branch.
3. In Unity Hub, add the cloned project folder containing `Assets`, `Packages` and `ProjectSettings`.
4. Open the project and allow Unity to import assets and resolve dependencies.
5. In the Project window, navigate to `Assets/Scenes/` and open `EOSAT1_MainScene 4..unity` (the filename contains two periods before `unity`).
6. Press Play to launch the simulator in the Unity Editor.

For VR use, connect a compatible headset, configure the active OpenXR runtime and verify the project's XR settings before entering Play mode. A Meta Quest headset connected to a compatible PC was used during development.

## Repository Structure

| Directory | Purpose |
| --- | --- |
| `Assets/` | Unity scenes, scripts, models and other project assets |
| `Packages/` | Project package dependencies |
| `ProjectSettings/` | Unity project configuration |
| `Telemetry/` | Project telemetry resources |


## Project Developers

This project was jointly designed, developed, integrated,
and tested by two engineering students at the University
of Ottawa, with shared responsibility for the development
and delivery of the final product.

| Developer | Role |
|---|---|
| [Al-Hassan Moalla](https://github.com/amoal293) | Co-Developer |
| [Noor](https://github.com/noordhazim) | Co-Developer |

Both developers contributed to the engineering design,
software development, system integration, testing,
debugging, and final product delivery.

The `release-v1.0` branch is based on the team's selected working version, `nov26-testing`. A clean-install validation and distributable build are pending.

This repository is private. Redistribution of source code, assets, telemetry or compiled builds requires appropriate permission from the project stakeholders and applicable rights holders.
