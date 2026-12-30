# Motion

All motion runs on the Windows Composition thread. The UI thread starts a motion and is then not involved, so a busy UI thread
cannot make a running animation stutter, and the frame rate is whatever the display and DWM deliver.

## The spring

`Island.Core/Motion/Spring.cs` solves the damped oscillator in closed form for all three damping regimes. Position and velocity
follow directly from elapsed time; there is no frame stepping. Parameters are a damping ratio ζ and a period T, with
ω = 2π/T (undamped). `FromPhysical` accepts mass, stiffness and damping instead.

`SpringTrack` is one animated number. `Retarget` starts a new spring from the exact current value and velocity.

### How it reaches the compositor

`SpringValue` keeps two scalars in a `CompositionPropertySet`:

- a clock: a linear key-frame animation from 0 to the settling time;
- the value: an expression animation containing the same closed-form formula (`SpringExpression`).

When the clock reaches its end the expression returns the target exactly and nothing changes any more, so an idle island should
cost no composition work.

Composition's own spring animations are deliberately not used:

| Question | Native `Spring*NaturalMotionAnimation` | ISLAND |
|---|---|---|
| Is velocity kept when a running spring is replaced? | Not documented. `InitialVelocity` is documented as "default 0". | The velocity comes from `SpringTrack` and is part of the formula. |
| Can the UI thread know the current size? | Only if `Period` means what we assume. Microsoft documents it as "a single oscillation" but recommends 50 ms for visible motion, which does not fit that reading. | Same formula on both sides. |
| Is there a jump when the change arrives a frame late? | No, it starts at the current value. | No, the formula starts at `this.StartingValue`, the compositor's current value. |

The UI thread is one or two frames ahead of the compositor. Position is therefore never taken from it; only the velocity is, and
a velocity that is a frame old is not visible.

## Presets (`MotionProfile`)

Calculated, not measured. "90 %" is the time to cover 90 % of the distance, "settled" the time to stay within 0.1 DIP or less.

| Preset | ζ | T | 90 % | Settled | Overshoot | Used for |
|---|---|---|---|---|---|---|
| Expand | 0.76 | 0.42 s | 190 ms | 710 ms | 2.5 % (5.6 DIP on 180→400) | island grows |
| Contract | 0.94 | 0.36 s | 205 ms | 435 ms | 0.02 % | island shrinks |
| Content | 0.86 | 0.36 s | 185 ms | 270 ms | 0.5 % | views, layout moves, entrances |
| Artwork | 0.70 | 0.44 s | 185 ms | 630 ms | 4.6 % | track change |
| Text | 0.88 | 0.36 s | 190 ms | 290 ms | 0.3 % | title and artist |
| Hover | 0.80 | 0.26 s | 125 ms | 245 ms | 1.5 % | hover and press |
| Pulse | 0.50 | 0.30 s | n/a | 0.4 s | n/a | in-place update |
| FadeIn / FadeOut | 1 | 0.24 / 0.15 s | 150 / 95 ms | 295 / 185 ms | none | opacity |

**Intensity** (0 to 1) moves ζ linearly towards 1. It changes overshoot, not speed.
**Reduced motion** removes every change of place and size over time: the surface takes its new size at once, and views, artwork
and text only cross-fade. Color fades stay.

## Building blocks (`Island.App/Motion`)

| Type | Behavior when interrupted |
|---|---|
| `MorphSurface` | Continues from the current size and speed. `Settled` is raised only for the last `MorphTo`; `JumpTo` cancels it. |
| `ContentTransition` | The newest view wins. A view that is still leaving comes back from where it is and is not reported as `Exited`. |
| `ArtworkTransition`, `TextTransition` | If the arriving layer is below 35 % opacity its content is replaced in place. Otherwise it starts to leave and the faintest layer takes the new content. With three layers no clearly visible layer is cut. Exception: several plain artwork cross-fades (reduced motion) within 240 ms, where the cut layer is partly covered by the newer ones. |
| `ColorTransition` | Fades from the color on screen. |
| `LayoutMotion` | Re-expresses the running motion relative to the new layout, keeping speed. |
| `EntranceMotion`, `HoverMotion` | Share the element's springs (`ElementMotion`) with all of the above. |

Rules for callers:

- `MorphSurface`: both hosts must fill the same area. The window region must cover `PeakSize`, which includes overshoot, hover and
  pulse, and may shrink to `CurrentSize` on `Settled`.
- Hover and pulse make the island up to about 15 DIP wider than its layout size; the content does not scale.
- Do not set `Opacity`, `Scale` or `Translation` on an element that a helper animates.
- `ArtworkTransition` needs decoded images: `await bitmap.SetSourceAsync(...)` before passing one. Pass the same `ImageSource`
  instance for the same picture, or it cross-fades with itself.
- `LayoutMotion.Animate(root, elements, change)`: `root` must get its final size before or inside `change`, because the new
  layout is measured right after it. Give elements that move independently, not an element and its own ancestor.
- Give `TextTransition` a stretched width. In an auto-sized column the outgoing text would influence layout until it is gone.

### The pill

The island is drawn with radius `min(r, w/2, h/2)`. For pill targets `r` springs to the full height, twice what is needed, so the limit
decides the radius and the ends stay semicircles in every frame, overshoot included. A shrinking panel keeps its 32 DIP corners
until its height reaches 64 DIP and is a pill from there on.

## FrameProbe

`FrameProbe.MeasureAsync(window)` returns two independent things:

- **UI-thread intervals**: time between `CompositionTarget.Rendering` callbacks: count, mean, p95, max, and refreshes that passed without a
  callback. This shows whether the UI thread kept up. It does **not** show dropped animation frames: springs run on the
  compositor and stay smooth while these numbers are bad, and good numbers do not prove that every frame was displayed.
- **DWM counters** (`DwmGetCompositionTimingInfo`): refreshes, late, dropped and missed frames for the **whole desktop**, not for ISLAND.
  Compare against an idle run. They can be absent or zero on virtual machines and remote sessions. On systems with several refresh rates it is
  unclear which display they describe.

The probe has a cost of its own: while attached, `Rendering` makes XAML produce frames continuously. Idle CPU must be measured
without it. For real per-frame data use PresentMon or a GPUView trace.
