# Bubbly dashboard polish: design

**Why:** PC Monitor goes on GitHub next; screenshots are the first thing people judge. The user wants it more aesthetic, unique and "a bit bubbly".

**Goals**
- Rounder, softer look everywhere: big card radius, pill buttons and nav items.
- CPU and GPU temperature as rings filling toward the trigger (mint, amber near it, red at it); CPU load, GPU load and RAM as rounded bars.
- Silent / Standard / Full as one pill segmented control with a sliding mint highlight.
- Fan rows: a small fan icon spinning at the fan's real speed (stopped at 0 rpm), RPM text and a rounded duty bar, Test button.
- Shorter temperature chart with a soft fill under the CPU line.
- A mint fan-blade app icon for window, taskbar and tray.

**Non-goals:** no change to Settings layout, colours (mint on anthracite), frosted glass or eclipse glow; no behaviour change.

**Anti-goals:** nothing that hurts reading the numbers; no animation that burns CPU when the window is hidden.

**Approaches considered**
1. Polish pass inside the current WPF views, small custom controls (Ring, FanSpinner) drawn in code. Picked: smallest, keeps all bindings and tests.
2. Swap in a UI library (WPF-UI, MaterialDesign). Rejected: new dependency, fights the existing glass theme.
3. Rewrite views from scratch. Rejected: risk to working features for a visual change.

**Left to the builder:** exact sizes, spin speed scale (visual, not literal rpm), icon drawing.
