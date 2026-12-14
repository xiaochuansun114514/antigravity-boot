# Antigravity Boot Animation

A zero-dependency HTML5 Canvas boot animation inspired by minimalist fluid line choreography, bundled with a non-invasive native Windows borderless WebView2 splash launcher for Google Antigravity.

## Editions

- **`index.html`** — **Minimalist Fluid-Line Edition (Default)**
  - Pure negative space (Obsidian / Porcelain / Mono Dark / Mono Light) with five strictly `C¹`-continuous, arc-length-parameterized variable-width ribbons.
  - **1s Anti-Gravity Prelude**: three lines accelerate downward under gravity, bending a single hairline horizon; at the nadir they arrest weightlessly in mid-air while the horizon elastically snaps upward, inverting and launching the exact same lines into the converged Antigravity Arch and wordmark.
  - **Post-Boot Interaction**: critically-damped zero-G spring repulsion, subtle elastic ribbon flex, per-letter buoyant hover & tilt on `Antigravity`, and single-click rising echo pulses with synchronized satin sheen sweep.
  - **Procedural Audio**: optional Web Audio API glassy harmonic chime (muted by default).
- **`v1-cosmos.html`** — **Cosmic Prism Edition (v1 Preserved)**
  - Deep-space warped gravity grid, particle buoyancy physics, 3D orbital halo, and interactive pulse field (Cosmos / Studio / Warp).

## Quick Preview (Browser)

Open `index.html` or `v1-cosmos.html` directly in any modern browser — zero external dependencies, works fully offline.

### URL Query Parameters

- `?theme=obsidian` | `porcelain` | `monolineDark` | `monolineLight` (aliases: `dark`, `light`)
- `?minimal=1` — hides the floating control bar (ideal for screen capture or splash embedding)
- `?splash=1` — enables native WebView2 splash bridge (`antigravity:ready` / `antigravity:skip`)
- `?sound=1` — starts with procedural chime enabled

### Keyboard Shortcuts

- `Space` / `R` — Replay animation
- `M` — Toggle sound
- `1` / `2` / `3` / `4` — Switch appearance presets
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

By default, `followWindow: true` automatically matches Antigravity's actual window position, size, monitor, and maximized/windowed corner style in real time (and remembers the last window bounds for seamless cold starts). Edit `launcher/config.local.json` (generated on install, gitignored) to adjust `theme`, `followWindow`, `fullscreen`, `sound`, `launchDelayMs`, and `holdAfterReadyMs`.

### Uninstall / Restore Original Shortcuts

```powershell
.\launcher\uninstall-launcher.ps1
```

## License

MIT
