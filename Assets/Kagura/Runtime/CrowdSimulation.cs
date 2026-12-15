using UnityEngine;
using UnityEngine.Rendering;

namespace Kagura.Combat
{
    // One manager for the entire crowd. No per-enemy GameObject, Animator, Rigidbody or Update.
    public sealed class CrowdSimulation
    {
        struct Enemy
        {
            public Vector3 Position, Velocity, Steering;
            public float Health, Stun, Height, VerticalSpeed, Cooldown, Windup, Flash, Yaw, Phase, DeathTimer;
        }

        const int SeparationLimit = 12;
        const int MaxAttackers = 6;
        const int BatchSize = 256; // below the ordinary instancing limit when inverse matrices are included
        readonly Enemy[] enemies = new Enemy[CombatRules.MaxEnemies];
        readonly CrowdGrid grid = new CrowdGrid(CombatRules.ArenaExtent, 2f, CombatRules.MaxEnemies);
        readonly Matrix4x4[] bodies = new Matrix4x4[CombatRules.MaxEnemies];
        readonly Matrix4x4[] helmets = new Matrix4x4[CombatRules.MaxEnemies];
        readonly Matrix4x4[] warned = new Matrix4x4[CombatRules.MaxEnemies];
        readonly Matrix4x4[] weapons = new Matrix4x4[CombatRules.MaxEnemies];
        readonly Mesh bodyMesh, headMesh, boxMesh;
        readonly Material soldier, trim, warning, steel;
        int count, frame, attackers;
        float clock;
        public int Alive { get; private set; }
        public int Count => count;

        public CrowdSimulation(Mesh bodyMesh, Mesh headMesh, Mesh boxMesh, Material soldier, Material trim, Material warning, Material steel)
        {
            this.bodyMesh = bodyMesh; this.headMesh = headMesh; this.boxMesh = boxMesh;
            this.soldier = soldier; this.trim = trim; this.warning = warning; this.steel = steel;
        }

        public void Reset(int population)
        {
            count = Mathf.Clamp(population, 1, CombatRules.MaxEnemies);
            Alive = count; attackers = 0; frame = 0; clock = 0;
            // Seed-free deterministic spiral: no initial pile-up and repeatable stress modes.
            for (int i = 0; i < count; i++)
            {
                float angle = i * 2.39996323f;
                float radius = Mathf.Sqrt(Mathf.Lerp(42f, 21f * 21f, (i + .5f) / count));
                Vector3 p = new Vector3(Mathf.Cos(angle) * radius, 0, Mathf.Sin(angle) * radius);
                enemies[i] = new Enemy { Position = p, Health = CombatRules.EnemyMaxHealth,
                    Cooldown = .55f + (i % 19) * .09f, Phase = angle, Yaw = angle * Mathf.Rad2Deg };
            }
            RebuildGrid();
        }

        void RebuildGrid()
        {
            grid.Clear();
            for (int i = 0; i < count; i++)
                if (enemies[i].Health > 0) grid.Insert(i, enemies[i].Position.x, enemies[i].Position.z);
        }

        Vector3 Separation(int index, Vector3 p)
        {
            Vector3 sum = Vector3.zero;
            int seen = 0, cx = grid.Cell(p.x), cz = grid.Cell(p.z);
            for (int z = cz - 1; z <= cz + 1 && seen < SeparationLimit; z++)
                for (int x = cx - 1; x <= cx + 1 && seen < SeparationLimit; x++)
                    for (int other = grid.Head(x, z); other >= 0 && seen < SeparationLimit; other = grid.Next(other))
                    {
                        if (other == index) continue;
                        seen++;
                        Vector3 delta = p - enemies[other].Position;
                        float d2 = delta.sqrMagnitude;
                        if (d2 > .0001f && d2 < 1.15f * 1.15f)
                            sum += delta * ((1.15f - Mathf.Sqrt(d2)) / Mathf.Sqrt(d2));
                        else if (d2 <= .0001f)
                            sum += (index < other ? Vector3.right : Vector3.left) * .35f;
                    }
            return Vector3.ClampMagnitude(sum, 1.8f);
        }

        public int Step(float dt, Vector3 player, bool vulnerable)
        {
            if (dt <= 0) return 0;
            frame++; clock += dt;
            RebuildGrid();
            int hitCount = 0;
            for (int i = 0; i < count; i++)
            {
                ref Enemy e = ref enemies[i];
                if (e.Health <= 0)
                {
                    if (e.DeathTimer > 0)
                    {
                        e.DeathTimer = Mathf.Max(0, e.DeathTimer - dt);
                        e.Velocity *= Mathf.Exp(-3.2f * dt);
                        e.Position += e.Velocity * dt;
                        e.VerticalSpeed -= 18f * dt;
                        e.Height = Mathf.Max(0, e.Height + e.VerticalSpeed * dt);
                    }
                    continue;
                }
                Vector3 toPlayer = player - e.Position;
                toPlayer.y = 0;
                float d2 = toPlayer.sqrMagnitude;
                e.Flash = Mathf.Max(0, e.Flash - dt);
                e.Cooldown = Mathf.Max(0, e.Cooldown - dt);
                e.Stun = Mathf.Max(0, e.Stun - dt);

                if (e.Height > 0 || e.VerticalSpeed > 0)
                {
                    e.VerticalSpeed -= 18f * dt;
                    e.Height = Mathf.Max(0, e.Height + e.VerticalSpeed * dt);
                    if (e.Height == 0) e.VerticalSpeed = 0;
                }
                if (e.Windup > 0)
                {
                    e.Windup -= dt;
                    if (d2 > .001f) e.Yaw = Mathf.Atan2(toPlayer.x, toPlayer.z) * Mathf.Rad2Deg;
                    if (e.Windup <= 0)
                    {
                        e.Windup = 0; attackers = Mathf.Max(0, attackers - 1); e.Cooldown = 1.1f + (i % 7) * .11f;
                        if (vulnerable && d2 <= 2.35f * 2.35f) hitCount++;
                    }
                }
                else if (e.Stun <= 0 && e.Height <= .05f && e.Cooldown <= 0 && d2 < 2.0f * 2.0f && attackers < MaxAttackers)
                {
                    e.Windup = .46f + (i % 3) * .05f; attackers++;
                }

                int interval = d2 < 64f ? 1 : d2 < 225f ? 2 : 4;
                if (e.Stun > 0 || e.Height > .05f || e.Windup > 0)
                    e.Steering = Vector3.zero;
                else if ((i + frame) % interval == 0)
                {
                    Vector3 direction = d2 > .001f ? toPlayer / Mathf.Sqrt(d2) : Vector3.zero;
                    float approach = d2 > 2.1f * 2.1f ? 3.2f : 0f;
                    e.Steering = direction * approach + Separation(i, e.Position) * 2.2f;
                    if (direction.sqrMagnitude > .01f) e.Yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
                }
                e.Velocity *= Mathf.Exp(-5.8f * dt);
                e.Position += (e.Steering + e.Velocity) * dt;
                e.Position.x = Mathf.Clamp(e.Position.x, -CombatRules.ArenaExtent, CombatRules.ArenaExtent);
                e.Position.z = Mathf.Clamp(e.Position.z, -CombatRules.ArenaExtent, CombatRules.ArenaExtent);
            }
            RebuildGrid();
            return hitCount;
        }

        public int Strike(in AttackSpec attack, Vector3 origin, Vector3 forward, out int kills)
        {
            kills = 0; int hits = 0;
            int minX = grid.Cell(origin.x - attack.Range), maxX = grid.Cell(origin.x + attack.Range);
            int minZ = grid.Cell(origin.z - attack.Range), maxZ = grid.Cell(origin.z + attack.Range);
            for (int z = minZ; z <= maxZ; z++)
                for (int x = minX; x <= maxX; x++)
                    for (int i = grid.Head(x, z); i >= 0; i = grid.Next(i))
                    {
                        ref Enemy e = ref enemies[i];
                        if (e.Health <= 0) continue;
                        Vector3 delta = e.Position - origin;
                        if (!CombatRules.Contains(delta.x, delta.z, forward.x, forward.z, attack.Range, attack.HalfAngle)) continue;
                        hits++; e.Health -= attack.Damage; e.Flash = .15f; e.Stun = .18f + attack.Knockback * .035f;
                        e.Steering = Vector3.zero;
                        if (e.Windup > 0) { e.Windup = 0; attackers = Mathf.Max(0, attackers - 1); }
                        e.Cooldown = Mathf.Max(e.Cooldown, .35f);
                        e.Velocity = (delta.sqrMagnitude > .001f ? delta.normalized : forward) * attack.Knockback;
                        e.VerticalSpeed = Mathf.Max(e.VerticalSpeed, attack.Lift);
                        if (e.Health <= 0) { kills++; Alive--; e.DeathTimer = .65f; e.VerticalSpeed = Mathf.Max(e.VerticalSpeed, 2.5f); }
                    }
            return hits;
        }

        public void Render(Camera camera)
        {
            Vector3 cameraPosition = camera.transform.position;
            int bodyCount = 0, headCount = 0, warnedCount = 0, weaponCount = 0;
            for (int i = 0; i < count; i++)
            {
                ref Enemy e = ref enemies[i];
                if (e.Health <= 0 && e.DeathTimer <= 0) continue;
                Vector3 p = e.Position + Vector3.up * e.Height;
                Quaternion yaw = Quaternion.Euler(e.Health <= 0 ? Mathf.Lerp(85, 0, e.DeathTimer / .65f) : 0f, e.Yaw, 0);
                float moving = Mathf.Clamp01(e.Steering.sqrMagnitude * .12f);
                float bob = Mathf.Sin(clock * 9f + e.Phase) * .045f * moving;
                Matrix4x4 body = Matrix4x4.TRS(p + Vector3.up * (.84f + bob), yaw, new Vector3(.72f, .82f, .52f));
                if (e.Windup > 0 || e.Flash > 0) warned[warnedCount++] = body;
                else bodies[bodyCount++] = body;
                // Distance-dependent visual detail, fixed batch buffers, no per-frame allocation.
                if ((p - cameraPosition).sqrMagnitude < 34f * 34f)
                {
                    helmets[headCount++] = Matrix4x4.TRS(p + Vector3.up * (1.78f + bob), yaw, new Vector3(.47f, .40f, .47f));
                    if ((p - cameraPosition).sqrMagnitude < 19f * 19f)
                    {
                        float swing = e.Windup > 0 ? 65f : 0f;
                        Vector3 weaponPos = p + yaw * new Vector3(.48f, 1.0f, .2f);
                        weapons[weaponCount++] = Matrix4x4.TRS(weaponPos, yaw * Quaternion.Euler(swing, 0, -25f), new Vector3(.075f, .85f, .10f));
                    }
                }
            }
            Draw(camera, bodyMesh, soldier, bodies, bodyCount);
            Draw(camera, bodyMesh, warning, warned, warnedCount);
            Draw(camera, headMesh, trim, helmets, headCount);
            Draw(camera, boxMesh, steel, weapons, weaponCount);
        }

        static void Draw(Camera camera, Mesh mesh, Material material, Matrix4x4[] matrices, int length)
        {
            if (length == 0 || mesh == null || material == null) return;
            var parameters = new RenderParams(material) { camera = camera, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            if (SystemInfo.supportsInstancing && material.enableInstancing)
                for (int offset = 0; offset < length; offset += BatchSize)
                    Graphics.RenderMeshInstanced(parameters, mesh, 0, matrices, Mathf.Min(BatchSize, length - offset), offset);
            else
                for (int i = 0; i < length; i++) Graphics.RenderMesh(parameters, mesh, 0, matrices[i]);
        }
    }
}
