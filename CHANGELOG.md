
# Changelog

## [1.0.8-rc41] - unstable

### Added

* [PostIt/Video] Open any supported video from the server-side personal file space in the replay editor. The generic `VideoEditorViewModel` derives the title from the relative filename, starts with an empty mark/range plan, discovers duration from LibVLC, and streams the existing `/files/{login}/{path}` resource through verified byte ranges without requiring a file id; the podcast-specific editor inherits the same editing surface and keeps save/publish persistence. An owner can open video editing for any ended podcast with media, including an audio-only live and an older replay whose original segments were purged; a missing private source is initialized on demand instead of being treated as an MP4 retry.

* [PostIt/Live] Start an immediate broadcast from "Control live" without preparing a planned podcast first. A user-editable default title (`Direct`) is persisted in `PodcastDefaultTitle`, shown on the live page, and used when creating the spontaneous broadcast. A microphone with no selected camera enables the Start action and automatically takes the audio-only capture path.

* [PostIt/Calls] Add group call invitations and participant state across SignalR, PostIt room multi-selection, Desktop, Android, and a Browser WebRTC adapter. Group sessions keep one accepted device per account, enforce relay-only policy per participant, and leave SFU media publishing behind an explicit configuration gate.

* [PostIt/SFU] Activate group audio through a self-hosted .NET SIPSorcery sidecar using WHIP/WHEP, short scoped JWT access, relay-only TURN policy, and Browser, Android, and Linux Desktop media adapters. Add optional Compose deployment, health checks, cleanup limits, and focused SFU/security regressions.

* [PostIt/SFU] Add VP8 group video with stable participant slots, multi-track SFU forwarding, participant tiles in PostIt, Browser and Android camera capture, and a C# Linux bridge driven by FFmpeg.

* [Yavsc/Deployment] Add opt-in Yavsc.Sfu publication, systemd unit and `sfu.*` nginx generation to `contrib/Makefile`, with required URL/origin/secret validation before production installation.

### Changed

* [Yavsc/Files] Address personal files and estimate/query attachments by their relative path instead of `UploadedFile` ids. Upload/list no longer create or expose personal-file rows, and the obsolete ID join tables are removed in favor of persisted path lists.

* [Build] Migrate the repository solution from `yavsc.sln` to the .NET solution XML format `yavsc.slnx`, and update VS Code solution selection accordingly.

### Fixed

* [PostIt/Video] Render edit marks directly on the replay timeline overlay on Desktop and Android, keep that overlay visible in the editor, and restart a completed replay from zero instead of leaving the Play control unable to replay it.

* [PostIt/Browser] Restore the Podcasts menu and route browser playback to the web catalogue, while keeping unsupported native capture and video editing disabled.

* [Yavsc/Deployment] Source `.production.env` directly inside systemd unit generation so quoted SMTP, API-key and SFU secrets are not interpolated into malformed shell assignments.

* [Yavsc/Deployment] Make `contrib/Makefile` production-only, remove the preproduction service/domain prefixes, and validate/export the SFU secret without shell interpolation so generated systemd units support quoted and metacharacter-containing secrets. Distinguish a missing `SFU_SHARED_SECRET` from one shorter than 32 characters.

* [Tests] Make the root `make test` target run `dotnet clean` on `src/PostIt/PostIt/PostIt.csproj` in the requested configuration, then execute the six test projects sequentially. This avoids selecting the Android application as a test module and clears stale Avalonia XAML resources before the PostIt tests. Pin only `PostIt.Tests` to xUnit 3.2.2, the version range required by Avalonia Headless, and skip unavailable xUnit report extensions for that one runner.

## [1.0.8-rc40] - unstable

### Added

* [Podcasts/Audio] Add audio-only live broadcasts in PostIt: desktop and Android capture only the microphone, replace the camera with the owner's avatar presentation, and keep live/replay identity (login and full name) visible in PostIt and Yavsc.Org. The mode is persisted for planned and immediate broadcasts, exposed to the web catalogue and announcements, and backed by the `PodcastAudioOnly` database migration.

* [PostIt/Podcasts] Split live preparation, device/OBS broadcasting, and replay browsing into dedicated navigable pages and ViewModels while retaining shared state and capture lifecycle.

### Fixed

* [PostIt/Podcasts] Convert Linux microphone device identifiers such as `default` to a valid `pulse://` LibVLC MRL for audio-only desktop broadcasts, avoiding the `MRL 'default'` startup failure.

* [Yavsc.Org/Tests] Serialize OIDC seed tests with the shared Yavsc server collection to prevent parallel fixture environment interference.

* [Yavsc/Deployment] Install Org, API, and Blogs into isolated `$APPDIR/{org,api,blogs}` directories and regenerate their systemd units during reinstallation, preventing shared dependency overwrites.

* [Yavsc.Org/Debug] Build the backend before launching the VS Code debugger, preventing cached missing-assembly failures after target-framework or package transitions.

* [Tests] Update the Makefile xUnit reporters for xUnit 4.0.4 and propagate failing test exit codes.

### Changed

## [1.0.8-rc39] - unstable

* [PostIt/Release] Discover signed Android APKs independently of the target framework and replace existing release assets, making Forgejo release reruns reliable.


### Fixed

* the login mandatory default Url

## [1.0.8-rc38] - unstable

### Added

* [Yavsc/Blogs] Renforce la protection des pièces jointes de billets : les URLs sous `/files/{auteur}/blogs/{postId}` héritent désormais de l'autorisation de lecture du billet, et les réponses liste/détail/création exposent dans `BlogPostDto.Attachments` les références, chemins, tailles et types MIME des fichiers enregistrés.

* [PostIt/Android] Port the replay draft editor to Android: the page stacks the mark and range panel under the native video in portrait, the native replay seek bar previews the dragged position (latest position only, at most every 60 ms, shared `ReplayControlsState`), and mark thumbnails are copied from the native surface with `PixelCopy` through the new `IVideoFrameCapture`, since the LibVLC snapshot cannot read hardware-decoded output.

* [Podcasts] Publish named marks as replay chapters: the draft stores optional mark titles (`Chapters`, at most 120 characters, a title's time is also a mark, titles of removed marks are dropped). Publication converts their times to the published timeline, embeds them in the MP4 with an FFmpeg stream copy (titles only go through an escaped metadata file) and exposes them in `PodcastResponse.Chapters`. The PostIt editor names marks, and the PostIt replay player and the web podcasts page list the chapters as buttons that seek the replay.

* [PostIt/Podcasts] Add the desktop replay draft editor: from the refinement panel, the owner plays the private draft source, steps frame by frame, adds marks at the current time (Ctrl+M) with local thumbnails, picks start and end marks to remove ranges, restores ranges, then saves with the read revision (a conflict keeps local edits and asks for a reload) or publishes after saving pending edits. `ReplayEditPlan` moves to `Yavsc.Abstract` so the editor merges and validates ranges like the server.

* [PostIt/Podcasts] Add the refined replay options and owner controls to the podcasts page: opt into refinement and choose the originals retention (0–365 days) for planned and immediate lives, see the draft state and originals deadline, publish the draft unchanged, and delete the originals after publication with confirmation. Playback now prefers the published MP4, lets the owner play unpublished originals, and tells other viewers the replay is being finalized instead of failing.

* [Yavsc.Api.Client/Podcasts] Add the refined replay client: create a live with `RefineReplay` and `RetentionDays`, save and publish drafts, delete published originals, and read the owner-only draft source by bounded, verified byte ranges. `PodcastReplayMediaInput` can stream the draft source for the upcoming PostIt editor.

* [Yavsc.Server/Podcasts] Apply the retention of refined replays: `RetentionDays` (0–365, default 7; migration `PodcastReplayRetention` adds `LiveFlow.RetentionDays`) sets `OriginalsExpireAt` from the end of the live, or from publication with 0 days. The replay worker then deletes the segments, source and draft of published emissions (`OriginalsDeleted`, the MP4 stays playable but no longer re-editable) and deletes emissions never published by the deadline, marking their flow deleted. The owner can purge published originals early with `DELETE podcasts/{id}/originals`. The web catalogue keeps showing the published MP4 after the purge.

* [Yavsc.Server/Podcasts] Add the private replay draft for emissions opted into refinement (`RefineReplay`, ignored for OBS; migration `PodcastRefineReplay` adds `LiveFlow.RefineReplay`). After the live, or after an interruption, the segments are remuxed into an owner-only `source.mp4` draft (`Preparing`, `Ready`, `Publishing`, `Failed`); the owner saves revisioned marks and removed ranges (`PUT podcasts/{id}/draft`, 409 on stale revision, marks inside removed ranges dropped), streams the source (`GET/HEAD podcasts/{id}/draft/source.mp4`) and queues an idempotent publication (`POST podcasts/{id}/draft/publish`). The worker renders or copies the source within quota and atomically replaces `replay.mp4`, keeping the previous replay on failure; re-edition is supported. Until publication, playlist and segments return 403 to other users, drafts are hidden from listeners, and the web catalogue shows "Replay en préparation". The FFmpeg editor now detects audio itself and keeps the last range open to the real end of the media.

* [Yavsc.Server/Podcasts] Add the frame-accurate replay editing prototype: `ReplayEditPlan` turns removed ranges into kept ranges (merge, clamp, reject empty, out-of-range, total or excessive removals) and `FfmpegPodcastReplayEditor` renders them with one accurate-seek FFmpeg input per range, `concat` and H.264/AAC re-encoding. Share the FFmpeg runner with the replay remuxer. Tests check exact kept frames, audio/video durations, faststart and quota on synthetic sources with and without a start offset; the editor is not wired to the API yet.

* [PostIt/Podcasts] Preview the replay frame while dragging the desktop position slider, coalescing seek requests to the latest position. A native LibVLC test checks frame-accurate paused seeking on a synthetic video; the video edition document records the prototype result.

* [Docs/Podcasts] Add the video edition design document: optional author-only replay refinement (marks, frame-accurate cuts, chapters, timed overlays, re-edition and retention), live credits and overlays, end postponement and server-side "Direct interrompu" handling. Desktop first; OBS broadcasts are out of scope.

* [PostIt/Calls] Allow direct SRTP calls without a camera on Linux and Android by transmitting the user's avatar as repeating video with microphone audio through the existing LibVLC H.264/AAC pipeline. Announce transport-specific support, retain video reception and address-disclosure consent, and capture only microphone audio on Android in avatar mode. Add avatar lifecycle, UI, signaling and real IPv4/IPv6 media regressions; document validation and remaining Android device testing.

* [PostIt/Chat] Add audio-only WebRTC calls on Linux and Android with the user's avatar as a static image, microphone-only capture, dedicated navigation and capability-aware invitations. Keep direct SRTP audio-video only; add signaling, UI and Linux native-media regressions.

* [PostIt/Chat] Filter video invitations and private messages by announced per-connection preferences, stop affected calls when preferences change, and prepare mode-aware audio signaling. Audio-only calls and static images are not implemented yet; legacy clients without preferences remain reachable.

* [PostIt/Chat] Persist audio, audio-video and private-message contact preferences and announce them to ChatHub on connection and reconnection. Add the audio-only call display contract; filtering contacts and audio-only media are not implemented yet.

### Fixed

* [PostIt/Android] Add a non-Play-Store update flow: Yavsc.Api exposes the newest compatible stable or insider Forgejo release, PostIt checks it at startup, and an opt-in installer downloads the architecture-specific signed APK. Release builds now stamp the tag into Android display/version metadata and compute a monotonic `versionCode`.

* [PostIt/Browser] Repli sur l'archive WASM native `Onigwrap` fournie par
  le paquet lorsque .NET 11 expose une version Emscripten sans binaire
  correspondant, afin que la cible `net11.0-browser` puisse être liée.

* [PostIt/Blogs] Restore the dedicated blog article editor: bind the editable Markdown document and LiveMarkdown preview to the same source, initialize editor ViewModels with the active API client and settings, persist Save, and highlight it while the draft has modifications.

* [PostIt/Browser] Initialize root navigation before attaching the browser view, and handle roots already attached to the visual tree. Prevent a successful login from closing the authentication modal onto an empty screen; cover immediate attachment and the OIDC login transition with a UI regression.

* [Yavsc.Api/Tests] Preserve the shared SQLite schema while resetting API integration-test data, preventing hosted workers from observing missing `LiveFlow` tables during test-host shutdown.

* [PostIt/Blogs] Keep a newly created post readable when its creation response temporarily omits author details, and include the author in server-side create/detail payloads so relative resource URLs can be resolved after save.

* [PostIt/Capture] Automatically upload finalized screen recordings as `video/mp4` to `Mes fichiers / screencast`, streaming the multipart file from disk and retaining the local copy if the upload fails.

* [PostIt/Capture] Decode the PipeWire node identifier from the ScreenCast portal `streams` array of `(node id, properties)` structures, let the user choose a full screen, a window or the portal picker, and mux system audio from the default output monitor into the H.264/AAC MP4. Stop GStreamer with SIGINT so the muxer receives EOS and writes a valid `moov` atom.

* [PostIt.Tests] Run every Avalonia UI test in the shared `AvaloniaUiCollection` fixture: replace `[AvaloniaFact]`/`[AvaloniaTheory]` and direct `GetOrStartForAssembly` dispatches, which started a second headless session alongside the fixture's and could hang `PodcastBroadcasterTests`, with `ui.RunAsync` (new synchronous overload). Update contact-preference assertions in `MessagingSessionTests` for the audio-only capabilities the Linux desktop announces.

* [PostIt/Podcasts] Reuse the replay playback controls for live video on desktop and Android, remove the duplicate play/pause button, and retain seeking only for replays. Report resume failures and cover playback controls with targeted tests.

* [PostIt] Restore selectable error notification messages and update blog and rendez-vous tests for the current layouts and address editor.

* [PostIt] Set a custom OpenStreetMap User-Agent for the address editor map tiles to satisfy the OSM tile usage policy.

## [1.0.8-rc37] - unstable

### Added

* [PostIt] Replace the persistent status bar with a global notification service using ephemeral toasts for info/success and dismissible modal alerts for warnings/errors.

* [PostIt] Refactor rendez-vous address editing around a dedicated physical-address view model and a dedicated address editor page so the map remains usable without a ScrollViewer and the main command form stays compact on small screens.

* [PostIt/Administration] Rechercher les utilisateurs côté serveur par login ou nom, par pages de 25 résultats maximum avec navigation précédente/suivante.

* [PostIt] Telemetry

## [1.0.8-rc36] - unstable

### Added

* [PostIt/Authentication] Remove the persistent session status bar to recover small-screen space. Restore cached sessions silently and launch OIDC login automatically at startup when restoration fails. Keep proactive renewal and transient-failure retries; display a blocking, scrollable authentication modal on login failure, logout, expired/revoked sessions or a final authenticated 401, with login, registration and password recovery on the configured authority. Move settings, About and logout to the Home menu, preserve the current page during recovery, and cover startup, renewal, account URLs, focus and compact layouts.

* [Resources/Notifications] Persist private user alerts when net resource consumption crosses 50%, 75%, 90%, 95% or 99% of the personal limit, atomically with accounting. Report only the highest threshold crossed per update and rearm after credits or released storage lower consumption. Keep notification consultation and dismissal accessible at quota without consuming resources; no email or live push is sent.

* [Yavsc.Api] Preserve `application/problem+json` for resource-usage relief errors instead of overriding it with a JSON-only Produces attribute; document success/error media types in OpenAPI and verify error payloads. Restore the haircut and grouped-haircut commands removed from the test seed while retaining its three catalog prestations, with repeated-reset coverage.

* [Yavsc.Api/Tests] Reset the anchored shared SQLite in-memory database by dropping and recreating its tables before seeding, avoiding duplicate user emails across tests. Restore foreign-key enforcement after cleanup and cover repeated resets with a regression test; leave PostgreSQL cleanup unchanged.

* [Yavsc/Tests] Apply the class-level `Category=non-reg` trait to all test classes in Yavsc.Org.Tests, Yavsc.Api.Tests, Yavsc.Blogs.Tests and Yavsc.Server.Tests, including inherited tests, while preserving existing traits. Remove the empty Services class.

* [PostIt/Tests] Add an xUnit collection fixture owning a headless UI session and its thread, with shared window creation, layout, closing and binding cleanup even after failures. Migrate the subscription page binding test as a pilot; retain per-dispatch application isolation and the parallelism guard during coexistence with legacy headless tests.

* [PostIt/Tests] Disable parallel execution of test collections sharing the Avalonia runtime and static platform state, preventing cross-thread headless initialization and test-case cleanup failures when UI and ordinary tests run together.

* [PostIt/Calls] Move WebRTC and direct SRTP controls out of the text chat into a dedicated call page, opened for a selected room member or an incoming invitation. Include resolved room-member names in chat snapshots for call targeting, without replacing internal connection identifiers. Preserve the call when leaving the chat for that page and hang up when leaving the call page.

* [PostIt/Contacts] Add a Contacts page listing circle members and their associated circles, with duplicate members merged. Presence and calling contacts outside a shared chat room are not yet implemented.

* [PostIt/Calls] Restore the direct IPv4/IPv6 VLC/SRTP call panel alongside WebRTC on supported platforms, route invitations to the matching transport, and retain explicit IP disclosure consent and server privacy policy. Add transport routing and lifecycle regressions.

* [PostIt/Administration] Add an administrator-only consumption relief page reachable from Administration: select a user at their limit, preview and confirm an arbitrary point erasure up to current consumption. Protect the quota-exempt API with the Administrator policy, serialize adjustments with accounting, reject stale confirmations, preserve technical counters and disk quotas, and audit the actor. Add API, service, client and responsive-page regressions.

* [PostIt] Upgrade Avalonia to 12.1.6 and align the headless and native Skia test rendering packages.

* [PostIt/Calls] Replace the chat's direct VLC/SRTP call panel with native WebRTC on Android and Linux: official libwebrtc/Camera2 and GStreamer webrtcbin, existing consent/SignalR signaling, ICE/STUN/coturn, and fail-closed relay-only IP masking. Cancel pending startup and release media on hangup, navigation, interruption and backgrounding. Add privacy/lifecycle, real Linux media/rendering and debug Android interoperability regressions, coturn deployment instructions and a protected-server-secret configuration example.

* [PostIt/PayPal] Add a native subscription page reachable from Home, profile and About: load server-priced Discovery/Premium offers, prepare or resume checkout with the current bearer session, open only PayPal for approval, reconcile confirmed payments and balances, and cancel with confirmation. Add quota-exempt bearer-only endpoints on Yavsc.Org, sharing checkout/cancellation logic with the existing web flow, and regression coverage. Browser return never confirms payment.

## [1.0.8-rc35] - unstable

### Added

* [Resource usage] Let users with the `Administrator` role continue making requests after reaching their consumption quota, while still recording their usage.

* [PostIt.Android/Podcasts] Add an optional persisted background blur for camera preview and broadcasting. Run the bundled PPHumanSeg model locally with ONNX Runtime and composite with OpenGL before encoding; preserve the unfiltered pipeline for calls and OBS.

* [Podcasts/OBS/PostIt] Replace the MediaMTX relay with direct encrypted SRT ingestion managed by [FFmpeg.NET](https://github.com/cmxl/FFmpeg.NET). Reserve bounded UDP listeners on activation, display a secret SRT URL with an empty OBS stream-key field, start on received media, preserve revocation/expiry/quotas and authenticated replay, and invalidate in-memory activations after restart. Remove relay configuration and its authentication endpoint; update deployment, privacy and real-media regressions. Use separate request connections to the shared SQLite test database for reliable concurrent podcast requests.

* [Podcasts/OBS/PostIt] Add opt-in MediaMTX RTMPS ingestion for programmed emissions, activated explicitly from PostIt with one-time scoped, expiring and revocable keys. Start on publisher connection, remux H.264/AAC into the existing authenticated segments and MP4 replay workflow, bound concurrency/duration/buffering, enforce consumption and effective disk quotas, account storage with deletion refunds, and report owner-only ingest errors. Add relay configuration, installation instructions and real synthetic RTMP/RTMPS-to-replay regressions, including active revocation.

* [Yavsc/PostIt/Privacy] Close and pseudonymize withdrawn accounts, cancel PayPal subscriptions before confirming withdrawal, erase managed personal files, avatars and podcasts, and reject old sessions across hosts. Purge eligible technical payment residues one year after effective withdrawal automatically and through a confirmed administrator-only PostIt action; preserve accounting records separately. Clarify the privacy policy, recipients, third-party integrations, withdrawal failures and deployment responsibilities. Make the unique email constraint mutable to support pseudonymization without deleting accounting identities.

* [Yavsc/API/Blogs/PostIt] Refund tracked storage points when personal files are deleted or replaced, and when generated PDFs are replaced. Persist per-file accounting receipts, preserve them on rename, reject refunds for untracked legacy files, and allow deletion at the consumption limit without refunding API/CPU/transfer costs. Update CGU and installation instructions.

* [Yavsc/PostIt/PayPal] Add monthly Découverte (EUR 1 excluding VAT) and Premium (EUR 2 excluding VAT) resource subscriptions, charged at EUR 1.20 / EUR 2.40 including 20% VAT. Confirmed monthly PayPal payments erase up to one / three default quotas, carry two thirds of unused monthly credit without expiry, and preserve historical counters. Add persistent idempotent payment credits, refund reconciliation, authenticated Web subscription/cancellation pages, verified REST webhooks, PostIt links and balances, migration and updated CGU.
* [Yavsc/PostIt/Subscriptions] Align new users' free quota with the existing 500 MiB database default; grant twice that standard quota for Discovery (1,000 MiB) and five times for Premium (2,500 MiB) during confirmed paid monthly periods, including their remainder after cancellation. Restore the user's base quota after expiry or refund without deleting files, refuse uploads beyond available space before writing, and expose the effective quota in profile and usage responses.
* [PostIt/API/Blogs/Yavsc.Org] Compute cumulative resource consumption in configurable points per API call, recorded CPU second, MiB transferred and MiB added to storage, with backend-defined defaults, a default 1,000-point limit and per-user overrides. Serialize accounting and known-cost admission across PostgreSQL hosts, count streamed HTTP bodies, reject further consuming operations with HTTP 429, and check personal uploads before writing. Keep usage/session access available, display the indicator and balance in PostIt, and publish linked CGU explaining the rule and after-measurement enforcement.
* [PostIt.Android] Embed managed assemblies in APKs by default, including Debug builds launched outside the Makefile, to prevent the native startup abort "No assemblies found" when fast-deployment files are absent.
* [PostIt] Remove the redundant "Post detail" heading and its grid row from the blog editor, including the compact layout.
* [PostIt/Android] Combine system-bar/cutout safe-area insets with actual keyboard overlap at the root, instead of replacing Avalonia's automatic safe-area padding with keyboard-only padding. Preserve the toolbar, session banner, attachments and status controls; place article details beside the editor during landscape keyboard input. Only on Android, temporarily hide the title input while editing in compact mode with the keyboard open, restoring it on keyboard closure or focus change without modifying the draft. Verify visible controls outside native system bars, at least three editor lines and the editor's bottom above IME insets.
* [PostIt/Android] Remove the outer blog-page scroll container so the editor, reader and list retain bounded viewports. Keep the editing caret visible after the keyboard resizes the editor; request the native keyboard on a touch tap, not a scroll gesture, without cycling focus or replacing the selection. Add headless regressions and a debug-only device check using a local synthetic article.
* [PostIt.Android] Fix the crash when starting a podcast broadcast with camera preview active: detach preview callbacks using the retained surface holder, before deferred native-view destruction, without accessing an already disposed SurfaceView. Add a device regression covering preview teardown followed by local capture.
* [PostIt.Android] Keep the screen awake during foreground video playback and release it on pause, stop, completion, error or video teardown. Add a persisted, default-off podcast option to keep the screen awake during camera preview/live capture; release on capture end and allow normal sleep in the background without changing the broadcast service. Include native LibVLC libraries when building with a single runtime identifier (including physical ARM64 phones).
* [PostIt/Podcasts] Preview the selected camera before starting a live broadcast, without creating an emission, encoding files or opening the microphone. Release preview on stop, navigation, logout and Android backgrounding, and before starting the actual broadcast. Correct Android portrait orientation for rear and front cameras: subtract the sensor rotation already carried by Camera2's SurfaceTexture matrix, reversing the remaining rotation when that matrix mirrors the front camera (it was turned 90° or upside down); track display changes for both preview and encoded frames, preserving aspect ratio and fixed live stream dimensions.
* [PostIt] Schedule silent OIDC renewal independently of API traffic and SignalR reconnects, while the app is active or background chat is enabled. Derive the wait from the access-token expiration minus the existing 60-second safety margin instead of polling; recalculate after token rotation, login/logout, activity and preference changes. Persist rotated tokens and serialize with request-driven renewal/logout. Run the same maintenance in headless Android chat; background execution and absolute refresh-token lifetime remain subject to Android/identity-provider limits.
* [PostIt.Android] Request Android's battery optimization exemption when explicitly saving settings with background chat enabled, only if not already exempt. Keep automatic settings saves and reconnects free of prompts; refusal does not disable SignalR.
* [PostIt.Android] Add an opt-in ordinary background service for the existing SignalR ChatHub connection, without a permanent notification; show native alerts only for received messages/events and attempt restart after phone startup where Android permits it. Reuse one process-wide connection between service, pages and calls, restore locally remembered rooms per account/host and clean up on opt-out/logout. No Firebase, Google push configuration or server push migration; explain background-data/battery settings and Android execution limits.
* [PostIt/Calls] Support direct IPv6 SRTP calls using global, ULA and loopback addresses, shared endpoint validation, IPv6 UDP sockets and bracketed reception URLs. Exclude scoped/link-local, multicast, unspecified and IPv4-mapped addresses; verify real bidirectional IPv6 audio/video, wrong-key rejection and port lifecycle with LibVLC.
* [PostIt/Calls] Allow directly assigned public IPv4 addresses for direct SRTP calls, alongside LAN/VPN and loopback addresses. Share unicast validation between interface discovery, media and server signaling; continue rejecting unspecified, link-local, multicast, reserved and IPv6 addresses. Keep explicit address-disclosure consent and no automatic NAT traversal.
* [PostIt] Update bundled settings with the default podcast title, camera/microphone preferences and French language selection.
* [Performers] Allow performer profiles without a business registration for amateur use; keep activities available while disabling estimate issuance and new invoicing in the UI and server APIs.

## [1.0.8-rc34] - unstable

### Added

* [PostIt] Share podcast camera/microphone preferences with chat-room calls and persist the selected LAN/VPN address. Restore only currently available network addresses without remembering address-disclosure consent; require an explicit microphone choice for calls when podcasts use no microphone.
* [PostIt] Remember detected podcast cameras/microphones, selected devices (including no microphone) and the default title in user settings; restore them when reopening the page and report persistence failures.
* [Podcasts] Reuse persisted LiveFlow entities to prepare, edit and delete emissions from PostIt with a title, scheduled start and estimated duration. Keep start/stop manual and plans private; optionally publish presentation-only announcements on Yavsc.Org without opening anonymous playback. Preserve broadcast identifiers, legacy recordings and authenticated HLS/MP4 access; add a scheduling migration and lifecycle/privacy regressions.
* [PostIt/API/Yavsc.Org] Expose the private PayPal recipient setting in PostIt's performer editor and authenticated profile API; validate addresses, allow disabling with an empty value and preserve the setting for older clients. Make Web donation settings discoverable from the performer profile and podcast catalogue.
* [API] Initialize the required address field when creating a performer profile so a first configuration can be saved.
* [Yavsc.Org] Add an authenticated Razor podcast catalogue with same-origin API-backed HLS/MP4 playback and replay byte-range support. Reuse Site.ApiUrl and the authority's signing credentials to issue short-lived user tokens, without a separate OAuth client or PodcastWeb configuration. Distinguish an empty catalogue from API/configuration failures.
* [Yavsc.Org] Integrate direct PayPal donations to performers: self-service recipient settings, Yavsc donation pages/history, server-verified checkout and capture, antiforgery/concurrency protection, and validated IPN reconciliation. Reuse the existing merchant settings and persist donation receipts in a dedicated migration; keep uncertain and pending payments distinct from completed donations.
* [PostIt] Open the Yavsc.Org podcast catalogue in the browser instead of the authenticated API playlist; preserve embedded playback and external blog-video links.
* [PostIt.Android/Desktop] Extend LAN/VPN SRTP calls to Android 8+ using the existing front-camera/microphone Podcast capture, rotated native preview and embedded LibVLC remote video, without libwebrtc or new dependencies. Pass the live MediaRecorder pipe directly to the shared SRTP engine without HLS files or transcoding; add a call-specific foreground notification, stop on backgrounding, and allow incoming callers to configure devices before acceptance. Use separate RTP/RTCP UDP ports to avoid a diagnosed Android VLC `rtcp-mux` SDP-generation crash. Add debug-only physical camera/SRTP checks and shared control/pipe-input regressions; Internet/TURN/group calls remain outside this transport.

* [PostIt.Desktop/API] Add opt-in Linux LAN/VPN peer calls through the existing ChatHub, reusing Podcast LibVLC camera/microphone capture and H.264/AAC encoding with direct SRTP instead of HLS. Add consent, embedded local/remote video, hangup/interruption cleanup, private IPv4 validation and per-direction ephemeral keys over HTTPS-only signaling. Reject IP-masking accounts rather than silently bypassing TURN; keep this transport disabled by default and separate from the future Internet/group-call design. Test real bidirectional encrypted audio/video, wrong-key rejection, preview output, signaling and UI lifecycle; physical camera/two-machine rendering remains to validate.
* [PostIt/API] Begin Android/Linux call integration on the existing authenticated ChatHub: typed invitation, single-device consent, bounded SDP/ICE exchange and hangup; derive relay policy from account preferences and issue temporary coturn credentials. Attach the shared PostIt signaling client to the chat connection, end calls on disconnect/room departure/privacy activation, and add targeted regression tests. Calls remain disabled by default; native media adapters and Android/Linux end-to-end validation are not implemented yet.
* [PostIt] Clarify reuse of the existing ChatHub for call signaling and document the inconclusive Android native WebRTC experiment; discard the isolated laboratory without changing production chat or media behavior.
* [PostIt/API] Persist the account-level `HideIpAddressInCalls` preference (default false), expose it through the authenticated profile API and PostIt profile editor, and preserve it when older clients omit it. Prepare future TURN-only calls without enabling media transport yet.
* [PostIt] Show a local live capture preview on Android and Desktop without opening a second camera or reading back uploaded segments. Share Android's oriented EGL frames with an aspect-preserving preview surface; duplicate Desktop LibVLC output without local microphone playback.
* [Podcasts] Prepare authenticated, seekable MP4 replays for new and existing Completed broadcasts using server-side FFmpeg stream copy and faststart. Retain MPEG-TS, account for both copies in the owner quota, recover preparation after restarts, and expose owner-only retries plus GET/HEAD byte-range playback.
* [PostIt] Add Android/Desktop native video overlays for MP4 replay position, duration, seeking and play/pause, with three-second auto-hide. Use bounded authenticated range input with token refresh; preserve MPEG-TS live/interrupted playback.

## [1.0.8-rc33] - unstable

### Added

### Changed

### Fixed

* [PostIt.Android] Avoid applying camera sensor rotation twice: account for the rotation already included in Camera2's SurfaceTexture matrix before rotating encoder input, while retaining portrait output dimensions.
* [PostIt.Android] Fix zero-second camera captures after adding OpenGL rotation: align Camera2 timestamps with the recorder's monotonic clock, preserve frame intervals, ignore duplicate frames and start camera requests only after the encoder is ready. Add a real Camera2/microphone regression check for segment duration and H.264/AAC tracks.
* [PostIt.Android] Keep the `VideoLAN.LibVLC.Android` JNI/native bindings alive in Release builds with a ProGuard rule set so the bundled `libvlc`/`libc++_shared` libraries are not stripped.
* [PostIt.Android] Rotate camera frames before H.264 encoding using an OpenGL surface, based on sensor orientation, lens facing and display rotation at capture start. Portrait captures swap the encoded dimensions; live MPEG-TS/HLS and replays no longer depend on an ineffective MP4-only orientation hint. Restore compilation by reading display orientation from the activity rather than the capture service.

## [1.0.8-rc32] - unstable

### Added

### Changed

### Fixed

* Performer notification audience
* [PostIt.Android] Upgrade `VideoLAN.LibVLC.Android` to 3.7.0-beta to resolve the runtime `failed to load libc++_shared.so` problem on 16 KiB-page Android devices and document the native-library compatibility requirement.

## [1.0.8-rc31] - unstable

### Added

* [Yavsc.Org] Permalien public de podcasts performer avec jeton a durée
  limitée, page Razor de presentation et bandeau de prospection vers
  l'inscription Yavsc et le téléchargement de PostIt.

### Changed

### Fixed

* Podcast availability from Android
* avoid NRE in MailSender on rdv query notifications
* Android emulator smoke test skipped in CI because Calabash instrumentation signature mismatches the target APK on hosted runners

## [1.0.8-rc30] - unstable

### Added

### Changed

### Fixed

* Podcast availability from Android

## [1.0.8-rc29] - unstable

### Added

* [PostIt.Android] Lecture des podcasts directs et replays dans la page
  video partagée avec le desktop : surface LibVLC native Android et moteur
  embarque, transport authentifie commun et contrôles uniques. Liberation
  du lecteur en arrière-plan ; réouverture du flux au retour dans l'application.

* [PostIt.Android] Emission depuis la camera et le microphone Android
  (Android 8 minimum), encodage H.264/AAC natif et segmentation MPEG-TS
  sur images clés. Interface, envoi authentifie, retries et finalisation
  du replay partages avec le desktop. Service de premier plan avec
  notification d'arrêt et maintien de la capture en arrière-plan.

### Changed

* [PostIt] Mise a jour d'Avalonia vers 12.1.4.

### Fixed

* [Yavsc.Api, Yavsc.Server] Une demande de rendez-vous ne provoque plus
  d'erreur 500 (NullReferenceException dans MailSender) : l'API lie
  désormais la section Smtp, le modèle appsettings-api fournit Site.Owner
  et Smtp, et un envoi sans configuration mail complete est journalise
  puis ignore.


## [1.0.8-rc28] - unstable

### Added

* [Yavsc.Api, Yavsc.Server, Yavsc.Api.Client] Creation explicite et
  idempotente d'une facture depuis un devis doublement signe, avec lignes,
  total et parties figes. Historique des encaissements hors ligne attestes
  par le prestataire et des transactions PayPal vérifiées cote serveur ;
  references uniques, cumul atomique et protection contre les écritures
  concurrentes. Routes documentées, client HTTP et migration associes.

* [Yavsc.Abstract, Yavsc.Server] Modèle de solde des commandes facturables :
  montants dus et payes persistants, reste a payer et états non paye,
  partiellement paye ou acquitte. L'acquittement depend des montants,
  et non du seul statut PayPal ; migration sans montant historique invente.

* [PostIt.Desktop, Yavsc.Api] Podcasts en direct avec replay HLS conserve :
  capture camera et microphone par LibVLC (H.264/AAC, segments MPEG-TS),
  envoi ordonne et idempotent, catalogue et lecture authentifiée dans PostIt.
  L'auteur peut terminer ou supprimer ses emissions ; stockage prive sur
  disque, quotas dédiés et conservation des segments reçus apres interruption.

### Changed

### Fixed

* [Facturation] Les commandes facturées et leur devis ne peuvent plus être
  supprimes via les routes de commande usuelles. Les additions distinguent
  montant verse, solde restant et acquittement ; les anciennes routes de
  generation exigent une facture établie depuis un devis signe.

## [1.0.8-rc27] - unstable

### Added

* [PostIt.Desktop] Installeur NSIS Windows x64 par utilisateur, sans
  elevation : publication autonome, raccourci du menu Démarrer,
  protocole `postit://` pour la connexion et désinstallation via Windows.
  Instructions de generation ajoutées dans `INSTALL.md`.

* [PostIt, Yavsc.Api] Portage des outils des contrôleurs web
  d’administration : tableau de bord, rôles et affectations, clients OIDC
  (paramètres, collections et secrets), scopes API et modèles de courriels.
  Le dernier administrateur ne peut pas être exclu ; les suppressions et
  rotations de secrets demandent une confirmation dans PostIt.
* [Yavsc.Api] Routes `api/v1/administration`, DTO dédiés, client
  `AdministrationApiClient` et documentation OpenAPI protégée en développement.
  Les secrets OIDC sont hachés en SHA-256 et seule leur création restitue
  la valeur en clair, sans cache.
* [PostIt, Yavsc.Api] Export et import JSON transactionnel des données
  métier des comptes, billets et activités. Les comptes sont transférés
  sans mots de passe, jetons, confirmations ou rôles ; les contrôles
  d’accès des billets sont conservés et leurs références sont validées.

* [PostIt] Service `CameraStreamer` (préliminaire) : détection des
  périphériques de capture vidéo (DirectShow sous Windows via le paquet
  `DirectShowLib`, `/dev/video*` sous Linux) et création d'un média
  LibVLC de capture pour le périphérique choisi.

### Changed

* [PostIt] Une seule page Administration regroupe les utilisateurs et
  leurs usages, avec le détail d’usage de l’utilisateur sélectionné.
  L’accès depuis l’accueil et sa commande sont désormais réservés au rôle `Administrator`,
  vérifié via le profil du backend. « Mon profil » conserve la gestion
  du compte et accueille l’usage personnel, sans consulter les usages globaux.
* [Yavsc.Api] Les listes d’utilisateurs et d’usages globaux sont désormais
  réservées au rôle `Administrator`, comme les autres outils d’administration.

* [PostIt] La page des blogs passe en deux colonnes lorsque la largeur de
  la fenêtre atteint sa hauteur : billet à gauche, recherche, commandes et
  liste à droite, avec séparateur vertical redimensionnable. La disposition
  verticale revient en portrait sans perdre le brouillon ; la barre de
  navigation est plus compacte en mode large et conserve le bouton Retour.

### Fixed

* [Yavsc.Server] Reception WebSocket historique : correction du tampon
  reutilise, suppression de la file non synchronisee et liberation des
  connexions. Les podcasts utilisent desormais une ingestion HTTP bornee.

* [PostIt.Android] Restauration de la pile de navigation lors de la
  recréation de l'activité après suspension : nouvelles pages liées aux
  mêmes modèles de vue, sans plus de procès.
* [PostIt] Le changement de disposition de la page des blogs est différé
  sur le thread UI, évitant l'exception « Visual was invalidated during
  the render pass » au redimensionnement.
* [PostIt] Le bouton d'enregistrement des billets reflète les modifications
  non sauvegardées et réinitialise son surlignage après sauvegarde, sans
  fermer l'éditeur ni perdre la sélection.

## [1.0.8-rc26] - unstable

### Added

* [PostIt] Vue de lecture des billets par défaut, avec titre, auteur,
  date et contenu Markdown défilant ; l'édition et la création restent
  accessibles par des actions explicites, sans perdre le brouillon en
  passant de la lecture à l'édition.
* [PostIt] Résolution des liens et images relatifs depuis
  `<autorité Yavsc.Org>/files/<login auteur>/`, reconnaissance des fichiers
  utilisateur sur cette origine et détection du type MIME par HTTP.
* [PostIt] Page vidéo dédiée utilisant LibVLCSharp.Avalonia sur desktop,
  avec lecture/pause, libération du lecteur à la fermeture et accès au
  navigateur en cas d'indisponibilité de LibVLC. Les autres fichiers et
  les vidéos sur mobile/navigateur s'ouvrent dans le navigateur système.
* [Yavsc.Api] Contrôleur `DismissClicksApiController` (déplacé depuis
  Yavsc.Org) exposant des DTO `DismissedNotification` :
  `GET api/v1/dismiss`, `POST api/v1/dismiss/click/{notificationId}`
  (idempotent, 404 si la notification n'existe pas) et
  `DELETE api/v1/dismiss/click/{notificationId}` ; authentification requise.
* [Yavsc.Api.Client] `NotificationsApiClient.DismissAsync`,
  `GetDismissedAsync` et `RestoreAsync`.
* [PostIt] Bouton de fermeture sur chaque notification de l'accueil
  qui la démet auprès de Yavsc.Api pour un utilisateur connecté, ou la
  masque localement sans appel API pour un visiteur non connecté
  (jusqu'au prochain rechargement des notifications).

### Changed

* L'administration est maintenant restreinte aux emails configurés dans les paramétres applicatifs de Yavsc.Org (`appsettings-org.json`)
* [Yavsc.Org] L'API `api/v1/dimiss` est supprimée ; le site web démet ses
  notifications via `POST /Home/DismissNotification/{id}` (base pour un
  utilisateur connecté, session pour un visiteur anonyme).

## [1.0.8-rc25] - unstable

### Added

* [Yavsc.Api] Notification du performer à la création d'un rendez-vous
  depuis PostIt, selon ses préférences de contact, sans supprimer l'envoi Org.
* [Yavsc.Api][Yavsc.Server] Notification du performer à la signature
  client d'un devis (JSON ou image), enregistrée pour l'accueil PostIt
  et transmise par e-mail et SignalR.
* [Yavsc.Api] Nouveau point d'entrée `GET /api/v1/notifications/me`
  pour exposer les notifications publiques et ciblées à PostIt sur la
  Home page ; les notifications d'administration restent filtrées.
* [PostIt] Affichage des notifications sur la page d'accueil, avec
  actualisation, indicateur de chargement et message d'erreur. Les
  notifications publiques sont accessibles sans connexion et la liste
  est rechargée lors d'un changement de session.

### Changed

* [PostIt] Insertion des liens de fichiers dès leur ajout au brouillon ;
  les liens provisoires des nouveaux billets sont résolus au premier
  enregistrement. Save conserve l'édition ouverte et est mis en valeur
  lorsque le titre, le corps ou les pièces jointes sont modifiés.

* [Projet] Instructions Copilot persistantes : mise à jour du changelog
  par défaut à chaque commit, avec justification explicite des exceptions.

### Fixed

* [PostIt.Tests] Les tests du bandeau de session utilisent le bandeau
  réellement monté dans la fenêtre headless, au lieu d'un contrôle détaché.
  Les fenêtres sont fermées après chaque test et les quatre boutons
  de navigation sont vérifiés.

* [PostIt] Les liens Markdown des pièces jointes utilisent désormais
  le même filtre de nom que l'upload serveur, avant l'encodage URL.
  Le libellé conserve le nom original, notamment ses accents.

* [Yavsc.Abstract][Yavsc.Blogs] Encodage des caractères non supportés
  dans les noms de fichiers téléversés avec `_` au lieu de `#`, pour
  éviter les fragments d'URL et permettre le téléchargement via les
  fichiers statiques, notamment pour les noms accentués.

* [Yavsc.Api][Yavsc.Blogs] Les appels API et la bande passante sont
  désormais enregistrés côté serveur pour les requêtes authentifiées :
  le middleware de télémétrie est maintenant branché après
  l'authentification, ce qui permet de comptabiliser `ApiCalls` et
  `BandwidthMb` au lieu d'enregistrer des zéros.

## [1.0.8-rc24] - unstable

### Added

* [PostIt] Reconnection automatique aux salons de discussion au reconnect

### Changed

* [PostIt] La liste des billets et l'éditeur Markdown se partagent
  l'espace disponible et défilent séparément ; un séparateur permet
  de redimensionner les deux zones.

### Fixed

* [PostIt] Défilement des articles longs en édition et en aperçu :
  suppression de la limite de hauteur qui masquait le contenu Markdown
  et du défilement imbriqué autour d'AvaloniaEdit. Six tests headless
  couvrent les barres automatiques, le redimensionnement et le
  défilement indépendant de la liste.

## [1.0.8-rc23] - unstable

### Added

* [PostIt] Badge « Publié » à côté du titre des billets publiés dans la
  liste, mis à jour lors de la publication ou du retour en brouillon.
* [PostIt] Gestion native du compte inspirée de `/Manage` : modification
  du nom d'utilisateur, du nom complet et de l'adresse, téléversement
  d'avatar, confirmation e-mail, préférence de courriel mensuel,
  création ou changement de mot de passe et activation/désactivation
  de l'authentification à deux facteurs.
* [PostIt][Yavsc.Api] Sélection d'un agenda Google, gestion séparée des
  comptes bancaires, dissociation des connexions externes et suppression
  du compte avec confirmation du nom d'utilisateur.
* [PostIt] Configuration du profil professionnel et des activités,
  navigation vers les cercles et les publications depuis le compte.
* [PostIt][Yavsc.Api] Administration des utilisateurs avec recherche
  dans les métadonnées du profil et consultation de la consommation
  de ressources.
* [Yavsc.Server][Yavsc.Api][Yavsc.Blogs] Suivi de la consommation de
  ressources, API de synthèse et migration `ResourceUsageRecords`.
* [Tests] Couverture des parcours profil et professionnel, de l'API de
  consommation de ressources et du renouvellement des jetons :
  rotation à usage unique, appels simultanés, réponses 401 concurrentes
  et rejet d'un jeton de renouvellement révoqué.

### Changed

* [PostIt] Réorganisation de la page de compte en sections de profil,
  sécurité et préférences ; actions de modification désactivées tant
  que le profil n'est pas chargé ou qu'une opération est en cours.
* [PostIt] Utilisation de `PlaceholderText` à la place de `Watermark`
  dans les pages de profil et de configuration professionnelle.
* [Yavsc.Api] `GET account/me` renvoie le DTO partagé attendu par
  PostIt, avec l'état de sécurité, les connexions externes, les comptes
  bancaires et les compteurs du compte.

### Fixed

* [PostIt/OIDC] Rétablit une politique durable pour le client `postit`
  (`offline_access`, jetons JWT, expiration glissante et durée absolue
  d'un an) et évite le doublon de notification d'erreur lors du rejet
  d'un ancien refresh token pendant une reconnexion réussie.
* [Yavsc.Api] Enregistrement des services ASP.NET Identity et des stores
  EF nécessaires à `UserManager<ApplicationUser>` : leur absence
  empêchait l'activation du contrôleur de compte et provoquait une 500.
* [Yavsc.Api] Chargement du profil : réponse adaptée lorsqu'un jeton
  ne contient pas d'identifiant utilisateur ou que le compte n'existe
  plus, au lieu d'une exception serveur.
* [PostIt] Synchronisation de tous les chemins de renouvellement des
  jetons, y compris après une 401 et au démarrage : les appels
  concurrents ne réutilisent plus le même `refresh_token`. Un rejet
  `invalid_grant` efface la session et invite à se reconnecter.
* [PostIt] Effacement des informations obsolètes après un échec de
  rechargement du profil et normalisation des valeurs de calendrier
  lors de la sauvegarde.
* [PostIt][Yavsc.Api] Préservation de l'identité du profil professionnel
  lors de son enregistrement.
* [Yavsc.Api] Les coordonnées bancaires ne sont plus modifiées à partir
  d'un résumé agrégé : opérations dédiées avec contrôle de propriété
  et validation de longueur des champs.

### Known limitations

* [PostIt] L'ajout d'un nouveau fournisseur OAuth et la gestion des
  crédits ne sont pas encore disponibles dans l'interface native.

## [1.0.8-rc22] - unstable

### Fixed

User experience login into PostIt

## [1.0.8-rc21] - unstable

### Fixed

User experience editing the blog article.

## [1.0.8-rc20] - unstable

Chat SignalR fonctionnel de bout en bout (connexion, salons multiples,
envoi/réception de messages), enregistreur audio et localisation dans
PostIt, intégration Live.Avalonia démarrée, et reverse-proxy nginx
apprêté pour WebSocket.

### Added

* [PostIt] Interface de chat : page `ChatPage` (connexion au hub,
  saisie du nom de salon, liste des messages et des membres présents),
  entrée depuis la page d'accueil.
* [PostIt] Envoi de messages dans un salon joint : DTO `ChatMessage`
  (Name/Room/Message) pour l'événement `ReceiveMessage`, saisie avec
  envoi sur `Enter`, commande inactive tant qu'aucune salle n'est en
  focus (le hub refuse l'envoi hors salon, `LabNoJoinNoSend`).
* [PostIt] Modèle multi-salles côté client : `JoinedRooms`,
  `SelectedRoom` (salle en focus), messages et utilisateurs indexés par
  salle (`FocusedMessages`/`FocusedUsers`), ComboBox de choix de la
  salle active ; un `Join` sur une salle déjà jointe ne fait que
  changer le focus.
* [PostIt] Enregistreur audio (`AudioRecorder`, interface
  `IPCMProcessor`) et ressources de localisation
  (`Resources.{resx,en-EN,pt-PT}`).
* [PostIt][WIP] Début d'intégration Live.Avalonia (preview XAML à
  chaud ; encore KO).
* [contrib] Bloc `location /chathub` dans `template.vhost` : upgrade
  WebSocket (`Upgrade`/`Connection`), `proxy_read_timeout 3600s` et
  `proxy_buffering off` — sans quoi la connexion SignalR tombait au
  premier silence ou l'upgrade échouait derrière nginx.

### Changed

* [PostIt] `StatusNotice` déplacé de `Models` vers `ViewModels` et
  enrichi d'une commande d'action optionnelle (`CheckCommand` +
  `CheckCommandLabel`, interface `IWithLabel`) : le bandeau de statut
  propose désormais l'action contextuelle (Connecter / Déconnecter /
  Reconnecter / Vérifier la connexion).
* [PostIt] `ChatViewModel` suit le cycle de vie complet de la
  connexion : handlers `Reconnecting` / `Reconnected` / `Closed` de
  `WithAutomaticReconnect`, pour refléter l'état réel au lieu d'un
  `IsConnected` optimiste.
* [Yavsc.Api] `AddSignalR().AddJsonProtocol(IncludeFields = true)` :
  `ChatRoomInfo` n'expose que des champs publics, que System.Text.Json
  ne sérialise pas par défaut — le client recevait des objets vides
  (`Name` null, `Users` vide) et la liste des salons joints n'était
  jamais alimentée.
* [Yavsc.Server] `IConnexionManager.OnConnected` prend le `userName`
  en paramètre (résolu depuis les claims dans `ChatHub`) au lieu de le
  relire depuis un dictionnaire jamais alimenté.
* [PostIt.Android] `network_security_config.xml` déplacé sous
  `Resources/xml/` (chemin canonique Android).

### Fixed

* [Yavsc.Server] `KeyNotFoundException` dans
  `HubConnectionManager.OnConnected` à chaque connexion SignalR :
  `ChatUserNames` (et `ChatCxIds`) n'étaient jamais alimentés — relique
  d'un `SetUserName` disparu lors d'une refactorisation. L'exception
  dans `OnConnectedAsync` faisait fermer la connexion par le hub, et
  PostIt affichait « Déconnecté (The server closed the connection…) »
  immédiatement après la connexion.
* [PostIt] URL du hub SignalR : retrait du préfixe `/api/v1` de
  `ApiUrl` avant d'apposer `Constants.ChatHubPath` (le hub est mappé à
  la racine du service, pas sous le préfixe versionné).
* [PostIt] La `StatusBar` de la page chat référençait `Grid.Row="4"`
  sur une grille à 3 rangées (rangée hors limites, bandeau invisible).

## [1.0.8-rc19] - unstable

[PostIt] Blogs UX

### Fixed

La saisie du billet est maintenant plutôt possible,
en petit écran.

## [1.0.8-rc18] - unstable

* [PostIt] Page "About" avec lines vers le dépôt et les issues Forgejo

* Accès aux fichiers personnels PostIt rendu fonctionnel de bout en bout
(arbre de stockage indexé par le login, pas par le `sub`), boutons
d'action des listes réparés (binding `$parent`), revendication `name`
enfin présente dans les access tokens (branchement du `ProfileService`),
et négociation HTTP/3 côté client PostIt.


### Added

* [PostIt] Négociation HTTP/3 (QUIC) pour les appels API Yavsc :
  `DefaultRequestVersion = 3.0`, `DefaultVersionPolicy =
  RequestVersionOrLower` sur le `HttpClient` partagé de `YavscApiClient`,
  avec repli h2/h1.1 où QUIC n'est pas disponible (WASM fetch, Android/
  desktop sans libmsquic).
* [Tests] `MyFilesPageHeadlessTests` : monte `MyFilesPage` via
  `NavigationPage` + `Window.Show()` et vérifie que chaque bouton de
  ligne (Télécharger / Supprimer) a sa `Command` liée, est armé
  (`CanExecute`) et déclenche l'appel API au clic.
* [Tests] `Remoting.PasswordToken_carries_name_claim_equal_to_login` :
  mint un vrai JWT via le token endpoint IdentityServer (password grant,
  `openid profile`) et asserte que l'access token porte `name`=login et
  que `GetUserName()` résout vers ce login.
* [Tests] `FileSystemApiTests.Get_fs_lists_files_stored_under_the_user_login` :
  découple `sub` et login, téléverse sous le login, et asserte que
  `GET /api/v1/fs` retourne le fichier (et que le répertoire nommé d'après
  le `sub` n'existe pas).

### Changed

* [Yavsc.Org] Branchement du `ProfileService` custom
  (`AddProfileService<ProfileService>()` après
  `AddAspNetIdentity<ApplicationUser>()`). La classe était du code mort :
  IdentityServer8 retombait sur son profile service par défaut, qui
  n'émet que les claims listés dans les `UserClaims` des API resources.
  `name` n'en faisait jamais partie, donc tout access token était sans
  `name` et `GetUserName()` résolvait à `null` sur les hosts ressources
  (Blogs/Api) — cause du 500 sur l'upload MyFiles et du
  `User.Identity.Name` injoignable. Le service émet désormais
  `name`=`user.UserName`, `email` et les rôles pour tout client dont
  les `AllowedScopes` contiennent `profile`, indépendamment du caller.
* [Yavsc.Server] `ServiceExtensions` : `NameClaimType =
  JwtClaimTypes.Name`, `MapInboundClaims = false` (conserver les noms
  courts de claims tels qu'émis).
* [Yavsc.Blogs] `FileSystemHelpers.EnsureDestinationDirectory` utilise
  `GetUserName()` (claim `name`) au lieu de `User.Identity.Name` pour
  la racine de stockage par utilisateur.
* [Tests] `WebServerFixture` : `AccessTokenType = 0` (Jwt dans IS8 ;
  1 = Reference, l'inverse de Duende) ; `openid`+`profile` sur le client
  de test ; réensemencement des identity resources openid/profile dans
  `ReseedAuthTestData` (un `ResetAndMigrateDatabase` vide le store
  in-memory partagé et les laissait absentes → `invalid_scope`).
* [Tests] `TestTokenIssuer.Issue` gagne un paramètre `name` optionnel
  (défaut = subject) pour refléter la forme production où
  `sub` (GUID) ≠ `name` (login).
* [Tests] `BillingServiceTests` : `[Collection("Yavsc Server")]` pour
  sérialiser avec le build d'hôte qui mute les registres statiques
  `BillingService`/`Config` (race parallèle pré-existante).

### Fixed

* [Yavsc.Blogs] La liste `GET /api/v1/fs` cherchait sous
  `{Blog}/{sub-GUID}` (`User.GetUserId()`), alors que l'arbre de
  stockage perso est indexé par le login partout ailleurs
  (`EnsureDestinationDirectory` écrit sous `{Blog}/{name-claim}`,
  le endpoint de téléchargement et les avatars utilisent
  `user.UserName`). Une fois l'upload corrigé, les fichiers
  atterrissaient sous `{Blog}/{login}` tandis que la liste cherchait
  sous `{Blog}/{GUID}` — un arbre vide — d'où la page PostIt
  « Mes fichiers » qui ne listait rien. `GetDir` résout désormais
  l'utilisateur en base et liste sous `user.UserName`.
  `UploadedFile.OwnerId` reste `sub`, donc `EnrichWithFileIds`
  interpole toujours par `uid`.
* [PostIt] Boutons d'action des lignes de liste grisés et inactifs au
  clic (Télécharger / Supprimer / Joindre sur MyFiles ; download/detach
  sur les listes de pièces jointes de `BillingQueryDetailsPage` et
  `EstimateEditionPage`). Le binding `$parent[vm:XxxViewModel].Cmd`
  cherchait un ancêtre CONTRÔLE de type `XxxViewModel` — un viewmodel,
  pas un contrôle — donc résolvait à `null` et le `Button` restait
  désactivé (grisé) et inerte au clic. Corrigé en
  `$parent[ContentPage].((vm:XxxViewModel)DataContext).Cmd` (syntaxe
  déjà en vigueur dans `CirclesPage` / `EstimateListPage`).
* [PostIt] Les messages de la barre de statut (`StatusBar`) n'étaient
  pas sélectionnables/copiables : le texte était un `TextBlock` (non
  sélectionnable dans Avalonia). Remplacé par `SelectableTextBlock`.
* [Yavsc.Blogs] La suppression d'un fichier (`DELETE api/v1/fs/{name}`)
  renvoyait un 40x alors que le fichier était bien supprimé du disque.
  `DeleteUserDirOrFile` (et `DeleteUserFile`) lisaient
  `FileInfo.Length` **après** `fi.Delete()` ; or `FileInfo.Length`
  lève `FileNotFoundException` une fois le fichier disparu — le `catch`
  du contrôleur transformait cette exception en 400, d'où le message
  perçu « le fichier n'existe pas sur le serveur » tandis que la
  suppression avait réussi. La taille est désormais capturée avant la
  suppression.
* PostIt default settings

## [1.0.8-rc17] - unstable

Fichiers utilisateur et pièces jointes sur les devis/demandes (PostIt +
API), système de génération `contrib` (vhosts nginx HTTP/3 edge +
appsettings jq + QUIC logiciel Kestrel), et correction du bug de
production où `IsPublished` disparaissait du payload de liste du blog API.

### Added

* [PostIt] Espace de stockage personnel (« MyFiles ») : page de gestion
  des fichiers de l'utilisateur, entrée depuis la page d'accueil.
* [PostIt] Pièces jointes aux devis et aux demandes : attachement depuis
  le détail de demande et la page d'édition de devis.
* [Yavsc.Api] Endpoints d'attachement de fichiers sur les devis
  (`EstimateApiController`) et les demandes front-office
  (`FrontOfficeApiController`).
* [Yavsc.Api.Client] `UserFilesApiClient` + DTOs associés ; méthodes
  d'attachement sur `EstimateApiClient` et `FrontOfficeApiClient`.
* [Yavsc.Server] Modèles `EstimateAttachedFile`, `QueryAttachedFile`,
  `BlogAttachedFile`, `AttachFileRequest` ; migration EF Core
  `UserFileAttachments`.
* [contrib] Système de génération `Makefile` : vhosts nginx HTTP/3 edge
  (`template.vhost`, `QUIC_OPTS`), appsettings générés via jq
  (`template.appsettings-{org,api,blogs}.json`, échappement JSON-safe des
  secrets), QUIC logiciel Kestrel (`Http1AndHttp2AndHttp3`), et
  `README.nginx.md`.
* [Tests] Projet `Yavsc.Server.Tests` : tests du service
  `BlogSpotService.Details` + `ServerServicesFixture` (SQLite `:memory:`
  par défaut, Npgsql opt-in via `YAVSC_SERVER_TEST_DB_PROVIDER`).
* [Tests] `IBlogPostWireShapeTests` (forme du wire blog),
  `EstimateAttachmentsApiTests`, `FrontOfficeQueryAttachmentsApiTests`,
  `FileSystemApiTests` (pièces jointes et stockage perso).
* [CI] Intégration Gitleaks / analyse de secrets (`.pre-commit-config.yaml`).

### Changed

* [contrib] `QUIC_OPTS` (`reuseport`) désormais activé uniquement en
  production sur le vhost Org. La preprod et la prod partageant la même
  IP, `reuseport` — légal une seule fois par `addr:port` (443/udp) —
  serait sinon en conflit entre preprod-Org et prod-Org et ferait refuser
  la config par nginx.
* [Yavsc.Api.Test] `ApiWebServerFixture` : la connexion admin PostgreSQL
  provient de la variable d'environnement
  `YAVSC_API_TEST_NPGSQL_ADMIN_CONNECTION` ; plus de mot de passe en
  source.

### Fixed

* [Yavsc.Blogs] Bug de production : `IsPublished` était absent du payload
  de la liste du blog API. Le endpoint `GetBlogspot` retourne
  `IEnumerable<IBlogPost>` sérialisé par System.Text.Json d'après le type
  déclaré (l'interface), qui omet les propriétés du type concret —
  `IsPublished` vivait sur `BlogPost` / `BlogPostDto` mais pas sur
  `IBlogPost`. PostIt lisait donc `IsPublished == false` pour tout billet,
  y compris publiés (https://yavsc.pschneider.fr/BlogSpot/Details/13).
  Corrigé en déclarant `IsPublished` sur `IBlogPost`.
* [Yavsc.Org] Accès au Swagger UI : les actions MVC scaffoldées de
  `CommentsController` (Index/Details/…) atterrissaient sur la même route
  `POST api/v1/blogcomments` que l'action d'API `Post`, provoquant une
  `SwaggerGeneratorException` (conflit method/path) au chargement de
  `/swagger`. Corrigé par `[ApiExplorerSettings(IgnoreApi = true)]` sur
  les actions scaffoldées.

## [1.0.8-rc16] - unstable

Flux de signature et de génération de devis : un devis peut désormais être
signé par les deux parties (fournisseur et client) puis téléchargé en PDF
ou TeX depuis PostIt, avec les signatures dessinées en vecteur.

### Added

* [PostIt] Pad de signature sur la page de validation d'un devis : on valide
  ou on refuse en joignant une signature (côté fournisseur ou client), capturée
  au format filaire PostIt (strokes) et envoyée sur l'acceptation.
* [Yavsc.Api] Finalisation de `POST /api/v1/front/query/accept` et `.../reject` :
  autorisation selon le rôle (fournisseur/client/admin), signature optionnelle
  persistée sur l'estimate avec horodatage `ProviderValidationDate` /
  `ClientValidationDate` selon le côté signataire.
* [Yavsc.Api] `QueryStatus.Accepted` éclaté en `ProAccepted` / `ClientAccepted`
  pour distinguer l'acceptation de chaque partie.
* [Yavsc.Api] Endpoints de devis `GET /api/v1/front/query/{id}/estimate.tex` et
  `estimate.pdf` (clé par id de query). Le flux de génération TeX/PDF est
  rapatrié de Yavsc.Org vers Yavsc.Api (`TeXHelpers`, `PdfGenerationViewModel`,
  `BillViewComponent`, modèles Bill/Estimate, `_ViewImports` ; `Program.cs`
  câble `AddControllersWithViews` + `SiteSettings`).
* [Yavsc.Api] Signatures du devis dessinées en TikZ vectoriel
  (`TeXHelpers.SignatureToTikz`) en bas du document, fournisseur et client
  côte à côte dans deux minipages ; plus de dépendance à un PNG de signature.
* [Yavsc.Api.Client] `DownloadAsync` sur le client + `GetEstimateTexAsync` /
  `GetEstimatePdfAsync` ; boutons « Télécharger PDF » / « Télécharger TeX »
  dans PostIt sur la page de validation du devis et le détail de commande,
  avec un helper `StorageProvider` d'enregistrement de fichier.
* [PostIt] La liste des devis se rafraîchit au retour de navigation (pop-back),
  de sorte qu'un devis validé quitte immédiatement la liste du signataire.
* [PostIt] Renommage des titres de liste : « Devis en attente de signature
  fournisseur » / « Devis en attente de signature client ».
* [Yavsc.Abstract] `SignatureType` déplacé dans `Yavsc.Abstract.Billing`.
* [CLI] Option `-c configuration-file.json` au lancement.
* [Tests] `EstimatePdfGenerationTests` : tests unitaires du pipeline
  signature → TikZ → PDF (devis signé des deux côtés), assertant que le PDF
  existe au chemin de sortie attendu et que seul le PDF persiste (aux/log
  nettoyés) ; skip propre si `lualatex` est absent.
* [README] Dépendances système au runtime pour la génération PDF :
  `texlive-binaries` (lualatex), `texlive-luatex` (luaotfload),
  `texlive-pictures` (tikz), `texlive-fonts-extra` (bera).

### Changed

* [Yavsc.Api] `GetOngoingEstimatesAsProvider` filtre désormais sur
  `ProviderValidationDate` : un devis signé par le fournisseur quitte sa liste
  « en attente ».
* [Yavsc.Api] La génération PDF compile via le `lualatex` système, le TeX fourni
  sur l'entrée standard (`/dev/stdin`), le PDF écrit directement dans le
  répertoire des factures (`Site.Bills`), les artefacts `.aux`/`.log` nettoyés
  afin que seul le `.pdf` persiste.

### Fixed

* [Yavsc.Api] `Emergency stop` à la génération PDF : `lualatex` sans argument
  fichier lit stdin en mode terminal et s'arrête après la première ligne d'un
  document multi-lignes. Corrigé en passant `/dev/stdin` comme nom de fichier
  d'entrée — stdin est alors traité comme un fichier régulier et le document
  multi-lignes compile. C'était la cause racine de l'échec en production, pas
  `bera` ni `luaotfload` (problèmes réels mais séparés, comblés côté paquets).
* [Yavsc.Api] `I can't write on file 'estimate-1.log'` : le chemin relatif
  `Site.Bills` (`"bills"`) était imbriqué quand il servait à la fois de
  `-output-directory` et de répertoire de travail ; résolu en chemin absolu.
* [Yavsc.Api] NRE dans `RenderViewToString` (RouteData / `ViewData.Model`
  nuls) : reconstruit sur le `ControllerContext` du contrôleur ; `IViewEngine`
  résolu via `IRazorViewEngine` (.NET 10 n'enregistre pas de `IViewEngine`
  unique).
* [Yavsc.Api] `Layout = "null"` (chaîne) dans les modèles TeX cherchait
  `null.cshtml` ; corrigé en `Layout = null` (null C#).
* [Yavsc.Api] `texi2pdf` (outil Texinfo, inadapté au LaTeX) remplacé par
  `lualatex`.
* [Yavsc.Api] Les diagnostics lualatex étaient perdus (écrits dans le `.log`
  qu'on supprimait) ; stdout/stderr sont désormais capturés dans le message
  d'erreur, et le `.log` est conservé en cas d'échec.

## [1.0.8-rc15] - unstable

### Added

* [PostIt] Saisie et envoi de pieces jointes sur un billet de blog: le client monte les fichiers en `multipart/form-data` lors du `Save`, ajoute un lien Markdown par piece jointe a l'article, puis re-PUT le billet. Une collection `DraftAttachments` porte les fichiers en cours d'edition.
* [PostIt] Apercu Markdown dans l'editeur de blogs (integration `MarkdownViewer.Core`) avec bascule edition/preview sur `BlogsPage`.
* [PostIt] Gestion des devis: page de liste `EstimateListPage` (vues client et prestataire), page d'edition `EstimateEditionPage` avec lignes de devis (`EstimateLineItemViewModel`), et flux de validation d'un devis.
* [PostIt] Flux des requetes en cours cote prestataire (`ProviderOngoingRequestsPage`) avec tri persistant.
* [Yavsc.Api] Endpoints devis `GET /api/v1/estimate/asclient` et `GET /api/v1/estimate/asprovider` pour lister les devis en cours selon le role.
* [Yavsc.Api] Endpoint `GET /api/v1/billing/provider/ongoing` et `POST /api/v1/billing/prosign/{billingCode}/{id}` pour le flux prestataire.
* [Yavsc.Api.Client] `EstimateApiClient` + DTOs (`EstimateDto`, `EstimateLineDto`) pour le pipeline devis cote client lourd.
* [Yavsc.Api.Client] Reprise de l'upload de fichiers blog dans `BlogApiClient` (`CreateMultipartContent`, `BlogUploadFile`) — la meme forme filaire que PostIt utilise en production.
* [Yavsc.Abstract] `FileServerUrlHelpers` pour deriver les URLs publiques des fichiers utilisateur depuis l'autorite OIDC (alignement sur `UserFilesPath`).
* [Yavsc.Server] `BlogSpotService.AttachFiles` : ecrit les pieces jointes sous la racine des fichiers utilisateur (`{UserFilesDirName}/{user}/blogs/{postId}/{fileName}`).
* [Yavsc.Blogs] `BlogApiController` accepte `multipart/form-data` (champ `blog` + parts `file`) sur `POST` et `PUT /api/v1/blogspot`, en plus du payload JSON existant.
* [PostIt] Variable d'environnement `POSTIT_SETTINGS_JSON` pour surcharger les parametres au lancement (utile en CI/test).
* [Yavsc.Server] Migration EF `fileACL`: `CircleAuthorizationToFile` gagne `OwnerId` + `Access` et un graphe proprieetaire, base du controle d'acces fichier par cercle.
* [Yavsc.Server] Migration EF `genericEstimate`: `Estimate.Query` passe de `RdvQuery` a `NominativeServiceCommand?` pour supporter des devis non lies a un RDV.
* [Yavsc.Server] Migrations EF `NominativeServiceCommand` et `AddHairCutQueryLocationId` (localisation de la coupe).
* [CI] Integration du scan de secrets Gitleaks dans le pipeline Forgejo + `.gitleaksignore`.
* [Tests] Non-regressions: round-trip multipart blog (`BlogApiTests`, `CreateMultipartContentTests` forme + serveur), `BlogAttachmentLinkTests`, `FileServerUrlHelpersTests`, `EstimateApiControllerTests`, VMs `EstimateList`/`EstimateEdition`/`ProviderOngoingRequests`, `BillingControllerTests` (filtrage par utilisateur), `GetOpenIdConfiguration` contre l'hote de test.

### Changed

* [PostIt] Renommage `MainPage` -> `BlogsPage` (et `PushMainPageAsync` -> `PushBlogsPageAsync`) pour refletter le role de la page.
* [PostIt] Refacto des `SiteSettings` : reorganisation des parametres, nouvelles valeurs par defaut, et indications plus claires dans les `appsettings`.
* [Yavsc.Api] `BillingController` ne liste plus que les codes billing de l'utilisateur authentifie (filtre par `UserId`), au lieu de l'ensemble des requetes prestataire.
* [Yavsc.Api] Mutualisation d'un `YavscMessageSender` partage dans l'hote API (au lieu d'une instance par controller).
* [Yavsc.Org] La detection du doublon d'email a l'inscription utilise desormais le code erreur generic `DbException` 23505 (fournisseur-agnostique) au lieu de `PostgresException`, pour rester correct en test SQLite.
* [PostIt] `YavscApiClient` tolere les corps vides (`204 No Content` sur `PUT /blogspot/{id}`) au lieu de lever un `JsonException`.
* [CI] Le pipeline compile avant les tests, installe les dependances natives, et retire le `ItemGroup.Using Include=Xunit` superflu.

### Fixed

* [PostIt] Suppression d'un faux message d'erreur affiche apres un `PUT /blogspot/{id}` reussi (204 traite comme succes, plus comme une reponse vide invalide).
* [PostIt] Correction de la creation des liens de pieces jointes (`TryAppendAttachmentLinks`) : segment proprietaire et chemin `blogs/{id}/{fileName}` alignes sur ce que `AttachFiles` ecrit reellement.
* [Yavsc.Blogs] Correction de l'upload / de la persistance des pieces jointes (`FileSystemHelpers` + `BlogApiController` multipart).
* [Tests] Stabilisation des suites: seeds billing avec metadonnees d'audit, `GetOpenIdConfiguration_returns_ok` contre l'hote de test, retraits d'assertions abusives, tests SQLite verts.
* [PostIt] Nettoyage de fichiers temporaires accidentels et ignore des repertoires `tmp` dans le depot.

## [1.0.8-rc14] - unstable

### Added

* [PostIt] Ajout d'un `BillingQueryDetailsPageViewModel` et de sa page associee pour afficher le detail d'une commande billing depuis l'historique.
* [PostIt] Ajout d'un mode detail avec section metier (statut, date, description, motif, infos) et section technique repliable (code, client, provision, lieu, prestations).
* [PostIt] Ajout d'un badge de statut enrichi (couleur + pictogramme) sur le detail d'une commande pour visualiser l'etat en un coup d'oeil.
* [PostIt] Ajout d'un bloc d'actions rapide en tete du detail (`Retour`, `Ouvrir en edition`) pour eviter le scroll jusqu'au bas de page.
* [PostIt] Ajout d'un style monospace sur les metadonnees techniques (code billing, client, provision, lieu, prestations) pour faciliter la lecture des identifiants et valeurs brutes.

### Changed

* [PostIt] Le bouton d'ouverture depuis la liste billing ouvre maintenant une page de detail dediee avant l'eventuelle edition.
* [PostIt] Amelioration UX des pages billing: badges de statut colores, actions remontees en haut de page, et typographie monospace sur les metadonnees techniques.

### Fixed

* [Yavsc.Api] Correction d'un 500 sur le refresh du catalogue d'activites lorsque `Activity.Description` est `NULL` en base (nullabilite explicite + projection null-safe + gardes sur codes vides).
* [Yavsc.Api] Correction des erreurs 400/500 sur les routes billing (`Rdv`, `Brush`, `MBrush`) en imposant `ClientId` depuis l'utilisateur authentifie et en ignorant les champs server-owned lors de la validation modele.
* [Yavsc.Api] Correction du `PUT /api/v1/billing/Rdv/{id}`: mise a jour controlee de l'entite existante (et non remplacement brut du graphe JSON), ce qui supprime les `BadRequest` parasites.
* [Yavsc.Api] Correction PostgreSQL `timestamptz` sur RDV: normalisation UTC de `EventDate` sur `POST/PUT /api/v1/billing/Rdv` pour eviter l'erreur `Cannot write DateTime with Kind=Local`.
* [Yavsc.Api] Correction du flux FrontOffice accept/reject de query: sauvegarde avec contexte utilisateur et fallback d'injection pour `IBillingService` afin d'eviter les erreurs serveur en environnement de test.
* [Yavsc.Blogs] Correction des `BadRequest` sur `POST/PUT /api/v1/blogspot` avec payload JSON (PostIt): les proprietes de navigation/serveur (`Author`, `Tags`, `Comments`, audit) ne bloquent plus la validation.
* [Yavsc.Org] Correction du flux MVC de creation de commentaire: `SaveChangesAsync(userId)` est utilise pour renseigner les champs d'audit requis (`UserCreated`/`UserModified`).
* [Yavsc.Api.Test] Stabilisation des fixtures de seed billing: remplissage des metadonnees d'audit (`UserCreated`, `UserModified`, dates) pour eviter les echecs SQLite `NOT NULL`.

## [1.0.8-rc13] - unstable

### Added

* [PostIt] Integration d'un selecteur de lieu RDV base sur Mapsui (carte interactive dans le formulaire `Rdv`).
* [PostIt] Ajout d'un marqueur de position et d'une action de recentrage sur la carte RDV.
* [PostIt] Ajout d'un service de reverse geocoding pour suggerer une adresse a partir des coordonnees carte.
* [PostIt] Cache et debounce des resolutions d'adresse RDV pour limiter les appels reseau et lisser l'UX.
* [PostIt.Tests] Nouvelles non-regressions sur le panneau d'adresse suggeree RDV et le comportement de la carte.
* [Yavsc.Abstract] Activation de `#nullable enable annotations` sur les fichiers legacy avec annotations nullable.
* [Yavsc.Server] Activation de `#nullable enable annotations` sur les fichiers legacy avec annotations nullable.

### Changed

* [PostIt] Generalisation de la barre de statut d'action (severite explicite) sur pages principales, dialogues et formulaires billing.
* [PostIt] Harmonisation des messages de statut utilisateur en francais.
* [PostIt] Renforcement des gardes de navigation dans les flux de gestion des membres de cercle.
* [PostIt] Le flux RDV conserve l'adresse saisie manuellement et propose l'adresse resolue comme suggestion explicite.
* [PostIt] Le flux de geolocalisation RDV tolere les positions proches dans le cache de suggestion d'adresse.

### Fixed

* [PostIt.Desktop] Correction d'un crash au demarrage OIDC (`No authority specified`) via durcissement des valeurs par defaut de configuration d'authentification.
* [PostIt] Correction de la persistance des settings: l'etat runtime de statut n'est plus serialize dans le JSON utilisateur.
* [PostIt.Tests] Ajout d'un verrou de non-regression sur le premier chargement des settings.
* [PostIt] Correction du binding de la date RDV: `DatePicker.SelectedDate` est aligne sur un proxy `DateTimeOffset?` (`EventDateSelection`).

## [1.0.8-rc12] - unstable

### Added

* [PostIt] Nouveau helper d'image `ImageHelper` pour charger des bitmaps depuis les ressources et depuis le web.
* [PostIt] Affichage de l'avatar XS dans la liste des performers d'activites, avec fallback visuel (initiale utilisateur).
* [PostIt.Tests] Nouveaux tests autour des URLs avatar et de la source d'autorite.
* [contrib] Ajout d'un `README.md` utilitaire pour les symboles/icones.

### Changed

* [PostIt] Les avatars ne sont plus relies en string sur `Image.Source`: ils sont telecharges et lies en `Bitmap`.
* [Yavsc.Api.Client] `ActivityApiClient` accepte une base d'avatar dediee et construit les URLs avatar depuis l'autorite d'identification.
* [PostIt] Les clients Activites/Billing utilisent maintenant `ApiUrl` en lecture dynamique: un changement via Parametres prend effet sans redemarrer l'application (apres sauvegarde et rafraichissement de la page).
* [PostIt] Le header de `MainPage` n'utilise plus `ScrollViewer`; remplacement par une barre de commandes basee sur `WrapPanel`.
* [PostIt] Alignement de la navigation blogs: renommage `PushMainPageAsync` -> `PushBlogsPageAsync` et ajustement de `HomePageViewModel`.

### Fixed

* [PostIt.Android] Correction d'un 404 sur la page Activites au premier lancement: la configuration embarquee pointait `ApiUrl` vers le host Blogs au lieu de l'API metier.
* [PostIt] Correction du bouton Sauver de la page Parametres: binding vers `SaveCommand` pour persister correctement `ApiUrl`/`BlogsApiUrl`.

## [1.0.8-rc11] - unstable

### Added

nothing

### Changed

* [Yavsc.Api.Test] Mise a jour de `Microsoft.EntityFrameworkCore.Sqlite` vers `10.0.11` afin de supprimer l'alerte NU1903 liee a `SQLitePCLRaw.lib.e_sqlite3` 2.1.11.
* [Yavsc.Org] Nettoyage de la configuration NuGet pour le restore: suppression du fichier local `Directory.Packages.props` au profit du fichier racine centralise.
* [Yavsc.Org] Suppression de references de packages redondantes dans le projet, sans impact fonctionnel attendu.

### Fixed

* [Yavsc.Api.Test] Le restore n'emet plus le warning de vulnerabilite `NU1903` sur `SQLitePCLRaw.lib.e_sqlite3`.
* [Yavsc.Org] Suppression d'une vulnerabilite de severite elevee sur AutoMapper apres publication et consommation de la nouvelle version candidate de `HigginsSoft.IdentityServer8`.

## [1.0.8-rc10] - unstable

### Added

* [PostIt] Une page d'historique des commandes billing permet maintenant d'ouvrir une commande existante.
* [PostIt] Une vue "Demandes en cours" en lecture seule est disponible pour le performer, filtrée sur les statuts actifs (Inserted, Accepted, InProgress).
* [Yavsc.Org] Nouvelles entités `Country` et `PerformerCodeInputValidation` pour piloter la validation du code entreprise performer par pays.

### Changed

* [PostIt] La page détail billing se préremplit depuis une commande existante (Rdv, Brush, MBrush) et passe en mode mise à jour.
* [Yavsc.Org] Le formulaire `Manage/SetActivity` inclut désormais le pays d'exercice (`fr`, `en`, `pt`) et applique la regex associée au champ `SIREN`.
* [Yavsc.Org] La vérification externe du numéro d'entreprise est conservée uniquement pour le pays `fr`.

### Fixed

* [PostIt] Le flux historique n'est plus limité à une simple liste: l'action d'ouverture charge la commande cible puis navigue vers la page détail.
* [Yavsc.Org] Le champ `SIREN` n'est plus validé avec une règle unique indépendante du pays d'exercice.

## [1.0.8-rc9] - unstable

### Added

nothing

### Changed

masquage non-owner côté backend de l'ACL du billet

### Fixed

On a maintenant le comportement attendu bout en bout:

ACL chargée depuis le BlogPostDto
noms de cercles affichés dans le dialogue ACL côté PostIt

## [1.0.8-rc8] - unstable

### Added

nothing

### Changed

nothing

### Fixed

The PostIt publish toggle button

## [1.0.8-rc7] - unstable

### Added

* [PostIt] The search pattern now persists

### Changed

* The blog spot path is now `/api/v1/blogspot` (yet in last release)

### Fixed

* [Yavsc.Org] (Ticket #45) La forme de l'email de l'utilisateur est maintenant validée avant l'envoi du formulaire d'enregistrement

## [1.0.8-rc6] - unstable

### Added

* a code cleanup,
* a first Xamarin.UITest is successful, but disabled, because breaking the actual CI process,
* Android app starts, the login process succeeds

### Changed

L'identifiant de l'application client Android a changé, il passe en minuscules :
`fr.pschneider.postit`

### Fixed

a bug posting and retrieving ACL from the backend,
the ACL now comes along with the article,
[TODO][PostIt] keep ACL along with the article

## [1.0.8-rc1] - unstable

### Added
- `BlogAclApiTests.PostCircleAuthorization_returns_201_when_payload_mirrors_PostIt_shape_against_existing_circle_named_test`
  : test de non-régression qui épingle la forme exacte du payload
  que PostIt envoie à `POST /api/v1/blogacl` (un objet
  `PostAccessControlRulePayload` avec `CircleId` et `BlogPostId`).
  C'est le verrou côté test du fix applicatif PostIt + serveur.
- `BlogAclApiTests.PostCircleAuthorization_never_returns_500` : une
  `[Theory]` couvrant quatre shapes de payload (`{ circleId }`,
  corps vide, `{ blogPostId }` seul, `{ circleId, blogPostId: 0 }`)
  qui doivent tous retourner un statut différent de 500. Toute
  réintroduction d'un chemin 500 dans le futur fera rougir ce test.
- `BlogAclApiTests.PostCircleAuthorization_dosent_return_500` et
  `..._dosent_return_500_on_success` : entry points `[Fact]` qui
  appellent la `[Theory]` ci-dessus avec un payload spécifique
  chacun, pour pouvoir filtrer en isolation depuis la ligne de
  commande ou le CI.
- Règle « Pas de `object` dans le code source applicatif » ajoutée
  à `CONTRIBUTING.md` : types de retour, paramètres, champs,
  propriétés, variables locales doivent être typés statiquement.
  `dynamic` est interdit pour les mêmes raisons.

### Changed
- `BlogAclApiController.CheckOwner` devient `CheckOwnerAsync` et
  utilise `FirstOrDefaultAsync` au lieu de `First`, supprimant
  l'appel LINQ synchrone sur le fil de la requête et retournant
  `false` sur cercle manquant (le contrôleur mappe déjà cela vers
  `ChallengeResult`).
- `BlogsWebServerFixture` seed `alice`, son `Circle` et son
  `BlogPost` une seule fois au démarrage du host, sur la
  `SqliteConnection` partagée (`Cache=Shared`). Le précédent
  `EnsureDeleted` au début de chaque test fermait la connexion
  statique et détruisait le store `:memory:` pour tous les autres
  `DbContext` ; il est retiré au profit d'un `EnsureCreated`
  idempotent.

### Fixed
- `POST /api/v1/blogacl` ne retourne plus 500 sur les payloads
  dont `BlogPostId` est absent ou à zéro. Le contrôleur rejette
  `BlogPostId <= 0` avec `400 BadRequest` avant que la requête
  n'atteigne `SaveChangesAsync`. L'incident de prod du 2026-08-21
  sur mercure (PostIt envoyant seulement `circleId`, le serveur
  voyant `BlogPostId = default(long) = 0` et EF Core levant
  `InvalidOperationException` sur l'INSERT) n'est plus atteignable.
- PostIt `PostAclDialogViewModel.AddAsync` envoie désormais le
  payload explicite `PostAccessControlRulePayload { CircleId,
  BlogPostId }` au lieu de l'ancien `CircleAuthorization {
  CircleId }`. Le DTO serveur `PostAccessControlRulePayload` est
  introduit dans `Yavsc.Abstract` pour porter le contrat.

## [1.0.7] - preview

### Added
- Per-post ACL in PostIt: a new “Manage ACL” page, opened from the ACL
  button on a selected post, lets the post author grant or revoke
  grants for individuals or circles. The server scopes each grant
  operation to `caller == post.AuthorId` and returns `404` (not `403`)
  for posts the caller does not own, so the existence of another
  user's post is not leaked.
- Circle membership API + UI: three new REST endpoints under
  `/api/circle/{id}/members` (`GET` list, `POST` add, `DELETE`
  remove) and a new “Members” column on the *My Circles* page with an
  “Add a member” button that opens a search modal. The search modal
  reuses `IUserDirectory` (introduced by the `IContactService` split
  in this same release) — exactly the use case the abstraction was
  carved out for.
- Publish toggle for blog posts: a new `PUT /api/BlogApi/{id}/publish`
  endpoint, and a `Published` checkbox in the post toolbar that
  toggles a `BlogSpotPublication` row for the post. The publish
  signal flows through the pre-existing `PermissionHandler.IsPublic`
  path, so no new column was needed and the server-side authorisation
  logic is unchanged.
- `UserSearchApiController` in `Yavsc.Blogs`:
  `GET /api/user-search?q=...&e=...&take=...`. Any-authenticated-
  caller endpoint that exposes the user's email under a closed-
  community assumption (documented in the controller's XML doc).
  Wired to the PostIt Desktop address book so the user search modal
  picks it up.
- `IYavscApiClient` abstraction in `Yavsc.Api.Client`. The transport
  for the blog/circle/blog-acl/user-search clients is now accessed
  through this interface, so `PostIt.Tests` can stub the HTTP layer
  without spinning up a real WebAPI host.
- Forgejo Actions release workflow: a `.forgejo/workflows/release.yml`
  pipeline that builds and publishes a release with the PostIt APK
  on tag push. Written in pure bash (the runner image has no Node),
  uses `jq` for JSON body construction and response parsing, uses the
  runner-provided `GITHUB_TOKEN` (no repo-level secret needed),
  validates the CHANGELOG section heading before allowing the tag
  to ship.
- `make release V=<version>` target: creates a `release/<V>` branch
  from `main`, bumps the `<Version>` property in every `.csproj` via
  `dotnet-gitversion /updateprojectfiles`, commits the bump on the
  release branch, and pushes to `origin`. Fails fast if the working
  tree is dirty or if `HEAD` is not on `main`.
- Forgejo status badges in the README.

### Changed
- The new Publish toggle replaces the “Visibility enum” approach
  originally drafted in this branch: the existing `BlogSpotPublication`
  table already carried enough information to expose a publish
  switch, so no schema change was needed. The original `feat(blog):
  add Visibility { Private, Public }` commit and its EF migration
  were reverted in favour of the endpoint-only toggle.
- `BlogPost` DTO and `IBlogPost` moved from `PostIt.Models` to
  `Yavsc.Abstract.Blogspot`, the shared assembly where the server-side
  entity and the wire DTO both live. Renamed `Yavsc.Blogspot.BlogPost`
  to `BlogPostDto` to make the wire/entity distinction explicit.
- `BlogAclApiController` and `CircleApiController` moved from
  `Yavsc.Api` (not yet enabled in production) to `Yavsc.Blogs`, where
  they belong next to the `BlogSpotService` they depend on.
- `IContactService` split from `IUserDirectory`: the two interfaces
  previously conflated the local address-book access (mobile-only,
  via `Contacts.Default`) and the Yavsc user-search access
  (Desktop-only, via `/api/user-search`) behind a single facade. The
  split restores the `ContactDto.Emails` multi-value shape that was
  being silently flattened to a single string before.
- CI: the Forgejo Actions build now compiles `.csproj` projects
  directly inside the runner container (which ships the .NET SDK +
  Android workload), instead of relying on a separate Docker build
  step. Node-based third-party actions were replaced with bash + curl
  + `jq`. The validate-release job parses the CHANGELOG section
  heading to derive the channel (`stable` / `preview` / `unstable`)
  rather than the patch-version parity alone.

### Fixed
- `CircleApiController` used to read the caller's user id via
  `FindFirstValue(ClaimTypes.NameIdentifier)`, which does not match
  when JWT Bearer middleware has `MapInboundClaims = false`. Switched
  to `User.GetUserId()` (tries `sub` first, then
  `ClaimTypes.NameIdentifier`, then `nameid`). This was a latent
  bug visible in tests but easy to ship to production if a host
  ever disabled the remap.
- `CircleApiController` and `BlogAclApiController` reads and writes
  were not always scoped to the caller's own data. Tightened the
  authorisation checks: cross-user reads now return `404`, not the
  raw record.
- `validate-release` CHANGELOG channel check used to parse the
  patch-version parity only, which disagreed with the channel
  suffix in the section heading (e.g. `## [1.0.7] - preview`
  would be flagged as `stable` from the parity alone). The job now
  inspects the heading line and trusts the suffix when present.
- `.forgejo/workflows/release.yml`: the asset-upload URL now carries
  the asset name as a query-string parameter instead of a `curl`
  positional argument. The previous shape triggered Forgejo's
  “Missing `name` parameter” 400 in some cases.

### Removed
- The `## [Unreleased]` block has been moved into this section.
- The abandoned `Visibility { Private, Public }` enum and its EF
  migration, reverted in this release. The publish toggle covers
  the same user-visible switch without a schema change.

[Unreleased]: https://forgejo.pschneider.fr/notazof/yavsc/compare/HEAD
[1.0.8-rc16]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.8-rc15...1.0.8-rc16
[1.0.8-rc17]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.8-rc16...1.0.8-rc17
[1.0.8-rc18]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.8-rc17...1.0.8-rc18
[1.0.8-rc15]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.8-rc14...1.0.8-rc15
[1.0.8-rc1]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.7...1.0.8-rc1
[1.0.7]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.6...1.0.7
[1.0.6]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.5...1.0.6

## [1.0.6] - stable

### Added
- Self-hosted Forgejo Actions runner now drives the CI build for the
  yavsc repository, using the
  `pazof/yavsc-build-env:debian12-dotnet10-android36-v2` image pulled
  from Docker Hub. Workflow runs end-to-end: clone, restore, build,
  test, with NuGet.config picking up the `isn.pschneider.fr` feed.
- The build-env image now ships `jq` (Debian package, ≥ 1.7), so the
  release workflow can build JSON bodies and parse API responses
  without a hand-rolled `sed`-based extractor that was matching the
  wrong `id` field on minified responses.

### Changed
- CI workflow `.forgejo/workflows/buildAndTest.yml` no longer relies on
  `actions/checkout` (the runner image has no Node); clones yavsc via
  `git`, fetches the ref under test, and initializes submodules over
  HTTPS.

### Fixed
- `Dockerfile` and `Dockerfile.backend` no longer carry a redundant
  `dotnet nuget add source` step that conflicted with the GitHub
  Actions APK build (`--allow-insecure-connections` on an HTTPS
  endpoint, exit 1). `NuGet.config` at the repo root supplies the
  `isn.pschneider.fr` feed for every restore, including inside Docker.
- `.forgejo/workflows/release.yml`: PATCH on `/releases/{id}` no longer
  404s on existing releases. The previous `sed`-based `json_field`
  matched the last `id` on the line (the author's), so it tried to
  PATCH `/releases/1` (the first user of the instance) instead of the
  actual release id. Switched to `jq` for both body construction and
  field extraction.

[1.0.6]: https://forgejo.pschneider.fr/notazof/yavsc/compare/1.0.5...1.0.6
