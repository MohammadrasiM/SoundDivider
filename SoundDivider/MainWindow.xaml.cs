using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NAudio.CoreAudioApi;
using SoundDivider.Audio;
using Forms = System.Windows.Forms;

namespace SoundDivider;

public partial class MainWindow : Window
{
    private readonly Forms.NotifyIcon tray;
    private readonly Forms.ToolStripMenuItem trayAction;
    private readonly string settingsPath;
    private readonly DispatcherTimer saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private Preferences settings;
    private MMDeviceEnumerator? devices;
    private MMDeviceNotificationClient? notifications;
    private Outputs outputs = new(null, []);
    private MirrorSession? session;
    private bool updating, closed, saveFailed;
    private string? notice;

    public MainWindow() : this(Preferences.FilePath) { }

    internal MainWindow(string settingsPath)
    {
        this.settingsPath = settingsPath;
        settings = Preferences.Load(settingsPath);
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        Volume.Value = settings.Volume;
        Delay.Value = settings.Delay;
        Volume.ValueChanged += ControlChanged;
        Delay.ValueChanged += ControlChanged;
        saveTimer.Tick += (_, _) => Save();

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Sound Divider", null, (_, _) => Restore());
        trayAction = new Forms.ToolStripMenuItem();
        trayAction.Click += (_, _) => ToggleSharing();
        menu.Items.Add(trayAction);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Close());
        using var icon = Application.GetResourceStream(new Uri("pack://application:,,,/SoundDivider;component/SoundDivider.ico")).Stream;
        tray = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(icon, Forms.SystemInformation.SmallIconSize),
            ContextMenuStrip = menu, Text = "Sound Divider", Visible = true
        };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Restore(); };
        RefreshOutputs();
    }

    private void RefreshOutputs()
    {
        if (closed) return;
        try
        {
            devices ??= new MMDeviceEnumerator();
            if (notifications is null)
            {
                notifications = devices.CreateNotificationClient(useSynchronizationContext: false);
                notifications.DeviceAdded += (_, _) => Dispatcher.InvokeAsync(RefreshOutputs);
                notifications.DeviceRemoved += (_, e) => OnEndpointChange(e.DeviceId);
                notifications.DeviceStateChanged += (_, e) =>
                    OnEndpointChange(e.NewState == DeviceState.Active ? null : e.DeviceId);
                notifications.DefaultDeviceChanged += (_, e) =>
                {
                    if (e.Flow == DataFlow.Render && e.Role == Role.Multimedia)
                        OnEndpointChange(null, e.DeviceId ?? "");
                };
            }
            UpdateOutputs(Outputs.Read(devices));
        }
        catch (Exception ex)
        {
            Trace.WriteLine(ex);
            Stop();
            Notify("Can't access Windows audio. Check Sound settings and try again.");
            UpdateOutputs(new(null, []));
        }
    }

    // Queue the event as well as a fresh scan. A quick reconnect can otherwise
    // make an invalidated endpoint appear active again before the scan runs.
    private void OnEndpointChange(string? removed, string? newDefault = null) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (closed) return;
            if (session is not null && (removed == settings.PrimaryId || removed == settings.SecondaryId ||
                (newDefault is not null && newDefault != settings.PrimaryId))) StopForDeviceChange();
            RefreshOutputs();
        });

    private void StopForDeviceChange()
    {
        Stop();
        Notify("Sharing stopped because a sound output changed.");
    }

    internal void UpdateOutputs(Outputs current)
    {
        outputs = current;
        bool valid = outputs.CanShare(settings.PrimaryId, settings.SecondaryId);
        if (session is not null && !valid) StopForDeviceChange();
        updating = true;
        PrimaryName.Text = outputs.Primary?.Name ?? "No default output";
        Secondary.ItemsSource = outputs.Others;
        Secondary.SelectedItem = valid ? outputs.Others.First(device => device.Id == settings.SecondaryId) : null;
        updating = false;
        UpdateDisplay();
    }

    private void OutputChanged(object sender, SelectionChangedEventArgs e)
    {
        if (updating || Secondary.SelectedItem is not Output choice) return;
        settings = settings with { PrimaryId = outputs.Primary?.Id, SecondaryId = choice.Id };
        notice = null;
        Save();
    }

    private void ControlChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        settings = settings with { Volume = (int)Volume.Value, Delay = (int)Delay.Value };
        ApplyLevels();
        saveTimer.Stop();
        saveTimer.Start();
    }

    private void ApplyLevels()
    {
        VolumeValue.Text = $"{settings.Volume}%";
        DelayValue.Text = $"{settings.Delay} ms";
        if (session is null) return;
        session.Buffer.VolumePercent = settings.Volume;
        session.Buffer.DelayMs = settings.Delay;
    }

    private void Save()
    {
        saveTimer.Stop();
        saveFailed = !settings.Save(settingsPath);
        UpdateDisplay();
    }

    private void Toggle(object sender, RoutedEventArgs e) => ToggleSharing();

    private void ToggleSharing()
    {
        notice = null;
        if (session is not null)
        {
            Stop();
        }
        else
        {
            bool wasReady = outputs.CanShare(settings.PrimaryId, settings.SecondaryId);
            RefreshOutputs();
            if (!wasReady || devices is null || !outputs.CanShare(settings.PrimaryId, settings.SecondaryId))
            {
                Restore();
                return;
            }
            try
            {
                session = new MirrorSession(devices, settings.PrimaryId!, settings.SecondaryId!);
                session.Interrupted += (sender, args) => Dispatcher.InvokeAsync(() =>
                {
                    if (session != sender) return;
                    Trace.WriteLine(args.Exception);
                    Stop();
                    Notify("Audio sharing stopped. Check both outputs and start again.");
                    RefreshOutputs();
                });
                ApplyLevels();
                session.Start();
            }
            catch (Exception ex)
            {
                Trace.WriteLine(ex);
                Stop();
                Notify("Couldn't start sharing. Check both devices and close any app using exclusive audio.");
            }
        }
        UpdateDisplay();
    }

    private void Stop()
    {
        var previous = session;
        session = null;
        previous?.Dispose();
    }

    private void Notify(string message)
    {
        notice = message;
        if (!IsVisible)
            tray.ShowBalloonTip(3000, "Sound Divider", message, Forms.ToolTipIcon.Info);
    }

    private void UpdateDisplay()
    {
        bool running = session is not null;
        bool ready = outputs.CanShare(settings.PrimaryId, settings.SecondaryId);
        bool retry = outputs.Primary is null || outputs.Others.Length == 0;
        Secondary.IsEnabled = !running && !retry;
        ApplyLevels();
        Status.Text = running ? "Sharing" : ready ? "Ready" : "Setup";
        Dot.Fill = Status.Foreground = (Brush)FindResource(running ? "Mint" : "Muted");
        Note.Text = notice ?? (saveFailed ? "Settings couldn't be saved. Changes will last until you exit."
            : running ? "Minimize to keep sharing. Use the tray icon to stop."
            : retry ? "Connect two playback devices, then refresh the list."
            : ready ? "Apps playing through the Windows default will also play on the second output."
            : "Set your wireless headphones as the Windows default, then select your AUX output here.");
        Share.IsEnabled = running || ready || retry;
        ActionText.Text = running ? "Stop sharing" : retry ? "Refresh outputs" : "Start sharing";
        ShareSymbol.Data = Geometry.Parse(running ? "M0,0 H12 V12 H0 Z" :
            retry ? "M0,4 A6,6 0 1 1 0,10 L2,9 A4,4 0 1 0 2,5 L5,6 L0,7 Z" : "M0,0 L12,7 0,14 Z");
        Share.Background = running ? new SolidColorBrush(Color.FromRgb(54, 65, 75)) : (Brush)FindResource("Mint");
        Share.Foreground = running ? Brushes.White : new SolidColorBrush(Color.FromRgb(16, 42, 37));
        System.Windows.Automation.AutomationProperties.SetName(Share, ActionText.Text);
        trayAction.Text = ActionText.Text;
        trayAction.Enabled = Share.IsEnabled;
        tray.Text = $"Sound Divider · {Status.Text}";
    }

    private void ChangeDefault(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception)
        {
            Notify("Open Windows Settings → System → Sound to change the default output.");
            UpdateDisplay();
        }
    }

    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Exit(object sender, RoutedEventArgs e) => Close();

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) Hide();
    }

    internal void Restore()
    {
        if (closed) return;
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        if (saveTimer.IsEnabled) Save();
        Stop();
        notifications?.Dispose();
        devices?.Dispose();
        tray.Visible = false;
        tray.ContextMenuStrip?.Dispose();
        tray.Icon?.Dispose();
        tray.Dispose();
        base.OnClosed(e);
    }
}
