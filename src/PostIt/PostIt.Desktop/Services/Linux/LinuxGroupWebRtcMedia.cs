using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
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
    private long _videoPackets;
    private Task? _monitor;
    private readonly Image _localVideo = new();
    private readonly GroupWebRtcRemoteVideo[] _remoteVideos =
        Enumerable.Range(0, 8)
            .Select(slot => new GroupWebRtcRemoteVideo(slot, new Image()))
            .ToArray();
    private FfmpegVideoPublisher? _videoPublisher;
    private FfmpegVideoReceiver[] _videoReceivers = [];

    public event Action<GroupWebRtcMediaStatus>? StatusChanged;
    public Task Completion => _completion.Task;
    public Control LocalVideo => _localVideo;
    public IReadOnlyList<GroupWebRtcRemoteVideo> RemoteVideos => _remoteVideos;

    public async Task StartAsync(
        GroupWebRtcMediaConfiguration configuration, CancellationToken ct)
    {
        if (_publishPeer is not null)
            throw new InvalidOperationException("Group WebRTC already started.");
        _access = configuration.Access;
        _relayOnly = configuration.Access.IceServers.Length > 0 &&
            configuration.Access.IceServers.SelectMany(server => server.Urls)
                .All(WebRtcPrivacy.IsTurn);
        if (configuration.VideoEnabled)
        {
            _videoPublisher = new FfmpegVideoPublisher(configuration.Camera, DisplayFrame);
            _videoReceivers = Enumerable.Range(0, configuration.ReceiveSlots)
                .Select(slot => new FfmpegVideoReceiver(slot, DisplayFrame))
                .ToArray();
        }
        _publishPeer = CreatePeer(sendOnly: true, configuration.ReceiveSlots);
        _subscribePeer = CreatePeer(sendOnly: false, configuration.ReceiveSlots);
        _subscribePeer.OnRtpPacketReceivedByIndex += OnRtpPacket;
        if (configuration.VideoEnabled)
        {
            _videoPublisher!.Start(packet => SendVideoPacket(_publishPeer, packet));
            foreach (var receiver in _videoReceivers) receiver.Start();
        }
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
        _subscribePeer.OnRtpPacketReceivedByIndex += OnRtpPacket;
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

    private void OnRtpPacket(
        int index, System.Net.IPEndPoint endpoint, SDPMediaTypesEnum media, RTPPacket packet)
    {
        if (media == SDPMediaTypesEnum.audio)
        {
            Interlocked.Increment(ref _audioPackets);
            try
            {
                var pcm = _encoder.DecodeAudio(packet.Payload, OpusFormat);
                if (pcm.Length > 0) _output.Write(pcm);
            }
            catch (InvalidOperationException)
            {
            }
            return;
        }
        if (media == SDPMediaTypesEnum.video && index >= 0 && index < _videoReceivers.Length)
        {
            Interlocked.Increment(ref _videoPackets);
            _videoReceivers[index].Write(packet);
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
            Interlocked.Read(ref _audioPackets),
            Interlocked.Read(ref _videoPackets)));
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
        {
            peer.addTrack(new MediaStreamTrack(OpusFormat, MediaStreamStatusEnum.SendOnly));
            if (_access != null && _videoPublisher is not null)
                peer.addTrack(new MediaStreamTrack(
                    new VideoFormat(VideoCodecsEnum.VP8, 96), MediaStreamStatusEnum.SendOnly));
        }
        else
        {
            for (var index = 0; index < receiveSlots; index++)
                peer.addTrack(new MediaStreamTrack(OpusFormat, MediaStreamStatusEnum.RecvOnly));
            if (_access != null && _videoPublisher is not null)
                for (var index = 0; index < receiveSlots; index++)
                    peer.addTrack(new MediaStreamTrack(
                        new VideoFormat(VideoCodecsEnum.VP8, 96), MediaStreamStatusEnum.RecvOnly));
        }
        return peer;
    }

    private void SendVideoPacket(RTCPeerConnection? peer, RTPPacket packet)
    {
        if (peer is null || peer.connectionState != RTCPeerConnectionState.connected) return;
        try
        {
            peer.SendRtpRaw(SDPMediaTypesEnum.video, packet.Payload,
                packet.Header.Timestamp, packet.Header.MarkerBit,
                96, packet.Header.SequenceNumber);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private void DisplayFrame(int slot, byte[] imageBytes)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            using var stream = new MemoryStream(imageBytes, writable: false);
            var bitmap = new Bitmap(stream);
            var image = slot < 0 ? _localVideo :
                (Image)_remoteVideos[slot].View;
            if (image.Source is Bitmap previous) previous.Dispose();
            image.Source = bitmap;
        });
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
            _videoPublisher?.Dispose();
            foreach (var receiver in _videoReceivers) receiver.Dispose();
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

    internal sealed class FfmpegVideoPublisher : IDisposable
    {
        private readonly UdpClient _udp = new(AddressFamily.InterNetwork);
        private readonly Process _ffmpeg;
        private readonly Action<int, byte[]> _display;
        private readonly CancellationTokenSource _lifetime = new();
        private Action<RTPPacket>? _send;
        private bool _disposed;

        public FfmpegVideoPublisher(string camera, Action<int, byte[]> display)
        {
            _display = display;
            _udp.Client.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
            _ffmpeg = System.Diagnostics.Process.Start(new ProcessStartInfo("ffmpeg")
            {
                ArgumentList =
                {
                    "-loglevel", "error", "-fflags", "nobuffer",
                    "-f", "v4l2", "-framerate", "15",
                    "-video_size", "640x360", "-i", camera,
                    "-filter_complex", "[0:v]split=2[out][preview]",
                    "-map", "[out]", "-c:v", "libvpx", "-deadline", "realtime",
                    "-cpu-used", "8", "-b:v", "500k", "-g", "30",
                    "-payload_type", "96", "-f", "rtp", $"rtp://127.0.0.1:{port}",
                    "-map", "[preview]", "-vf", "fps=5", "-f", "image2pipe",
                    "-vcodec", "mjpeg", "-q:v", "6", "pipe:1"
                },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Cannot start FFmpeg camera capture.");
        }

        public void Start(Action<RTPPacket> send)
        {
            _send = send;
            _ = ReceiveRtpAsync();
            _ = FfmpegVideo.ReadImagesAsync(
                _ffmpeg.StandardOutput.BaseStream,
                bytes => _display(-1, bytes),
                _lifetime.Token);
        }

        private async Task ReceiveRtpAsync()
        {
            try
            {
                while (!_lifetime.IsCancellationRequested)
                {
                    var result = await _udp.ReceiveAsync(_lifetime.Token);
                    var packet = new RTPPacket(result.Buffer);
                    _send?.Invoke(packet);
                }
            }
            catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _udp.Dispose();
            if (!_ffmpeg.HasExited) _ffmpeg.Kill(entireProcessTree: true);
            _ffmpeg.Dispose();
            _lifetime.Dispose();
        }
    }

    internal sealed class FfmpegVideoReceiver : IDisposable
    {
        private readonly UdpClient _udp = new(AddressFamily.InterNetwork);
        private readonly Process _ffmpeg;
        private readonly int _port;
        private readonly CancellationTokenSource _lifetime = new();
        private readonly Task _reader;
        private readonly string _sdpPath;
        private bool _disposed;

        public FfmpegVideoReceiver(int slot, Action<int, byte[]> display)
        {
            using (var reservation = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
                _port = ((IPEndPoint)reservation.Client.LocalEndPoint!).Port;
            _sdpPath = Path.Combine(
                Path.GetTempPath(), $"postit-sfu-video-{Guid.NewGuid():N}.sdp");
            File.WriteAllText(_sdpPath,
                "v=0\r\n" +
                "o=- 0 0 IN IP4 127.0.0.1\r\n" +
                "s=PostIt\r\n" +
                "c=IN IP4 127.0.0.1\r\n" +
                "t=0 0\r\n" +
                $"m=video {_port} RTP/AVP 96\r\n" +
                "a=rtpmap:96 VP8/90000\r\n");
            _ffmpeg = System.Diagnostics.Process.Start(new ProcessStartInfo("ffmpeg")
            {
                ArgumentList =
                {
                    "-loglevel", "error", "-protocol_whitelist", "file,udp,rtp",
                    "-i", _sdpPath, "-an", "-vf", "fps=10",
                    "-f", "image2pipe", "-vcodec", "mjpeg", "-q:v", "6", "pipe:1"
                },
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            }) ?? throw new InvalidOperationException("Cannot start FFmpeg video decoder.");
            _reader = FfmpegVideo.ReadImagesAsync(
                _ffmpeg.StandardOutput.BaseStream,
                bytes => display(slot, bytes),
                _lifetime.Token);
        }

        public void Start() { }

        public void Write(RTPPacket packet) =>
            _udp.Send(packet.GetBytes(), new IPEndPoint(IPAddress.Loopback, _port));

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _udp.Dispose();
            if (!_ffmpeg.HasExited) _ffmpeg.Kill(entireProcessTree: true);
            _ffmpeg.Dispose();
            File.Delete(_sdpPath);
            _lifetime.Dispose();
        }
    }

    internal static class FfmpegVideo
    {
        public static async Task ReadImagesAsync(
            Stream stream, Action<byte[]> image, CancellationToken ct)
        {
            var buffer = new byte[8192];
            var jpeg = new List<byte>(65536);
            var previous = -1;
            while (true)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(), ct);
                if (read == 0) return;
                for (var index = 0; index < read; index++)
                {
                    var value = buffer[index];
                    jpeg.Add(value);
                    if (previous == 0xff && value == 0xd9)
                    {
                        image(jpeg.ToArray());
                        jpeg.Clear();
                    }
                    previous = value;
                    if (jpeg.Count > 1024 * 1024)
                        jpeg.Clear();
                }
            }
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
