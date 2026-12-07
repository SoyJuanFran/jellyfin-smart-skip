(function () {
    'use strict';
    if (window.__smartSkipClientLoaded) {
        return;
    }
    window.__smartSkipClientLoaded = true;

    var config = {
        skipKey: 's',
        skipIntroWithKey: true,
        skipCreditsWithKey: true,
        autoSkipIntro: false,
        autoSkipCredits: false
    };

    var segmentCache = {};
    var autoSkipped = {};

    function api() {
        return window.ApiClient;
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
                config.skipKey = String(resp.skipKey || 'S').toLowerCase();
                config.skipIntroWithKey = resp.skipIntroWithKey !== false;
                config.skipCreditsWithKey = resp.skipCreditsWithKey !== false;
                config.autoSkipIntro = !!resp.autoSkipIntro;
                config.autoSkipCredits = !!resp.autoSkipCredits;
            }
        }).catch(function () { /* anonymous users skip config */ });
    }

    function isTextInputActive() {
        var el = document.activeElement;
        if (!el) {
            return false;
        }
        var tag = el.tagName;
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
            return true;
        }
        if (el.isContentEditable) {
            return true;
        }
        if (document.querySelector('.dialog-open input, .dialog-open textarea')) {
            return true;
        }
        return false;
    }

    function getVideoElement() {
        var osd = document.querySelector('.videoPlayerContainer video, .mainAnimatedPage video, video');
        return osd || null;
    }

    function getPlaybackPositionSeconds(video) {
        return video ? video.currentTime : null;
    }

    function getCurrentItemId() {
        var client = api();
        if (client && client.getCurrentItemId) {
            var id = client.getCurrentItemId();
            if (id) {
                return id;
            }
        }
        var hash = window.location.hash || '';
        var match = hash.match(/[?&]id=([^&]+)/) || hash.match(/details\?id=([^&]+)/);
        if (match) {
            return match[1];
        }
        return null;
    }

    function fetchSegments(itemId) {
        if (segmentCache[itemId]) {
            return Promise.resolve(segmentCache[itemId]);
        }
        var client = api();
        if (!client) {
            return Promise.resolve([]);
        }
        var types = ['Intro', 'Outro'];
        var queries = types.map(function (t) {
            return 'includeSegmentTypes=' + encodeURIComponent(t);
        }).join('&');
        var jellyfinReq = client.ajax({
            url: client.getUrl('MediaSegments/' + itemId + '?' + queries),
            type: 'GET',
            dataType: 'json'
        }).catch(function () { return []; });
        var pluginReq = client.ajax({
            url: client.getUrl('SmartSkip/Segments/' + itemId),
            type: 'GET',
            dataType: 'json'
        }).catch(function () { return []; });
        return Promise.all([jellyfinReq, pluginReq]).then(function (parts) {
            var merged = [];
            parts.forEach(function (list) {
                (list || []).forEach(function (s) {
                    var type = s.Type || s.type;
                    var start = (s.StartTicks != null) ? (s.StartTicks / 10000000) : s.startSeconds;
                    var end = (s.EndTicks != null) ? (s.EndTicks / 10000000) : s.endSeconds;
                    if (start != null && end != null) {
                        merged.push({ type: type, start: start, end: end });
                    }
                });
            });
            segmentCache[itemId] = merged;
            return merged;
        });
    }

    function toast(msg) {
        var host = document.querySelector('.skinHeader') || document.body;
        var el = document.createElement('div');
        el.textContent = msg;
        el.style.cssText = 'position:fixed;bottom:2em;left:50%;transform:translateX(-50%);background:rgba(0,0,0,0.8);color:#fff;padding:0.5em 1em;border-radius:4px;z-index:10000;font-size:14px;';
        host.appendChild(el);
        setTimeout(function () { el.remove(); }, 2000);
    }

    function inSegment(position, segments, type) {
        return segments.find(function (s) {
            return String(s.type).toLowerCase() === type.toLowerCase()
                && position >= s.start && position < s.end;
        }) || null;
    }

    function seekTo(seconds) {
        var player = window.MediaController && window.MediaController.currentPlayer;
        if (player && player.seek) {
            player.seek(seconds * 10000);
            return;
        }
        var video = getVideoElement();
        if (video) {
            video.currentTime = seconds;
        }
    }

    function goNextEpisode() {
        var mgr = window.playbackManager;
        if (mgr && mgr.nextTrack) {
            mgr.nextTrack();
            return;
        }
        var btn = document.querySelector('.btnNextTrack, .paper-icon-button[data-nexttrack], button[title="Next"]');
        if (btn) {
            btn.click();
        }
    }

    function handleSkip(forceCredits) {
        var video = getVideoElement();
        if (!video) {
            return;
        }
        var itemId = getCurrentItemId();
        if (!itemId) {
            return;
        }
        var position = getPlaybackPositionSeconds(video);
        fetchSegments(itemId).then(function (segments) {
            var runtime = video.duration || 0;
            var intro = config.skipIntroWithKey && inSegment(position, segments, 'Intro');
            var outro = config.skipCreditsWithKey && inSegment(position, segments, 'Outro');
            if (intro) {
                seekTo(intro.end);
                toast('Skipped intro');
                return;
            }
            if (outro) {
                if (outro.end >= runtime - 3 || position >= runtime - 3) {
                    goNextEpisode();
                } else {
                    seekTo(outro.end);
                }
                toast('Skipped credits');
            }
        });
    }

    document.addEventListener('keydown', function (event) {
        if (event.defaultPrevented) {
            return;
        }
        if (event.ctrlKey || event.altKey || event.metaKey) {
            return;
        }
        if (isTextInputActive()) {
            return;
        }
        if (!getVideoElement()) {
            return;
        }
        if (String(event.key).toLowerCase() !== config.skipKey) {
            return;
        }
        var video = getVideoElement();
        var itemId = getCurrentItemId();
        if (!video || !itemId) {
            return;
        }
        var position = getPlaybackPositionSeconds(video);
        fetchSegments(itemId).then(function (segments) {
            var intro = config.skipIntroWithKey && inSegment(position, segments, 'Intro');
            var outro = config.skipCreditsWithKey && inSegment(position, segments, 'Outro');
            if (!intro && !outro) {
                return;
            }
            event.preventDefault();
            event.stopImmediatePropagation();
            var runtime = video.duration || 0;
            if (intro) {
                seekTo(intro.end);
                toast('Skipped intro');
            } else if (outro) {
                if (outro.end >= runtime - 3 || position >= runtime - 3) {
                    goNextEpisode();
                } else {
                    seekTo(outro.end);
                }
                toast('Skipped credits');
            }
        });
    }, true);

    function onTimeUpdate() {
        var video = getVideoElement();
        if (!video) {
            return;
        }
        if (!config.autoSkipIntro && !config.autoSkipCredits) {
            return;
        }
        var itemId = getCurrentItemId();
        if (!itemId) {
            return;
        }
        var position = getPlaybackPositionSeconds(video);
        var key = itemId;
        if (!autoSkipped[key]) {
            autoSkipped[key] = {};
        }
        fetchSegments(itemId).then(function (segments) {
            var runtime = video.duration || 0;
            if (config.autoSkipIntro) {
                var intro = inSegment(position, segments, 'Intro');
                if (intro && !autoSkipped[key].intro) {
                    autoSkipped[key].intro = true;
                    seekTo(intro.end);
                    toast('Skipped intro');
                }
            }
            if (config.autoSkipCredits) {
                var outro = inSegment(position, segments, 'Outro');
                if (outro && !autoSkipped[key].outro && position >= outro.start + 1) {
                    autoSkipped[key].outro = true;
                    if (outro.end >= runtime - 3) {
                        goNextEpisode();
                    } else {
                        seekTo(outro.end);
                    }
                    toast('Skipped credits');
                }
            }
        });
    }

    document.addEventListener('timeupdate', onTimeUpdate, true);
    loadConfig();
})();