using SoundDivider.Audio;

namespace SoundDivider.Tests;

internal static class BufferTests
{
    public static void Run()
    {
        ShortPacketsSurviveCaptureGaps();
        LiveControlsAffectQueuedFrames();
        InterpolatesBothChannels();
        StalledRenderDropsOldFrames();
        TracksClockDrift(-1);
        TracksClockDrift(1);
    }

    private static void ShortPacketsSurviveCaptureGaps()
    {
        var buffer = new MirrorBuffer(1000, 1000) { DelayMs = 200 };
        buffer.Write([1, -1, 0.25f, 0.5f]);
        var result = new float[800];
        buffer.Read(result.AsSpan(0, 200));
        buffer.Write([-0.5f, 0.75f]);
        buffer.Read(result.AsSpan(200));

        var expected = new float[800];
        expected[480] = 1;
        expected[481] = -1;
        expected[482] = 0.25f;
        expected[483] = 0.5f;
        expected[680] = -0.5f;
        expected[681] = 0.75f;
        Check(result.SequenceEqual(expected), "Lost a delayed tail or compressed a pause.");

        buffer.Write([1, 1]);
        buffer.Read(result);
        Check(result[480] == 1 && result.Sum() == 2, "Resume lost delay or replayed stale frames.");
    }

    private static void LiveControlsAffectQueuedFrames()
    {
        var buffer = new MirrorBuffer(1000, 1000);
        buffer.Write([1, -1, 1, -1]);
        buffer.DelayMs = 600;
        Check(buffer.DelayMs == 500, "Delay limit.");
        buffer.DelayMs = 75;
        buffer.VolumePercent = 25;
        var result = new float[232];
        buffer.Read(result);
        Check(result[230] == 0.25f && result[231] == -0.25f, "Live volume or delay.");
        buffer.VolumePercent = 0;
        buffer.Read(result);
        Check(result.All(x => x == 0), "Mute leaked a queued sample.");
    }

    private static void InterpolatesBothChannels()
    {
        var buffer = new MirrorBuffer(24000, 48000);
        buffer.Write([1, 0, 0, -1]);
        var result = new float[3850];
        buffer.Read(result);
        Check(result.AsSpan(3840, 6).SequenceEqual(new float[] { 1, 0, 0.5f, -0.5f, 0, -1 }),
            "Stereo interpolation at a different sample rate.");
    }

    private static void StalledRenderDropsOldFrames()
    {
        var buffer = new MirrorBuffer(1000, 1000);
        var block = new float[200];
        for (int i = 0; i < 50; i++)
        {
            Array.Fill(block, i / 100f);
            buffer.Write(block);
        }
        var result = new float[600];
        buffer.Read(result);
        Check(result.Contains(0.49f) && result[^1] == 0, "Backlog kept stale audio after a render stall.");
    }

    private static void TracksClockDrift(int direction)
    {
        var buffer = new MirrorBuffer(44100, 48000) { DelayMs = 120 };
        var packet = new float[441 * 2];
        Array.Fill(packet, 1f);
        var block = new float[481 * 2];

        // Three minutes of 10 ms packets, with a render clock off by ~520 ppm.
        // Without correction the delay would change by more than 90 ms.
        for (int i = 0; i < 18000; i++)
        {
            buffer.Write(packet);
            int frames = 480 + (i % 4 == 0 ? direction : 0);
            var output = block.AsSpan(0, frames * 2);
            buffer.Read(output);
            if (i > 20) Check(!output.ContainsAnyExcept(1f), "Dropout under clock drift.");
        }
        var tail = new float[48000];
        buffer.Read(tail);
        double remainingMs = Array.IndexOf(tail, 0f) / 96.0;
        Check(Math.Abs(remainingMs - 160) < 10, $"Delay drifted to {remainingMs:F1} ms.");
    }

    private static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }
}
