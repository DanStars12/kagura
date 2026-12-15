using System;

namespace Kagura.Combat
{
    // A bounded rolling frame-time window. This is frame interval, not CPU/GPU profiler timing.
    public sealed class FrameMeter
    {
        readonly float[] samples, scratch;
        int count, cursor;
        public FrameMeter(int capacity = 240)
        {
            capacity = Math.Max(1, capacity); samples = new float[capacity]; scratch = new float[capacity];
        }
        public void Add(float seconds)
        {
            if (seconds <= 0 || float.IsNaN(seconds) || float.IsInfinity(seconds)) return;
            samples[cursor] = seconds * 1000;
            cursor = (cursor + 1) % samples.Length;
            count = Math.Min(samples.Length, count + 1);
        }
        public void Clear() { count = 0; cursor = 0; }
        public void Read(out float fps, out float low, out float meanMs)
        {
            fps = low = meanMs = 0;
            if (count == 0) return;
            double sum = 0;
            for (int i = 0; i < count; i++) { scratch[i] = samples[i]; sum += samples[i]; }
            meanMs = (float)(sum / count);
            fps = 1000f / meanMs;
            Array.Sort(scratch, 0, count);
            int worstCount = Math.Max(1, (int)Math.Ceiling(count * .01));
            double worstSum = 0;
            for (int i = count - worstCount; i < count; i++) worstSum += scratch[i];
            low = (float)(1000.0 / (worstSum / worstCount));
        }
    }
}
