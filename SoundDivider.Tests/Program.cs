using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using SoundDivider.Audio;

namespace SoundDivider.Tests;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        BufferTests.Run();
        Console.WriteLine("PASS  Stereo, silence, resampling, gain, live delay, overrun and six minutes of simulated clock drift");
        var pair = new Outputs(new Output("A", "Headphones"), [new Output("B", "Headphones")]);
        Check(pair.CanShare("A", "B") && !pair.CanShare("A", "A") && !pair.CanShare("A", "C")
            && !pair.CanShare("C", "B") && !(pair with { Primary = null }).CanShare(null, "B"),
            "Endpoint identity, removal, feedback and default changes");

        string path = Path.Combine(Path.GetTempPath(), $"SoundDivider-{Guid.NewGuid():N}.json");
        try
        {
            Check(Preferences.Load(path) == new Preferences(), "First-run defaults");
            var settings = new Preferences("A", "B", 51, 178);
            Check(settings.Save(path) && Preferences.Load(path) == settings, "Remember device pair, gain and delay");
            File.WriteAllText(path, "{");
            Check(Preferences.Load(path) == new Preferences(), "Ignore corrupt preferences");
            Check((settings with { Volume = -1, Delay = 650 }).Save(path)
                && Preferences.Load(path) == (settings with { Volume = 0, Delay = 500 }), "Clamp preferences");
            if (args.Contains("--devices") || args.Contains("--smoke"))
                CheckDevices(args.Contains("--smoke"));
            if (args.Contains("--ui")) WindowTests.Run(path, args.Contains("--smoke"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void CheckDevices(bool smoke)
    {
        using var devices = new MMDeviceEnumerator();
        var outputs = Outputs.Read(devices);
        Console.WriteLine($"Windows default: {outputs.Primary?.Name ?? "none"}");
        foreach (var target in outputs.Others) Console.WriteLine($"Available: {target.Name}");
        if (!smoke) return;
        if (outputs.Primary is null || outputs.Others.Length == 0)
            throw new InvalidOperationException("The muted smoke test requires two active playback devices.");
        var secondary = outputs.Others.FirstOrDefault(d => d.Name.Contains("C-Media")) ?? outputs.Others[0];
        // Loopback can be idle until the source has an active stream.
        using var primary = devices.GetDevice(outputs.Primary.Id);
        using var silence = new WasapiPlayerBuilder().WithDevice(primary).WithSharedMode().Build();
        silence.Init(new SilenceProvider(silence.DeviceMixFormat));
        silence.Play();
        using var failed = new ManualResetEventSlim();
        for (int i = 0; i < 2; i++)
        {
            using var run = new MirrorSession(devices, outputs.Primary.Id, secondary.Id);
            run.Buffer.VolumePercent = 0;
            run.Buffer.DelayMs = i * 500;
            run.Interrupted += (_, e) => { Console.Error.WriteLine(e.Exception); failed.Set(); };
            run.Start();
            Check(!failed.Wait(1500) && run.RenderPosition > 0, $"Muted WASAPI rendering to {secondary.Name}, run {i + 1}");
            Check(run.CapturedFrames > 0, $"Received {run.CapturedFrames} loopback frames during silent playback");
        }
        Check(Outputs.Read(devices).Primary == outputs.Primary, "Windows default unchanged after stop");
    }

    internal static void Check(bool success, string scenario)
    {
        if (!success) throw new InvalidOperationException(scenario);
        Console.WriteLine($"PASS  {scenario}");
    }
}
