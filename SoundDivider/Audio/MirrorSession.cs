using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace SoundDivider.Audio;

// Each run owns a fixed pair of endpoints. Never follow default-device changes
// automatically, since that could send the captured audio back to its source.
internal sealed class MirrorSession : IDisposable
{
    private readonly MMDevice primary;
    private readonly MMDevice secondary;
    private readonly WasapiPlayer player;
    private readonly WasapiRecorder recorder;
    private long capturedFrames;
    private bool disposed;

    public MirrorBuffer Buffer { get; }
    internal long RenderPosition => player.GetPosition();
    internal long CapturedFrames => Interlocked.Read(ref capturedFrames);
    public event EventHandler<StoppedEventArgs>? Interrupted;

    public MirrorSession(MMDeviceEnumerator devices, string primaryId, string secondaryId)
    {
        primary = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        try
        {
            secondary = devices.GetDevice(secondaryId);
            if (primary.ID != primaryId || primary.ID == secondary.ID ||
                secondary.DataFlow != DataFlow.Render || secondary.State != DeviceState.Active)
                throw new InvalidOperationException("The selected outputs have changed.");

            using var sourceClient = primary.CreateAudioClient();
            int captureRate = sourceClient.MixFormat.SampleRate;
            recorder = new WasapiRecorderBuilder()
                .WithDevice(primary).WithSharedMode().WithLoopbackCapture()
                .WithFormat(WaveFormat.CreateIeeeFloatWaveFormat(captureRate, 2))
                .WithBufferLength(30).WithEventSync().WithMmcssThreadPriority("Audio").Build();
            player = new WasapiPlayerBuilder()
                .WithDevice(secondary).WithSharedMode().WithLatency(20)
                .WithEventSync().WithMmcssThreadPriority("Audio").Build();

            int renderRate = player.DeviceMixFormat.SampleRate;
            Buffer = new MirrorBuffer(captureRate, renderRate);
            recorder.DataAvailable += (bytes, _, _, _) =>
            {
                var samples = MemoryMarshal.Cast<byte, float>(bytes);
                Buffer.Write(samples);
                Interlocked.Add(ref capturedFrames, samples.Length / 2);
            };
            player.Init(new RenderSource(Buffer, renderRate));
            player.PlaybackStopped += OnInterrupted;
            recorder.RecordingStopped += OnInterrupted;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Start()
    {
        player.Play();
        recorder.StartRecording();
    }

    private void OnInterrupted(object? sender, StoppedEventArgs args)
    {
        if (!disposed) Interrupted?.Invoke(this, args);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        // A constructor failure can leave only some of the clients initialized.
        player?.Dispose();
        recorder?.Dispose();
        secondary?.Dispose();
        primary.Dispose();
    }

    private sealed class RenderSource(MirrorBuffer buffer, int rate) : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(rate, 2);

        public int Read(Span<byte> destination)
        {
            buffer.Read(MemoryMarshal.Cast<byte, float>(destination));
            return destination.Length;
        }
    }
}
