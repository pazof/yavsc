using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using PostIt.Services;
using Yavsc.Abstract.Chat.Calls;

namespace PostIt.Desktop.Services.Linux;

internal sealed class LinuxGroupWebRtcMedia : IGroupWebRtcMedia, IPCMProcessor
{
    private static readonly AudioFormat OpusFormat =
        AudioCommonlyUsedFormats.OpusWebRTC;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly AudioEncoder _encoder = new(OpusFormat);
    private readonly PcmAudioOutput _output = new();
    private WhipWhepClient? _publishClient;
    private WhipWhepClient? _subscribeClient;
    private RTCPeerConnection? _publishPeer;
    private RTCPeerConnection? _subscribePeer;
    private AudioRecorder? _recorder;
    private CallMediaAccess? _access;
    private bool _relayOnly;
    private bool _muted;
    private bool _disposed;
    private long _audioPackets;
    private Task? _monitor;

    public event Action<GroupWebRtcMediaStatus>? StatusChanged;
    public Task Completion => _completion.Task;

    public async Task StartAsync(
        GroupWebRtcMediaConfiguration configuration, CancellationToken ct)
    {
        if (_publishPeer is not null)
            throw new InvalidOperationException("Group WebRTC already started.");
        _access = configuration.Access;
        _relayOnly = configuration.Access.IceServers.Length > 0 &&
            configuration.Access.IceServers.SelectMany(server => server.Urls)
                .All(WebRtcPrivacy.IsTurn);
        _publishPeer = CreatePeer(sendOnly: true, configuration.ReceiveSlots);
        _subscribePeer = CreatePeer(sendOnly: false, configuration.ReceiveSlots);
        _subscribePeer.OnRtpPacketReceivedByIndex += OnAudioPacket;
        _publishPeer.onconnectionstatechange += _ => ReportStatus();
        _subscribePeer.onconnectionstatechange += _ => ReportStatus();

        _publishClient = new();
        _subscribeClient = new();
        await _publishClient.PublishAsync(
            _publishPeer, configuration.Access.WhipUrl,
            configuration.Access.PublishToken, ct);
        await _subscribeClient.PlayAsync(
            _subscribePeer, configuration.Access.WhepUrl,
            configuration.Access.SubscribeToken, ct);

        _recorder = new AudioRecorder(this, frameLength: 480);
        _recorder.Start();
        _monitor = Task.Run(MonitorAsync);
        ReportStatus();
    }

    public async Task RefreshSubscriptionAsync(
        CallMediaAccess access, CancellationToken ct)
    {
        if (_subscribeClient is not null)
            await _subscribeClient.DeleteAsync(_access?.SubscribeToken, ct);
        _subscribePeer?.Dispose();
        _subscribeClient?.Dispose();
        _access = access;
        _subscribePeer = CreatePeer(sendOnly: false, 8);
        _subscribePeer.OnRtpPacketReceivedByIndex += OnAudioPacket;
        _subscribePeer.onconnectionstatechange += _ => ReportStatus();
        _subscribeClient = new();
        await _subscribeClient.PlayAsync(
            _subscribePeer, access.WhepUrl, access.SubscribeToken, ct);
        ReportStatus();
    }

    public void SetMuted(bool muted) => _muted = muted;

    public void Dispose() { }

    public void Process(short[] audioFrame)
    {
        if (_muted || _publishPeer is null || _publishPeer.connectionState !=
            RTCPeerConnectionState.connected)
            return;
        short[] samples = _recorder?.SampleRate == 48000
            ? audioFrame
            : Resample(audioFrame, _recorder?.SampleRate ?? 16000, 48000);
        var encoded = _encoder.EncodeAudio(samples, OpusFormat);
        if (encoded.Length == 0) return;
        try
        {
            _publishPeer.SendAudio((uint)(samples.Length * 48000 / 48000), encoded);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void OnAudioPacket(
        int index, System.Net.IPEndPoint endpoint, SDPMediaTypesEnum media, RTPPacket packet)
    {
        if (media != SDPMediaTypesEnum.audio) return;
        Interlocked.Increment(ref _audioPackets);
        try
        {
            var pcm = _encoder.DecodeAudio(packet.Payload, OpusFormat);
            if (pcm.Length > 0) _output.Write(pcm);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private async Task MonitorAsync()
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
            while (await timer.WaitForNextTickAsync(_lifetime.Token))
                ReportStatus();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { _completion.TrySetException(error); }
    }

    private void ReportStatus()
    {
        StatusChanged?.Invoke(new(
            _publishPeer?.connectionState.ToString().ToLowerInvariant() ?? "closed",
            _subscribePeer?.connectionState.ToString().ToLowerInvariant() ?? "closed",
            _relayOnly && _publishPeer?.connectionState == RTCPeerConnectionState.connected
                ? "relay" : null,
            _relayOnly && _subscribePeer?.connectionState == RTCPeerConnectionState.connected
                ? "relay" : null,
            Interlocked.Read(ref _audioPackets)));
    }

    private RTCPeerConnection CreatePeer(bool sendOnly, int receiveSlots)
    {
        var configuration = new RTCConfiguration
        {
            iceTransportPolicy = _relayOnly
                ? RTCIceTransportPolicy.relay
                : RTCIceTransportPolicy.all,
            iceServers = _access!.IceServers
                .SelectMany(server => server.Urls.Select(url => new RTCIceServer
                {
                    urls = url,
                    username = server.Username,
                    credential = server.Credential
                }))
                .ToList()
        };
        var peer = new RTCPeerConnection(configuration);
        if (sendOnly)
            peer.addTrack(new MediaStreamTrack(OpusFormat, MediaStreamStatusEnum.SendOnly));
        else
            for (var index = 0; index < receiveSlots; index++)
                peer.addTrack(new MediaStreamTrack(OpusFormat, MediaStreamStatusEnum.RecvOnly));
        return peer;
    }

    private static short[] Resample(short[] source, int sourceRate, int targetRate)
    {
        if (sourceRate <= 0 || sourceRate == targetRate) return source;
        var length = source.Length * targetRate / sourceRate;
        var result = new short[length];
        for (var index = 0; index < length; index++)
        {
            var sourceIndex = index * sourceRate / targetRate;
            result[index] = source[Math.Min(sourceIndex, source.Length - 1)];
        }
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_recorder is not null)
            {
                _recorder.Stop();
                _recorder.Dispose();
            }
            if (_publishClient is not null)
                await _publishClient.DeleteAsync(_access?.PublishToken);
            if (_subscribeClient is not null)
                await _subscribeClient.DeleteAsync(_access?.SubscribeToken);
        }
        finally
        {
            _publishPeer?.Dispose();
            _subscribePeer?.Dispose();
            _publishClient?.Dispose();
            _subscribeClient?.Dispose();
            _encoder.Dispose();
            _output.Dispose();
            _lifetime.Cancel();
            if (_monitor is not null) await _monitor;
            _lifetime.Dispose();
            _completion.TrySetResult();
        }
    }
}

internal sealed class PcmAudioOutput : IDisposable
{
    private readonly Process _process;
    private readonly object _gate = new();
    private bool _disposed;

    public PcmAudioOutput()
    {
        _process = Process.Start(new ProcessStartInfo("paplay")
        {
            ArgumentList =
            {
                "--raw", "--rate=48000", "--channels=1", "--format=s16le"
            },
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        }) ?? throw new InvalidOperationException("Cannot start PulseAudio playback.");
    }

    public void Write(short[] samples)
    {
        lock (_gate)
        {
            if (_disposed || _process.HasExited) return;
            Span<byte> bytes = stackalloc byte[samples.Length * 2];
            samples.AsSpan().CopyTo(
                System.Runtime.InteropServices.MemoryMarshal.Cast<byte, short>(bytes));
            _process.StandardInput.BaseStream.Write(bytes);
            _process.StandardInput.BaseStream.Flush();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        lock (_gate)
        {
            try { _process.StandardInput.Close(); }
            catch (InvalidOperationException) { }
        }
        if (!_process.HasExited && !_process.WaitForExit(2000))
            _process.Kill(entireProcessTree: true);
        _process.Dispose();
    }
}
