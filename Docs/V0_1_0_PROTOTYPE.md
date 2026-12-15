# v0.1.0 — combat prototype / first development slice

## Status
The source-only, PC-independent development pass introduces a playable-intent combat prototype. Unity compilation, graphics, Play Mode and Windows builds have **not** yet been verified in Unity. All visual models and effects are original procedural placeholders, not final anime-quality characters or art. No purchased or externally sourced asset is used.

## Start on the Windows development PC
1. Fetch the feature branch described in the PR; keep any local changes safe. Open the project with Unity 6000.7.0f1 / URP 17.7.0 and allow C# compilation.
2. In the Unity menu, click `Tools > KAGURA > Run Combat Logic Self Checks`. Review the Console. These C# checks are callable in the Editor; cloud static checks do not execute them.
3. Click `Tools > KAGURA > Play Combat Prototype`. This generates and opens `Assets/Kagura/Scenes/CombatPrototype.unity` if absent, without modifying SampleScene. Subsequent runs open the saved isolated scene. The visual arena, player and crowd are built at runtime; Scene view before Play will show only the bootstrap.
4. Select a 1920x1080 Game view if available, click the Game window and play. Escape releases the mouse. Stop Play before switching branches or changing files. The scene is editor-generated; initial feature branch does not include the generated scene or change build settings.

## Controls
| Action | Keyboard/mouse | Gamepad (PS face labels) |
| --- | --- | --- |
| Move / camera | WASD / mouse | Left / right sticks |
| Normal attack, up to five stages | Left mouse | West (square) |
| Charge (normal-stage-dependent) | Right mouse | North (triangle) |
| Dodge | Shift | South (cross) |
| Sprint | Ctrl | L3 |
| Ultimate | R | East (circle) |
| Restart / population | F1=100, F2=300, F3=500, F4=1000 | Start when battle ends |
| Benchmark | F6 | - |

## Core implementation
- Five normal attack stages with a finite input buffer; charge branches with lift or circular sweep. The ultimate starts full for early testing and refills through hits. Attack data drives horizontal sector/radius, damage, stun, launch, impulse and hit pause.
- `AttackTimeline` issues one hit per attack, with a chain window. The game-local `HitPauseClock` takes the maximum pause, not the sum; camera and input stay responsive and Unity's global timescale is not changed.
- Dodge is invulnerable for its movement interval, has a cooldown and can cancel normal or charge. Enemy windups are visibly colored; a bounded number may attack simultaneously. Dead enemies are briefly knocked away before disappearing. Defeated/cleared states and health/KO/combo/ultimate HUD implemented.
- Runtime-generated test arena with torii, stone path, maples, basic geometric ronin, mesh-arc effects, short original synth hit/swing sounds and text-based ultimate cut-in. No final skeletal animations, imported model or production NPR shader yet.
- One array-backed crowd manager; bounded grid separation; staggered distant AI, no Rigidbody per enemy; batched instanced body/head/weapon draws, distance detail suppression, fixed VFX pool, shared materials and bounded frame metrics. GPU instancing availability must be verified on the target machine. No gameplay collision geometry or navigation mesh yet; arena bounds only.

## First real QA pass
- [ ] Project imports with zero C# compile errors. C# logic self checks pass.
- [ ] Open prototype without touching SampleScene; controls work in Game view and with gamepad.
- [ ] Check five normal stages and buffer reliability; charge after normal 1/2 (lift) and 3/4 (wide sweep); ultimate consumes meter and launches groups; one damage event per swing.
- [ ] Check dodge during/after attacks, invulnerability and stun, no stacked hit pause, visual effects, cursor unlock, KO counters and restart.
- [ ] At 100/300/500/1000 population, run F6 after resetting the population; 2 sec warmup + 15 sec frame timing. Compare a stationary crowd and repeated attacks; record Game view resolution, alive count, settings, averaged FPS/1% low and the exact scenario. Results are frame intervals, not separated CPU/GPU timings.
- [ ] In Unity Profiler, inspect `KAGURA.Player`, `KAGURA.Crowd.Step`, `KAGURA.Crowd.Strike`, `KAGURA.Crowd.Render`, GC alloc, render stats and GPU load. Check 120/60 FPS targets on actual hardware, not extrapolated results.
- [ ] Only after the Editor smoke test, configure the generated prototype scene for Windows Mono build, verify execution, then decide on IL2CPP setup.

Cloud verification: static repository checks and their regression tests; syntax parsing where a parser is available. No Unity license was accessed and no paid workflow was configured. Do not treat these checks as Unity runtime approval.
