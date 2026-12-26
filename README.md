# SmartTeachPen

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="Assets/Applogo/white.png">
    <img src="Assets/Applogo/black.png" width="144" alt="SmartTeachPen Logo">
  </picture>
</p>

<p align="center">
  <strong>面向课堂大屏的轻量级批注工具</strong>
</p>

<p align="center">
  <a href="https://github.com/HelloBang-Dev/SmartTeachPen/releases">
    <img src="https://img.shields.io/github/v/release/HelloBang-Dev/SmartTeachPen" alt="Release">
  </a>
  <a href="https://github.com/HelloBang-Dev/SmartTeachPen/blob/main/LICENSE">
    <img src="https://img.shields.io/github/license/HelloBang-Dev/SmartTeachPen" alt="License">
  </a>
  <a href="https://github.com/HelloBang-Dev/SmartTeachPen/issues">
    <img src="https://img.shields.io/github/issues/HelloBang-Dev/SmartTeachPen" alt="Issues">
  </a>
  <a href="https://github.com/HelloBang-Dev/SmartTeachPen/stargazers">
    <img src="https://img.shields.io/github/stars/HelloBang-Dev/SmartTeachPen" alt="Stars">
  </a>
</p>

SmartTeachPen 是一款适用于班级大屏的屏幕批注工具，可帮助教师在课件、网页、PDF、视频等任意内容上快速书写、圈画和标注，提高课堂讲解效率。项目采用轻量化设计，兼顾低配教学设备的流畅运行。

## 功能特性

- 悬浮式批注胶囊，支持拖拽、展开与收纳
- 多颜色画笔、压感笔刷、触屏橡皮与面积擦除
- 尺规工具、图形绘制、画面定格与屏幕穿透
- 课堂点名、名单导入与语音朗读
- 天气组件、主题切换及个性化设置
- 所有设置项即时生效
- 支持 Windows 教学大屏与触控设备

## 截图预览

> 将截图放入 `Assets/Screenshots/` 目录后，取消下面的注释即可。

<!--
<p align="center">
  <img src="Assets/Screenshots/main.png" width="80%" alt="主界面">
</p>
-->

## 快速开始

### 系统要求

- Windows 10/11
- 支持触控或鼠标操作
- 建议内存：4 GB 及以上；低配置设备也可尝试运行

### 下载使用

1. 前往 [Releases](https://github.com/HelloBang-Dev/SmartTeachPen/releases) 下载最新版本。
2. 解压或运行安装程序。
3. 启动 SmartTeachPen，在设置中调整画笔、主题、点名、天气等选项。
4. 打开课件或其他教学内容，即可开始批注。

## 从源码构建

### 环境要求

- .NET 8 SDK
- Windows 操作系统
- Visual Studio 2022 或 Visual Studio 2026

### 构建步骤

```bash
git clone https://github.com/HelloBang-Dev/SmartTeachPen.git
cd SmartTeachPen
dotnet restore
dotnet build
