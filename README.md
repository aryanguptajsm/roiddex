# Roiddex — Low-Memory Android Launcher

Lightweight native Windows desktop app built with .NET WinForms (`< 40 MB` RAM) to run a single low-memory Android Virtual Device (AVD) comfortably on an 8 GB RAM laptop.

## Implemented Low-Memory Features
- **Single Virtual Device**: Enforces running only one emulator instance at a time (`Roiddex_Standard` or `Roiddex_Lite`, or an existing AVD).
- **Standard Mode**: `720x1280` (320 dpi), **2048 MB RAM default** (selectable up to **3072 MB**), **2 CPU cores**.
- **Lite Mode**: `540x960` (240 dpi), **1536 MB RAM**, **2 CPU cores**, and prefers an AOSP system image without Google Play.
- **Graphics**: Hardware GPU (`-gpu host`) with automatic fallback to software rendering (`-gpu swiftshader_indirect`) if hardware GPU startup fails.
- **Stripped Virtual Hardware & Optional Audio**: Disables boot animation (`-no-boot-anim`), front/back cameras (`none`), GPS, D-pad, trackball, and unused sensors (`orientation`, `proximity`, `magnetic_field`, `temperature`, `light`, `pressure`, `humidity`). Audio is off by default (`-no-audio`) and toggleable.
- **Quick Boot**: Enabled by default (`fastboot.forceFastBoot=yes`) so Android resumes quickly after the first boot.
- **Full Stop & RAM Cleanup**: Closing the emulator (or closing Roiddex) sends `adb emu kill` for clean Quick Boot snapshot saving, waits for exit, and terminates any lingering `emulator*` / `qemu-system-*` processes to free RAM.
- **Pre-Launch Free RAM Check**: Checks host free RAM via `GlobalMemoryStatusEx` and warns before launching if free RAM is tight.
- **Live RAM/CPU & Reduced Effects Mode**: Displays live Host RAM/CPU, Roiddex App RAM/CPU, and Android Emulator RAM/CPU. While Android is running, Roiddex enters Reduced Effects Mode (disables hover transitions, slows polling from 1s to 2s, and trims its working set).

## What You Lose in Lite Mode (Without Google Play)
- **No Google Play Store** app (apps must be installed via APK sideloading / `adb install`).
- **No Google Play Services**, so apps that rely on Google Sign-In, Play Integrity / SafetyNet, Google Maps SDK, Firebase Cloud Messaging push notifications, or Play Billing may not work.
- **No pre-installed Google apps** (Chrome, Gmail, YouTube, Maps) or Play Protect / auto-updates.

## Build & Self-Test
```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Configuration Release
.\bin\Release\Roiddex.exe --self-test .\bin\Release\self-test-report.txt
```

