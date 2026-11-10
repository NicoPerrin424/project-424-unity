# Experimental clone damper correction

`Drive424DamperStepCorrection` preserves the isolated 250 Hz investigation as a runtime component. It is **enabled by default on new physics clones**, and does not change the project's 500 Hz timestep, solver substeps, prefabs or damper tuning assets. It requires no VPP DLL changes.

## Default clone behaviour

`Drive424PhysicsClone` adds one fresh, enabled correction after stripping copied scripts and before activating the clone. Existing source addons are stripped and recreated; source opt-out state and counters are not shared. The source car is not modified. To opt out on a clone, clear `enableCorrection` on that clone after construction.

At the current 500 Hz reference the callback returns without changing wheel coefficients. Enabling the component by default therefore does not retune the car or activate 250 Hz behaviour. The experimental compensation is applied only if a supported coarser timestep is subsequently selected.

The tested comparison is 250 Hz (`fixedDeltaTime = 0.004`) / four VPP substeps versus 500 Hz (`0.002`) / two substeps. This component does not configure either setting. Unity's fixed timestep is shared; it must not be changed casually in a scene containing a 500 Hz reference car.

The hook runs after `VPAdvancedDamper` chooses each wheel's nonlinear coefficient. It uses the actual unsprung mass and changes only the coefficient used for that update:

```
r = D * 0.002 / m
D_effective = m / 0.004 * (1 - (1 - r)^2)
```

This approximates two 2 ms explicit damping decays for a constant coefficient and isolated mass. It is not an exact integration of a velocity-dependent damper coupled to tyres, springs, chassis and road contact. The mapping is non-monotonic above `r = 1`; its `r < 2` scalar-domain guard does not establish vehicle stability or fidelity. This is the revised (unclipped) research formula.

The reference timestep and finer steps retain their coefficient. Unsupported coarser timesteps, wheel types, nonfinite values, invalid mass or `r >= 2` retain their original damping and increment `UnsupportedEvaluations`, with one warning per vehicle enable. This diagnoses unsupported use; it does not make it safe or automatically select a fallback timestep. Disable the experiment or return to the validated reference configuration when unsupported evaluations occur.

## Evidence and limits

The [2026-11-09 frozen validation](../Tools/PhysicsCloneDamper/Validation/2026-11-09/report.txt) contains 448 isolated runs. Seventeen of 23 synthetic configurations meet the provisional consistency gates across three paired repeats per braking/steering maneuver. They cover chassis masses 600–1200 kg, speeds 10–65 m/s, changed springs/damping, shifted load distribution and reduced grip.

Within the passing range, worst braking-distance change was 0.184%, steering trajectory RMS 2.04 cm, and ground-clearance RMS 1.523 mm. Ten-clone fixed-path elapsed cost on the M2 Max fell 46.7% on smooth road and 48.6% on the heavy/rough setup. These are headless fixed-update measurements, not whole-application CPU or frame-budget guarantees.

The 30 kg wheel case brakes about 1.8% farther. Roughness and repeated kerbs remain outside the consistency screen, including controlled road-entry checks. Kerb runs are sensitive even at 500 Hz; equivalence is not demonstrated and neither rate is validated against a physical car. The authored Silverstone scene check is unqualified due a first-spawn excursion at either rate. Reduced-grip tests vary friction, without modelling water or aquaplaning.

Discovery's original height probe hit the car. The report uses reconstructed synthetic clearance and corrected-probe repeats; the faulty measurements are not passing evidence. Native-rate force diagnostics supplement sparse 50 Hz observations.

The broad benchmark used a frozen project snapshot. Concurrent changes to the main clone factory, PID, regen lap events and pit-input handling were not folded into it. Preserving this addon does not certify that newer integration or justify a project-wide 250 Hz switch. The default attachment and unchanged reference-rate behaviour have focused regression tests; selecting 250 Hz still needs integration validation on the intended surfaces.

The checked-in evidence preserves the report, numerical summaries, input hashes and curves. The full raw archive is intentionally external to the source repository; its checksum is recorded alongside the summaries. The original isolated benchmark and local evidence bundle were retained when this component was preserved.
