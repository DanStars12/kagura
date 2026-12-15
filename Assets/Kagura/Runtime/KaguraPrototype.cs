using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using Unity.Profiling;

namespace Kagura.Combat
{
    [DisallowMultipleComponent]
    public sealed class KaguraPrototype : MonoBehaviour
    {
        [SerializeField] Shader litShader, unlitShader;
        [SerializeField, Range(1, CombatRules.MaxEnemies)] int initialEnemyCount = 100;
        [SerializeField, Range(30, 240)] int targetFps = 120;
        readonly AttackTimeline timeline = new AttackTimeline();
        readonly HitPauseClock pause = new HitPauseClock();
        readonly FrameMeter meter = new FrameMeter();
        readonly FrameMeter benchmark = new FrameMeter(7200);
        static readonly ProfilerMarker PlayerMarker = new ProfilerMarker("KAGURA.Player");
        static readonly ProfilerMarker CrowdMarker = new ProfilerMarker("KAGURA.Crowd.Step");
        static readonly ProfilerMarker StrikeMarker = new ProfilerMarker("KAGURA.Crowd.Strike");
        static readonly ProfilerMarker RenderMarker = new ProfilerMarker("KAGURA.Crowd.Render");
        PrototypeArt art;
        CrowdSimulation crowd;
        Camera view;
        AudioSource audioSource;
        AudioClip whoosh, impact, ultimate;
        Vector3 actorPosition, attackForward = Vector3.forward, dodgeDirection, cameraVelocity, cameraPosition;
        float yaw, pitch = 28f, health, gauge, dodgeRemaining, dodgeCooldown, invulnerable, comboRemaining;
        float actionBuffer, dodgeBuffer, shake, cutin, posingTime, speed, hudTimer;
        int comboStage = -1, combo, bestCombo, kills;
        AttackKind buffered;
        bool active, savedSettings;
        int previousTarget, previousVsync;
        CursorLockMode previousCursorLock;
        bool previousCursorVisible;
        GUIStyle hudStyle, titleStyle, bannerStyle, hintStyle;
        string countText = "", statusText = "", healthText = "", actionText = "", performanceText = "", comboText = "";
        float haltCombo, benchmarkWarmup, benchmarkRemaining;
        string benchmarkText = "F6: 15s frame benchmark";
        const float WalkSpeed = 7.4f;
        const float RunSpeed = 10.6f;
        const float CameraDistance = 7.2f;
        const float HurtDelay = .38f;

        // Editor scene generator assigns references so the URP shaders can also be included in a player build.
        public void ConfigureShaders(Shader lit, Shader unlit) { litShader = lit; unlitShader = unlit; }

        void Start()
        {
            previousTarget = Application.targetFrameRate; previousVsync = QualitySettings.vSyncCount;
            previousCursorLock = Cursor.lockState; previousCursorVisible = Cursor.visible; savedSettings = true;
            Application.targetFrameRate = targetFps; QualitySettings.vSyncCount = 0;
            if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (unlitShader == null) unlitShader = Shader.Find("Universal Render Pipeline/Unlit");
            if (litShader == null || unlitShader == null)
            {
                Debug.LogError("KAGURA prototype could not find URP shaders. Open via Tools/KAGURA/Open Combat Prototype.");
                enabled = false; return;
            }
            CreateCameraAndLighting();
            art = new PrototypeArt(transform, litShader, unlitShader);
            crowd = new CrowdSimulation(art.Capsule, art.Sphere, art.Box, art.EnemyBody, art.EnemyHead, art.EnemyWarn, art.Steel);
            audioSource = gameObject.AddComponent<AudioSource>(); audioSource.playOnAwake = false; audioSource.spatialBlend = 0;
            whoosh = MakeSound("Swing", .18f, 160f, .15f, 9);
            impact = MakeSound("Impact", .13f, 95f, .21f, 23);
            ultimate = MakeSound("Ultimate", .58f, 75f, .24f, 47);
            if (!SystemInfo.supportsInstancing) Debug.LogWarning("GPU instancing is unavailable; crowd uses a slower functional fallback.");
            active = true; ResetBattle(initialEnemyCount); LockCursor(true);
        }

        void CreateCameraAndLighting()
        {
            GameObject cameraObject = new GameObject("KAGURA Camera", typeof(Camera), typeof(AudioListener));
            cameraObject.transform.SetParent(transform, false);
            view = cameraObject.GetComponent<Camera>(); view.fieldOfView = 59f;
            view.nearClipPlane = .12f; view.farClipPlane = 160f; view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = new Color(.085f, .12f, .19f); view.allowHDR = true;
            var lightObject = new GameObject("Moonlight", typeof(Light)); lightObject.transform.SetParent(transform, false);
            lightObject.transform.rotation = Quaternion.Euler(43f, -35f, 0f);
            Light sun = lightObject.GetComponent<Light>(); sun.type = LightType.Directional;
            sun.color = new Color(.75f, .85f, 1f); sun.intensity = 1.4f; sun.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = AmbientMode.Flat; RenderSettings.ambientLight = new Color(.42f, .40f, .47f);
            RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogColor = view.backgroundColor;
            RenderSettings.fogStartDistance = 27; RenderSettings.fogEndDistance = 85;
        }

        static AudioClip MakeSound(string name, float duration, float frequency, float amount, uint seed)
        {
            const int sampleRate = 22050; int size = Mathf.CeilToInt(duration * sampleRate); var samples = new float[size];
            float phase = 0f;
            for (int i = 0; i < size; i++)
            {
                float t = i / (float)size;
                seed ^= seed << 13; seed ^= seed >> 17; seed ^= seed << 5;
                float noise = ((seed & 65535) / 32767.5f - 1f);
                phase += 2f * Mathf.PI * frequency * (1.65f - t) / sampleRate;
                float envelope = Mathf.Min(1f, t * 55f) * Mathf.Exp(-5f * t) * (1f - t);
                samples[i] = (Mathf.Sin(phase) * .65f + noise * .35f) * envelope * amount;
            }
            var clip = AudioClip.Create(name, size, 1, sampleRate, false); clip.SetData(samples, 0); return clip;
        }

        void ResetBattle(int enemyCount)
        {
            actorPosition = Vector3.zero; art.Player.SetPositionAndRotation(actorPosition, Quaternion.identity);
            attackForward = Vector3.forward; health = CombatRules.PlayerMaxHealth; gauge = 1f;
            comboStage = -1; combo = bestCombo = kills = 0; comboRemaining = haltCombo = 0;
            dodgeRemaining = dodgeCooldown = invulnerable = cutin = shake = posingTime = speed = 0;
            actionBuffer = dodgeBuffer = 0; buffered = AttackKind.None; timeline.Cancel(); pause.Reset();
            yaw = 0; pitch = 28; cameraVelocity = Vector3.zero;
            crowd.Reset(enemyCount); art.ResetEffects(); meter.Clear(); benchmark.Clear();
            benchmarkWarmup = benchmarkRemaining = 0; benchmarkText = "F6: 15s frame benchmark"; hudTimer = 0;
            UpdateCamera(1f, true); RefreshHud();
        }

        void Update()
        {
            if (!active) return;
            float rawDt = Time.unscaledDeltaTime;
            meter.Add(rawDt);
            TickBenchmark(rawDt);
            // Avoid huge simulation advances after suspend or editor stalls, but retain the true frame interval in metrics.
            float dt = Mathf.Min(rawDt, .05f);
            Keyboard keyboard = Keyboard.current; Mouse mouse = Mouse.current; Gamepad pad = Gamepad.current;
            if (keyboard != null)
            {
                if (keyboard.f1Key.wasPressedThisFrame) ResetBattle(100);
                else if (keyboard.f2Key.wasPressedThisFrame) ResetBattle(300);
                else if (keyboard.f3Key.wasPressedThisFrame) ResetBattle(500);
                else if (keyboard.f4Key.wasPressedThisFrame) ResetBattle(1000);
                if (keyboard.escapeKey.wasPressedThisFrame) LockCursor(false);
                if (keyboard.f6Key.wasPressedThisFrame) BeginBenchmark();
            }
            bool relock = Cursor.lockState != CursorLockMode.Locked && mouse != null && mouse.leftButton.wasPressedThisFrame;
            if (relock) LockCursor(true);
            Vector2 movement = Vector2.zero, look = Vector2.zero;
            bool dashHeld = false, normal = false, charge = false, dodge = false, useUltimate = false, restart = false;
            if (keyboard != null)
            {
                movement = new Vector2((keyboard.dKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed ? 1 : 0));
                dashHeld = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
                dodge = keyboard.leftShiftKey.wasPressedThisFrame || keyboard.rightShiftKey.wasPressedThisFrame;
                useUltimate = keyboard.rKey.wasPressedThisFrame;
            }
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                look += mouse.delta.ReadValue() * .105f;
                normal = mouse.leftButton.wasPressedThisFrame && !relock;
                charge = mouse.rightButton.wasPressedThisFrame;
            }
            if (pad != null)
            {
                Vector2 stick = pad.leftStick.ReadValue(); if (stick.sqrMagnitude > movement.sqrMagnitude) movement = stick;
                look += pad.rightStick.ReadValue() * (150f * dt);
                dashHeld |= pad.leftStickButton.isPressed;
                normal |= pad.buttonWest.wasPressedThisFrame; charge |= pad.buttonNorth.wasPressedThisFrame;
                dodge |= pad.buttonSouth.wasPressedThisFrame; useUltimate |= pad.buttonEast.wasPressedThisFrame;
                restart = pad.startButton.wasPressedThisFrame;
            }
            if (restart && (health <= 0 || crowd.Alive == 0)) ResetBattle(crowd.Count);
            yaw += look.x; pitch = Mathf.Clamp(pitch - look.y, 12f, 68f);
            yaw = Mathf.Repeat(yaw + 180f, 360f) - 180f;
            actionBuffer = Mathf.Max(0, actionBuffer - dt); dodgeBuffer = Mathf.Max(0, dodgeBuffer - dt);
            if (actionBuffer <= 0) buffered = AttackKind.None;
            if (normal || charge || useUltimate && gauge >= .999f)
            {
                buffered = useUltimate && gauge >= .999f ? AttackKind.Ultimate : charge ? AttackKind.Charge : AttackKind.Normal;
                actionBuffer = CombatRules.InputBuffer;
            }
            if (dodge) dodgeBuffer = CombatRules.InputBuffer;
            float simulationDt = pause.Consume(dt);
            Vector3 cameraForward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Vector3 right = Quaternion.Euler(0f, yaw, 0f) * Vector3.right;
            Vector3 direction = Vector3.ClampMagnitude(cameraForward * movement.y + right * movement.x, 1f);
            if (health > 0 && simulationDt > 0)
            {
                using (PlayerMarker.Auto()) TickPlayer(simulationDt, direction, cameraForward, dashHeld);
                int enemyHits;
                using (CrowdMarker.Auto()) enemyHits = crowd.Step(simulationDt, actorPosition, invulnerable <= 0 && dodgeRemaining <= 0);
                if (enemyHits > 0 && invulnerable <= 0 && dodgeRemaining <= 0)
                {
                    health = Mathf.Max(0, health - (8f + Mathf.Min(2, enemyHits - 1) * 3f));
                    invulnerable = HurtDelay; shake = Mathf.Max(shake, .16f); combo = 0; comboStage = -1;
                    if (health <= 0) { timeline.Cancel(); buffered = AttackKind.None; dodgeRemaining = 0; }
                }
            }
            else if (health <= 0) speed = 0;
            posingTime += simulationDt;
            cutin = Mathf.Max(0, cutin - dt); shake = Mathf.Max(0, shake - dt * 1.3f);
            art.Pose(posingTime, speed, timeline, dodgeRemaining > 0);
            art.TickEffects(dt);
            hudTimer -= dt;
            if (hudTimer <= 0) { hudTimer = .28f; RefreshHud(); }
        }

        void TickPlayer(float dt, Vector3 direction, Vector3 cameraForward, bool sprint)
        {
            dodgeCooldown = Mathf.Max(0, dodgeCooldown - dt); invulnerable = Mathf.Max(0, invulnerable - dt);
            if (!timeline.Active) comboRemaining = Mathf.Max(0, comboRemaining - dt);
            if (comboRemaining <= 0 && !timeline.Active) comboStage = -1;
            haltCombo = Mathf.Max(0, haltCombo - dt); if (haltCombo <= 0) combo = 0;
            if (dodgeBuffer > 0 && dodgeCooldown <= 0 && dodgeRemaining <= 0 &&
                (!timeline.Active || timeline.Spec.Kind != AttackKind.Ultimate))
            {
                timeline.Cancel(); comboStage = -1; comboRemaining = 0; dodgeBuffer = 0;
                dodgeDirection = direction.sqrMagnitude > .04f ? direction.normalized : cameraForward;
                dodgeRemaining = CombatRules.DodgeDuration; dodgeCooldown = CombatRules.DodgeDuration + CombatRules.DodgeCooldown;
                invulnerable = Mathf.Max(invulnerable, CombatRules.DodgeDuration); shake = Mathf.Max(shake, .06f);
            }
            if (dodgeRemaining > 0)
            {
                float step = Mathf.Min(dodgeRemaining, dt); dodgeRemaining -= step;
                actorPosition += dodgeDirection * CombatRules.DodgeSpeed * step;
                art.Player.rotation = Quaternion.LookRotation(dodgeDirection, Vector3.up); speed = 1;
            }
            else
            {
                if (buffered != AttackKind.None && actionBuffer > 0 && (!timeline.Active || (timeline.Spec.Kind != AttackKind.Ultimate && timeline.CanChain)))
                {
                    AttackKind kind = buffered; buffered = AttackKind.None; actionBuffer = 0;
                    if (kind != AttackKind.Ultimate || gauge >= .999f)
                        StartAttack(kind, direction.sqrMagnitude > .035f ? direction.normalized : cameraForward);
                }
                if (timeline.Active)
                {
                    AttackSpec spec = timeline.Spec;
                    float moveFactor = timeline.Elapsed < spec.Windup ? 1f : .24f;
                    actorPosition += (attackForward * spec.Lunge * moveFactor + direction * 1.3f) * dt;
                    speed = .25f;
                    ClampActor();
                    if (timeline.Advance(dt)) OnStrike(spec);
                    if (!timeline.Active && spec.Kind != AttackKind.Normal) comboStage = -1;
                }
                else
                {
                    speed = direction.magnitude;
                    actorPosition += direction * (sprint ? RunSpeed : WalkSpeed) * dt;
                    if (direction.sqrMagnitude > .02f)
                        art.Player.rotation = Quaternion.RotateTowards(art.Player.rotation, Quaternion.LookRotation(direction, Vector3.up), 900f * dt);
                }
            }
            ClampActor();
            art.Player.position = actorPosition;
        }

        void ClampActor()
        {
            actorPosition.x = Mathf.Clamp(actorPosition.x, -CombatRules.ArenaExtent, CombatRules.ArenaExtent);
            actorPosition.z = Mathf.Clamp(actorPosition.z, -CombatRules.ArenaExtent, CombatRules.ArenaExtent);
        }

        void StartAttack(AttackKind kind, Vector3 direction)
        {
            attackForward = direction; art.Player.rotation = Quaternion.LookRotation(direction, Vector3.up);
            AttackSpec spec;
            if (kind == AttackKind.Normal)
            {
                comboStage = CombatRules.NextNormal(comboStage); spec = CombatRules.Normal(comboStage); comboRemaining = CombatRules.ComboWindow;
            }
            else if (kind == AttackKind.Charge) { spec = CombatRules.Charge(comboStage); comboStage = -1; }
            else
            {
                spec = CombatRules.Ultimate; gauge = 0; cutin = .70f; comboStage = -1;
                invulnerable = Mathf.Max(invulnerable, spec.Duration);
            }
            timeline.Start(spec);
            audioSource.PlayOneShot(kind == AttackKind.Ultimate ? ultimate : whoosh);
        }


        void OnStrike(AttackSpec spec)
        {
            art.Slash(actorPosition, Quaternion.LookRotation(attackForward, Vector3.up), spec);
            int hits, defeated;
            using (StrikeMarker.Auto()) hits = crowd.Strike(spec, actorPosition, attackForward, out defeated);
            if (hits <= 0) return;
            kills += defeated; combo += hits; bestCombo = Mathf.Max(bestCombo, combo); haltCombo = 2.1f;
            if (spec.Kind != AttackKind.Ultimate) gauge = Mathf.Clamp01(gauge + hits * .032f + defeated * .02f);
            pause.Trigger(spec.HitPause); // exactly once per swing; never per enemy
            shake = Mathf.Max(shake, spec.Kind == AttackKind.Ultimate ? .43f : spec.Kind == AttackKind.Charge ? .21f : .11f);
            audioSource.PlayOneShot(impact, spec.Kind == AttackKind.Ultimate ? 1.5f : 1f);
        }

        void LateUpdate()
        {
            if (!active) return;
            UpdateCamera(Mathf.Min(Time.unscaledDeltaTime, .05f), false);
            using (RenderMarker.Auto()) crowd.Render(view);
        }
        void UpdateCamera(float dt, bool snap)
        {
            Quaternion orbit = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 target = actorPosition + Vector3.up * 1.55f;
            float distance = CameraDistance + (timeline.Active && timeline.Spec.Kind == AttackKind.Ultimate ? .75f : 0f);
            Vector3 desired = target - orbit * Vector3.forward * distance;
            cameraPosition = snap ? desired : Vector3.SmoothDamp(cameraPosition, desired, ref cameraVelocity, .075f, Mathf.Infinity, dt);
            float now = Time.unscaledTime;
            Vector3 transient = new Vector3(Mathf.Sin(now * 77f), Mathf.Sin(now * 91f), 0) * shake * .28f;
            // Do not feed screen shake into the smoothing state.
            view.transform.SetPositionAndRotation(cameraPosition + transient, Quaternion.LookRotation(target - cameraPosition, Vector3.up));
        }

        void BeginBenchmark()
        {
            benchmark.Clear(); benchmarkWarmup = 2f; benchmarkRemaining = 15f;
            benchmarkText = "BENCHMARK: warming up";
        }
        void TickBenchmark(float rawDt)
        {
            if (benchmarkRemaining <= 0) return;
            if (benchmarkWarmup > 0) { benchmarkWarmup = Mathf.Max(0, benchmarkWarmup - rawDt); return; }
            benchmark.Add(rawDt); benchmarkRemaining = Mathf.Max(0, benchmarkRemaining - rawDt);
            if (benchmarkRemaining <= 0)
            {
                benchmark.Read(out float fps, out float low, out float ms);
                benchmarkText = $"15s: {fps:F1} FPS / 1% LOW {low:F1}";
                Debug.Log($"KAGURA BENCHMARK: population={crowd.Count}, alive={crowd.Alive}, screen={Screen.width}x{Screen.height}, meanFrameMs={ms:F2}, FPS={fps:F1}, 1% low={low:F1}; frame intervals, manual scenario, not CPU/GPU profiling.");
            }
        }

        void RefreshHud()
        {
            countText = $"KO {kills:D3}   /   {crowd.Count}     ALIVE {crowd.Alive}";
            healthText = $"HP {Mathf.CeilToInt(health)} / 100";
            actionText = timeline.Active ? timeline.Spec.Name : dodgeRemaining > 0 ? "DODGE" : "READY";
            comboText = combo > 0 ? $"{combo} HIT" : $"BEST {bestCombo}";
            meter.Read(out float fps, out float low, out float mean);
            performanceText = $"{fps:F0} FPS   1% LOW {low:F0}   {mean:F1} ms";
            if (benchmarkRemaining > 0 && benchmarkWarmup <= 0) benchmarkText = $"BENCHMARK: {benchmarkRemaining:F0}s remaining";
            statusText = health <= 0 ? "DEFEATED  /  F1-F4 or pad START to retry" : crowd.Alive == 0 ? "FIELD CLEARED  /  F1-F4 or pad START" : "";
        }

        void OnGUI()
        {
            if (!active) return;
            if (hudStyle == null)
            {
                hudStyle = new GUIStyle(GUI.skin.label) { fontSize = 19, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
                titleStyle = new GUIStyle(hudStyle) { fontSize = 28, normal = { textColor = new Color(1f, .86f, .65f) } };
                bannerStyle = new GUIStyle(titleStyle) { fontSize = 35, alignment = TextAnchor.MiddleCenter };
                hintStyle = new GUIStyle(hudStyle) { fontSize = 14, normal = { textColor = new Color(.79f, .84f, .89f) } };
            }
            Matrix4x4 saved = GUI.matrix;
            float s = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            if (s <= 0) return;
            GUI.matrix = Matrix4x4.TRS(new Vector3((Screen.width - 1920 * s) * .5f, (Screen.height - 1080 * s) * .5f, 0), Quaternion.identity, new Vector3(s, s, 1));
            Box(new Rect(26, 26, 385, 151), new Color(.035f, .05f, .08f, .83f));
            GUI.Label(new Rect(42, 33, 350, 34), "KAGURA  /  TEST FIELD", titleStyle);
            GUI.Label(new Rect(43, 74, 330, 27), healthText, hudStyle);
            Bar(new Rect(43, 102, 348, 9), health / 100f, new Color(.8f, .17f, .25f));
            Bar(new Rect(43, 121, 348, 9), gauge, new Color(1f, .62f, .14f));
            GUI.Label(new Rect(43, 133, 345, 25), gauge >= .999f ? "ULTIMATE READY  [ R / East ]" : "ULTIMATE", hintStyle);
            Box(new Rect(1507, 26, 387, 104), new Color(.035f, .05f, .08f, .83f));
            GUI.Label(new Rect(1523, 37, 350, 30), countText, titleStyle);
            GUI.Label(new Rect(1523, 79, 350, 29), performanceText, hintStyle);
            GUI.Label(new Rect(1505, 146, 390, 45), comboText, titleStyle);
            GUI.Label(new Rect(1505, 190, 390, 30), actionText, hudStyle);
            GUI.Label(new Rect(1505, 225, 390, 25), benchmarkText, hintStyle);
            Box(new Rect(26, 990, 965, 62), new Color(.035f, .05f, .08f, .85f));
            GUI.Label(new Rect(42, 996, 920, 25), "WASD / Left stick  •  Mouse / Right stick  •  LMB / West: Attack  •  RMB / North: Charge", hintStyle);
            GUI.Label(new Rect(42, 1020, 920, 25), "Shift / South: Dodge   Ctrl / L3: Sprint   R / East: Ultimate   F1/F2/F3/F4: 100/300/500/1000   Esc: Cursor", hintStyle);
            if (cutin > 0)
            {
                Box(new Rect(0, 375, 1920, 169), new Color(.055f, .025f, .05f, .88f));
                Box(new Rect(0, 375, 1920, 4), new Color(.85f, .18f, .24f));
                GUI.Label(new Rect(0, 409, 1920, 72), "K A G U R A   /   F U L L   M O O N", bannerStyle);
            }
            if (statusText.Length > 0)
            {
                Box(new Rect(390, 502, 1140, 82), new Color(.035f, .05f, .08f, .90f));
                GUI.Label(new Rect(390, 510, 1140, 66), statusText, bannerStyle);
            }
            GUI.matrix = saved;
        }
        static void Bar(Rect rect, float value, Color fill)
        {
            Box(rect, new Color(.17f, .19f, .24f)); rect.width *= Mathf.Clamp01(value); Box(rect, fill);
        }
        static void Box(Rect rect, Color color)
        {
            Color before = GUI.color; GUI.color = color; GUI.DrawTexture(rect, Texture2D.whiteTexture); GUI.color = before;
        }
        static void LockCursor(bool locked) { Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None; Cursor.visible = !locked; }
        void OnDestroy()
        {
            art?.Dispose();
            if (whoosh != null) Destroy(whoosh); if (impact != null) Destroy(impact); if (ultimate != null) Destroy(ultimate);
            if (savedSettings)
            {
                Application.targetFrameRate = previousTarget; QualitySettings.vSyncCount = previousVsync;
                Cursor.lockState = previousCursorLock; Cursor.visible = previousCursorVisible;
            }
        }
    }
}
