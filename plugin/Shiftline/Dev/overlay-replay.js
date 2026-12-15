'use strict';
// Developer tool: shows the HTML overlays in a normal browser with the messages the Debug gallery recorded.
// The gallery (Debug build, overlay settings page) writes <folder>/messages/<variant>.json next to its pictures; this server
// plays such a file into the page as C# would, so changes to the HTML, CSS and JavaScript of an overlay can be looked at
// without building. It serves the page files straight from plugin/Shiftline/Overlays/Html/web, the fonts and flags from
// Assets, and Windows' Bahnschrift.
//
//   node plugin/Shiftline/Dev/overlay-replay.js [--messages <folder>] [--port 8766]
//   then open http://127.0.0.1:8766/
//
// The messages hold sample data only (StandingsSample, TrackMapSample), so the files may be kept with the pictures.
// What it cannot show: SimHub itself, the edit mode frame of a real window, live data. Node 18 or newer, no packages.

const http = require('http');
const fs = require('fs');
const path = require('path');

const repo = path.resolve(__dirname, '..', '..', '..');
const args = process.argv.slice(2);
const arg = (name, fallback) => {
    const i = args.indexOf(name);
    return i >= 0 && args[i + 1] ? args[i + 1] : fallback;
};
const port = Number(arg('--port', 8766));
// the notes folder as tools/dev.ps1 finds it: SHIFTLINE_NOTES, else ../private/shiftline-dev next to the repository, else .dev
const notes = process.env.SHIFTLINE_NOTES ||
    (fs.existsSync(path.join(repo, '..', 'private', 'shiftline-dev')) ? path.join(repo, '..', 'private', 'shiftline-dev') : path.join(repo, '.dev'));
const messages = path.resolve(arg('--messages', path.join(notes, 'screenshots', 'messages')));
const web = path.join(repo, 'plugin', 'Shiftline', 'Overlays', 'Html', 'web');
const fonts = path.join(repo, 'plugin', 'Shiftline', 'Assets', 'Fonts');
const flags = path.join(repo, 'plugin', 'Shiftline', 'Assets', 'Flags');
const bahnschrift = path.join(process.env.WINDIR || 'C:\\Windows', 'Fonts', 'bahnschrift.ttf');

const types = {
    '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
    '.json': 'application/json; charset=utf-8', '.png': 'image/png', '.ttf': 'font/ttf', '.svg': 'image/svg+xml'
};

// Stands in for chrome.webview inside the page: keeps the listener of core.js, then plays the recorded messages into it.
const shim = `<script>
(() => {
    const listeners = [];
    window.chrome = window.chrome || {};
    window.chrome.webview = {
        addEventListener: (type, f) => { if (type === 'message') listeners.push(f); },
        postMessage: (m) => { window.parent.postMessage({ replaySent: m }, '*'); }
    };
    const name = new URLSearchParams(location.search).get('replay');
    window.addEventListener('load', async () => {
        const file = await (await fetch('/messages/' + encodeURIComponent(name) + '.json', { cache: 'no-store' })).json();
        for (const m of file.messages) { listeners.forEach((f) => f({ data: m })); }
        await document.fonts.ready;
        window.parent.postMessage({ replayDone: name }, '*');
    });
})();
</script>`;

// Only plain file names inside a known folder: no "..", no sub folders except the ones mapped here.
function inside(folder, name) {
    if (!/^[\w.\-]+$/.test(name) || name.startsWith('.')) {
        return null;
    }
    const full = path.join(folder, name);
    return full.startsWith(folder + path.sep) && fs.existsSync(full) ? full : null;
}

function send(res, status, type, body) {
    res.writeHead(status, { 'Content-Type': type, 'Cache-Control': 'no-store' });
    res.end(body);
}

function list() {
    if (!fs.existsSync(messages)) {
        return [];
    }
    return fs.readdirSync(messages).filter((f) => f.endsWith('.json')).map((f) => f.slice(0, -5)).sort();
}

const server = http.createServer((req, res) => {
    const url = new URL(req.url, 'http://127.0.0.1');
    const parts = url.pathname.split('/').filter(Boolean).map(decodeURIComponent);
    let file = null;

    if (parts.length === 0) {
        file = path.join(__dirname, 'overlay-replay.html');
    } else if (parts[0] === 'list' && parts.length === 1) {
        return send(res, 200, types['.json'], JSON.stringify({ folder: messages, names: list() }));
    } else if (parts[0] === 'messages' && parts.length === 2) {
        file = inside(messages, parts[1]);
    } else if (parts[0] === 'web' && parts.length === 2) {
        file = inside(web, parts[1]);
        if (file && file.endsWith('.html') && url.searchParams.get('replay')) {
            const html = fs.readFileSync(file, 'utf8').replace(/<head>/i, '<head>\n' + shim);
            return send(res, 200, types['.html'], html);
        }
    } else if (parts[0] === 'web' && parts.length === 3 && parts[1] === 'fonts') {
        file = inside(fonts, parts[2]);
    } else if (parts[0] === 'web' && parts.length === 3 && parts[1] === 'flags') {
        file = inside(flags, parts[2]);
    } else if (parts[0] === 'web' && parts.length === 3 && parts[1] === 'system' && parts[2] === 'bahnschrift.ttf') {
        file = fs.existsSync(bahnschrift) ? bahnschrift : null;
    }

    if (!file) {
        return send(res, 404, 'text/plain', 'Not found');
    }
    send(res, 200, types[path.extname(file).toLowerCase()] || 'application/octet-stream', fs.readFileSync(file));
});

server.listen(port, '127.0.0.1', () => {
    console.log('Overlay replay on http://127.0.0.1:' + port + '/  (messages: ' + messages + ', ' + list().length + ' files)');
});
