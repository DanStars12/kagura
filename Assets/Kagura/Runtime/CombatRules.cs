using System;

namespace Kagura.Combat
{
    public enum AttackKind { None, Normal, Charge, Ultimate }

    public readonly struct AttackSpec
    {
        public readonly AttackKind Kind;
        public readonly string Name;
        public readonly float Windup, Duration, Range, HalfAngle, Damage, Knockback, Lift, HitPause, Lunge;

        public AttackSpec(AttackKind kind, string name, float windup, float duration, float range,
            float halfAngle, float damage, float knockback, float lift, float hitPause, float lunge)
        {
            Kind = kind; Name = name; Windup = windup; Duration = duration; Range = range;
            HalfAngle = halfAngle; Damage = damage; Knockback = knockback; Lift = lift;
            HitPause = hitPause; Lunge = lunge;
        }
    }

    public static class CombatRules
    {
        public const int MaxEnemies = 1000;
        public const int NormalCount = 5;
        public const float ArenaExtent = 24f;
        public const float PlayerMaxHealth = 100f;
        public const float EnemyMaxHealth = 85f;
        public const float ComboWindow = 0.85f;
        public const float InputBuffer = 0.26f;
        public const float DodgeDuration = 0.23f;
        public const float DodgeSpeed = 16f;
        public const float DodgeCooldown = 0.33f;
        public const float MaxHitPause = 0.18f;

        static readonly AttackSpec[] normals = {
            new AttackSpec(AttackKind.Normal, "I / Wind", 0.12f, 0.34f, 3.1f, 65f, 26f, 2.5f, 0f, .035f, 3.8f),
            new AttackSpec(AttackKind.Normal, "II / Returning", .11f, .33f, 3.4f, 75f, 28f, 3.2f, 0f, .04f, 4f),
            new AttackSpec(AttackKind.Normal, "III / Rising", .15f, .39f, 3.5f, 85f, 30f, 3.5f, 2.5f, .05f, 3.8f),
            new AttackSpec(AttackKind.Normal, "IV / Crescent", .14f, .38f, 3.9f, 100f, 33f, 4.5f, .4f, .055f, 4.5f),
            new AttackSpec(AttackKind.Normal, "V / Crimson", .2f, .52f, 4.4f, 125f, 48f, 8f, 2f, .10f, 3f),
        };

        public static AttackSpec Normal(int stage) => normals[Math.Max(0, Math.Min(NormalCount - 1, stage))];
        public static int NextNormal(int previous) => previous < 0 || previous >= NormalCount - 1 ? 0 : previous + 1;

        public static AttackSpec Charge(int previous)
        {
            if (previous == 0 || previous == 1)
                return new AttackSpec(AttackKind.Charge, "Charge / Ascend", .21f, .62f, 4.7f, 115f, 65f, 5.5f, 5.5f, .09f, 4f);
            if (previous == 2 || previous == 3)
                return new AttackSpec(AttackKind.Charge, "Charge / Tempest", .24f, .67f, 5.6f, 180f, 76f, 10f, 3f, .105f, 2f);
            return new AttackSpec(AttackKind.Charge, "Charge / Sweep", .25f, .66f, 5.0f, 180f, 60f, 8.5f, 1.6f, .085f, 2.5f);
        }

        public static AttackSpec Ultimate => new AttackSpec(AttackKind.Ultimate, "KAGURA / Full Moon", .38f, 1.12f, 10.5f, 180f, 160f, 13f, 4.5f, .16f, 1f);

        // Horizontal sector, including its boundary. Forward is a unit vector supplied by the actor.
        public static bool Contains(float dx, float dz, float forwardX, float forwardZ, float range, float halfAngle)
        {
            float d2 = dx * dx + dz * dz;
            if (range <= 0 || d2 > range * range) return false;
            if (d2 < 0.000001f || halfAngle >= 180f) return true;
            double dot = (dx * forwardX + dz * forwardZ) / Math.Sqrt(d2);
            return dot + 0.000001 >= Math.Cos(halfAngle * Math.PI / 180.0);
        }
    }

    // One hit event per action, even if a long frame crosses both windup and recovery.
    public sealed class AttackTimeline
    {
        public AttackSpec Spec { get; private set; }
        public float Elapsed { get; private set; }
        public bool Active { get; private set; }
        public bool HitIssued { get; private set; }
        public bool CanChain => Active && HitIssued && Elapsed >= Spec.Duration * .68f;

        public void Start(AttackSpec attack)
        {
            Spec = attack; Elapsed = 0; Active = true; HitIssued = false;
        }
        public bool Advance(float seconds)
        {
            if (!Active || seconds <= 0) return false;
            Elapsed += seconds;
            bool trigger = !HitIssued && Elapsed >= Spec.Windup;
            if (trigger) HitIssued = true;
            if (Elapsed >= Spec.Duration) Active = false;
            return trigger;
        }
        public void Cancel() { Active = false; }
    }

    public sealed class HitPauseClock
    {
        public float Remaining { get; private set; }
        public void Trigger(float seconds)
        {
            Remaining = Math.Max(Remaining, Math.Min(CombatRules.MaxHitPause, Math.Max(0f, seconds)));
        }
        public float Consume(float seconds)
        {
            if (seconds <= 0) return 0;
            float frozen = Math.Min(seconds, Remaining);
            Remaining -= frozen;
            return seconds - frozen;
        }
        public void Reset() { Remaining = 0; }
    }

    // Array-backed local spatial index, reused every frame; no dictionary/list allocation.
    public sealed class CrowdGrid
    {
        readonly int[] heads, next;
        readonly int width;
        readonly float extent, cellSize;
        public int Width => width;
        public CrowdGrid(float extent, float cellSize, int capacity)
        {
            this.extent = extent; this.cellSize = cellSize;
            width = (int)Math.Ceiling(2f * extent / cellSize) + 1;
            heads = new int[width * width]; next = new int[capacity]; Clear();
        }
        public void Clear() { for (int i = 0; i < heads.Length; i++) heads[i] = -1; }
        public int Cell(float coordinate) => Math.Max(0, Math.Min(width - 1, (int)Math.Floor((coordinate + extent) / cellSize)));
        public int Head(int x, int z) => x < 0 || z < 0 || x >= width || z >= width ? -1 : heads[z * width + x];
        public int Next(int index) => next[index];
        public void Insert(int index, float x, float z)
        {
            int cell = Cell(z) * width + Cell(x);
            next[index] = heads[cell]; heads[cell] = index;
        }
    }
}
