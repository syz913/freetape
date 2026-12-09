using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace FreeTape.Audio;

internal sealed class ProcessLoopbackCapture(int processId) : IWaveIn
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly WaveFormat format = new(44100, 16, 2);
    private Task? worker;

    public event EventHandler<WaveInEventArgs>? DataAvailable;
    public event EventHandler<StoppedEventArgs>? RecordingStopped;

    public WaveFormat WaveFormat
    {
        get => format;
        set => throw new NotSupportedException("Process loopback uses 44.1 kHz stereo PCM.");
    }

    public Task Ready => ready.Task;

    public void StartRecording() => worker ??= Task.Run(CaptureAsync);

    public void StopRecording() => cancellation.Cancel();

    public void Dispose()
    {
        cancellation.Cancel();
        if (worker is null) cancellation.Dispose();
        else _ = worker.ContinueWith(_ => cancellation.Dispose(), TaskScheduler.Default);
    }

    private async Task CaptureAsync()
    {
        Exception? failure = null;
        try
        {
            using var client = await ActivateAsync(processId).ConfigureAwait(false);
            cancellation.Token.ThrowIfCancellationRequested();
            using var samplesReady = new AutoResetEvent(false);
            client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm,
                0, 0, format, Guid.Empty);
            client.SetEventHandle(samplesReady.SafeWaitHandle.DangerousGetHandle());
            using var capture = client.AudioCaptureClient;
            byte[] buffer = [];
            WaitHandle[] handles = [cancellation.Token.WaitHandle, samplesReady];
            client.Start();
            ready.TrySetResult();
            try
            {
                while (WaitHandle.WaitAny(handles) == 1)
                {
                    while (capture.GetNextPacketSize() > 0)
                    {
                        var data = capture.GetBuffer(out int frames, out AudioClientBufferFlags flags);
                        int size = frames * format.BlockAlign;
                        try
                        {
                            if (buffer.Length < size) buffer = new byte[size];
                            if ((flags & AudioClientBufferFlags.Silent) != 0)
                                Array.Clear(buffer, 0, size);
                            else
                                Marshal.Copy(data, buffer, 0, size);
                        }
                        finally
                        {
                            capture.ReleaseBuffer(frames);
                        }
                        DataAvailable?.Invoke(this, new WaveInEventArgs(buffer, size));
                    }
                }
            }
            finally
            {
                client.Stop();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            ready.TrySetCanceled();
        }
        catch (Exception error)
        {
            failure = error;
            ready.TrySetException(error);
        }
        finally
        {
            RecordingStopped?.Invoke(this, new StoppedEventArgs(failure));
        }
    }

    private static async Task<AudioClient> ActivateAsync(int pid)
    {
        // AUDIOCLIENT_ACTIVATION_PARAMS for process loopback including child processes.
        var parameters = Marshal.AllocCoTaskMem(12);
        try
        {
            Marshal.WriteInt32(parameters, 0, 1); // AUDIOCLIENT_ACTIVATION_TYPE_PROCESS_LOOPBACK
            Marshal.WriteInt32(parameters, 4, pid);
            Marshal.WriteInt32(parameters, 8, 0); // PROCESS_LOOPBACK_MODE_INCLUDE_TARGET_PROCESS_TREE
            var blob = new ActivationVariant { Type = 65, Size = 12, Data = parameters }; // VT_BLOB
            var handler = new CompletionHandler();
            var iid = typeof(IAudioClient).GUID;
            Marshal.ThrowExceptionForHR(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, ref blob, handler, out var operation));
            try
            {
                return new AudioClient(await handler.Result.Task.ConfigureAwait(false));
            }
            finally
            {
                Marshal.ReleaseComObject(operation);
                GC.KeepAlive(handler);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(parameters);
        }
    }

    // PROPVARIANT blob layout on x64. FreeTape targets Windows x64.
    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct ActivationVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public int Size;
        [FieldOffset(16)] public IntPtr Data;
    }

    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string deviceInterfacePath, ref Guid iid,
        ref ActivationVariant parameters, IActivationHandler handler, out IActivationOperation operation);

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }

    [ComImport, Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationHandler
    {
        [PreserveSig] int ActivateCompleted(IActivationOperation operation);
    }

    [ComImport, Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAgileObject;

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class CompletionHandler : IActivationHandler, IAgileObject
    {
        public TaskCompletionSource<IAudioClient> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int ActivateCompleted(IActivationOperation operation)
        {
            try
            {
                Marshal.ThrowExceptionForHR(operation.GetActivateResult(out int activationResult, out var client));
                Marshal.ThrowExceptionForHR(activationResult);
                Result.TrySetResult((IAudioClient)client);
            }
            catch (Exception error)
            {
                Result.TrySetException(error);
            }
            return 0;
        }
    }
}
