# ReentrySoot
[English](README.md) | [中文](README-zh.md)

## Introduction
Fuel tanks pick up **shaped soot blotches** during high-speed atmospheric flight and reentry (not a solid black wrap). A windward-biased island density map is cutoff/custom-shader masked so clean metal stays between patches; more exposure grows the blotches — original part materials stay untouched.

## Features
* Accumulates from dynamic pressure / speed / Mach proxies, descending only by default.
* Max opacity is capped (default **0.7**); the mottled mask leaves clean metal between flecks.
* PAW shows soot % once any film is present.
* Difficulty Settings: toggle visuals, descent-only accumulation, PAW debug mode, accumulation rate and max opacity.
* PAW debug mode provides a percentage slider plus ±10%, maximum and clear controls.

## Dependencies
* **Module Manager** — required for part patching.

## Installation
1. Build the C# plugin (`Source/ReentrySoot.csproj`) so `GameData/ReentrySoot/Plugins/ReentrySoot.dll` exists.
2. Copy the `ReentrySoot` folder from `GameData` into the game’s `GameData`.

## Targeted parts
Module Manager adds `ModuleReentrySoot` to parts with common propellants (`LiquidFuel`, `Oxidizer`, `MonoPropellant`, `SolidFuel`, `XenonGas`, and several RO resource names) and RealFuels / ModularFuelTanks modules.
