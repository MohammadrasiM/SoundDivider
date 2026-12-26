using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using SoundDivider.Audio;

namespace SoundDivider.Tests;

internal static class WindowTests
{
    public static void Run(string settingsPath, bool smoke)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        new Preferences().Save(settingsPath);
        MainWindow Open()
        {
            var window = new MainWindow(settingsPath)
            {
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -16000, Top = -16000, ShowActivated = false, ShowInTaskbar = false
            };
            window.Show();
            window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            return window;
        }

        var first = Open();
        Program.Check(first.ActualHeight > 400 && first.PrimaryName.Text.Length > 0
            && first.VolumeValue.Text == "75%" && first.DelayValue.Text == "0 ms", "Initial window and labels");
        Snapshot(first, "setup");
        bool hasOutput = first.Secondary.IsEnabled && first.Secondary.Items.Count > 0;
        if (hasOutput)
        {
            Program.Check(!first.Share.IsEnabled, "An output must be chosen first");
            first.Secondary.SelectedIndex = 0;
            first.Volume.Value = 38;
            first.Delay.Value = 120;
            Program.Check(first.Share.IsEnabled && first.Status.Text == "Ready"
                && first.VolumeValue.Text == "38%" && first.DelayValue.Text == "120 ms", "Select and adjust outputs");
            first.UpdateLayout();
            Snapshot(first, "ready");
        }
        first.WindowState = WindowState.Minimized;
        Program.Check(!first.IsVisible, "Minimize to tray");
        first.Restore();
        Program.Check(first.IsVisible && first.WindowState == WindowState.Normal, "Restore from tray");
        first.Close();
        var second = Open();
        if (hasOutput)
        {
            Program.Check(second.Secondary.SelectedIndex == 0 && second.Volume.Value == 38 &&
                second.Delay.Value == 120 && second.Status.Text == "Ready", "Reopen with same preferences, sharing off");
            using var devices = new MMDeviceEnumerator();
            var outputs = Outputs.Read(devices);
            second.UpdateOutputs(outputs with { Primary = new Output("different", "New default") });
            Program.Check(second.Secondary.SelectedItem is null && !second.Share.IsEnabled, "Clear selection on default change");
            second.UpdateOutputs(outputs);
            if (smoke)
            {
                second.Volume.Value = 0;
                void ClickShare() => second.Share.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ClickShare();
                Program.Check(second.Status.Text == "Sharing" && !second.Secondary.IsEnabled, "Start sharing from window");
                second.UpdateLayout();
                Snapshot(second, "sharing");
                second.UpdateOutputs(outputs with { Others = [] });
                Program.Check(second.Status.Text == "Setup" && second.Secondary.SelectedItem is null, "Stop on simulated unplug");
                ClickShare();
                Program.Check(second.Status.Text == "Ready", "Restore selection without automatic playback on refresh");
                ClickShare();
                ClickShare();
                Program.Check(second.Status.Text == "Ready" && second.Secondary.IsEnabled, "Manual restart and stop");
            }
        }
        second.Close();
        app.Shutdown();
    }

    private static void Snapshot(MainWindow window, string name)
    {
        var root = (FrameworkElement)window.Content;
        var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(AppContext.BaseDirectory, name + ".png"));
        png.Save(stream);
    }
}
