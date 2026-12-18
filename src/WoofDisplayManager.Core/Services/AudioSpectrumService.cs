using System.Buffers.Binary;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace WoofDisplayManager.Core.Services;

/// <summary>
/// Pure, zero-allocation real-time audio spectrum analyzer:
/// - Fixed 1024-sample mono ring buffer with Hann window
/// - Precomputed bit-reversal &amp; twiddle-factor in-place Radix-2 Cooley-Tukey FFT
/// - 14 logarithmically spaced frequency bands (~45 Hz bass on left to ~14 kHz treble on right)
/// - Soft Automatic Gain Control (AGC) + fast attack / smooth exponential gravity decay
/// </summary>
public sealed class SpectrumAnalyzer
{
    public const int FftSize = 1024;
    public const int BandCount = 14;
    public const float MinFreqHz = 45f;
    public const float MaxFreqHz = 14000f;
    private const float SilenceRmsFloor = 0.00045f;
    private const float AgcFloor = 0.018f;

    private readonly object _lock = new();
    private readonly float[] _ringBuffer = new float[FftSize];
    private readonly float[] _hannWindow = new float[FftSize];
    private readonly float[] _fftReal = new float[FftSize];
    private readonly float[] _fftImag = new float[FftSize];
    private readonly int[] _bitReverse = new int[FftSize];
    private readonly float[] _cosTable = new float[FftSize / 2];
    private readonly float[] _sinTable = new float[FftSize / 2];

    private readonly int[] _bandBinStart = new int[BandCount];
    private readonly int[] _bandBinEnd = new int[BandCount];
    private readonly float[] _bandWeights = new float[BandCount];
    private readonly float[] _rawBands = new float[BandCount];
    private readonly float[] _smoothedBands = new float[BandCount];

    private int _writeIndex;
    private int _samplesSinceLastFft;
    private int _configuredSampleRate;
    private float _agcEnvelope = 0.08f;
    private long _lastSignalTicks;

    public SpectrumAnalyzer(int initialSampleRate = 48000)
    {
        // Precompute Hann window
        for (int i = 0; i < FftSize; i++)
        {
            _hannWindow[i] = 0.5f * (1f - MathF.Cos(2f * MathF.PI * i / (FftSize - 1)));
        }

        // Precompute bit-reversal indices (log2(1024) = 10)
        int bits = 10;
        for (int i = 0; i < FftSize; i++)
        {
            int x = i;
            int rev = 0;
            for (int b = 0; b < bits; b++)
            {
                rev = (rev << 1) | (x & 1);
                x >>= 1;
            }
            _bitReverse[i] = rev;
        }

        // Precompute FFT twiddle factors
        for (int i = 0; i < FftSize / 2; i++)
        {
            float angle = -2f * MathF.PI * i / FftSize;
            _cosTable[i] = MathF.Cos(angle);
            _sinTable[i] = MathF.Sin(angle);
        }

        // Gentle perceptual tilt: natural music has more low-frequency energy than high-frequency treble
        for (int b = 0; b < BandCount; b++)
        {
            float t = (float)b / (BandCount - 1);
            _bandWeights[b] = 0.85f + 1.15f * MathF.Pow(t, 0.85f);
        }

        ConfigureBandBins(initialSampleRate);
    }

    private void ConfigureBandBins(int sampleRate)
    {
        if (sampleRate < 8000)
            sampleRate = 48000;
        if (sampleRate == _configuredSampleRate)
            return;

        _configuredSampleRate = sampleRate;
        int nyquistBin = FftSize / 2 - 1;
        float binHz = (float)sampleRate / FftSize;
        float maxFreq = Math.Min(MaxFreqHz, sampleRate * 0.45f);
        float logRatio = MathF.Log(maxFreq / MinFreqHz);

        int prevEnd = 0;
        for (int b = 0; b < BandCount; b++)
        {
            float f0 = MinFreqHz * MathF.Exp(logRatio * b / BandCount);
            float f1 = MinFreqHz * MathF.Exp(logRatio * (b + 1) / BandCount);

            int start = Math.Clamp((int)MathF.Floor(f0 / binHz), 1, nyquistBin);
            int end = Math.Clamp((int)MathF.Ceiling(f1 / binHz), start, nyquistBin);

            // Ensure strictly monotonic, distinct band coverage even at low bass frequencies
            if (b > 0 && start <= prevEnd && prevEnd < nyquistBin)
                start = prevEnd + 1;
            if (end < start)
                end = start;

            _bandBinStart[b] = start;
            _bandBinEnd[b] = end;
            prevEnd = end;
        }
    }

    /// <summary>
    /// Pushes interleaved 32-bit IEEE float PCM samples (standard WASAPI Loopback format),
    /// mixes to mono in-place, and updates the 14-band FFT spectrum with zero heap allocations.
    /// </summary>
    public void PushPcmFloatInterleaved(ReadOnlySpan<float> interleaved, int channels, int sampleRate)
    {
        if (interleaved.IsEmpty || channels <= 0)
            return;

        int frames = interleaved.Length / channels;
        if (frames <= 0)
            return;

        lock (_lock)
        {
            ConfigureBandBins(sampleRate);
            float invChannels = 1f / channels;
            int idx = 0;

            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                    sum += interleaved[idx++];

                _ringBuffer[_writeIndex] = sum * invChannels;
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }

            _samplesSinceLastFft += frames;
            if (_samplesSinceLastFft >= 256)
            {
                _samplesSinceLastFft = 0;
                ComputeFftLocked();
            }
        }
    }

    /// <summary>
    /// Pushes interleaved 16-bit signed PCM bytes (fallback for non-float audio endpoints).
    /// </summary>
    public void PushPcm16Interleaved(ReadOnlySpan<byte> pcm16Bytes, int channels, int sampleRate)
    {
        if (pcm16Bytes.IsEmpty || channels <= 0)
            return;

        int bytesPerFrame = channels * 2;
        int frames = pcm16Bytes.Length / bytesPerFrame;
        if (frames <= 0)
            return;

        lock (_lock)
        {
            ConfigureBandBins(sampleRate);
            float scale = 1f / (32768f * channels);
            int bytePos = 0;

            for (int f = 0; f < frames; f++)
            {
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                {
                    short s = BinaryPrimitives.ReadInt16LittleEndian(pcm16Bytes.Slice(bytePos, 2));
                    bytePos += 2;
                    sum += s;
                }

                _ringBuffer[_writeIndex] = sum * scale;
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }

            _samplesSinceLastFft += frames;
            if (_samplesSinceLastFft >= 256)
            {
                _samplesSinceLastFft = 0;
                ComputeFftLocked();
            }
        }
    }

    /// <summary>
    /// Directly processes a full mono buffer (convenient for deterministic unit tests and DSP verification).
    /// </summary>
    public void PushMonoSamples(ReadOnlySpan<float> mono, int sampleRate)
    {
        if (mono.IsEmpty)
            return;

        lock (_lock)
        {
            ConfigureBandBins(sampleRate);
            for (int i = 0; i < mono.Length; i++)
            {
                _ringBuffer[_writeIndex] = mono[i];
                _writeIndex = (_writeIndex + 1) & (FftSize - 1);
            }

            _samplesSinceLastFft = 0;
            ComputeFftLocked();
        }
    }

    /// <summary>
    /// Copies the smoothed 14-band spectrum [0..1] into <paramref name="destination"/>
    /// using fast attack and smooth gravity falloff. Zero heap allocations.
    /// </summary>
    public void CopySmoothedBands(Span<float> destination, bool isAudioActive, float dtSeconds)
    {
        int count = Math.Min(destination.Length, BandCount);
        if (count <= 0)
            return;

        float dt = Math.Clamp(dtSeconds, 0.008f, 0.25f);
        float attackAlpha = 1f - MathF.Exp(-dt * 30f);
        float decayAlpha = 1f - MathF.Exp(-dt * 8.5f);
        long nowTicks = Environment.TickCount64;

        lock (_lock)
        {
            // If WASAPI stopped delivering packets (silence / stream idle > 350ms), smoothly decay to zero
            bool staleAudio = !isAudioActive || (nowTicks - _lastSignalTicks > 350);

            for (int b = 0; b < count; b++)
            {
                float target = staleAudio ? 0f : _rawBands[b];
                float cur = _smoothedBands[b];
                float alpha = target >= cur ? attackAlpha : decayAlpha;
                float next = cur + (target - cur) * alpha;
                if (next < 0.004f)
                    next = 0f;
                _smoothedBands[b] = next;
                destination[b] = next;
            }
        }
    }

    /// <summary>
    /// Reads the latest instantaneous raw (unsmoothed) 14-band spectrum [0..1].
    /// </summary>
    public void CopyRawBands(Span<float> destination)
    {
        int count = Math.Min(destination.Length, BandCount);
        lock (_lock)
        {
            for (int b = 0; b < count; b++)
                destination[b] = _rawBands[b];
        }
    }

    public void Reset()
    {
        lock (_lock)
        {
            Array.Clear(_ringBuffer);
            Array.Clear(_rawBands);
            _samplesSinceLastFft = 0;
            _writeIndex = 0;
            _agcEnvelope = 0.08f;
            _lastSignalTicks = 0;
        }
    }

    private void ComputeFftLocked()
    {
        // Copy ring buffer in chronological order with Hann window applied & compute RMS for silence gate
        double energySum = 0.0;
        int readIdx = _writeIndex;
        for (int i = 0; i < FftSize; i++)
        {
            float sample = _ringBuffer[readIdx];
            readIdx = (readIdx + 1) & (FftSize - 1);
            energySum += sample * sample;

            int rev = _bitReverse[i];
            _fftReal[rev] = sample * _hannWindow[i];
            _fftImag[rev] = 0f;
        }

        float rms = (float)Math.Sqrt(energySum / FftSize);
        if (rms < SilenceRmsFloor)
        {
            Array.Clear(_rawBands);
            _agcEnvelope = MathF.Max(AgcFloor, _agcEnvelope * 0.96f);
            return;
        }

        _lastSignalTicks = Environment.TickCount64;

        // In-place iterative Radix-2 Cooley-Tukey FFT
        for (int size = 2; size <= FftSize; size <<= 1)
        {
            int halfSize = size >> 1;
            int tableStep = FftSize / size;

            for (int i = 0; i < FftSize; i += size)
            {
                int k = 0;
                for (int j = i; j < i + halfSize; j++)
                {
                    float cos = _cosTable[k];
                    float sin = _sinTable[k];
                    int match = j + halfSize;

                    float tReal = _fftReal[match] * cos - _fftImag[match] * sin;
                    float tImag = _fftReal[match] * sin + _fftImag[match] * cos;

                    _fftReal[match] = _fftReal[j] - tReal;
                    _fftImag[match] = _fftImag[j] - tImag;
                    _fftReal[j] += tReal;
                    _fftImag[j] += tImag;

                    k += tableStep;
                }
            }
        }

        // Group into 14 logarithmic bands using RMS + peak blend for crisp musical response
        const float normScale = 2f / FftSize;
        float frameMax = 0f;

        for (int b = 0; b < BandCount; b++)
        {
            int start = _bandBinStart[b];
            int end = _bandBinEnd[b];
            float peak = 0f;
            float sumSq = 0f;
            int binCount = Math.Max(1, end - start + 1);

            for (int bin = start; bin <= end; bin++)
            {
                float re = _fftReal[bin] * normScale;
                float im = _fftImag[bin] * normScale;
                float mag = MathF.Sqrt(re * re + im * im);
                if (mag > peak) peak = mag;
                sumSq += mag * mag;
            }

            float bandRms = MathF.Sqrt(sumSq / binCount);
            float weighted = (0.55f * peak + 0.45f * bandRms) * _bandWeights[b];
            _rawBands[b] = weighted;
            if (weighted > frameMax)
                frameMax = weighted;
        }

        // Soft Automatic Gain Control (AGC): fast upward adaptation, gentle downward release
        if (frameMax > _agcEnvelope)
            _agcEnvelope += (frameMax - _agcEnvelope) * 0.35f;
        else
            _agcEnvelope = MathF.Max(AgcFloor, _agcEnvelope * 0.985f + frameMax * 0.015f);

        float denom = MathF.Max(AgcFloor, _agcEnvelope);
        for (int b = 0; b < BandCount; b++)
        {
            // Log-like compression (sqrt / power 0.72) keeps quiet details visible without pinning loud bars
            float linear = Math.Clamp(_rawBands[b] / denom, 0f, 1.35f) / 1.12f;
            _rawBands[b] = Math.Clamp(MathF.Pow(Math.Max(0f, linear), 0.72f), 0f, 1f);
        }
    }
}

/// <summary>
/// Ultra-lightweight Windows WASAPI Loopback audio capture service feeding <see cref="SpectrumAnalyzer"/>.
/// Capture runs ONLY when explicitly activated (Music mode active AND IsPlaying == true),
/// guaranteeing 0% audio CPU overhead during gaming, Ambient Weather, or paused playback.
/// Automatically follows Windows default output device changes (e.g. speakers ↔ headset).
/// </summary>
public sealed class AudioSpectrumService : IDisposable
{
    private readonly SpectrumAnalyzer _analyzer = new();
    private readonly object _captureLock = new();

    private MMDeviceEnumerator? _deviceEnumerator;
    private DefaultEndpointWatcher? _endpointWatcher;
    private WasapiLoopbackCapture? _capture;
    private bool _desiredActive;
    private bool _isCapturing;
    private long _lastRestartAttemptTicks;
    private bool _disposed;

    public bool IsCapturing
    {
        get
        {
            lock (_captureLock)
                return _isCapturing;
        }
    }

    /// <summary>
    /// Enables or suspends WASAPI Loopback capture.
    /// Call with <c>true</c> ONLY when DisplayMode is Music and media is actively playing.
    /// </summary>
    public void SetCaptureActive(bool active)
    {
        if (_disposed || !OperatingSystem.IsWindows())
            return;

        lock (_captureLock)
        {
            _desiredActive = active;

            if (!active)
            {
                if (_isCapturing)
                    StopCaptureLocked();
                return;
            }

            if (_isCapturing)
                return;

            long now = Environment.TickCount64;
            if (now - _lastRestartAttemptTicks < 1500)
                return;

            _lastRestartAttemptTicks = now;
            StartCaptureLocked();
        }
    }

    public void GetSpectrumBands(Span<float> destination, bool isPlaying, float dtSeconds)
    {
        _analyzer.CopySmoothedBands(destination, isPlaying && _desiredActive, dtSeconds);
    }

    private void StartCaptureLocked()
    {
        try
        {
            EnsureEndpointWatcherLocked();

            var capture = new WasapiLoopbackCapture();
            capture.DataAvailable += OnAudioDataAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            capture.StartRecording();

            _capture = capture;
            _isCapturing = true;
        }
        catch
        {
            StopCaptureLocked();
        }
    }

    private void StopCaptureLocked()
    {
        _isCapturing = false;
        var cap = _capture;
        _capture = null;

        if (cap is not null)
        {
            try { cap.DataAvailable -= OnAudioDataAvailable; } catch { /* ignore */ }
            try { cap.RecordingStopped -= OnRecordingStopped; } catch { /* ignore */ }
            try { cap.StopRecording(); } catch { /* ignore */ }
            try { cap.Dispose(); } catch { /* ignore */ }
        }

        _analyzer.Reset();
    }

    private void EnsureEndpointWatcherLocked()
    {
        if (_deviceEnumerator is not null)
            return;

        try
        {
            _deviceEnumerator = new MMDeviceEnumerator();
            _endpointWatcher = new DefaultEndpointWatcher(OnDefaultRenderDeviceChanged);
            _deviceEnumerator.RegisterEndpointNotificationCallback(_endpointWatcher);
        }
        catch
        {
            // Device change notifications unavailable — standard capture still works
        }
    }

    private void OnDefaultRenderDeviceChanged()
    {
        if (_disposed)
            return;

        // Restart loopback capture on the newly selected Windows playback device (e.g. speakers -> headphones)
        _ = Task.Run(() =>
        {
            lock (_captureLock)
            {
                if (_disposed || !_desiredActive)
                    return;

                StopCaptureLocked();
                _lastRestartAttemptTicks = Environment.TickCount64;
                StartCaptureLocked();
            }
        });
    }

    private void OnAudioDataAvailable(object? sender, WaveInEventArgs e)
    {
        if (_disposed || e.BytesRecorded <= 0)
            return;

        var cap = _capture;
        if (cap is null)
            return;

        var wf = cap.WaveFormat;
        var span = e.Buffer.AsSpan(0, e.BytesRecorded);

        if (wf.Encoding == WaveFormatEncoding.IeeeFloat || (wf.Encoding == WaveFormatEncoding.Extensible && wf.BitsPerSample == 32))
        {
            var floatSpan = MemoryMarshal.Cast<byte, float>(span);
            _analyzer.PushPcmFloatInterleaved(floatSpan, wf.Channels, wf.SampleRate);
        }
        else if (wf.BitsPerSample == 16)
        {
            _analyzer.PushPcm16Interleaved(span, wf.Channels, wf.SampleRate);
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        lock (_captureLock)
        {
            if (ReferenceEquals(sender, _capture))
            {
                StopCaptureLocked();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        lock (_captureLock)
        {
            _desiredActive = false;
            StopCaptureLocked();

            if (_deviceEnumerator is not null && _endpointWatcher is not null)
            {
                try { _deviceEnumerator.UnregisterEndpointNotificationCallback(_endpointWatcher); } catch { /* ignore */ }
            }
            try { _deviceEnumerator?.Dispose(); } catch { /* ignore */ }
            _deviceEnumerator = null;
            _endpointWatcher = null;
        }
    }

    private sealed class DefaultEndpointWatcher : IMMNotificationClient
    {
        private readonly Action _onDefaultRenderChanged;

        public DefaultEndpointWatcher(Action onDefaultRenderChanged) => _onDefaultRenderChanged = onDefaultRenderChanged;

        public void OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
        {
            if (flow == DataFlow.Render && (role == Role.Multimedia || role == Role.Console))
                _onDefaultRenderChanged();
        }

        public void OnDeviceAdded(string pwstrDeviceId) { }
        public void OnDeviceRemoved(string deviceId) { }
        public void OnDeviceStateChanged(string deviceId, DeviceState newState) { }
        public void OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }
    }
}
