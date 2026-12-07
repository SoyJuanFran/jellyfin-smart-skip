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