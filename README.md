# Antigravity Boot Animation

A zero-dependency HTML5 Canvas boot animation inspired by minimalist fluid line choreography, bundled with a non-invasive native Windows borderless WebView2 splash launcher for Google Antigravity.

## Editions

- **`index.html`** — **Minimalist Fluid-Line Edition (Default)**
  - Pure negative space (Obsidian / Porcelain / Mono Dark / Mono Light) with five strictly `C¹`-continuous, arc-length-parameterized variable-width ribbons.
  - **1s Anti-Gravity Prelude**: three lines accelerate downward under gravity, bending a single hairline horizon; at the nadir they arrest weightlessly in mid-air while the horizon elastically snaps upward, inverting and launching the exact same lines into the converged Antigravity Arch and wordmark.
  - **Post-Boot Interaction & Antigravity Particle Halo**: critically-damped zero-G spring repulsion, subtle elastic ribbon flex, per-letter buoyant hover & tilt on `Antigravity`, single-click rising echo pulses with synchronized satin sheen sweep, plus an Antigravity-site-inspired radial micro-capsule particle halo that blooms smoothly after convergence on **Obsidian (#1)** and **Porcelain (#2)** (while **Mono (#3)** stays pure single-line minimalism).
  - **Procedural Audio**: optional Web Audio API glassy harmonic chime (muted by default).
- **`v1-cosmos.html`** — **Cosmic Prism Edition (v1 Preserved)**
  - Deep-space warped gravity grid, particle buoyancy physics, 3D orbital halo, and interactive pulse field (Cosmos / Studio / Warp).

## Quick Preview (Browser)

Open `index.html` or `v1-cosmos.html` directly in any modern browser — zero external dependencies, works fully offline.

### URL Query Parameters

- `?theme=auto` | `obsidian` (`1`) | `porcelain` (`2`) | `monolineDark` (`3`)
  - In `auto` mode (default): dark UI randomly alternates between **#1 Obsidian** and **#3 Mono Dark**; light UI automatically uses **#2 Porcelain**.
- `?minimal=1` — hides the floating control bar (ideal for screen capture or splash embedding)
- `?splash=1` — enables native WebView2 splash bridge (`antigravity:ready` / `antigravity:skip`) and seamless continuous looping while the host app is still loading
- `?sound=1` — starts with procedural chime enabled

### Keyboard Shortcuts

- `Space` / `R` — Replay animation (rerolls #1/#3 when in `Auto` dark mode)
- `M` — Toggle sound
- `0` / `1` / `2` / `3` — Switch Auto / Obsidian / Porcelain / Mono
- `F` — Toggle fullscreen
- `Double-click` — Replay from start (`Single-click` triggers lift pulse after boot completes)

### JavaScript Integration API

```js
window.AntigravityBoot.replay();
window.AntigravityBoot.setTheme('porcelain');
window.AntigravityBoot.setSound(true);
window.AntigravityBoot.dismiss();

window.addEventListener('antigravity:ready', (e) => {
  console.log('Boot locked:', e.detail);
});
```

## Windows Native Splash Launcher (Non-Invasive)

Antigravity does not require patching or modifying its installed executable. The included C# WebView2 launcher wraps your existing Desktop / Start Menu shortcuts to play the borderless splash window in parallel while launching `Antigravity.exe`, then smoothly fades out.

### Requirements

- Windows 10 / 11 with Microsoft Edge WebView2 Runtime (pre-installed on modern Windows)
- Built-in `.NET Framework 4.x` (`csc.exe`, pre-installed on Windows — no Visual Studio or .NET SDK needed)

### Build & Install

```powershell
# Compile AntigravitySplash.exe, back up original shortcuts, and wire Desktop + Start Menu shortcuts
.\launcher\install-launcher.ps1

# Optional flags:
.\launcher\install-launcher.ps1 -Theme porcelain -Fullscreen -Sound
```

### Preview Without Launching Antigravity

```powershell
.\launcher\dist\AntigravitySplash.exe --preview
.\launcher\dist\AntigravitySplash.exe --preview --fullscreen --theme=porcelain
```

### Configuration

- **`theme: "auto"` (Default)**: Reads Antigravity's actual UI background luminance (`hubSurfaceBackgroundColor` in `%APPDATA%\Antigravity\app_storage.json`, falling back to Windows app theme). Dark UI randomly alternates between **#1 Obsidian** and **#3 Mono Dark**; Light UI uses **#2 Porcelain**.
- **Instant Parallel Pre-Launch & Loading Gate**: Starts `Antigravity.exe` immediately at `t = 0ms` in parallel with the splash animation, waits until both the primary animation completes **and** Antigravity's main window is visible, responsive (`WM_NULL`), and rendered (`renderSettleMs`), and seamlessly continues the animation if Antigravity is still loading.
- **`followWindow: true` (Default)**: Automatically matches Antigravity's actual window position, size, monitor, and maximized/windowed corner style in real time (and reads `window_state.json` / `last_bounds.json` for zero-jump cold starts).
- Edit `launcher/config.local.json` (generated on install, gitignored) to customize `theme`, `followWindow`, `fullscreen`, `sound`, `holdAfterReadyMs`, `renderSettleMs`, and `maxWaitMs`.

### Uninstall / Restore Original Shortcuts

```powershell
.\launcher\uninstall-launcher.ps1
```

## License

MIT
