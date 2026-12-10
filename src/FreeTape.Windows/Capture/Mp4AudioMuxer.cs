using System.Runtime.InteropServices;
using NAudio.MediaFoundation;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace FreeTape.Capture;

internal static class Mp4AudioMuxer
{
    public static void Write(string video, IReadOnlyList<string> audioTracks, string output)
    {
        if (audioTracks.Count == 0)
        {
            File.Move(video, output);
            return;
        }

        var audio = Path.Combine(Path.GetDirectoryName(video)!, "mixed.m4a");
        EncodeAudio(audioTracks, audio);
        using var videoStream = new CompressedTrack(video, MediaFoundationInterop.MF_SOURCE_READER_FIRST_VIDEO_STREAM);
        using var audioStream = new CompressedTrack(audio, MediaFoundationInterop.MF_SOURCE_READER_FIRST_AUDIO_STREAM);
        MFCreateAttributes(out var attributes, 1);
        try
        {
            attributes.SetUINT32(MediaFoundationAttributes.MF_SINK_WRITER_DISABLE_THROTTLING, 1);
            MediaFoundationInterop.MFCreateSinkWriterFromURL(output, null, attributes, out var writer);
            try
            {
                videoStream.AddTo(writer);
                audioStream.AddTo(writer);
                writer.BeginWriting();
                videoStream.Advance();
                audioStream.Advance();
                while (videoStream.HasSample || audioStream.HasSample)
                {
                    var next = !audioStream.HasSample || videoStream.HasSample && videoStream.Timestamp <= audioStream.Timestamp
                        ? videoStream : audioStream;
                    next.WriteTo(writer);
                    next.Advance();
                }
                writer.DoFinalize();
            }
            finally
            {
                Marshal.ReleaseComObject(writer);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(attributes);
        }
    }

    private static void EncodeAudio(IReadOnlyList<string> tracks, string output)
    {
        var pcm = new WaveFormat(48000, 16, 2);
        List<IDisposable> resources = [];
        try
        {
            List<ISampleProvider> inputs = [];
            foreach (string path in tracks)
            {
                var wave = new WaveFileReader(path);
                resources.Add(wave);
                var resampler = new MediaFoundationResampler(wave, pcm);
                resources.Add(resampler);
                inputs.Add(resampler.ToSampleProvider());
            }
            ISampleProvider mix = inputs.Count == 1 ? inputs[0] : new MixingSampleProvider(inputs);
            MediaFoundationEncoder.EncodeToAac(new SampleToWaveProvider16(mix), output, 160000);
        }
        finally
        {
            for (int index = resources.Count - 1; index >= 0; index--) resources[index].Dispose();
        }
    }

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    private static extern void MFCreateAttributes([MarshalAs(UnmanagedType.Interface)] out IMFAttributes attributes, int initialSize);

    private sealed class CompressedTrack : IDisposable
    {
        private readonly IMFSourceReader reader;
        private readonly int stream;
        private IMFSample? sample;
        private int sinkStream;

        public CompressedTrack(string file, int stream)
        {
            this.stream = stream;
            MediaFoundationInterop.MFCreateSourceReaderFromURL(file, null, out reader);
        }

        public bool HasSample => sample is not null;
        public long Timestamp { get; private set; }

        public void AddTo(IMFSinkWriter sink)
        {
            reader.GetCurrentMediaType(stream, out var format);
            try
            {
                sink.AddStream(format, out sinkStream);
                sink.SetInputMediaType(sinkStream, format, null);
            }
            finally
            {
                Marshal.ReleaseComObject(format);
            }
        }

        public void Advance()
        {
            ReleaseSample();
            while (sample is null)
            {
                reader.ReadSample(stream, 0, out _, out var flags, out ulong timestamp, out sample);
                Timestamp = unchecked((long)timestamp);
                if ((flags & MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ERROR) != 0)
                    throw new IOException(L.Text("Could not read the recorded media."));
                if ((flags & MF_SOURCE_READER_FLAG.MF_SOURCE_READERF_ENDOFSTREAM) != 0) return;
            }
        }

        public void WriteTo(IMFSinkWriter sink) => sink.WriteSample(sinkStream, sample!);

        private void ReleaseSample()
        {
            if (sample is null) return;
            Marshal.ReleaseComObject(sample);
            sample = null;
        }

        public void Dispose()
        {
            ReleaseSample();
            Marshal.ReleaseComObject(reader);
        }
    }
}
