let connection;
let localStream;
let remoteStream;
let events = [];
let disposed = false;
let relayOnly = false;
let group;
let groupEvents = [];

function enqueue(value) {
    events.push(JSON.stringify(value));
}

function candidateSignal(candidate) {
    return {
        kind: "candidate",
        candidate: candidate.candidate,
        sdpMid: candidate.sdpMid ?? "",
        sdpMLineIndex: candidate.sdpMLineIndex
    };
}

function snapshot(video, target, slot = undefined) {
    if (!video?.videoWidth || !video?.videoHeight) return;
    const canvas = document.createElement("canvas");
    canvas.width = video.videoWidth > 640 ? 640 : video.videoWidth;
    canvas.height = Math.round(video.videoHeight * canvas.width / video.videoWidth);
    const context = canvas.getContext("2d");
    context.drawImage(video, 0, 0, canvas.width, canvas.height);
    const frame = { type: "frame", target, data: canvas.toDataURL("image/jpeg", 0.65).split(",")[1] };
    if (slot === undefined) enqueue(frame);
    else {
        frame.slot = slot;
        enqueueGroup(frame);
    }
}

function mediaElement(stream) {
    const video = document.createElement("video");
    video.autoplay = true;
    video.muted = true;
    video.playsInline = true;
    video.srcObject = stream;
    return video;
}

async function createOffer() {
    const offer = await connection.createOffer();
    await connection.setLocalDescription(offer);
    enqueue({ type: "signal", signal: { kind: "offer", sdp: offer.sdp } });
}

export async function start(commandJson) {
    dispose();
    disposed = false;
    events = [];
    const command = JSON.parse(commandJson);
    const configuration = command.configuration;
    relayOnly = configuration.relayOnly;
    const media = await navigator.mediaDevices.getUserMedia({
        audio: {
            echoCancellation: true,
            deviceId: configuration.microphone && configuration.microphone !== "default"
                ? { exact: configuration.microphone }
                : undefined
        },
        video: configuration.audioOnly ? false : {
            deviceId: configuration.camera && configuration.camera !== "default"
                ? { exact: configuration.camera }
                : undefined
        }
    });
    if (disposed) {
        media.getTracks().forEach(track => track.stop());
        return;
    }
    localStream = media;
    const localVideo = mediaElement(localStream);
    remoteStream = new MediaStream();
    const remoteVideo = mediaElement(remoteStream);
    remoteVideo.muted = false;
    connection = new RTCPeerConnection({
        iceServers: configuration.iceServers,
        iceTransportPolicy: relayOnly ? "relay" : "all"
    });
    for (const track of localStream.getTracks()) connection.addTrack(track, localStream);
    connection.ontrack = event => {
        event.streams[0].getTracks().forEach(track => remoteStream.addTrack(track));
        remoteVideo.srcObject = remoteStream;
    };
    connection.onicecandidate = event => {
        if (event.candidate) enqueue({ type: "signal", signal: candidateSignal(event.candidate) });
    };
    connection.onconnectionstatechange = () => reportStatus();
    connection.__postItMedia = { localVideo, remoteVideo, lastFrame: 0 };
    if (configuration.caller) await createOffer();
    reportStatus();
}

export function command(commandJson) {
    const command = JSON.parse(commandJson);
    if (!connection) throw new Error("Le média WebRTC du navigateur n'est pas démarré.");
    if (command.command !== "signal") throw new Error("Commande WebRTC navigateur inconnue.");
    void applySignal(command.signal);
}

async function applySignal(signal) {
    try {
        if (signal.kind === "candidate") {
            if (!signal.candidate) return;
            await connection.addIceCandidate({
                candidate: signal.candidate,
                sdpMid: signal.sdpMid || undefined,
                sdpMLineIndex: signal.sdpMLineIndex
            });
            return;
        }
        await connection.setRemoteDescription({ type: signal.kind, sdp: signal.sdp });
        if (signal.kind === "offer") {
            const answer = await connection.createAnswer();
            await connection.setLocalDescription(answer);
            enqueue({ type: "signal", signal: { kind: "answer", sdp: answer.sdp } });
        }
    } catch (error) {
        enqueue({ type: "error", message: error?.message ?? String(error) });
    }
}

async function reportStatus() {
    if (!connection) return;
    const stats = await connection.getStats();
    let audioPackets = 0;
    let videoFrames = 0;
    stats.forEach(value => {
        if (value.type === "inbound-rtp" && value.kind === "audio")
            audioPackets += value.packetsReceived ?? 0;
        if (value.type === "inbound-rtp" && value.kind === "video")
            videoFrames += value.framesDecoded ?? 0;
    });
    let localCandidateType = null;
    stats.forEach(value => {
        if (value.type === "candidate-pair" && value.state === "succeeded" && value.nominated) {
            const candidate = stats.get(value.localCandidateId);
            localCandidateType = candidate?.candidateType ?? null;
        }
    });
    enqueue({
        type: "status",
        status: {
            connectionState: connection.connectionState,
            localCandidateType,
            audioPackets,
            videoFrames,
            localVideoRendered: true,
            remoteVideoRendered: true
        }
    });
    const media = connection.__postItMedia;
    if (media && performance.now() - media.lastFrame > 200) {
        snapshot(media.localVideo, "local");
        snapshot(media.remoteVideo, "remote");
        media.lastFrame = performance.now();
    }
}

export function poll() {
    if (connection && !disposed) {
        const last = connection.__postItLastReport ?? 0;
        if (performance.now() - last > 1000) {
            connection.__postItLastReport = performance.now();
            void reportStatus();
        }
    }
    return events.shift() ?? "";
}

export function dispose() {
    disposed = true;
    localStream?.getTracks().forEach(track => track.stop());
    remoteStream?.getTracks().forEach(track => track.stop());
    connection?.close();
    connection = undefined;
    localStream = undefined;
    remoteStream = undefined;
    events.push(JSON.stringify({ type: "closed" }));
}

function enqueueGroup(value) {
    groupEvents.push(JSON.stringify(value));
}

function groupError(error) {
    enqueueGroup({ type: "error", message: error?.message ?? String(error) });
}

function rtcOptions(access) {
    return {
        iceServers: access.iceServers,
        iceTransportPolicy: access.iceServers.length > 0 &&
            access.iceServers.every(server => server.urls.every(url =>
                url.startsWith("turn:") || url.startsWith("turns:")))
            ? "relay"
            : "all"
    };
}

async function gatherIce(connection) {
    if (connection.iceGatheringState === "complete") return;
    await new Promise((resolve, reject) => {
        const timeout = setTimeout(() => reject(new Error("Collecte ICE SFU expirée.")), 30000);
        connection.addEventListener("icegatheringstatechange", () => {
            if (connection.iceGatheringState === "complete") {
                clearTimeout(timeout);
                resolve();
            }
        });
    });
}

async function postSdp(url, token, connection) {
    const offer = await connection.createOffer();
    await connection.setLocalDescription(offer);
    await gatherIce(connection);
    const response = await fetch(url, {
        method: "POST",
        headers: {
            "Authorization": `Bearer ${token}`,
            "Content-Type": "application/sdp"
        },
        body: connection.localDescription.sdp
    });
    if (!response.ok) throw new Error(`SFU HTTP ${response.status}`);
    await connection.setRemoteDescription({ type: "answer", sdp: await response.text() });
    return new URL(response.headers.get("Location"), url).toString();
}

async function connectionStatus(connection) {
    if (!connection) return { state: "closed", candidate: null, videoPackets: 0 };
    const stats = await connection.getStats();
    let candidate = null;
    let audioPackets = 0;
    let videoPackets = 0;
    stats.forEach(value => {
        if (value.type === "inbound-rtp" && value.kind === "audio")
            audioPackets += value.packetsReceived ?? 0;
        if (value.type === "inbound-rtp" && value.kind === "video")
            videoPackets += value.packetsReceived ?? 0;
        if (value.type === "candidate-pair" && value.state === "succeeded" && value.nominated) {
            candidate = stats.get(value.localCandidateId)?.candidateType ?? null;
        }
    });
    return { state: connection.connectionState, candidate, audioPackets, videoPackets };
}

async function reportGroupStatus() {
    if (!group) return;
    const publish = await connectionStatus(group.publish);
    const subscribe = await connectionStatus(group.subscribe);
    enqueueGroup({
        type: "status",
        status: {
            publishState: publish.state,
            subscribeState: subscribe.state,
            publishCandidateType: publish.candidate,
            subscribeCandidateType: subscribe.candidate,
            audioPackets: subscribe.audioPackets,
            videoPackets: subscribe.videoPackets
        }
    });
    if (group.videoEnabled) {
        snapshot(group.localVideoElement, "local", -1);
        group.videoElements.forEach((video, slot) => snapshot(video, "group-remote", slot));
    }
}

async function openGroupSubscription(access) {
    if (group?.subscribe) {
        group.subscribe.close();
        if (group.subscribeResource)
            await fetch(group.subscribeResource, {
                method: "DELETE",
                headers: { "Authorization": `Bearer ${group.subscribeToken}` }
            }).catch(() => {});
        group.audioElements.forEach(element => element.remove());
        group.audioElements = [];
        group.videoElements.forEach(element => element.remove());
        group.videoElements = [];
    }
    const connection = new RTCPeerConnection(rtcOptions(access));
    for (let slot = 0; slot < (group.receiveSlots ?? 8); slot++)
        connection.addTransceiver("audio", { direction: "recvonly" });
    const videoReceivers = group.videoEnabled
        ? Array.from({ length: group.receiveSlots ?? 8 },
            () => connection.addTransceiver("video", { direction: "recvonly" }))
        : [];
    connection.ontrack = event => {
        if (event.track.kind === "audio") {
            const audio = document.createElement("audio");
            audio.autoplay = true;
            audio.srcObject = new MediaStream([event.track]);
            audio.muted = group.muted;
            group.audioElements.push(audio);
            document.body.appendChild(audio);
            void audio.play().catch(groupError);
            return;
        }
        const slot = videoReceivers.indexOf(event.transceiver);
        if (slot < 0) return;
        const video = mediaElement(new MediaStream([event.track]));
        video.muted = true;
        video.style.display = "none";
        group.videoElements[slot] = video;
        document.body.appendChild(video);
        void video.play().catch(groupError);
    };
    connection.onconnectionstatechange = () => void reportGroupStatus().catch(groupError);
    group.subscribe = connection;
    group.subscribeToken = access.subscribeToken;
    group.subscribeResource = await postSdp(access.whepUrl, access.subscribeToken, connection);
    await reportGroupStatus();
}

export async function startGroup(configurationJson) {
    await disposeGroup();
    groupEvents = [];
    const configuration = JSON.parse(configurationJson);
    const access = configuration.access;
    const localStream = await navigator.mediaDevices.getUserMedia({
        audio: {
            echoCancellation: true,
            deviceId: configuration.microphone && configuration.microphone !== "default"
                ? { exact: configuration.microphone }
                : undefined
        },
        video: configuration.videoEnabled ? {
            width: { ideal: 640 },
            height: { ideal: 360 },
            frameRate: { ideal: 15, max: 24 },
            deviceId: configuration.camera && configuration.camera !== "default"
                ? { exact: configuration.camera }
                : undefined
        } : false
    });
    group = {
        localStream,
        publish: undefined,
        subscribe: undefined,
        publishResource: undefined,
        subscribeResource: undefined,
        publishToken: access.publishToken,
        subscribeToken: access.subscribeToken,
        receiveSlots: configuration.receiveSlots,
        audioElements: [],
        videoElements: [],
        localVideoElement: configuration.videoEnabled
            ? mediaElement(localStream)
            : undefined,
        videoEnabled: configuration.videoEnabled,
        muted: false,
        lastReport: 0
    };
    if (group.localVideoElement) {
        group.localVideoElement.style.display = "none";
        document.body.appendChild(group.localVideoElement);
        void group.localVideoElement.play().catch(groupError);
    }
    const publish = new RTCPeerConnection(rtcOptions(access));
    for (const track of localStream.getTracks()) publish.addTrack(track, localStream);
    publish.onconnectionstatechange = () => void reportGroupStatus().catch(groupError);
    group.publish = publish;
    group.publishResource = await postSdp(access.whipUrl, access.publishToken, publish);
    await openGroupSubscription(access);
    await reportGroupStatus();
}

export async function refreshGroupSubscription(accessJson) {
    if (!group) throw new Error("Le groupe SFU n'est pas démarré.");
    await openGroupSubscription(JSON.parse(accessJson));
}

export function setGroupMuted(muted) {
    if (!group) return;
    group.muted = muted;
    group.audioElements.forEach(element => element.muted = muted);
}

export function pollGroup() {
    if (group && performance.now() - group.lastReport > 1000) {
        group.lastReport = performance.now();
        void reportGroupStatus().catch(groupError);
    }
    return groupEvents.shift() ?? "";
}

export async function disposeGroup() {
    if (!group) return;
    const closing = group;
    group = undefined;
    closing.localStream.getTracks().forEach(track => track.stop());
    closing.publish?.close();
    closing.subscribe?.close();
    closing.audioElements.forEach(element => element.remove());
    closing.videoElements.forEach(element => element.remove());
    closing.localVideoElement?.remove();
    if (closing.publishResource)
        await fetch(closing.publishResource, {
            method: "DELETE",
            headers: { "Authorization": `Bearer ${closing.publishToken}` }
        }).catch(() => {});
    if (closing.subscribeResource)
        await fetch(closing.subscribeResource, {
            method: "DELETE",
            headers: { "Authorization": `Bearer ${closing.subscribeToken}` }
        }).catch(() => {});
    groupEvents.push(JSON.stringify({ type: "closed" }));
}
