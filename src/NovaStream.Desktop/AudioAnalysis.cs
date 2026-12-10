using System.Collections.Concurrent;
using System.Diagnostics;
using NAudio.Dsp;
using NAudio.Wave;

namespace NovaStream.Desktop;

internal sealed record AudioFrame(float[] Spectrum, float[] Waveform, float Peak)
{
    internal const int Size = 64;
}

// Reads a short window ahead of the native player from its authenticated
// stream. Seeking discards old frames without migrating audio to another player.
internal sealed class AudioAnalysis : IDisposable
{
    private const int FramesPerSecond = 30;
    private const int FftSize = 1024;
    private readonly CancellationTokenSource stopping = new();
    private readonly ConcurrentDictionary<int, AudioFrame> frames = new();
    private readonly Task worker;
    private int requested;

    internal AudioAnalysis(Uri source, double position)
    {
        requested = FrameIndex(position);
        worker = Task.Run(() => Analyze(source, stopping.Token));
    }

    internal AudioFrame? Get(double position)
    {
        var index = FrameIndex(position);
        Volatile.Write(ref requested, index);
        for (var candidate = index; candidate >= Math.Max(0, index - 3); candidate--)
            if (frames.TryGetValue(candidate, out var frame))
                return frame;
        return null;
    }

    private static int FrameIndex(double position) => (int)Math.Clamp(position * FramesPerSecond, 0, int.MaxValue - 1000);

    private void Analyze(Uri source, CancellationToken token)
    {
        try
        {
            using var reader = new MediaFoundationReader(source.AbsoluteUri, new MediaFoundationReader.MediaFoundationReaderSettings
            {
                RequestFloatOutput = true
            });
            var samples = reader.ToSampleProvider();
            var channels = samples.WaveFormat.Channels;
            var rate = samples.WaveFormat.SampleRate;
            var frameSamples = Math.Max(1, rate / FramesPerSecond);
            var buffer = new float[frameSamples * channels];
            var fft = new Complex[FftSize];
            var index = 0;
            var exhausted = false;
            while (!token.IsCancellationRequested)
            {
                var target = Volatile.Read(ref requested);
                if ((target < index - 30 && !frames.ContainsKey(target)) || target > index + 90)
                {
                    reader.CurrentTime = TimeSpan.FromSeconds(target / (double)FramesPerSecond);
                    index = target;
                    exhausted = false;
                }
                if (exhausted || index > target + 45)
                {
                    Thread.Sleep(45);
                    continue;
                }
                var length = samples.Read(buffer, 0, buffer.Length);
                if (length < channels)
                {
                    exhausted = true;
                    continue;
                }
                frames[index++] = Measure(buffer, length / channels, channels, rate, fft);
                if (frames.Count > 190)
                {
                    foreach (var key in frames.Keys)
                        if (key < target - 45 || key > target + 90)
                            frames.TryRemove(key, out _);
                }
            }
        }
        catch (Exception error) when (error is System.IO.IOException or System.Runtime.InteropServices.COMException or
                                           InvalidOperationException or NotSupportedException or ArgumentException or FormatException)
        {
            Trace.TraceInformation("Could not analyze audio for the visualizer: {0}", error.Message);
        }
    }

    private static AudioFrame Measure(float[] buffer, int count, int channels, int rate, Complex[] fft)
    {
        var wave = new float[AudioFrame.Size];
        var spectrum = new float[AudioFrame.Size];
        var peak = 0f;
        var fftCount = Math.Min(count, FftSize);
        Array.Clear(fft);
        for (var i = 0; i < count; i++)
        {
            var value = 0f;
            for (var channel = 0; channel < channels; channel++)
                value += buffer[i * channels + channel];
            value /= channels;
            var bin = Math.Min(wave.Length - 1, i * wave.Length / count);
            if (Math.Abs(value) > Math.Abs(wave[bin]))
                wave[bin] = value;
            peak = Math.Max(peak, Math.Abs(value));
            if (i < fftCount)
                fft[i].X = value * (float)FastFourierTransform.HammingWindow(i, fftCount);
        }
        FastFourierTransform.FFT(true, 10, fft);
        for (var i = 0; i < spectrum.Length; i++)
        {
            var low = 35 * Math.Pow(400, (double)i / spectrum.Length);
            var high = 35 * Math.Pow(400, (double)(i + 1) / spectrum.Length);
            var first = Math.Clamp((int)Math.Round(low * FftSize / rate), 1, FftSize / 2 - 1);
            var last = Math.Clamp((int)Math.Round(high * FftSize / rate), first + 1, FftSize / 2);
            var magnitude = 0f;
            for (var bin = first; bin < last; bin++)
                magnitude = Math.Max(magnitude, MathF.Sqrt(fft[bin].X * fft[bin].X + fft[bin].Y * fft[bin].Y));
            spectrum[i] = Math.Clamp((20 * MathF.Log10(Math.Max(.00003f, magnitude)) + 64) / 60, 0, 1);
        }
        return new AudioFrame(spectrum, wave, peak);
    }

    public void Dispose()
    {
        stopping.Cancel();
        _ = worker.ContinueWith(_ => stopping.Dispose(), TaskScheduler.Default);
    }
}
