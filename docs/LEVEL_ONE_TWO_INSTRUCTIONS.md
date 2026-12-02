# Level 1 and Level 2 guided instruction scripts

Implemented on Test; Windows compilation and PCEye 5 narration/layout checks pending.

## Level 1 overview
Welcome to Level 1. The goal is to build accurate, steady eye-gaze control. You will learn to find targets across the screen, focus on their centers, and hold your gaze to make a selection. These skills will help you use eye-gaze buttons for everyday communication and computer control.

## Level 1 target practice
This practice helps you improve target accuracy and learn how to keep your eyes steady while making a selection. Look directly at the center of each of the 35 targets and hold your gaze until the timer fills. Take your time.

## Trivia bonus
Trivia time! This bonus round lets you practice using your new targeting skills to choose between two buttons. Look at TRUE or FALSE to answer each of the ten fun facts. Focus on the center of your chosen button until it is selected.

## Level 2 overview
Welcome to Level 2. The goal is to gain control over when you make a selection. You will practice holding your gaze to select, looking away to cancel, and returning to select again. These skills help you make intentional choices and avoid unwanted selections in everyday eye-gaze applications.

## Level 2 practice sessions
### Hold and Select
This practice helps you develop steady gaze and complete longer selections across the entire screen. Look at the center of each of the 35 circles and hold your gaze for two seconds, until the timer fills. Take your time.

### Cancel a Selection
This practice teaches you how to stop an unwanted selection before it happens. Look at the circle until the timer begins, then look away before it fills. You have one and a half seconds before the selection completes.

### Release and Repeat
This practice teaches you to release and select the same button again without accidental repeat selections. Look at the circle until it is selected, look away, then return to select it again. Select each circle three times.

### Shuffleboard bonus
Great job! On to shuffleboard. This bonus round lets you practice choosing exactly when to look away. Look at Shoot to build power. The ring fills and empties. Look away when the ring reaches the yellow marker to release the puck.

## Presentation
The same script is displayed and narrated; the overview and practice instructions advance automatically after narration and a minimum reading period (20 seconds for the overview, 16–18 for practice). No new gaze selection is required. The instructions disappear before practice begins; coaching, scoring, dwell thresholds and bonus mechanics are unchanged. Text retains existing high-contrast colors and font, with down-only scaling for small windows. Verify navigation/replay, speech failure fallback, and small-display text legibility.

## Unified presentation revision
All seven Level 1/2 overview, practice and bonus instruction screens use shared 64 DIP gold title and 42 DIP cyan body styles, identical 1100 DIP design width, 22 DIP spacing and down-only scaling with room for a common upper-left Back button. Back is available during narration using native click or shared gaze selection and returns to the level menu; existing narration cancellation prevents stale practice start. The trivia overlay is inside the bonus panel, behind its Back control. Level 2 hides instruction headings and body during practice. Scripts and timing unchanged. Verify layout and Back during each introduction on Windows/PCEye 5.

## Skip instruction revision
All seven Level 1/2 instructional pages with Back controls now use SKIP instead. Native click and existing gaze dwell share the same action, which consumes the pending instruction continuation, cancels speech and advances immediately to the next instruction page or active practice/game. Automatic narration completion uses the same continuation and restores Back. A fresh gaze movement is required after the transition to prevent a held gaze from skipping another page or activating Back. Practice, score and completion screens retain Back; no change to Level 0 (which has no instruction Back button and introduces prerequisite selection skills). No training steps are skipped. Future instruction pages with Back should use NarrateSkippableInstruction. Verify rapid repeated skip, automatic completion, replay, mouse and gaze input on Windows.

## Level 1 target dwell revision
Level 1 target practice now requires 500 ms of uninterrupted dwell. The radial indicator, raw-hold completion threshold, virtual recommendation observation limit and therapist report use the same named duration. New comparable Level 1 session diagnostics use a separate 500ms storage key; the prior 1000ms session history is retained under its original key. Shared regional maps and virtual records remain available; virtual records carry their own observation limits. Level 2 exercise timings, menu/trivia dwell, 500 ms inter-target interval, target count and geometry are unchanged. Windows build and hardware validation pending.

## Instruction wording cleanup
Remove user-facing explanations of deferred failed-target retries from Level 1 and Level 2 practice narration and text. Retry behavior, diagnostics, and progress remain unchanged.

## Shared animated instruction examples
Add reusable noninteractive InstructionAnimation control to Level 0 discovery, vertical, horizontal, both diagonals, circles, pursuit and Home instruction pages; Level 1 overview and target practice; Level 2 overview and all three practice instructions. The existing Shuffleboard demonstration remains; Fun Facts has no example. Uses a white/blue eyeball, cyan guides, actual target styling and shared radial wheel. Timings match target holds (500, 2000, 1500, 1000 ms) and Home's standard 1500 ms dwell. Session 3 demonstrates partial dwell, silent release, return and full dwell. Animations loop only during instruction display, use separate visual-only timers and stop on practice start, Skip, navigation and exit. Level 0 retains automatic guided navigation rather than introducing an untaught Skip skill. No gameplay, scoring or diagnostic input generated. Windows layout/animation testing pending.

## Level 1 target visualization
Level 1 no longer renders the live radial dwell timer on practice targets. Selection still requires the same 500 ms hold; measurement, retry queues, scoring, audio and the shared session progress bar remain unchanged. Both Level 1 animated instruction pages show an eyeball gliding between alternating target positions, holding for 500 ms, and the target disappearing on successful acquisition. The example also omits the dwell wheel to match the real task. Spoken/displayed instructions no longer refer to a visible timer. Other levels and menu dwell wheels are unchanged. Windows build and visual verification pending.

## Animated eyeballs across instructional examples
All shared Level 0–2 examples now animate the eye's position and its iris/pupil/highlight in the direction of travel. Dwell examples include a smooth 500 ms approach, a stationary hold using the lesson's actual dwell duration, and a 350 ms departure; cancellation and reactivation include a visible look-away and return with reset progress. Level 1 retains its alternating targets and no dwell graphic. Shuffleboard uses the same pupil motion and approach/release easing, preserving the actual three-second power ramp and release marker. No change to gameplay, gaze input, diagnostics, or Fun Facts. Windows visual/build verification pending.

## Level 0 Back navigation
Optional Back button is visible on Level 0 instructional and practice screens (including Home selection), using the existing danger/navigation style, shared dwell, raw-gaze fallback and mouse click. It returns to Level Menu without completing Level 0; normal first-run automatic progression and persisted completion remain unchanged. Hide during completion celebration and stop all active Level 0 narration, timers and examples via existing navigation cleanup. Keep it fixed upper-left during movement and pursuit; moving target avoids its corner, and Back moves opposite Home only when Home is revealed. This is an optional escape before dwell is taught, not a new required skill. Windows gaze/mouse, layout and startup validation pending.

## Level 0 Skip during instructions
The existing Back button is relabeled SKIP (including accessibility name) whenever a Level 0 stage instruction and animated example are displayed. Selecting it by gaze or mouse cancels only that instruction, stops its example, and immediately starts the corresponding movement, pursuit or Home practice through the existing start routines. It restores BACK during practice and requires gaze rearm, so a held gaze cannot exit immediately. Invalidated asynchronous narration tasks cannot flag intentional cancellation as a speech failure or advance another stage. Automatic narration completion still starts practice normally; completion and practice criteria are unchanged. Windows build and live gaze/audio testing pending.
