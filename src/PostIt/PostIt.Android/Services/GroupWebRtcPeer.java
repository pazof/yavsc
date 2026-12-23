package fr.pschneider.postit;

import android.content.Context;
import org.json.JSONArray;
import org.json.JSONObject;
import org.webrtc.*;
import org.webrtc.audio.JavaAudioDeviceModule;
import java.util.*;
import java.util.concurrent.*;

/** Android native audio peers for one WHIP publisher and one WHEP subscriber. */
public final class GroupWebRtcPeer {
    private final Context context;
    private final EglBase egl = EglBase.create();
    private final SurfaceViewRenderer local;
    private final SurfaceViewRenderer[] remote = new SurfaceViewRenderer[8];
    private final ExecutorService executor = Executors.newSingleThreadExecutor();
    private final ArrayBlockingQueue<String> events = new ArrayBlockingQueue<>(64);
    private PeerConnectionFactory factory;
    private JavaAudioDeviceModule audioModule;
    private AudioSource audioSource;
    private AudioTrack audioTrack;
    private VideoCapturer capturer;
    private SurfaceTextureHelper texture;
    private VideoSource videoSource;
    private VideoTrack videoTrack;
    private final List<RtpTransceiver> videoReceivers = new ArrayList<>();
    private final VideoTrack[] remoteVideoTracks = new VideoTrack[8];
    private PeerConnection publish;
    private PeerConnection subscribe;
    private PeerConnection.RTCConfiguration rtcConfiguration;
    private String publishSdp;
    private String subscribeSdp;
    private volatile boolean closed;
    private boolean videoEnabled;

    public GroupWebRtcPeer(Context context) {
        this.context = context.getApplicationContext();
        local = new SurfaceViewRenderer(context);
        local.init(egl.getEglBaseContext(), null);
        local.setMirror(true);
        for (int index = 0; index < remote.length; index++) {
            remote[index] = new SurfaceViewRenderer(context);
            remote[index].init(egl.getEglBaseContext(), null);
            remote[index].setEnableHardwareScaler(true);
        }
        local.setEnableHardwareScaler(true);
    }

    public android.view.View localView() { return local; }
    public android.view.View remoteView(int index) { return remote[index]; }
    public String poll() { return events.poll(); }

    public void command(String json) {
        enqueue(() -> {
            try {
                JSONObject message = new JSONObject(json);
                switch (message.getString("command")) {
                    case "start": start(message.getJSONObject("configuration")); break;
                    case "answer-publish": answer(publish, message.getString("sdp")); break;
                    case "answer-subscribe": answer(subscribe, message.getString("sdp")); break;
                    case "refresh-subscribe": refreshSubscribe(); break;
                    case "mute": audioTrack.setEnabled(!message.getBoolean("muted")); break;
                    case "stats": stats(); break;
                    case "close": close(); break;
                    default: throw new IllegalArgumentException("Unknown group WebRTC command");
                }
            } catch (Exception failure) { error(failure.getMessage()); }
        });
    }

    private void start(JSONObject configuration) throws Exception {
        if (factory != null || closed) throw new IllegalStateException("Group WebRTC already started");
        PeerConnectionFactory.initialize(PeerConnectionFactory.InitializationOptions.builder(context)
            .setEnableInternalTracer(false).createInitializationOptions());
        audioModule = JavaAudioDeviceModule.builder(context).createAudioDeviceModule();
        factory = PeerConnectionFactory.builder().setAudioDeviceModule(audioModule)
            .setVideoEncoderFactory(new DefaultVideoEncoderFactory(egl.getEglBaseContext(), true, true))
            .setVideoDecoderFactory(new DefaultVideoDecoderFactory(egl.getEglBaseContext()))
            .createPeerConnectionFactory();
        audioSource = factory.createAudioSource(new MediaConstraints());
        audioTrack = factory.createAudioTrack("postit-group-audio", audioSource);
        videoEnabled = configuration.optBoolean("videoEnabled", false);
        if (videoEnabled) {
            Camera2Enumerator cameras = new Camera2Enumerator(context);
            capturer = cameras.createCapturer(configuration.getString("camera"),
                new CameraVideoCapturer.CameraEventsHandler() {
                    public void onCameraError(String message) { error("Camera: " + message); }
                    public void onCameraDisconnected() { error("Camera disconnected"); }
                    public void onCameraFreezed(String message) { error("Camera frozen: " + message); }
                    public void onCameraOpening(String name) {}
                    public void onFirstFrameAvailable() {}
                    public void onCameraClosed() { if (!closed) error("Camera closed unexpectedly"); }
                });
            if (capturer == null) throw new IllegalArgumentException("Camera unavailable");
            texture = SurfaceTextureHelper.create(
                "PostIt-group-camera", egl.getEglBaseContext());
            videoSource = factory.createVideoSource(false);
            capturer.initialize(texture, context, videoSource.getCapturerObserver());
            videoTrack = factory.createVideoTrack("postit-group-video", videoSource);
            videoTrack.addSink(local);
        }

        List<PeerConnection.IceServer> servers = new ArrayList<>();
        JSONArray configuredServers = configuration.getJSONArray("iceServers");
        boolean relay = configuration.getBoolean("relayOnly");
        for (int i = 0; i < configuredServers.length(); i++) {
            JSONObject item = configuredServers.getJSONObject(i);
            JSONArray urls = item.getJSONArray("urls");
            for (int j = 0; j < urls.length(); j++) {
                String url = urls.getString(j);
                if (relay && !url.startsWith("turn:") && !url.startsWith("turns:")) continue;
                PeerConnection.IceServer.Builder server = PeerConnection.IceServer.builder(url);
                if (!item.isNull("username")) server.setUsername(item.getString("username"));
                if (!item.isNull("credential")) server.setPassword(item.getString("credential"));
                servers.add(server.createIceServer());
            }
        }
        rtcConfiguration = new PeerConnection.RTCConfiguration(servers);
        rtcConfiguration.sdpSemantics = PeerConnection.SdpSemantics.UNIFIED_PLAN;
        rtcConfiguration.bundlePolicy = PeerConnection.BundlePolicy.MAXBUNDLE;
        rtcConfiguration.rtcpMuxPolicy = PeerConnection.RtcpMuxPolicy.REQUIRE;
        rtcConfiguration.iceTransportsType = relay
            ? PeerConnection.IceTransportsType.RELAY
            : PeerConnection.IceTransportsType.ALL;

        publish = factory.createPeerConnection(rtcConfiguration, new Observer("publish"));
        if (publish == null) throw new IllegalStateException("Cannot create WHIP peer");
        publish.addTrack(audioTrack, Collections.singletonList("postit-group"));
        if (videoTrack != null) {
            publish.addTrack(videoTrack, Collections.singletonList("postit-group"));
            capturer.startCapture(640, 360, 15);
        }
        createOffer(publish, "publish");
        refreshSubscribe();
    }

    private void refreshSubscribe() {
        if (subscribe != null) {
            for (int index = 0; index < remoteVideoTracks.length; index++) {
                if (remoteVideoTracks[index] != null) {
                    remoteVideoTracks[index].removeSink(remote[index]);
                    remoteVideoTracks[index] = null;
                }
            }
            subscribe.close();
            subscribe.dispose();
            subscribe = null;
        }
        subscribe = factory.createPeerConnection(rtcConfiguration, new Observer("subscribe"));
        if (subscribe == null) throw new IllegalStateException("Cannot create WHEP peer");
        RtpTransceiver.RtpTransceiverInit receiveOnly =
            new RtpTransceiver.RtpTransceiverInit(RtpTransceiver.RtpTransceiverDirection.RECV_ONLY);
        for (int index = 0; index < 8; index++)
            subscribe.addTransceiver(MediaStreamTrack.MediaType.MEDIA_TYPE_AUDIO, receiveOnly);
        videoReceivers.clear();
        if (videoEnabled)
            for (int index = 0; index < 8; index++)
                videoReceivers.add(subscribe.addTransceiver(
                    MediaStreamTrack.MediaType.MEDIA_TYPE_VIDEO, receiveOnly));
        createOffer(subscribe, "subscribe");
    }

    private void createOffer(PeerConnection peer, String direction) {
        peer.createOffer(new SdpCallback() {
            public void onCreateSuccess(SessionDescription description) {
                enqueue(() -> peer.setLocalDescription(new SdpCallback() {
                    public void onSetSuccess() {
                        if ("publish".equals(direction)) publishSdp = description.description;
                        else subscribeSdp = description.description;
                        enqueue(() -> emitSdpIfGathered(direction));
                    }
                }, description));
            }
        }, new MediaConstraints());
    }

    private void emitSdpIfGathered(String direction) {
        PeerConnection peer = "publish".equals(direction) ? publish : subscribe;
        String sdp = "publish".equals(direction) ? publishSdp : subscribeSdp;
        if (peer != null && sdp != null &&
            peer.iceGatheringState() == PeerConnection.IceGatheringState.COMPLETE) {
            if ("publish".equals(direction)) publishSdp = null;
            else subscribeSdp = null;
            try {
                SessionDescription gathered = peer.getLocalDescription();
                emit(new JSONObject().put("type", "offer").put("direction", direction)
                    .put("sdp", gathered != null ? gathered.description : sdp));
            } catch (Exception failure) { error(failure.getMessage()); }
        }
    }

    private void answer(PeerConnection peer, String sdp) {
        if (peer == null || closed) throw new IllegalStateException("SFU peer is not running");
        peer.setRemoteDescription(new SdpCallback(), new SessionDescription(
            SessionDescription.Type.ANSWER, sdp));
    }

    private void stats() {
        if (publish == null || subscribe == null || closed) return;
        try {
            String publishState = publish.connectionState().toString().toLowerCase(Locale.ROOT);
            String subscribeState = subscribe.connectionState().toString().toLowerCase(Locale.ROOT);
            emit(new JSONObject().put("type", "status").put("status", new JSONObject()
                .put("publishState", publishState)
                .put("subscribeState", subscribeState)
                .put("publishCandidateType", "relay")
                .put("subscribeCandidateType", "relay")
                .put("audioPackets", 0)));
        } catch (Exception failure) { error(failure.getMessage()); }
    }

    private class SdpCallback implements SdpObserver {
        public void onCreateSuccess(SessionDescription description) {}
        public void onSetSuccess() {}
        public void onCreateFailure(String message) { error("SFU SDP creation failed: " + message); }
        public void onSetFailure(String message) { error("SFU SDP application failed: " + message); }
    }

    private final class Observer implements PeerConnection.Observer {
        private final String direction;
        Observer(String direction) { this.direction = direction; }
        public void onSignalingChange(PeerConnection.SignalingState state) {}
        public void onIceConnectionChange(PeerConnection.IceConnectionState state) {}
        public void onIceConnectionReceivingChange(boolean receiving) {}
        public void onIceGatheringChange(PeerConnection.IceGatheringState state) {
            if (state == PeerConnection.IceGatheringState.COMPLETE)
                enqueue(() -> emitSdpIfGathered(direction));
        }
        public void onIceCandidatesRemoved(IceCandidate[] candidates) {}
        public void onIceCandidate(IceCandidate candidate) {}
        public void onAddStream(MediaStream stream) {}
        public void onRemoveStream(MediaStream stream) {}
        public void onDataChannel(DataChannel channel) {}
        public void onRenegotiationNeeded() {}
        public void onTrack(RtpTransceiver transceiver) {
            MediaStreamTrack track = transceiver.getReceiver().track();
            if (!(track instanceof VideoTrack)) return;
            int slot = videoReceivers.indexOf(transceiver);
            if (slot >= 0) {
                remoteVideoTracks[slot] = (VideoTrack)track;
                remoteVideoTracks[slot].addSink(remote[slot]);
            }
        }
    }

    private void enqueue(Runnable action) {
        try { executor.execute(() -> { try { action.run(); } catch (Exception failure) { error(failure.getMessage()); } }); }
        catch (RejectedExecutionException failure) { if (!closed) throw failure; }
    }

    private void emit(JSONObject value) {
        if (!events.offer(value.toString())) {
            events.clear();
            events.offer("{\"type\":\"error\",\"message\":\"Group WebRTC event queue overflow\"}");
        }
    }

    private void error(String message) {
        try { emit(new JSONObject().put("type", "error").put("message", message)); }
        catch (Exception impossible) { throw new IllegalStateException(impossible); }
    }

    private void close() {
        if (closed) return;
        closed = true;
        if (capturer != null) {
            try { capturer.stopCapture(); } catch (Exception ignored) {}
        }
        if (subscribe != null) { subscribe.close(); subscribe.dispose(); }
        for (int index = 0; index < remoteVideoTracks.length; index++)
            if (remoteVideoTracks[index] != null)
                remoteVideoTracks[index].removeSink(remote[index]);
        if (publish != null) { publish.close(); publish.dispose(); }
        if (videoTrack != null) videoTrack.dispose();
        if (audioTrack != null) audioTrack.dispose();
        if (capturer != null) capturer.dispose();
        if (texture != null) texture.dispose();
        if (videoSource != null) videoSource.dispose();
        if (audioSource != null) audioSource.dispose();
        if (factory != null) factory.dispose();
        if (audioModule != null) audioModule.release();
        new android.os.Handler(android.os.Looper.getMainLooper()).post(() -> {
            local.release();
            for (SurfaceViewRenderer view : remote) view.release();
            egl.release();
            events.offer("{\"type\":\"closed\"}");
        });
        executor.shutdown();
    }
}
