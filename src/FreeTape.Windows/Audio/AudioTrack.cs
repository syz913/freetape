using NAudio.Wave;

namespace FreeTape.Audio;

internal sealed class AudioTrack : IDisposable
{
    private readonly object gate = new();
    private readonly AudioInput input;
    private readonly Func<TimeSpan?> elapsed;
    private readonly WaveFileWriter writer;
    private readonly byte[] silence;
    private long framesWritten;
    private bool closed;

    public AudioTrack(AudioInput input, string path, Func<TimeSpan?> elapsed)
    {
        this.input = input;
        this.elapsed = elapsed;
        Path = path;
        writer = new WaveFileWriter(path, input.Format);
        silence = new byte[input.Format.BlockAlign * Math.Max(1, input.Format.SampleRate / 10)];
        if (input.Format.BitsPerSample == 8) Array.Fill(silence, (byte)128);
        input.Samples += OnSamples;
    }

    public string Path { get; }
    public Exception? Failure { get; private set; }

    private void OnSamples(object? sender, WaveInEventArgs args)
    {
        lock (gate)
        {
            if (closed || Failure is not null || elapsed() is not { } position) return;
            int align = input.Format.BlockAlign;
            int packetFrames = args.BytesRecorded / align;
            long start = Math.Max(0, (long)(position.TotalSeconds * input.Format.SampleRate) - packetFrames);
            long gap = start - framesWritten;
            try
            {
                // Small differences come from scheduling jitter. Real gaps preserve time with silence.
                if (gap > input.Format.SampleRate / 12) WriteSilence(gap);
                int skip = gap < -input.Format.SampleRate / 12 ? (int)Math.Min(-gap, packetFrames) : 0;
                writer.Write(args.Buffer, skip * align, (packetFrames - skip) * align);
                framesWritten += packetFrames - skip;
            }
            catch (Exception error) when (error is IOException or InvalidOperationException)
            {
                Failure = error;
            }
        }
    }

    public void Complete(TimeSpan duration)
    {
        input.Samples -= OnSamples;
        lock (gate)
        {
            if (closed) return;
            closed = true;
            try
            {
                if (Failure is null) WriteSilence((long)(duration.TotalSeconds * input.Format.SampleRate) - framesWritten);
            }
            finally
            {
                writer.Dispose();
            }
            if (Failure is not null) throw new IOException(L.Format("Could not save audio from {0}.", input.Name), Failure);
        }
    }

    private void WriteSilence(long frames)
    {
        while (frames > 0)
        {
            int count = (int)Math.Min(frames, silence.Length / input.Format.BlockAlign);
            writer.Write(silence, 0, count * input.Format.BlockAlign);
            framesWritten += count;
            frames -= count;
        }
    }

    public void Dispose() => Complete(TimeSpan.Zero);
}
