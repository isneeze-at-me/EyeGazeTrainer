# Level 2 — Dwell control

Implemented on Test; build and PCEye 5 validation pending.

Three exercises: 35 complete holds (one per 7×5 cell, 1250 ms dwell, 500 ms blank interval), ten deliberate cancellations, five locations with three selections each. Uses shared gaze stream, adaptive circular hit testing and shared radial wheel. Completed native gaze sessions save six aggregate metrics locally, latest/previous values and observation counts; no coordinates or mouse measurements. Tracking gaps invalidate a hold instead of firing a shot. Shuffleboard has ten shots, a new nonrepeating 25–85% marker, 3000 ms rise/fall, release after 120 ms confirmed outside with power frozen at initial exit, and 3/2/1 points within 3/7/12 percentage points. Personal best persists. No coaching during game. Back uses shared navigation.

## Pending hardware checks
- Verify narration finishes before target appears, cancellation and rearm, tracking loss, and mouse hover fallback.
- Verify 0/100% reversal and release on both slopes, marker stationarity, ten shots, scoring, personal best, and safe Back/exit.
- Verify all six Skills/Dwell values and text export after a native session; mouse does not modify training measurements.
- Verify Levels 0/1 and TD Control recovery unchanged.

Known initial limitations: independent puck shots (no collisions); no clinical validation; no Windows build executed here.

## Exercise 1 expansion
Nominal 160 DIP circles (reduced to fit small grid cells), white center bullseye, random cell order without replacement. Level 2 target metrics use a separate persistent history displayed alongside Level 1 in Skills/Targets and export. Valid raw settled precision and RMS jitter feed the shared maps and report; Level 1 speed, fixed-duration first-hold history and dwell recommendation are not contaminated. Shared accuracy grid receives precision only for these trials. Windows build and live tracking remain unverified.

## Exercise 1 revision
2000 ms hold replaces 1250 ms; new target-history storage key prevents mixing the two durations. Training exercises omit title and countdown; shuffleboard retains shot and score information. Back moves only for upper-left targets, returns to the left otherwise, resets dwell when relocated, and uses fresh layout coordinates plus raw-gaze fallback on both sides. Existing 1250 ms target history remains stored but is not shown as 2000 ms evidence. Build and hardware verification pending.

## Cancellation exercise revision
Exercise 2 (Cancel a Selection) now uses 1500 ms both for the visible activation threshold and the virtual measurement observation limit. Exercise 1 remains 2000 ms; Exercise 3 remains 1000 ms. Shuffleboard unchanged.

## Session 2 and 3 target/release revision
Session 2 retains 1500 ms cancellation dwell and its 112 DIP circle, now with the same 14 DIP center bullseye as Session 1. Session 3 uses an explicit 1000 ms dwell constant (already the prior effective duration), a nominal 160 DIP circle rather than 112 DIP, clamped on small displays, and the same noninteractive bullseye. After each of the first two completed selections at a location, required release is a distinct rearm state: confirm 120 ms outside before accepting a new hold, ignore boundary flicker, and do not play mistake audio or record a failed hold for the required release. Tracking interruptions preserve the pending release and restart its confirmation. Actual interrupted new holds remain eligible for mistake feedback. Instructions updated to mention center and one-second repeat dwell. Windows build and gaze verification pending.
