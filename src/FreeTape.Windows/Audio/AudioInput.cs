using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace FreeTape.Audio;

internal sealed class AudioInput : IAudioInput
{
    private readonly IWaveIn capture;
    private readonly MMDevice? device;
    private readonly Process? process;
    private volatile bool disposed;
    private float amplitude;
    private long lastSignal;

    private AudioInput(string name, IWaveIn capture, MMDevice? device, Process? process)
    {
        Name = name;
        this.capture = capture;
        this.device = device;
        this.process = process;
        capture.DataAvailable += OnData;
        capture.RecordingStopped += OnStopped;
    }

    public string Name { get; }
    public WaveFormat Format => capture.WaveFormat;
    public Exception? Failure { get; private set; }
    public event EventHandler<WaveInEventArgs>? Samples;

    public double Level
    {
        get
        {
            var age = Stopwatch.GetElapsedTime(Interlocked.Read(ref lastSignal)).TotalSeconds;
            var peak = Volatile.Read(ref amplitude) * Math.Max(0, 1 - age * 3);
            return Math.Clamp((20 * Math.Log10(Math.Max(peak, 0.001)) + 60) / 60, 0, 1);
        }
    }

    public static IReadOnlyList<AudioDevice> Devices(DataFlow flow)
    {
        using var devices = new MMDeviceEnumerator();
        List<AudioDevice> result = [new(null, flow == DataFlow.Render ? L.Text("System default playback device") : L.Text("System default microphone"))];
        foreach (var device in devices.EnumerateAudioEndPoints(flow, DeviceState.Active))
        {
            using (device) result.Add(new AudioDevice(device.ID, device.FriendlyName));
        }
        return result;
    }

    public static AudioInput OpenDevice(DataFlow flow, AudioDevice selection)
    {
        using var devices = new MMDeviceEnumerator();
        var device = selection.Id is null
            ? devices.GetDefaultAudioEndpoint(flow, Role.Multimedia)
            : devices.GetDevice(selection.Id);
        try
        {
            IWaveIn capture = flow == DataFlow.Render
                ? new WasapiLoopbackCapture(device)
                : new WasapiCapture(device, true, 50);
            var input = new AudioInput(device.FriendlyName, capture, device, null);
            try
            {
                capture.StartRecording();
                return input;
            }
            catch
            {
                input.Dispose();
                throw;
            }
        }
        catch
        {
            device.Dispose();
            throw;
        }
    }

    public static async Task<AudioInput> OpenProcessAsync(int processId, string name, CancellationToken cancellationToken)
    {
        var process = Process.GetProcessById(processId);
        var capture = new ProcessLoopbackCapture(processId);
        var input = new AudioInput(name, capture, null, process);
        try
        {
            capture.StartRecording();
            await capture.Ready.WaitAsync(TimeSpan.FromSeconds(6), cancellationToken).ConfigureAwait(false);
            return input;
        }
        catch
        {
            input.Dispose();
            throw;
        }
    }

    public bool IsAvailable()
    {
        if (disposed || Failure is not null) return false;
        try
        {
            return (process is null || !process.HasExited) && (device is null || device.State == DeviceState.Active);
        }
        catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return false;
        }
    }

    private void OnData(object? sender, WaveInEventArgs args)
    {
        var samples = args.Buffer.AsSpan(0, args.BytesRecorded);
        float peak = 0;
        var format = Format;
        bool isFloat = format.Encoding == WaveFormatEncoding.IeeeFloat ||
            format is WaveFormatExtensible extensible && extensible.SubFormat == new Guid("00000003-0000-0010-8000-00AA00389B71");
        int bytesPerSample = format.BitsPerSample / 8;
        if (bytesPerSample <= 0) return;
        for (int offset = 0; offset + bytesPerSample <= samples.Length; offset += bytesPerSample)
        {
            var value = bytesPerSample switch
            {
                1 => (samples[offset] - 128) / 128f,
                2 => BitConverter.ToInt16(samples[offset..]) / 32768f,
                3 => ((samples[offset] | samples[offset + 1] << 8 | samples[offset + 2] << 16) << 8) / 2147483648f,
                4 when isFloat => BitConverter.ToSingle(samples[offset..]),
                4 => BitConverter.ToInt32(samples[offset..]) / 2147483648f,
                _ => 0f
            };
            if (float.IsFinite(value)) peak = Math.Max(peak, Math.Abs(value));
        }
        Volatile.Write(ref amplitude, peak);
        Interlocked.Exchange(ref lastSignal, Stopwatch.GetTimestamp());
        Samples?.Invoke(this, args);
    }

    private void OnStopped(object? sender, StoppedEventArgs args)
    {
        if (!disposed) Failure = args.Exception ?? new InvalidOperationException(L.Text("Audio capture stopped unexpectedly."));
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        capture.DataAvailable -= OnData;
        capture.RecordingStopped -= OnStopped;
        capture.Dispose();
        device?.Dispose();
        process?.Dispose();
    }
}
