namespace SoundDivider.Audio;

// All positions count stereo frames at the capture rate. The render clock drives Read,
// including while WASAPI loopback has stopped delivering packets during silence.
internal sealed class MirrorBuffer
{
    private const int JitterMs = 40;
    private readonly object gate = new();
    private readonly int inputRate;
    private readonly double rateRatio;
    private readonly float[] samples;
    private int head, count, delayMs;
    private int volumePercent = 100;
    private double fraction, rateTrim;

    public MirrorBuffer(int inputRate, int outputRate)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(inputRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(outputRate);
        this.inputRate = inputRate;
        rateRatio = (double)inputRate / outputRate;
        samples = new float[checked(inputRate * 2)]; // One second, including the delay.
    }

    private int Frames(int ms) => (int)Math.Round(inputRate * (ms / 1000.0));

    public int VolumePercent
    {
        get => Volatile.Read(ref volumePercent);
        set => Volatile.Write(ref volumePercent, Math.Clamp(value, 0, 100));
    }

    public int DelayMs
    {
        get { lock (gate) return delayMs; }
        set
        {
            lock (gate)
            {
                int next = Math.Clamp(value, 0, 500);
                int delta = Frames(JitterMs + next) - Frames(JitterMs + delayMs);
                delayMs = next;
                if (count == 0 || delta == 0) return;

                if (delta > 0)
                {
                    if (count + delta > inputRate) Discard(count + delta - inputRate);
                    head = (head + inputRate - delta) % inputRate;
                    Silence(head, delta);
                    count += delta;
                }
                else
                {
                    Discard(-delta);
                }
                rateTrim = 0;
            }
        }
    }

    public void Write(ReadOnlySpan<float> interleavedStereo)
    {
        if (interleavedStereo.IsEmpty) return;
        if (interleavedStereo.Length % 2 != 0) throw new ArgumentException("Expected stereo frames.");
        lock (gate)
        {
            int target = Frames(JitterMs + delayMs);
            int frames = Math.Min(interleavedStereo.Length / 2, inputRate - target);
            interleavedStereo = interleavedStereo[^(frames * 2)..];

            if (count == 0 || target - count > Frames(JitterMs))
            {
                // Put a capture gap *after* any queued tail. A single short sound
                // can drain at its scheduled time without waiting for more packets.
                Silence((head + count) % inputRate, target - count);
                count = target;
                rateTrim = 0;
            }
            else if (count + frames > inputRate || count - target > Frames(100))
            {
                // The renderer stalled. Drop stale audio instead of growing latency.
                Discard(count - target);
                rateTrim = 0;
            }
            else
            {
                // Average over roughly a second so packet jitter doesn't modulate
                // pitch. A small speed adjustment tracks independent device clocks.
                double errorSeconds = (count - fraction - target) / inputRate;
                double trim = Math.Clamp(errorSeconds / 5, -0.003, 0.003);
                rateTrim += (trim - rateTrim) * frames / inputRate;
            }

            int tail = (head + count) % inputRate;
            int first = Math.Min(frames, inputRate - tail) * 2;
            interleavedStereo[..first].CopyTo(samples.AsSpan(tail * 2));
            interleavedStereo[first..].CopyTo(samples);
            count += frames;
        }
    }

    public void Read(Span<float> interleavedStereo)
    {
        if (interleavedStereo.Length % 2 != 0) throw new ArgumentException("Expected stereo frames.");
        lock (gate)
        {
            double step = rateRatio * (1 + rateTrim);
            float gain = VolumePercent / 100f;
            int i = 0;
            for (; i < interleavedStereo.Length && count > 0; i += 2)
            {
                int a = head * 2;
                int b = count == 1 ? a : (head + 1) % inputRate * 2;
                float t = (float)fraction;
                interleavedStereo[i] = gain * (samples[a] + (samples[b] - samples[a]) * t);
                interleavedStereo[i + 1] = gain * (samples[a + 1] + (samples[b + 1] - samples[a + 1]) * t);
                fraction += step;
                int consumed = (int)fraction;
                fraction -= consumed;
                Discard(consumed);
            }
            interleavedStereo[i..].Clear();
        }
    }

    private void Discard(int frames)
    {
        int consumed = Math.Min(count, frames);
        head = (head + consumed) % inputRate;
        count -= consumed;
        if (count == 0) fraction = 0;
    }

    private void Silence(int start, int frames)
    {
        int first = Math.Min(frames, inputRate - start);
        samples.AsSpan(start * 2, first * 2).Clear();
        samples.AsSpan(0, (frames - first) * 2).Clear();
    }
}
