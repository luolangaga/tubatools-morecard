using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace MoreCard.Core.Media;

/// <summary>
/// Windows application-loopback spectrum. Only the already matched playback process tree is sampled;
/// no microphone, no system mix, no file, no network, and only the normalized frequency bins leave this worker.
/// </summary>
internal sealed class ProcessSpectrum : IDisposable
{
    internal const int BandCount = 16;
    private const int SampleRate = 44100;
    private const ushort Channels = 2, BytesPerFrame = 4;
    private const uint SharedApplicationLoopback = 0x80060000; // Loopback, EventCallback, AutoConvertPcm.
    private const uint DataDiscontinuity = 1, Silent = 2;
    private const string VirtualProcessDevice = @"VAD\Process_Loopback";
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private readonly float[] _latest = new float[BandCount];
    private long _published;
    private int _disposed;

    internal ProcessSpectrum(int processId)
    {
        var token = _stop.Token;
        _worker = processId > 0 && processId != Environment.ProcessId && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348)
            ? Task.Factory.StartNew(() => Capture((uint)processId, token), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default)
            : Task.CompletedTask;
    }

    internal bool HasStopped => _worker.IsCompleted;

    internal float[]? ReadBands()
    {
        lock (_latest)
            return IsFresh() ? (float[])_latest.Clone() : null;
    }

    internal bool TryReadBands(Span<float> bands)
    {
        if (bands.Length < BandCount) return false;
        lock (_latest)
        {
            if (!IsFresh()) return false;
            _latest.AsSpan().CopyTo(bands);
            return true;
        }
    }

    private bool IsFresh() => Volatile.Read(ref _disposed) == 0 &&
        _published != 0 && Environment.TickCount64 - _published < 390;

    private void Publish(float[] bands)
    {
        lock (_latest)
        {
            if (Volatile.Read(ref _disposed) != 0) return;
            bands.AsSpan().CopyTo(_latest);
            _published = Environment.TickCount64;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        ClearPublication();
        _ = _worker.ContinueWith(_ => _stop.Dispose(), CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void ClearPublication()
    {
        lock (_latest)
        {
            _published = 0;
            Array.Clear(_latest);
        }
    }

    private void Capture(uint processId, CancellationToken ct)
    {
        // Holding the original process handle lets us stop when that identity exits,
        // rather than treating a potentially reused integer PID as the same source.
        using var process = OpenProcess(0x00101000, false, processId); // SYNCHRONIZE | QUERY_LIMITED_INFORMATION
        if (process.IsInvalid || WaitForSingleObject(process, 0) != 0x102) return;
        if (CoInitializeEx(IntPtr.Zero, 0) < 0) return;
        IActivationOperation? operation = null;
        object? clientObject = null;
        AudioClient? client = null;
        AudioCaptureClient? capture = null;
        var started = false;
        AutoResetEvent? samplesReady = null;
        try
        {
            samplesReady = new AutoResetEvent(false);
            var completion = new ActivationCompletion(processId);
            var iid = typeof(AudioClient).GUID;
            try
            {
                Check(ActivateAudioInterfaceAsync(VirtualProcessDevice, ref iid, completion.Parameters.DangerousGetHandle(),
                    completion, out operation));
                completion.Done.Task.WaitAsync(TimeSpan.FromSeconds(4), ct).GetAwaiter().GetResult();
                if (ct.IsCancellationRequested || WaitForSingleObject(process, 0) != 0x102) return;
                Check(operation.GetActivateResult(out var result, out clientObject));
                Check(result);
            }
            finally { GC.KeepAlive(completion); }

            if (clientObject is not AudioClient activeClient) return;
            client = activeClient;
            var format = new PcmWaveFormat
            {
                Format = 1, Channels = Channels, SamplesPerSecond = SampleRate,
                AverageBytesPerSecond = SampleRate * BytesPerFrame, BlockAlign = BytesPerFrame, BitsPerSample = 16,
            };
            Check(client.Initialize(0, SharedApplicationLoopback, 0, 0, ref format, IntPtr.Zero));
            iid = typeof(AudioCaptureClient).GUID;
            Check(client.GetService(ref iid, out capture));
            Check(client.SetEventHandle(samplesReady.SafeWaitHandle.DangerousGetHandle()));
            Check(client.Start());
            started = true;

            var scratch = new short[4096];
            var analyzer = new PlaybackSpectrumAnalyzer(SampleRate, Publish);
            var wait = new[] { ct.WaitHandle, samplesReady };
            try
            {
                while (!ct.IsCancellationRequested && WaitForSingleObject(process, 0) == 0x102)
                {
                    if (WaitHandle.WaitAny(wait, 150) == 0) break;
                    if (ct.IsCancellationRequested || WaitForSingleObject(process, 0) != 0x102) break;
                    Check(capture.GetNextPacketSize(out var packet));
                    while (packet > 0 && !ct.IsCancellationRequested && WaitForSingleObject(process, 0) == 0x102)
                    {
                        Check(capture.GetBuffer(out var data, out var frameCount, out var flags, out _, out _));
                        try
                        {
                            if ((flags & DataDiscontinuity) != 0) analyzer.ResetPartial();
                            if (frameCount > SampleRate * 2) return; // Reject a corrupt or unreasonable native packet.
                            if ((flags & Silent) != 0 || data == IntPtr.Zero)
                            {
                                analyzer.PushSilence((int)frameCount);
                            }
                            else
                            {
                                for (var offset = 0; offset < frameCount && !ct.IsCancellationRequested;)
                                {
                                    var frames = Math.Min(scratch.Length / Channels, (int)frameCount - offset);
                                    var count = frames * Channels;
                                    Marshal.Copy(IntPtr.Add(data, offset * BytesPerFrame), scratch, 0, count);
                                    try { analyzer.PushStereo(scratch.AsSpan(0, count)); }
                                    finally { Array.Clear(scratch, 0, count); }
                                    offset += frames;
                                }
                            }
                        }
                        finally { Check(capture.ReleaseBuffer(frameCount)); }
                        Check(capture.GetNextPacketSize(out packet));
                    }
                }
            }
            finally
            {
                Array.Clear(scratch);
                analyzer.ResetPartial();
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or
            OperationCanceledException or TimeoutException or EntryPointNotFoundException or InvalidOperationException or
            MarshalDirectiveException or ArgumentException)
        {
            // Old Windows, protected output and providers that cannot be sampled deliberately have no spectrum.
        }
        finally
        {
            if (started) _ = client?.Stop();
            Release(capture);
            Release(clientObject);
            Release(operation);
            samplesReady?.Dispose();
            ClearPublication();
            CoUninitialize();
        }
    }

    private static void Check(int result)
    {
        if (result < 0) Marshal.ThrowExceptionForHR(result);
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
    [DllImport("Mmdevapi.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int ActivateAudioInterfaceAsync(string id, ref Guid iid, IntPtr parameters,
        [MarshalAs(UnmanagedType.Interface)] IMoreCardAudioActivationCompletion handler, out IActivationOperation operation);

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    private struct PcmWaveFormat
    {
        public ushort Format, Channels;
        public uint SamplesPerSecond, AverageBytesPerSecond;
        public ushort BlockAlign, BitsPerSample, ExtraBytes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LoopbackActivation
    {
        public int ActivationType;
        public uint ProcessId;
        public int LoopbackMode;
    }

    // BLOB's pointer naturally aligns after its byte count on both x86 and x64.
    [StructLayout(LayoutKind.Sequential)]
    private struct BlobPropVariant
    {
        public ushort VariantType, Reserved1, Reserved2, Reserved3;
        public uint Count;
        public IntPtr Data;
    }

    private sealed class ActivationParameters : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal ActivationParameters(uint processId) : base(true)
        {
            var size = Marshal.SizeOf<BlobPropVariant>();
            var blobSize = Marshal.SizeOf<LoopbackActivation>();
            SetHandle(Marshal.AllocHGlobal(size + blobSize));
            var data = IntPtr.Add(handle, size);
            Marshal.StructureToPtr(new LoopbackActivation
            {
                ActivationType = 1, ProcessId = processId, LoopbackMode = 0, // INCLUDE_TARGET_PROCESS_TREE only.
            }, data, false);
            Marshal.StructureToPtr(new BlobPropVariant
            {
                VariantType = 65, Count = (uint)blobSize, Data = data, // VT_BLOB.
            }, handle, false);
        }

        protected override bool ReleaseHandle()
        {
            Marshal.FreeHGlobal(handle);
            return true;
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class ActivationCompletion : IMoreCardAudioActivationCompletion, IMoreCardAgileObject
    {
        internal readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        // Native code retains the callback while activation is in flight, including if our worker times out.
        internal readonly ActivationParameters Parameters;

        internal ActivationCompletion(uint processId) => Parameters = new ActivationParameters(processId);
        public int ActivateCompleted(IntPtr operation)
        {
            Done.TrySetResult();
            return 0;
        }
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IActivationOperation
    {
        [PreserveSig] int GetActivateResult(out int result, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioClient
    {
        [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long period, ref PcmWaveFormat format, IntPtr guid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int share, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long @default, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr signal);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.Interface)] out AudioCaptureClient capture);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong devicePosition, out ulong qpcPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

// Public visibility permits classic COM to query these managed callback interfaces.
// They are interoperability definitions, not plugin control or recording APIs.
[ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMoreCardAudioActivationCompletion
{
    [PreserveSig] int ActivateCompleted(IntPtr operation);
}

[ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMoreCardAgileObject { }

/// <summary>16 roughly half-octave bands, 42Hz to 12.8kHz, from a single transient FFT window.</summary>
internal sealed class PlaybackSpectrumAnalyzer
{
    private const int FftSize = 2048;
    private static readonly int[] Edges = [42, 70, 100, 145, 200, 285, 400, 565, 800, 1130, 1600, 2260, 3200, 4520, 6400, 9050, 12800];
    private static readonly float[] Window = Enumerable.Range(0, FftSize)
        .Select(i => .5f - .5f * MathF.Cos(MathF.Tau * i / (FftSize - 1))).ToArray();
    private static readonly float[] Cos = Enumerable.Range(0, FftSize / 2).Select(i => MathF.Cos(-MathF.Tau * i / FftSize)).ToArray();
    private static readonly float[] Sin = Enumerable.Range(0, FftSize / 2).Select(i => MathF.Sin(-MathF.Tau * i / FftSize)).ToArray();
    private static readonly float Normalization = 2f / Window.Sum();
    private readonly float[] _left = new float[FftSize], _right = new float[FftSize];
    private readonly float[] _leftImag = new float[FftSize], _rightImag = new float[FftSize];
    private readonly float[] _levels = new float[ProcessSpectrum.BandCount];
    private readonly int[] _bins;
    private readonly Action<float[]> _publish;
    private int _count;

    internal PlaybackSpectrumAnalyzer(int rate, Action<float[]> publish)
    {
        _publish = publish;
        _bins = Edges.Select(hertz => Math.Clamp((int)Math.Ceiling((double)hertz * FftSize / rate), 1, FftSize / 2)).ToArray();
    }

    internal void PushStereo(ReadOnlySpan<short> samples)
    {
        for (var i = 0; i + 1 < samples.Length; i += 2)
            Push(samples[i] / 32768f, samples[i + 1] / 32768f);
    }

    internal void PushSilence(int frames)
    {
        for (var i = 0; i < frames; i++) Push(0, 0);
    }

    private void Push(float left, float right)
    {
        _left[_count] = left * Window[_count];
        _right[_count] = right * Window[_count];
        if (++_count < FftSize) return;
        Transform(_left, _leftImag);
        Transform(_right, _rightImag);
        for (var band = 0; band < _levels.Length; band++)
        {
            var power = 0f;
            for (var bin = _bins[band]; bin < _bins[band + 1]; bin++)
            {
                var l = _left[bin] * _left[bin] + _leftImag[bin] * _leftImag[bin];
                var r = _right[bin] * _right[bin] + _rightImag[bin] * _rightImag[bin];
                power = Math.Max(power, (l + r) * .5f);
            }
            var amp = MathF.Sqrt(power) * Normalization;
            var level = amp <= .0018f ? 0 : Math.Clamp((20 * MathF.Log10(amp) + 54) / 54, 0, 1);
            _levels[band] += (level - _levels[band]) * (level > _levels[band] ? .88f : .41f);
            if (_levels[band] < .012f) _levels[band] = 0;
        }
        ResetPartial(); // No raw sample or reversible frequency coefficient survives publication.
        _publish(_levels);
    }

    internal void ResetPartial()
    {
        _count = 0;
        Array.Clear(_left);
        Array.Clear(_right);
        Array.Clear(_leftImag);
        Array.Clear(_rightImag);
    }

    private static void Transform(float[] real, float[] imag)
    {
        for (int i = 1, j = 0; i < FftSize; i++)
        {
            var bit = FftSize >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (real[i], real[j]) = (real[j], real[i]);
        }
        for (var len = 2; len <= FftSize; len <<= 1)
        {
            var half = len >> 1;
            var stride = FftSize / len;
            for (var root = 0; root < FftSize; root += len)
                for (var k = 0; k < half; k++)
                {
                    var a = root + k;
                    var b = a + half;
                    var c = Cos[k * stride];
                    var s = Sin[k * stride];
                    var re = real[b] * c - imag[b] * s;
                    var im = real[b] * s + imag[b] * c;
                    real[b] = real[a] - re;
                    imag[b] = imag[a] - im;
                    real[a] += re;
                    imag[a] += im;
                }
        }
    }
}