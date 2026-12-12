using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace NovaStream.Desktop;

internal sealed class EqualizerAudioPlayer : IDisposable
{
    private readonly MediaFoundationReader reader;
    private readonly WasapiOut output;
    private readonly EqualizerSampleProvider equalizer;
    private readonly VolumeSampleProvider volumeProvider;
    private bool disposed;

    internal Uri Source { get; }
    internal TimeSpan Duration => reader.TotalTime;
    internal bool HasDuration => Duration > TimeSpan.Zero;
    internal TimeSpan Position
    {
        get
        {
            lock (equalizer.SyncRoot)
                return reader.CurrentTime;
        }
        set
        {
            lock (equalizer.SyncRoot)
                reader.CurrentTime = value;
        }
    }
    internal double Volume
    {
        get => volumeProvider.Volume;
        set => volumeProvider.Volume = (float)Math.Clamp(value, 0, 1);
    }

    internal event EventHandler? Ended;
    internal event EventHandler<Exception>? Failed;

    internal EqualizerAudioPlayer(Uri source, double volume, EqualizerSettings settings)
    {
        Source = source;
        reader = new MediaFoundationReader(source.AbsoluteUri, new MediaFoundationReader.MediaFoundationReaderSettings
        {
            RequestFloatOutput = true
        });
        try
        {
            equalizer = new EqualizerSampleProvider(reader.ToSampleProvider(), settings);
            volumeProvider = new VolumeSampleProvider(equalizer) { Volume = (float)Math.Clamp(volume, 0, 1) };
            output = new WasapiOut();
            try
            {
                output.Init(new SampleToWaveProvider(volumeProvider));
                output.PlaybackStopped += (_, e) =>
                {
                    if (disposed) return;
                    if (e.Exception is { } error) Failed?.Invoke(this, error);
                    else Ended?.Invoke(this, EventArgs.Empty);
                };
            }
            catch
            {
                output.Dispose();
                throw;
            }
        }
        catch
        {
            reader.Dispose();
            throw;
        }
    }

    internal void SetEqualizer(EqualizerSettings settings) => equalizer.Set(settings);
    internal void Play() => output.Play();
    internal void Pause() => output.Pause();

    public void Dispose()
    {
        disposed = true;
        output.Stop();
        output.Dispose();
        reader.Dispose();
    }
}

internal sealed class EqualizerSampleProvider : ISampleProvider
{
    private readonly ISampleProvider source;
    private BiQuadFilter[][] filters = [];
    private bool enabled;
    private float preamp;
    internal object SyncRoot { get; } = new();
    public WaveFormat WaveFormat => source.WaveFormat;

    internal EqualizerSampleProvider(ISampleProvider source, EqualizerSettings settings)
    {
        this.source = source;
        Set(settings);
    }

    internal void Set(EqualizerSettings settings)
    {
        var normalized = settings.Normalize();
        var gains = normalized.Gains;
        lock (SyncRoot)
        {
            enabled = normalized.Enabled;
            preamp = (float)Math.Pow(10, (normalized.PreampDb - Math.Max(0, gains.Max())) / 20d);
            filters = Enumerable.Range(0, WaveFormat.Channels).Select(_ =>
                EqualizerSettings.Frequencies.Select((frequency, i) =>
                    BiQuadFilter.PeakingEQ(WaveFormat.SampleRate, Math.Min(frequency, WaveFormat.SampleRate * .45f), 1f, (float)gains[i])).ToArray()).ToArray();
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        lock (SyncRoot)
        {
            var read = source.Read(buffer, offset, count);
            if (!enabled) return read;
            var channels = WaveFormat.Channels;
            for (var i = 0; i < read; i++)
            {
                var sample = buffer[offset + i] * preamp;
                foreach (var filter in filters[i % channels])
                    sample = filter.Transform(sample);
                buffer[offset + i] = Math.Clamp(sample, -1f, 1f);
            }
            return read;
        }
    }
}
