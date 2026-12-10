using System.Globalization;
using static FreeTape.MacOS.MacNative;

namespace FreeTape.MacOS;

internal sealed class MacRecording : IRecordingSession
{
    private readonly MovieHandle movie;
    private readonly TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly object gate = new();
    private MovieState terminalStatus;

    public MacRecording(RecordingRequest request)
    {
        MacCaptureBackend.EnsureScreenPermission();
        var output = Path.GetFullPath(request.OutputPath);
        var directory = Path.GetDirectoryName(output)!;
        var working = Path.Combine(directory, $"FreeTape-{Guid.NewGuid():N}.partial");
        var pending = Path.Combine(working, "recording.mp4");
        var region = request.Mode == CaptureMode.Region ? request.Region : null;
        if (request.Mode != CaptureMode.Window && request.Display is null ||
            request.Mode == CaptureMode.Window && request.Window is null ||
            request.Mode == CaptureMode.Region && (region is null || !request.Display!.Contains(region)))
            throw new ArgumentException("所选录制范围不可用。");

        if (request.Audio.Any(input => input is not MacAudioInput mac || !mac.IsAvailable()))
            throw new IOException("所选音频来源不可用。");
        var inputs = request.Audio.Cast<MacAudioInput>().ToArray();
        var playback = inputs.SingleOrDefault(input => input.Kind != AudioKind.Microphone)?.Handle;
        var mic = inputs.SingleOrDefault(input => input.Kind == AudioKind.Microphone)?.Handle;
        var display = request.Display is null ? 0 : uint.Parse(request.Display.DeviceName, CultureInfo.InvariantCulture);
        var window = request.Window is null ? 0 : checked((uint)request.Window.Handle);
        Directory.CreateDirectory(working);
        try
        {
            bool playbackRef = false, micRef = false;
            try
            {
                playback?.DangerousAddRef(ref playbackRef);
                mic?.DangerousAddRef(ref micRef);
                movie = ft_movie_create((int)request.Mode, display, window, request.Window?.ProcessId ?? 0,
                    region?.X ?? 0, region?.Y ?? 0, region?.Width ?? 0, region?.Height ?? 0, pending,
                    playback?.DangerousGetHandle() ?? 0, mic?.DangerousGetHandle() ?? 0);
            }
            finally
            {
                if (micRef) mic!.DangerousRelease();
                if (playbackRef) playback!.DangerousRelease();
            }
            if (movie.IsInvalid) throw new IOException(L.Text("Could not start macOS recording."));
        }
        catch
        {
            RemoveWorkingFolder(working);
            throw;
        }
        Completion = CompleteAsync(output, working, pending);
    }

    public Task Started => started.Task;
    public Task<string> Completion { get; }
    public RecordingState State => (RecordingState)Math.Min(Status.State, (int)RecordingState.Finishing);
    public TimeSpan Elapsed => TimeSpan.FromSeconds(Status.Seconds);
    private MovieState Status { get { lock (gate) return movie.IsClosed ? terminalStatus : ft_movie_status(movie); } }

    public void Pause() { lock (gate) if (!movie.IsClosed) ft_movie_pause(movie, 1); }
    public void Resume() { lock (gate) if (!movie.IsClosed) ft_movie_pause(movie, 0); }
    public void Stop() { lock (gate) if (!movie.IsClosed) ft_movie_stop(movie); }

    private async Task<string> CompleteAsync(string output, string working, string pending)
    {
        bool keep = false;
        try
        {
            MovieState status;
            while (true)
            {
                status = Status;
                if (status.Started != 0) started.TrySetResult();
                if (status.State >= 4) break;
                await Task.Delay(40).ConfigureAwait(false);
            }
            if (status.State == 5)
            {
                keep = status.Recoverable != 0;
                throw new IOException(TakeString(ft_movie_error(movie)));
            }
            keep = true;
            File.Move(pending, output);
            keep = false;
            return output;
        }
        catch (Exception error)
        {
            var failure = keep ? new RecordingException(L.Format("{0} The finalized clip was kept in the temporary folder.", error.Message), working, error) : error;
            started.TrySetException(failure);
            throw failure;
        }
        finally
        {
            lock (gate)
            {
                terminalStatus = ft_movie_status(movie);
                movie.Dispose();
            }
            if (!keep) RemoveWorkingFolder(working);
        }
    }

    private static void RemoveWorkingFolder(string path)
    {
        try { Directory.Delete(path, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }
}
