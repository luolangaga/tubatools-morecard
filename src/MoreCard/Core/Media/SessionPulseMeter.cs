using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MoreCard.Core.Media;

/// <summary>
/// Samples metered render sessions for the displayed SMTC source. No microphone, PCM
/// capture, mix fallback, disk writes, or network. If Windows cannot match a source,
/// the caller renders a static ring instead of reacting to unrelated audio.
/// </summary>
internal sealed class SessionPulseMeter : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private float _pulse;
    public const int HistoryLength = 16;
    private readonly object _historyLock = new();
    private readonly float[] _history = new float[HistoryLength];
    private int _historyNext;
    private float _level;
    private int _processId;
    private int _disposed;

    public SessionPulseMeter(string source)
    {
        var token = _stop.Token;
        _worker = Task.Factory.StartNew(() => Run(source, token), token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public float Pulse => Volatile.Read(ref _pulse);
    public float Level => Volatile.Read(ref _level);
    public int MatchedProcessId => Volatile.Read(ref _processId);

    // Oldest → newest. Used as real waveform history if live spectral data is unavailable.
    public void CopyLevelHistory(Span<float> destination)
    {
        destination.Clear();
        if (Volatile.Read(ref _disposed) != 0) return;
        lock (_historyLock)
        {
            var count = Math.Min(HistoryLength, destination.Length);
            var offset = destination.Length - count;
            for (var i = 0; i < count; i++)
                destination[offset + i] = _history[(_historyNext + HistoryLength - count + i) % HistoryLength];
        }
    }

    private void RecordLevel(float level)
    {
        lock (_historyLock)
        {
            _history[_historyNext] = level;
            _historyNext = (_historyNext + 1) % HistoryLength;
        }
    }
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        Volatile.Write(ref _pulse, 0);
        Volatile.Write(ref _level, 0);
        Volatile.Write(ref _processId, 0);
        _ = _worker.ContinueWith(_ => _stop.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void Run(string source, CancellationToken ct)
    {
        var env = new AudioPulseEnvelope();
        AudioSessionPeakMeter? meter = null;
        long nextScan = 0, nextHistory = 0;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var now = Environment.TickCount64;
                if (now >= nextScan)
                {
                    var updated = AudioSessionPeakMeter.Open(source);
                    meter?.Dispose();
                    meter = updated;
                    Volatile.Write(ref _processId, meter?.MatchedProcessId ?? 0);
                    nextScan = now + 2450;
                }

                var peak = meter?.ReadPeak() ?? 0;
                Volatile.Write(ref _pulse, env.Step(peak));
                Volatile.Write(ref _level, env.Level);
                if (now >= nextHistory)
                {
                    RecordLevel(env.Level);
                    nextHistory = now + 39;
                }
                if (ct.WaitHandle.WaitOne(20)) break;
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or InvalidOperationException)
        {
            // Unsupported or revoked playback provider: keep the artwork quiet.
        }
        finally
        {
            meter?.Dispose();
            Volatile.Write(ref _pulse, 0);
            Volatile.Write(ref _level, 0);
            Volatile.Write(ref _processId, 0);
        }
    }
}

internal sealed class AudioPulseEnvelope
{
    private float _bed;
    private float _fast;
    private float _pulse;

    public float Level { get; private set; }

    // Full range to 0 dBFS. A logarithmic lane keeps quiet transients readable;
    // a high-headroom lane preserves differences inside mastered peaks. Never
    // flatten the entire loud part of a track before detecting its attacks.
    public float Step(float peak)
    {
        peak = float.IsFinite(peak) ? Math.Clamp(peak, 0, 1) : 0;
        var log = peak >= .0025f ? Math.Clamp((20 * MathF.Log10(peak) + 52) / 52, 0, 1) : 0;
        var input = peak >= .0025f ? .62f * log + .38f * MathF.Sqrt(peak) : 0;
        var previous = _fast;
        _fast += (input - _fast) * (input > _fast ? .86f : .45f);
        var rise = Math.Max(0, _fast - previous - .004f);
        var onset = Math.Clamp((_fast - _bed - .008f) * 7.8f + rise * 1.9f, 0, 1);
        _bed += (_fast - _bed) * (_fast > _bed ? .125f : .20f);
        _pulse = Math.Max(_pulse * .82f, onset);
        if (_pulse < .012f) _pulse = 0;

        // Continuous level subtly drives only the ring; echoes and recoil are
        // fed by attacks. A steady tone stops producing new impacts, and no
        // matching output means both channels return to zero.
        Level += (input - Level) * (input > Level ? .48f : .29f);
        if (Level < .012f) Level = 0;
        return _pulse;
    }
}


internal readonly record struct AudioPulseFrame(float Ring, float Halo, float Kick, float Rebound)
{
    public float RingScale => 1 + .30f * Ring;
    public float HaloScale => 1 + .45f * Halo;
    public float CoverScale => 1 - .18f * Kick + .125f * Rebound;
    public float CoverOffset => 2.6f * Kick - 1.2f * Rebound;
}

internal sealed class AudioPulseMotion
{
    private float _last;
    private float _kick;
    private float _halo;

    public AudioPulseFrame Step(float measuredPulse, float measuredLevel = 0)
    {
        var drive = measuredPulse >= .012f ? MathF.Sqrt(Math.Clamp(measuredPulse, 0, 1)) : 0;
        // An attack recoils the cover immediately; delayed energy expands the
        // outline as the cover springs back. Nothing advances on a beat clock.
        _kick = drive > _last + .025f ? Math.Max(_kick, drive) : _kick * .67f;
        _halo = Math.Max(_halo * .86f, _last * .96f);
        _last = drive;
        if (_kick < .013f) _kick = 0;
        if (_halo < .013f) _halo = 0;
        var level = float.IsFinite(measuredLevel) ? Math.Clamp(measuredLevel, 0, 1) : 0;
        var ring = Math.Max(drive, level * .30f);
        return new AudioPulseFrame(ring, _halo, _kick, Math.Max(0, _halo - _kick));
    }

    public void Reset() => _last = _kick = _halo = 0;
}

internal sealed class AudioSessionPeakMeter : IDisposable
{
    private static readonly Guid EnumeratorId = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private const int ActiveDevice = 1, Render = 0, ActiveSession = 1;
    private const uint ClsctxAll = 23;
    private readonly List<(AudioSessionControl Control, AudioMeter Meter, uint ProcessId)> _sources = [];

    public int MatchedProcessId
    {
        get
        {
            if (_sources.Count == 0) return 0;
            var first = _sources[0].ProcessId;
            return first <= int.MaxValue && _sources.All(x => x.ProcessId == first) ? (int)first : 0;
        }
    }

    private AudioSessionPeakMeter() { }

    public static AudioSessionPeakMeter? Open(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        var result = new AudioSessionPeakMeter();
        DeviceEnumerator? enumerator = null;
        DeviceCollection? devices = null;
        try
        {
            if (Type.GetTypeFromCLSID(EnumeratorId) is not { } type) return null;
            enumerator = (DeviceEnumerator?)Activator.CreateInstance(type);
            if (enumerator is null || enumerator.EnumAudioEndpoints(Render, ActiveDevice, out devices) < 0
                || devices is null || devices.GetCount(out var count) < 0) return null;
            Dictionary<uint, bool> matches = new();
            for (uint i = 0; i < count; i++)
            {
                Device? device = null;
                try
                {
                    if (devices.Item(i, out device) >= 0 && device is not null)
                        result.AddDevice(device, source, matches);
                }
                catch (COMException) { /* A device can vanish during enumeration. */ }
                finally { Release(device); }
            }
            if (result._sources.Count != 0) return result;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException)
        {
            result.Dispose();
        }
        finally { Release(devices); Release(enumerator); }
        return null;
    }

    private void AddDevice(Device device, string source, Dictionary<uint, bool> matches)
    {
        var iid = typeof(AudioSessionManager).GUID;
        object? activator = null;
        AudioSessionEnumerator? enumerator = null;
        try
        {
            if (device.Activate(ref iid, ClsctxAll, IntPtr.Zero, out activator) < 0 || activator is not AudioSessionManager manager
                || manager.GetSessionEnumerator(out enumerator) < 0 || enumerator is null || enumerator.GetCount(out var count) < 0) return;
            for (var i = 0; i < count; i++)
            {
                AudioSessionControlBase? entry = null;
                var keep = false;
                try
                {
                    if (enumerator.GetSession(i, out entry) < 0 || entry is not AudioSessionControl control || control.IsSystemSoundsSession() == 0
                        || control.GetState(out var state) < 0 || state != ActiveSession
                        || control.GetProcessId(out var pid) != 0 || pid == 0) continue;
                    if (!matches.TryGetValue(pid, out var match))
                        matches[pid] = match = MatchesSource(source, pid);
                    if (!match || control is not AudioMeter meter) continue;
                    _sources.Add((control, meter, pid));
                    keep = true;
                }
                finally { if (!keep) Release(entry); }
            }
        }
        finally { Release(enumerator); Release(activator); }
    }

    public float ReadPeak()
    {
        var highest = 0f;
        foreach (var (control, meter, _) in _sources)
        {
            try
            {
                if (control.GetState(out var state) >= 0 && state == ActiveSession &&
                    meter.GetPeakValue(out var peak) >= 0 && float.IsFinite(peak))
                    highest = Math.Max(highest, Math.Clamp(peak, 0, 1));
            }
            catch (COMException) { /* Reacquire disconnected sessions on the next scan. */ }
        }
        return highest;
    }

    public void Dispose()
    {
        // A meter is QueryInterface on its control's COM identity; release the
        // one retained RCW once, on the worker thread that acquired it.
        foreach (var (control, _, _) in _sources) Release(control);
        _sources.Clear();
    }

    private static bool MatchesSource(string source, uint pid)
    {
        const uint queryLimited = 0x1000;
        using var process = OpenProcess(queryLimited, false, pid);
        if (process.IsInvalid) return false;

        var name = new StringBuilder(512);
        var length = (uint)name.Capacity;
        var hasAumid = GetApplicationUserModelId(process, ref length, name) == 0;
        if (hasAumid && string.Equals(source, name.ToString(), StringComparison.OrdinalIgnoreCase)) return true;

        var bang = source.IndexOf('!');
        if (bang > 0 && !hasAumid)
        {
            name.Clear();
            length = (uint)name.Capacity;
            if (GetPackageFamilyName(process, ref length, name) == 0 &&
                string.Equals(source[..bang], name.ToString(), StringComparison.OrdinalIgnoreCase)) return true;
        }

        var explicitExe = source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
        var simpleName = source.Length <= 64 && source.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');
        if (explicitExe || simpleName)
        {
            name.Clear();
            length = (uint)name.Capacity;
            if (QueryFullProcessImageName(process, 0, name, ref length))
            {
                var image = name.ToString();
                return source.Contains('\\') || source.Contains('/')
                    ? string.Equals(source.Replace('/', '\\'), image, StringComparison.OrdinalIgnoreCase)
                    : string.Equals(source, explicitExe ? Path.GetFileName(image) : Path.GetFileNameWithoutExtension(image),
                        StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    private static void Release(object? value)
    {
        if (value is not null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetApplicationUserModelId(SafeProcessHandle process, ref uint length, StringBuilder value);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetPackageFamilyName(SafeProcessHandle process, ref uint length, StringBuilder value);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref uint length);

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface DeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int flow, int stateMask, out DeviceCollection devices);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface DeviceCollection
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int Item(uint index, out Device device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Device
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsctx, IntPtr activation, [MarshalAs(UnmanagedType.IUnknown)] out object instance);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioSessionManager
    {
        [PreserveSig] int GetAudioSessionControl(IntPtr sessionGuid, uint flags, out IntPtr control);
        [PreserveSig] int GetSimpleAudioVolume(IntPtr sessionGuid, uint flags, out IntPtr volume);
        [PreserveSig] int GetSessionEnumerator(out AudioSessionEnumerator enumerator);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioSessionEnumerator
    {
        [PreserveSig] int GetCount(out int count);
        [PreserveSig] int GetSession(int index, [MarshalAs(UnmanagedType.Interface)] out AudioSessionControlBase control);
    }

    [ComImport, Guid("F4B1A599-7266-4319-A8CA-E70ACB11E8CD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioSessionControlBase { }

    // Flatten the native inheritance in v-table order (IAudioSessionControl, then Control2).
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioSessionControl
    {
        [PreserveSig] int GetState(out int state);
        [PreserveSig] int GetDisplayName(out IntPtr name);
        [PreserveSig] int SetDisplayName(IntPtr name, IntPtr context);
        [PreserveSig] int GetIconPath(out IntPtr icon);
        [PreserveSig] int SetIconPath(IntPtr icon, IntPtr context);
        [PreserveSig] int GetGroupingParam(out Guid grouping);
        [PreserveSig] int SetGroupingParam(ref Guid grouping, IntPtr context);
        [PreserveSig] int RegisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int UnregisterAudioSessionNotification(IntPtr events);
        [PreserveSig] int GetSessionIdentifier(out IntPtr name);
        [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr name);
        [PreserveSig] int GetProcessId(out uint pid);
        [PreserveSig] int IsSystemSoundsSession();
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface AudioMeter
    {
        [PreserveSig] int GetPeakValue(out float peak);
    }
}
