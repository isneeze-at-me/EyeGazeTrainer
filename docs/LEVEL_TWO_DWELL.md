# Level 2 — Dwell control

Implemented on Test; build and PCEye 5 validation pending.

Three exercises: ten complete holds, ten deliberate cancellations, five locations with three selections each. Uses shared gaze stream, adaptive circular hit testing and shared radial wheel. Completed native gaze sessions save six aggregate metrics locally, latest/previous values and observation counts; no coordinates or mouse measurements. Tracking gaps invalidate a hold instead of firing a shot. Shuffleboard has ten shots, a new nonrepeating 25–85% marker, 3000 ms rise/fall, release after 120 ms confirmed outside with power frozen at initial exit, and 3/2/1 points within 3/7/12 percentage points. Personal best persists. No coaching during game. Back uses shared navigation.

## Pending hardware checks
- Verify narration finishes before target appears, cancellation and rearm, tracking loss, and mouse hover fallback.
- Verify 0/100% reversal and release on both slopes, marker stationarity, ten shots, scoring, personal best, and safe Back/exit.
- Verify all six Skills/Dwell values and text export after a native session; mouse does not modify training measurements.
- Verify Levels 0/1 and TD Control recovery unchanged.

Known initial limitations: independent puck shots (no collisions); no clinical validation; no Windows build executed here.
