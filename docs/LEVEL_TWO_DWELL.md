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

## Retry and repeat-release feedback correction
Session 2 advances only after successful cancellation; an unwanted full dwell records failure, plays mistake feedback once, resets the hold and requires release before retrying the same circle. Session 3 preserves successful repeat count and position through failed holds. To eliminate false negative audio during intentional look-away, all Session 3 early-release retries are silent, including truly interrupted new holds (explicit conservative design choice); meaningful interruptions remain diagnostic evidence. A 150 ms stable re-entry is credited toward the unchanged 1000 ms hold, so incidental border crossings do not become new attempts. Out-of-view tracking reset preserves pending release state and does not produce failure feedback. Progress advances only on successful cancellation or completed repeat selection. Verify with live gaze and mouse: failed cancellation, successful cancellation after retry, repeat release including brief re-entry, off-screen release, and three successful selections at a single position. Windows runtime verification pending.

## Cancel then complete and deferred retries (supersedes prior repeat/retry behavior)
Session 3 now requires a partial 1000 ms dwell (at least 150 ms intentional entry), confirmed 120 ms outside before full dwell, then a fresh full 1000 ms dwell at the same object. First valid look-away is silent. Completing the first dwell or interrupting the second deliberate dwell triggers the mistake sound once and queues that location for a full restart at the end. Incidental gaze crossing and tracking loss are not mistakes. Fifteen distinct grid locations instead of three selections at each of five. Sessions 1 and 2 and Level 1 also defer failed deliberate holds/cancellations to a FIFO retry queue; failures never increment completion progress. Retries revisit the original location and requeue until successful. The 500 ms blank interval separates targets. Failed first attempts remain reflected in diagnostics; tracking interruption is not scored. Level 0 movement guidance and game scoring (trivia and shuffleboard) retain their existing mechanics rather than treating incorrect knowledge or shot scores as failed gaze targeting. Future target exercises should use the same deferred retry policy. Windows build and hardware testing pending.

## Shared Back corner avoidance
All three Level 2 practice sessions use actual target diameter, assisted hitbox radius, dwell-wheel clearance and Back dimensions to detect upper-left overlap. Move Back to upper-right only when needed, returning upper-left otherwise. Instruction and shuffleboard screens retain upper-left. Existing bounds invalidation and gaze rearm on relocation are preserved. Windows visual/gaze verification pending.

## Shuffleboard layout revision
Board length increases from 290 to 720 DIP in its native geometry (300 DIP width); scales uniformly to fit the left column and available height below Back/score. Shoot is centered in the right column and grows from 64 to up to 300 DIP with a proportionally enlarged label and shared radial wheel/marker. Wheel scale resets on leaving or completing the game. Puck starting point, scoring zone lines and landing positions match the longer board; original release timing, points, shot count and animation duration are unchanged. Windows layout and gaze verification pending.

## Animated shuffleboard instruction example
The shuffleboard introduction includes an independent, non-interactive animated Shoot control below the existing title and instructions. It uses the shared radial wheel and enlarged game styling, with a fixed yellow 60% marker and cyan gaze dot. The demonstration alternates filling to the marker and filling then emptying to the marker, matching the game's 3000 ms per direction timing. At the marker the dot moves away and the caption indicates release; then the loop repeats. The existing instruction Viewbox scales the combined content, and Skip or automatic advance immediately stops the example. Uses the existing Level 2 timer, with no input, game scores, sounds, or diagnostics generated by the example. Windows layout and playback testing pending.

## Shuffleboard demonstration eye icon
The instructional gaze dot is replaced by a non-interactive 36 × 24 DIP white eyeball with blue iris, black pupil and white highlight. It moves between the same center and look-away positions at the existing release timing. No game mechanics or diagnostic changes. Windows visual verification pending.

## Shuffleboard back-rail rebound
Overpowered shots (release more than 12 percentage points above the marker) now travel to the inside edge of the back rail (puck top at 8 DIP), reverse direction, and decelerate to a stop on the board. Rebound distance increases with excess power and stays in the unscored region; no puck travels off the board. Approach takes 900 ms, rebound 800 ms, followed by the existing 800 ms result hold. Ordinary shots retain their 1400 ms travel. Scoring, release thresholds, shot count, and sound rules remain unchanged; result audio waits until the puck stops. Windows visual verification pending.
