(function () {
    'use strict';
    if (window.__smartSkipClientLoaded) {
        return;
    }
    window.__smartSkipClientLoaded = true;

    var TicksPerSecond = 10000000;

    var config = {
        skipKey: 'S',
        skipIntroWithKey: true,
        skipCreditsWithKey: true,
        showSkipButton: true,
        autoSkipIntro: false,
        autoSkipCredits: false
    };

    var osdButton = null;

    var segmentCache = {};
    var autoSkipped = {};
    var playback = {
        itemId: null,
        videoSrc: null,
        sessionId: null,
        sessionPositionTicks: null,
        sessionSampleWallMs: 0,
        runtimeTicks: null,
        lastSessionFetchMs: 0
    };

    function api() {
        return window.ApiClient;
    }

    var testHelpers = {
        normalizeItemId: normalizeItemId,
        parseItemIdFromVideoSrc: parseItemIdFromVideoSrc,
        inSegment: inSegment,
        outroSkipAction: outroSkipAction,
        dedupeSegments: dedupeSegments,
        keyMatchesConfig: keyMatchesConfig,
        formatKeyForLabel: formatKeyForLabel,
        storedKeyToEventKey: storedKeyToEventKey,
        playbackPositionOffset: playbackPositionOffset,
        resolvePositionSeconds: resolvePositionSeconds,
        isTextLikeInput: isTextLikeInput,
        isTextInputActive: isTextInputActive
    };
    window.SmartSkip = window.SmartSkip || {};
    window.SmartSkip._test = testHelpers;

    function normalizeItemId(id) {
        if (!id) {
            return null;
        }
        return String(id).toLowerCase().replace(/-/g, '');
    }

    function parseItemIdFromVideoSrc(src) {
        if (!src) {
            return null;
        }
        var match = String(src).match(/\/[Vv]ideos\/([0-9a-fA-F-]{32,36})\//);
        if (!match) {
            return null;
        }
        var raw = match[1].replace(/-/g, '');
        if (!/^[0-9a-f]{32}$/i.test(raw)) {
            return null;
        }
        return normalizeItemId(raw);
    }

    function storedKeyToEventKey(skipKey) {
        var s = String(skipKey || 'S');
        if (s.toLowerCase() === 'space') {
            return ' ';
        }
        if (s.length === 1) {
            return s.toLowerCase();
        }
        return s;
    }

    function formatKeyForLabel(skipKey) {
        var s = String(skipKey || 'S');
        if (s.toLowerCase() === 'space') {
            return 'Space';
        }
        if (s.length === 1) {
            return s.toUpperCase();
        }
        return s;
    }

    function keyMatchesConfig(event, skipKey) {
        if (event.repeat) {
            return false;
        }
        if (event.ctrlKey || event.altKey || event.metaKey) {
            return false;
        }
        var want = storedKeyToEventKey(skipKey);
        if (want.length === 1) {
            return String(event.key).toLowerCase() === want;
        }
        return event.key === want;
    }

    function inSegment(position, segments, type) {
        if (position == null || !segments || !segments.length) {
            return null;
        }
        var want = String(type).toLowerCase();
        for (var i = 0; i < segments.length; i++) {
            var s = segments[i];
            if (String(s.type).toLowerCase() !== want) {
                continue;
            }
            if (position >= s.start && position < s.end) {
                return s;
            }
        }
        return null;
    }

    function outroSkipAction(outro, runtimeSeconds, videoDuration) {
        var runtime = runtimeSeconds;
        if (runtime == null || !isFinite(runtime) || runtime <= 0) {
            runtime = videoDuration;
        }
        if (runtime != null && isFinite(runtime) && outro.end >= runtime - 3) {
            return 'next';
        }
        return 'seek';
    }

    function dedupeSegments(segments) {
        var byType = { intro: [], outro: [] };
        segments.forEach(function (s) {
            var t = String(s.type).toLowerCase();
            if (t === 'intro') {
                byType.intro.push(s);
            } else if (t === 'outro') {
                byType.outro.push(s);
            }
        });
        function mergeGroup(list) {
            if (!list.length) {
                return [];
            }
            list.sort(function (a, b) { return a.start - b.start; });
            var out = [];
            var cur = { type: list[0].type, start: list[0].start, end: list[0].end };
            for (var i = 1; i < list.length; i++) {
                var s = list[i];
                if (s.start <= cur.end) {
                    cur.end = Math.max(cur.end, s.end);
                } else {
                    out.push(cur);
                    cur = { type: s.type, start: s.start, end: s.end };
                }
            }
            out.push(cur);
            return out;
        }
        return mergeGroup(byType.intro).concat(mergeGroup(byType.outro));
    }

    function playbackPositionOffset(runtimeSeconds, videoDuration) {
        if (runtimeSeconds == null || !isFinite(runtimeSeconds)) {
            return 0;
        }
        if (videoDuration == null || !isFinite(videoDuration)) {
            return 0;
        }
        var diff = runtimeSeconds - videoDuration;
        if (diff > 30) {
            return diff;
        }
        return 0;
    }

    function resolvePositionSeconds(video, runtimeSeconds) {
        if (!video) {
            return null;
        }
        var offset = playbackPositionOffset(runtimeSeconds, video.duration);
        return video.currentTime + offset;
    }

    function loadConfig() {
        var client = api();
        if (!client) {
            return Promise.resolve();
        }
        return client.ajax({
            url: client.getUrl('SmartSkip/ClientConfig'),
            type: 'GET',
            dataType: 'json'
        }).then(function (resp) {
            if (resp) {
                config.skipKey = String(resp.skipKey || 'S');
                config.skipIntroWithKey = resp.skipIntroWithKey !== false;
                config.skipCreditsWithKey = resp.skipCreditsWithKey !== false;
                config.showSkipButton = resp.showSkipButton !== false;
                config.autoSkipIntro = !!resp.autoSkipIntro;
                config.autoSkipCredits = !!resp.autoSkipCredits;
            }
        }).catch(function () { /* need login for config */ });
    }

    function isTextLikeInput(el) {
        if (!el || !el.tagName) {
            return false;
        }
        var tag = el.tagName;
        if (tag === 'TEXTAREA' || tag === 'SELECT') {
            return true;
        }
        if (el.isContentEditable) {
            return true;
        }
        if (tag === 'INPUT') {
            var t = (el.type || 'text').toLowerCase();
            if (t === 'text' || t === 'search' || t === 'email' || t === 'password' ||
                t === 'url' || t === 'tel' || t === 'number') {
                return true;
            }
            return false;
        }
        return false;
    }

    function isTextInputActive() {
        return isTextLikeInput(document.activeElement);
    }

    function getVideoElement() {
        return document.querySelector('.videoPlayerContainer video, .mainAnimatedPage video, video');
    }

    function normalizeSegmentsPayload(data) {
        var list = [];
        if (!data) {
            return list;
        }
        var items = Array.isArray(data) ? data : (data.Items || data.items || []);
        if (!Array.isArray(items)) {
            return list;
        }
        items.forEach(function (s) {
            var type = s.Type || s.type;
            var start = (s.StartTicks != null) ? (s.StartTicks / TicksPerSecond) : (s.startSeconds != null ? s.startSeconds : s.start);
            var end = (s.EndTicks != null) ? (s.EndTicks / TicksPerSecond) : (s.endSeconds != null ? s.endSeconds : s.end);
            if (start != null && end != null) {
                list.push({ type: type, start: start, end: end });
            }
        });
        return list;
    }

    function fetchSegments(itemId) {
        var norm = normalizeItemId(itemId);
        if (segmentCache[norm]) {
            return Promise.resolve(segmentCache[norm]);
        }
        var client = api();
        if (!client) {
            return Promise.resolve([]);
        }
        return client.ajax({
            url: client.getUrl('SmartSkip/Segments/' + itemId),
            type: 'GET',
            dataType: 'json'
        }).then(function (part) {
            var merged = dedupeSegments(normalizeSegmentsPayload(part));
            segmentCache[norm] = merged;
            return merged;
        }).catch(function () {
            segmentCache[norm] = [];
            return [];
        });
    }

    function prefetchSegments(itemId) {
        if (!itemId) {
            return;
        }
        fetchSegments(itemId).catch(function () { });
    }

    function toast(msg) {
        var el = document.createElement('div');
        el.textContent = msg;
        el.style.cssText = 'position:fixed;bottom:2em;left:50%;transform:translateX(-50%);background:rgba(0,0,0,0.75);color:#fff;padding:0.4em 0.9em;border-radius:4px;z-index:100000;font-size:13px;pointer-events:none;';
        document.body.appendChild(el);
        setTimeout(function () { el.remove(); }, 1500);
    }

    function runtimeSeconds(video) {
        if (playback.runtimeTicks != null) {
            return playback.runtimeTicks / TicksPerSecond;
        }
        var d = video && video.duration;
        return (d != null && isFinite(d)) ? d : null;
    }

    var sessionRefreshVideos = typeof WeakSet !== 'undefined' ? new WeakSet() : null;
    var sessionRefreshVideoIds = sessionRefreshVideos ? null : [];

    function attachSessionRefreshOnVideo(video) {
        if (!video) {
            return;
        }
        if (sessionRefreshVideos) {
            if (sessionRefreshVideos.has(video)) {
                return;
            }
            sessionRefreshVideos.add(video);
        } else {
            var id = video._smartSkipSessionId || (video._smartSkipSessionId = 'v' + sessionRefreshVideoIds.length);
            if (sessionRefreshVideoIds.indexOf(id) >= 0) {
                return;
            }
            sessionRefreshVideoIds.push(id);
        }
        function onPlaybackEvent() {
            refreshSession(true);
        }
        video.addEventListener('loadedmetadata', onPlaybackEvent);
        video.addEventListener('playing', onPlaybackEvent);
    }

    function onSessionItemIdChanged(itemId) {
        if (!itemId) {
            return;
        }
        resetAutoSkipForItem(itemId);
        prefetchSegments(itemId);
    }

    function refreshSession(force) {
        var client = api();
        if (!client || !client.deviceId) {
            return Promise.resolve();
        }
        var now = Date.now();
        if (!force && now - playback.lastSessionFetchMs < 10000) {
            return Promise.resolve();
        }
        playback.lastSessionFetchMs = now;
        return client.ajax({
            url: client.getUrl('Sessions?deviceId=' + encodeURIComponent(client.deviceId())),
            type: 'GET',
            dataType: 'json'
        }).then(function (sessions) {
            if (!Array.isArray(sessions)) {
                return;
            }
            var deviceId = client.deviceId();
            var mine = sessions.find(function (s) {
                return s.DeviceId === deviceId || s.deviceId === deviceId;
            });
            if (!mine) {
                return;
            }
            var prevItemId = playback.itemId;
            playback.sessionId = mine.Id || mine.id;
            var item = mine.NowPlayingItem || mine.nowPlayingItem;
            if (item) {
                var id = item.Id || item.id;
                playback.runtimeTicks = item.RunTimeTicks != null ? item.RunTimeTicks : (item.runTimeTicks != null ? item.runTimeTicks : null);
                if (id) {
                    playback.itemId = normalizeItemId(id);
                }
            }
            if (playback.itemId && playback.itemId !== prevItemId) {
                onSessionItemIdChanged(playback.itemId);
            }
            var ps = mine.PlayState || mine.playState;
            if (ps && ps.PositionTicks != null) {
                playback.sessionPositionTicks = ps.PositionTicks;
                playback.sessionSampleWallMs = Date.now();
            }
        }).catch(function () { });
    }

    function seekToTicks(ticks) {
        var client = api();
        if (client && playback.sessionId) {
            return client.ajax({
                url: client.getUrl('Sessions/' + playback.sessionId + '/Playing/Seek?seekPositionTicks=' + Math.round(ticks)),
                type: 'POST'
            }).catch(function () {
                seekVideoDirect(ticks / TicksPerSecond);
            });
        }
        seekVideoDirect(ticks / TicksPerSecond);
        return Promise.resolve();
    }

    function seekVideoDirect(seconds) {
        var video = getVideoElement();
        if (video) {
            var runtime = runtimeSeconds(video);
            var offset = playbackPositionOffset(runtime, video.duration);
            video.currentTime = seconds - offset;
        }
    }

    function goNextEpisode() {
        var client = api();
        if (client && playback.sessionId) {
            return client.ajax({
                url: client.getUrl('Sessions/' + playback.sessionId + '/Playing/NextTrack'),
                type: 'POST'
            }).catch(function () {
                clickNextButton();
            });
        }
        clickNextButton();
        return Promise.resolve();
    }

    function clickNextButton() {
        var btn = document.querySelector('.btnNextTrack');
        if (btn) {
            btn.click();
        }
    }

    function ensureOsdButton() {
        if (osdButton) {
            return osdButton;
        }
        osdButton = document.createElement('button');
        osdButton.type = 'button';
        osdButton.className = 'emby-button raised button-submit smart-skip-segment-button';
        osdButton.style.cssText = 'display:none;position:fixed;right:2%;bottom:5.25em;z-index:100002;font-size:108%;padding:0.55em 1.15em;pointer-events:auto;box-shadow:0 2px 8px rgba(0,0,0,0.45);';
        osdButton.addEventListener('click', function (e) {
            e.preventDefault();
            e.stopPropagation();
            var video = getVideoElement();
            if (!video) {
                return;
            }
            var segments = cachedSegmentsForCurrentItem();
            if (!segments) {
                return;
            }
            var position = resolvePositionSeconds(video, runtimeSeconds(video));
            var intro = config.skipIntroWithKey && inSegment(position, segments, 'Intro');
            var outro = config.skipCreditsWithKey && inSegment(position, segments, 'Outro');
            if (!intro && !outro) {
                return;
            }
            performSkip(intro, outro, video);
        });
        document.body.appendChild(osdButton);
        return osdButton;
    }

    function updateOsdButton(video, segments, position) {
        if (!config.showSkipButton || !video || !segments) {
            if (osdButton) {
                osdButton.style.display = 'none';
            }
            return;
        }
        var intro = config.skipIntroWithKey && inSegment(position, segments, 'Intro');
        var outro = config.skipCreditsWithKey && inSegment(position, segments, 'Outro');
        var btn = ensureOsdButton();
        var keyHint = ' (' + formatKeyForLabel(config.skipKey) + ')';
        if (intro) {
            btn.textContent = 'Skip Intro' + keyHint;
            btn.style.display = '';
            return;
        }
        if (outro) {
            btn.textContent = 'Skip Credits' + keyHint;
            btn.style.display = '';
            return;
        }
        btn.style.display = 'none';
    }

    function performSkip(intro, outro, video) {
        var runtime = runtimeSeconds(video);
        if (intro) {
            seekToTicks(intro.end * TicksPerSecond);
            toast('Skipped intro');
            return;
        }
        if (outro) {
            if (outroSkipAction(outro, runtime, video.duration) === 'next') {
                goNextEpisode();
            } else {
                seekToTicks(outro.end * TicksPerSecond);
            }
            toast('Skipped credits');
        }
    }

    function cachedSegmentsForCurrentItem() {
        if (!playback.itemId) {
            return null;
        }
        return segmentCache[playback.itemId] || null;
    }

    function onKeyDown(event) {
        if (isTextInputActive()) {
            return;
        }
        if (!keyMatchesConfig(event, config.skipKey)) {
            return;
        }
        var video = getVideoElement();
        if (!video) {
            return;
        }
        var segments = cachedSegmentsForCurrentItem();
        if (!segments) {
            return;
        }
        var position = resolvePositionSeconds(video, runtimeSeconds(video));
        var intro = config.skipIntroWithKey && inSegment(position, segments, 'Intro');
        var outro = config.skipCreditsWithKey && inSegment(position, segments, 'Outro');
        if (!intro && !outro) {
            return;
        }
        event.preventDefault();
        event.stopImmediatePropagation();
        event.stopPropagation();
        performSkip(intro, outro, video);
    }

    function resetAutoSkipForItem(itemId) {
        var key = normalizeItemId(itemId);
        autoSkipped[key] = { intro: false, outro: false, introEnd: 0, outroEnd: 0 };
    }

    function pollPlayback() {
        var video = getVideoElement();
        if (!video) {
            if (osdButton) {
                osdButton.style.display = 'none';
            }
            return;
        }
        attachSessionRefreshOnVideo(video);
        var src = video.currentSrc || video.src || '';
        var parsedId = parseItemIdFromVideoSrc(src);
        var srcChanged = src && src !== playback.videoSrc;
        if (srcChanged || (parsedId && parsedId !== playback.itemId)) {
            playback.videoSrc = src;
            if (parsedId) {
                playback.itemId = parsedId;
                resetAutoSkipForItem(parsedId);
                prefetchSegments(parsedId);
            }
            refreshSession(true);
        } else if (parsedId && !segmentCache[parsedId]) {
            prefetchSegments(parsedId);
        }

        if (!video.paused && !video.ended) {
            refreshSession(false);
        }

        if (!playback.itemId) {
            return;
        }
        var position = resolvePositionSeconds(video, runtimeSeconds(video));
        var segments = segmentCache[playback.itemId];
        updateOsdButton(video, segments || null, position);
        if (!segments) {
            return;
        }

        var autoIntro = config.autoSkipIntro && config.skipIntroWithKey;
        var autoCredits = config.autoSkipCredits && config.skipCreditsWithKey;
        if (!autoIntro && !autoCredits) {
            return;
        }
        var stateKey = playback.itemId;
        if (!autoSkipped[stateKey]) {
            resetAutoSkipForItem(stateKey);
        }
        var st = autoSkipped[stateKey];
        var runtime = runtimeSeconds(video);

        if (autoIntro) {
            var intro = inSegment(position, segments, 'Intro');
            if (intro) {
                if (position < intro.start && st.intro) {
                    st.intro = false;
                }
                if (!st.intro) {
                    st.intro = true;
                    st.introEnd = intro.end;
                    seekToTicks(intro.end * TicksPerSecond);
                    toast('Skipped intro');
                }
            }
        }

        if (autoCredits) {
            var outro = inSegment(position, segments, 'Outro');
            if (outro) {
                if (st.outro && position < outro.start && position < st.outroEnd - 1) {
                    st.outro = false;
                }
                if (!st.outro && position >= outro.start + 0.5) {
                    st.outro = true;
                    st.outroEnd = outro.end;
                    if (outroSkipAction(outro, runtime, video.duration) === 'next') {
                        goNextEpisode();
                    } else {
                        seekToTicks(outro.end * TicksPerSecond);
                    }
                    toast('Skipped credits');
                }
            }
        }
    }

    window.addEventListener('keydown', onKeyDown, true);
    setInterval(pollPlayback, 1000);
    loadConfig();
})();