# Review: motion engineering

**Nothing in `Island.App/Motion` has run on Windows.** It was written on Linux and only type-checked against Windows App SDK 2.7.2.
What was executed is the platform-neutral part in `Island.Core/Motion`.

## Proposed solution
Closed-form springs in Core; the same formula runs on the compositor as an expression driven by a linear clock. Everything in
`Island.App/Motion` is built on that one primitive (`SpringValue`), so every transition is interruptible in the same way. Details: `docs/MOTION.md`.

## Feasibility
Uses property sets, expression and key-frame animations, geometric clips and sprite shapes. The spike has already shown on Windows that one
rounded-rectangle geometry can be animated and serve as shape and clip. New compared to the spike: expressions instead of
native springs, `this.StartingValue` when a running animation is replaced, the radial gradient, `XamlCompositionBrushBase`.

## Sources consulted
- https://raw.githubusercontent.com/MicrosoftDocs/windows-dev-docs/docs/hub/apps/develop/composition/spring-animations.md
- https://raw.githubusercontent.com/MicrosoftDocs/windows-dev-docs/docs/hub/apps/develop/composition/natural-animations.md
- https://github.com/MicrosoftDocs/winapps-winrt-api : `microsoft.ui.composition/` expressionanimation (functions, keywords, ternary),
  compositionobject, scalar/vector2 natural motion `InitialValue` and `InitialVelocity`, spring `Period`
- https://github.com/MicrosoftDocs/sdk-api : `dwmapi/` dwm_timing_info, dwmgetcompositiontiminginfo (window must be NULL since 8.1)
- https://raw.githubusercontent.com/mingw-w64/mingw-w64/master/mingw-w64-headers/include/dwmapi.h (field types; 292 bytes packed)
- Windows App SDK 2.7.2 metadata from NuGet (signatures, through the compiler)

## Alternatives rejected
- **Native spring animations.** Whether they inherit velocity is undocumented, and the documented meaning of `Period` does not fit the
  recommended 50 ms. `CurrentSize`, `PeakSize` and `Settled` would depend on a guess.
- **Per-frame updates from `CompositionTarget.Rendering`.** Stutters with the UI thread and keeps it awake.
- **Baked key frames.** Needs dozens per retarget and is only an approximation between them.
- **Scoped batches for completion.** They also complete when an animation is replaced. A one-shot timer from the calculated settling time is simpler.
- **Two artwork layers only.** On quick skips a visible layer would have to be cut. A third avoids it.

## Failure modes considered
- Interruption at any moment, 2000 random retargets, repeated identical targets: no jump in value or velocity (tested).
- NaN, infinity, zero-size elements, clock going backwards, very long times: finite results (tested).
- Skips 8 to 200 ms apart: the layer that is reused is never above 35 % opacity (tested on the model for sliding changes; quick plain cross-fades of artwork can cut a partly covered layer).
- Late artwork: carries its track key and is ignored when the track has changed.
- Element unloaded mid-motion: springs jump to their targets and animations stop.
- Position near 1.0 damping, where the usual formula loses precision: tested in single precision as well.

## Performance
Per retarget: one expression and one clock per value. At rest the clocks have ended. The probe attaches to `Rendering` only while measuring.
No timings exist yet; idle CPU and GPU cost on Windows is unmeasured.

## Security
No external input except text and images passed by callers. Text goes to `TextBlock.Text` only. Callers bound its length.

## How validated
- 100 Core motion tests pass on Linux. They compare the solver with Runge-Kutta integration, and evaluate the generated expression text in
  single precision against the solver.
- `tests/Island.Windows.Tests/Motion/SpringExpressionTests.cs` starts the expression on the system compositor to check that Windows parses it.
  **It has not run yet.** It also asserts that a malformed expression throws in `StartAnimation`; if that alone fails, the test's
  assumption is wrong, not the expression.

## Remaining uncertainties, to check on Windows in this order
1. An interrupted morph has no jump: `MorphTo` a large size, after about 100 ms `MorphTo` a small one, record the screen. This relies on
   `this.StartingValue` being the current animated value when a running expression is replaced.
2. The compositor goes idle after settling.
3. `Visual.Opacity`, `Scale` and `Translation` expressions on XAML elements survive layout passes and `Visibility` changes.
4. The relative mapping of the glow gradient refers to the shape's bounds. The glow is the least certain visual.
5. Preset values are chosen by calculation. They need tuning by eye on a real display.
