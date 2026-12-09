'use strict';

const assert = require('assert');
const test = require('node:test');
const fs = require('fs');
const path = require('path');
const vm = require('vm');

const scriptPath = path.join(__dirname, '..', '..', 'Jellyfin.Plugin.SmartSkip', 'Web', 'client.js');
const code = fs.readFileSync(scriptPath, 'utf8');
const sandbox = {
    window: {
        addEventListener: function () {},
        SmartSkip: {}
    },
    document: { body: { appendChild: function () {} }, querySelector: function () { return null; } },
    setInterval: function () {},
    Date: Date
};
sandbox.window = sandbox.window;
vm.createContext(sandbox);
vm.runInContext(code, sandbox);

const helpers = sandbox.window.SmartSkip._test;

test('normalizeItemId strips dashes', () => {
    assert.strictEqual(
        helpers.normalizeItemId('ABCDEF01-2345-6789-ABCD-EF0123456789'),
        'abcdef0123456789abcdef0123456789');
});

test('inSegment detects range', () => {
    const seg = helpers.inSegment(30, [{ type: 'Intro', start: 10, end: 60 }], 'Intro');
    assert.strictEqual(seg.end, 60);
});

test('outroSkipAction near end uses next', () => {
    assert.strictEqual(helpers.outroSkipAction({ end: 3598 }, 3600, 3600), 'next');
    assert.strictEqual(helpers.outroSkipAction({ end: 3500 }, 3600, 3600), 'seek');
});

test('isTextLikeInput ignores range and button inputs', () => {
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'INPUT', type: 'range' }), false);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'INPUT', type: 'checkbox' }), false);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'INPUT', type: 'button' }), false);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'INPUT', type: 'text' }), true);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'INPUT' }), true);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'TEXTAREA' }), true);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'SELECT' }), true);
    assert.strictEqual(helpers.isTextLikeInput({ tagName: 'DIV', isContentEditable: true }), true);
});

test('playbackPositionOffset for progressive transcode start', () => {
    assert.strictEqual(helpers.playbackPositionOffset(3600, 1200), 2400);
    assert.strictEqual(helpers.playbackPositionOffset(3600, 3575), 0);
    assert.strictEqual(helpers.playbackPositionOffset(null, 100), 0);
});

test('resolvePositionSeconds uses video time plus offset', () => {
    const video = { currentTime: 50, duration: 1200 };
    assert.strictEqual(helpers.resolvePositionSeconds(video, 3600), 2450);
    assert.strictEqual(helpers.resolvePositionSeconds(video, 1200), 50);
});

test('keyMatchesConfig supports Space Enter and arrows', () => {
    assert.strictEqual(helpers.keyMatchesConfig({ key: ' ', repeat: false }, 'Space'), true);
    assert.strictEqual(helpers.keyMatchesConfig({ key: 'Enter', repeat: false }, 'Enter'), true);
    assert.strictEqual(helpers.keyMatchesConfig({ key: 'ArrowRight', repeat: false }, 'ArrowRight'), true);
    assert.strictEqual(helpers.keyMatchesConfig({ key: 's', repeat: false }, 'S'), true);
    assert.strictEqual(helpers.keyMatchesConfig({ key: 'x', repeat: false }, 'S'), false);
});

test('formatKeyForLabel', () => {
    assert.strictEqual(helpers.formatKeyForLabel('Space'), 'Space');
    assert.strictEqual(helpers.formatKeyForLabel('s'), 'S');
    assert.strictEqual(helpers.formatKeyForLabel('ArrowLeft'), 'ArrowLeft');
});