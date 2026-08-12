# ReentrySoot / 再入积炭
[English](README.md) | [中文](README-zh.md)

## 简介
燃料罐在高速大气飞行与再入过程中会逐渐出现**有形状的积炭斑块**（非整罐黑罩）。按迎风气流烘焙岛状密度图，再用 cutoff / 自定义 shader 裁出斑驳；复用越多斑块越大越密，不改动原部件材质。

## 功能
* 由动压 / 速度 / 马赫数等代理量驱动积炭，默认仅在下降时积累。
* 不透明度有软上限（默认 **0.7**），斑驳贴图在干净金属间留空隙，不会整罐涂黑。
* 出现积炭后，右键菜单显示积炭百分比。
* 难度设置可开关视觉、下降限制、PAW 调试模式，并调节积炭速率与最大不透明度。
* 开启 PAW 调试模式后，可用百分比滑条及 ±10%、最大、清除按钮直接控制积炭。

## 依赖
* **Module Manager** —— 用于给部件打补丁。

## 安装
1. 编译 `Source/ReentrySoot.csproj`，生成 `GameData/ReentrySoot/Plugins/ReentrySoot.dll`。
2. 将 `GameData` 下的 `ReentrySoot` 文件夹放入游戏 `GameData`。

## 作用范围
Module Manager 会为含常见推进剂资源（`LiquidFuel`、`Oxidizer`、`MonoPropellant`、`SolidFuel`、`XenonGas` 以及部分 RO 资源名）和 RealFuels / ModularFuelTanks 模块的部件添加 `ModuleReentrySoot`。
