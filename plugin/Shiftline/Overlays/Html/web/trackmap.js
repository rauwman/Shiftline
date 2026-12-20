'use strict';
// The Track Map on a canvas. C# sends the layout (sizes, colours, the line, the ring or the fitted track shape), the cars
// with the update rate (what each shows) and their places from the fast position feed. Like the WPF map, every car is
// shown a short delay in the past, between the two known places around that moment, so it moves evenly however unevenly
// the data arrives. Drawn in the shared drawing loop (SL.draw) with the overlay frame rate of General.
// Follow me (track shapes only): the player's car stays at CAM_Y of the height, the track turns and zooms under it like a
// navigation view; the track is drawn again every frame from its points, so it stays sharp, and the circles stay upright.
(() => {
    const canvas = document.getElementById('tm');
    const ctx = canvas.getContext('2d');
    const MAX_GLIDE = 0.05;           // a step longer than this part of a lap is a jump, not glided
    const KEPT = 8;                   // places kept per car
    const WAVE_SECONDS = 1.6;
    const WAVE_REACH = 0.45;
    const FLOW_SECONDS = 4;
    const SHIFTLINE = ['#01ABFF', '#903AA1', '#FF8C00', '#D60000'];
    const START = { White: '#F4F6F9', Black: '#0E1219', Grey: '#8E98A6' };
    const EDGE = 'rgba(14,18,25,0.902)';
    const PLAYER_RING = '#F4F6F9';
    const LAP_AHEAD = '#F0403E';
    const LAP_BEHIND = '#7FB2E0';
    const FASTEST = '#C07CFF';
    // A ring starts where the glass edge of a plain circle starts and reaches this far past the circle (dark edge included);
    // the player's circle is smaller by the same, so its ring ends at the player radius (as TrackMapOverlay.RingOutset).
    const RING_OUTSET = 2.5 + 1 - 1.5;
    const NEAR_PLAYER = 0.05;         // part of a lap around the player where the closest car lies on top
    const CAM_Y = 0.65;               // Follow me: the player's car at this part of the height (more track ahead than behind)
    const CAM_SECONDS = 0.3;          // Follow me: time constant of the turning (against jitter at the corners of the shape)
    const CAM_JUMP = 0.08;            // Follow me: a step longer than this part of the track is a jump: the camera is set, not turned
    let L = null;                     // layout
    let track = null;                 // the background and the track, drawn once per layout
    let cars = [];
    let player = -1;
    let offset = 0;
    let reverse = false;              // the game drives the layout the other way round: our place = offset - the game's
    let iracing = false;              // the start mark beside the lap is where iRacing draws it, other games use the lap
    let talking = -1;
    let sample = true;
    let frames = 0;                   // drawn with live data, for the data check of the settings page
    let statsSent = 0;
    let dpr = 1;
    let pitLen = null;                // distances along the pit lane
    const glides = new Map();
    const gaps = [];
    let lastUpdate = -1;
    let delay = 0.1;
    const figures = new Map();        // text|size -> measured ink box
    let trackLong = 0;                // Follow me: the longer side of the track shape, in layout pixels
    let cam = null;                   // Follow me: { angle, x, y, t, s } of the last frame
    let view = null;                  // Follow me: shape point -> window point for this frame, else null
    let roadLayer = null;             // Follow me with the road style: the layer the road is cut on, every frame

    const wrap = (p) => p - Math.floor(p);
    const signed = (t, o) => { let d = (t - o) % 1; if (d > 0.5) { d -= 1; } else if (d <= -0.5) { d += 1; } return d; };

    // ------------------------------------------------------------------ messages

    SL.on('track-layout', (l) => {
        L = l;
        document.body.dataset.kind = 'track';
        dpr = window.devicePixelRatio || 1;
        canvas.style.width = l.width + 'px';
        canvas.style.height = l.height + 'px';
        canvas.width = Math.round(l.width * dpr);
        canvas.height = Math.round(l.height * dpr);
        figures.clear();
        pitLen = null;
        if (l.pit) {
            pitLen = [0];
            for (let i = 2; i < l.pit.length; i += 2) {
                pitLen.push(pitLen[pitLen.length - 1] + Math.hypot(l.pit[i] - l.pit[i - 2], l.pit[i + 1] - l.pit[i - 1]));
            }
        }
        trackLong = 0;
        if (l.points) {
            let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
            for (let i = 0; i < l.points.length; i += 2) {
                x0 = Math.min(x0, l.points[i]);
                x1 = Math.max(x1, l.points[i]);
                y0 = Math.min(y0, l.points[i + 1]);
                y1 = Math.max(y1, l.points[i + 1]);
            }
            trackLong = Math.max(x1 - x0, y1 - y0);
        }
        cam = null;
        roadLayer = null;
        track = drawTrack();
        if (document.fonts && l.font) {
            document.fonts.load('700 12px "' + l.font + '"').then(() => figures.clear());
        }
    });

    SL.on('track-cars', (m) => {
        cars = m.cars;
        player = m.player;
        offset = m.offset || 0;
        reverse = !!m.reverse;
        iracing = !!m.iracing;
        talking = m.talking;
        sample = m.sample;
    });

    SL.on('track-places', (m) => {
        stamp(m.t);
        for (const [idx, pct, pit] of m.cars) {
            addPlace(idx, pct, !!pit, m.t);
        }
    });

    // ------------------------------------------------------------------ gliding (as TrackMapOverlay: Stamp, AddPlace, Shown)

    function stamp(now) {
        if (lastUpdate >= 0) {
            gaps.push(Math.max(0.005, Math.min(0.5, now - lastUpdate)));
            if (gaps.length > 12) {
                gaps.shift();
            }
            const sorted = gaps.slice().sort((a, b) => a - b);
            delay = Math.max(0.04, Math.min(0.5, sorted[Math.floor(sorted.length / 2)] * 2 + 0.03));
        }
        lastUpdate = now;
    }

    function addPlace(idx, pct, pit, now) {
        let g = glides.get(idx);
        if (!g) {
            g = { times: [], places: [], pit };
            glides.set(idx, g);
        }
        if (g.times.length > 0 && now <= g.times[g.times.length - 1]) {
            return;
        }
        const known = g.places.length > 0 && g.places[0] >= 0 && g.places[g.places.length - 1] > -0.5;
        const last = known ? g.places[g.places.length - 1] : 0;
        const jump = !L || !L.smooth || pct < 0 || !known || pit !== g.pit || Math.abs(signed(pct, wrap(last))) > MAX_GLIDE;
        if (jump) {
            g.times.length = 0;
            g.places.length = 0;
            g.places.push(pct);
        } else {
            g.places.push(last + signed(pct, wrap(last)));
        }
        g.times.push(now);
        g.pit = pit;
        if (g.times.length > KEPT) {
            g.times.shift();
            g.places.shift();
        }
    }

    function shown(car, now) {
        const g = glides.get(car.i);
        if (!g || g.places.length === 0 || g.places[0] < 0) {
            return car.at;
        }
        const places = g.places;
        if (!L.smooth) {
            return wrap(places[places.length - 1]);
        }
        const times = g.times;
        const t = now - delay;
        if (t <= times[0]) {
            return wrap(places[0]);
        }
        for (let k = 1; k < times.length; k++) {
            if (t < times[k]) {
                const span = times[k] - times[k - 1];
                const f = span > 0 ? (t - times[k - 1]) / span : 1;
                return wrap(places[k - 1] + (places[k] - places[k - 1]) * f);
            }
        }
        return wrap(places[places.length - 1]);
    }

    // ------------------------------------------------------------------ geometry (as TrackShape and TrackMapOverlay)

    function shapeAt(pct) {
        const p = L.points;
        const n = p.length / 2;
        const f = L.closed ? wrap(pct) * n : Math.max(0, Math.min(1, pct)) * (n - 1);
        const i = Math.floor(f);
        const t = f - i;
        const a = L.closed ? i % n : Math.min(i, n - 1);
        const b = L.closed ? (i + 1) % n : Math.min(i + 1, n - 1);
        return [p[2 * a] + (p[2 * b] - p[2 * a]) * t, p[2 * a + 1] + (p[2 * b + 1] - p[2 * a + 1]) * t];
    }

    function shapeAcross(pct) {
        const a = shapeAt(pct + 0.002);
        const b = shapeAt(pct - 0.002);
        let x = a[0] - b[0];
        let y = a[1] - b[1];
        const len = Math.hypot(x, y);
        if (len < 1e-6) {
            return [0, 1];
        }
        x /= len;
        y /= len;
        return [-y, x];
    }

    function pitAt(pct) {
        if (!L.pit || !pitLen) {
            return null;
        }
        const span = wrap(L.pitExit - L.pitEntry);
        const into = wrap(pct - L.pitEntry);
        if (span <= 0 || into > span) {
            return null;
        }
        const total = pitLen[pitLen.length - 1];
        const target = into / span * total;
        const p = L.pit;
        for (let i = 1; i < pitLen.length; i++) {
            if (pitLen[i] >= target) {
                const piece = pitLen[i] - pitLen[i - 1];
                const t = piece > 0 ? (target - pitLen[i - 1]) / piece : 0;
                return [p[2 * i - 2] + (p[2 * i] - p[2 * i - 2]) * t, p[2 * i - 1] + (p[2 * i + 1] - p[2 * i - 1]) * t];
            }
        }
        return [p[p.length - 2], p[p.length - 1]];
    }

    function linePoint(fraction, cross) {
        const along = L.alongPad + fraction * L.length;
        return L.vertical ? [cross, L.height - along] : [along, cross];
    }

    function lineFraction(pct, playerPct, centred) {
        if (!centred || L.range <= 0) {
            return Math.max(0, Math.min(1, pct));
        }
        const d = signed(pct, playerPct);
        return Math.abs(d) <= L.range + 1e-9 ? 0.5 + d / (2 * L.range) : null;
    }

    const ringAngle = (pct, playerPct, centred) => centred ? L.turn * signed(pct, playerPct) * 360 : L.startAngle + L.turn * pct * 360;

    function ringPoint(angle, radius) {
        const rad = angle * Math.PI / 180;
        return [L.ringX + radius * Math.sin(rad), L.ringY - radius * Math.cos(rad)];
    }

    // ------------------------------------------------------------------ the track (once per layout)

    /** The path through flat points; f (Follow me) maps a shape point to the window, else the points are used as they are. */
    function shapePath(c, flat, f) {
        const p = flat;
        c.beginPath();
        if (f) {
            for (let i = 0; i < p.length; i += 2) {
                const q = f(p[i], p[i + 1]);
                if (i === 0) {
                    c.moveTo(q[0], q[1]);
                } else {
                    c.lineTo(q[0], q[1]);
                }
            }
            return;
        }
        c.moveTo(p[0], p[1]);
        for (let i = 2; i < p.length; i += 2) {
            c.lineTo(p[i], p[i + 1]);
        }
    }

    function trackPath(c, f) {
        if (L.mode === 'shape') {
            shapePath(c, L.points, f);
            if (L.closed) {
                c.closePath();
            }
        } else if (L.mode === 'ring') {
            c.beginPath();
            c.arc(L.ringX, L.ringY, L.ringR, 0, 2 * Math.PI);
        } else {
            const a = linePoint(0, L.cross);
            const b = linePoint(1, L.cross);
            c.beginPath();
            c.moveTo(a[0], a[1]);
            c.lineTo(b[0], b[1]);
        }
    }

    const following = () => L.follow && L.mode === 'shape' && L.zoom > 0 && trackLong > 0;

    /** The plate, and the track on it unless Follow me draws the track every frame (drawLines). */
    function drawTrack() {
        const layer = document.createElement('canvas');
        layer.width = canvas.width;
        layer.height = canvas.height;
        const c = layer.getContext('2d');
        c.scale(dpr, dpr);
        c.fillStyle = L.plate;
        c.beginPath();
        c.roundRect(0, 0, L.width, L.height, L.round);
        c.fill();
        if (!following()) {
            drawLines(c, null);
        }
        return layer;
    }

    /** The pit lane and the track in the chosen style; f as in shapePath. */
    function drawLines(c, f) {
        c.lineJoin = 'round';
        if (L.mode === 'shape' && L.extraRoads) {   // beside the lap, in the colour of the track but thinner; below everything
            c.save();
            c.lineCap = 'round';
            c.lineWidth = Math.max(1.5, L.thickness / 2);
            c.strokeStyle = L.line;
            for (const road of L.extraRoads) {
                shapePath(c, road, f);
                c.stroke();
            }
            c.restore();
        }
        if (L.mode === 'shape' && L.pit) {
            c.save();
            c.setLineDash([3, 3]);              // WPF dashes count in pen widths: 2 x 1.5 px
            c.lineWidth = 1.5;
            c.strokeStyle = L.pitLane;
            shapePath(c, L.pit, f);
            c.stroke();
            c.restore();
        }
        if (L.style === 'Strip') {
            if (L.mode === 'line') {
                const h = L.stripW;
                c.fillStyle = L.strip;
                c.beginPath();
                if (L.vertical) {
                    c.roundRect(L.cross - h / 2, L.alongPad - h / 2, h, L.length + h, Math.min(L.round, h / 2));
                } else {
                    c.roundRect(L.alongPad - h / 2, L.cross - h / 2, L.length + h, h, Math.min(L.round, h / 2));
                }
                c.fill();
            } else {
                c.lineWidth = L.stripW;
                c.strokeStyle = L.strip;
                trackPath(c, f);
                c.stroke();
            }
        } else if (L.style === 'Road') {
            // two thin lines along the track: a wide band with its middle cut out (on a layer of its own)
            if (!roadLayer) {
                roadLayer = document.createElement('canvas');
                roadLayer.width = canvas.width;
                roadLayer.height = canvas.height;
            }
            const road = roadLayer;
            const r = road.getContext('2d');
            r.setTransform(1, 0, 0, 1, 0, 0);
            r.globalCompositeOperation = 'source-over';
            r.clearRect(0, 0, road.width, road.height);
            r.scale(dpr, dpr);
            r.lineJoin = 'round';
            r.lineCap = 'butt';
            if (L.roadFill) {
                // the fill between the two lines, in the line colour
                c.save();
                c.lineCap = 'butt';
                c.lineWidth = L.roadGap;
                c.strokeStyle = L.roadFill;
                trackPath(c, f);
                c.stroke();
                c.restore();
            }
            r.strokeStyle = L.road;
            trackPath(r, f);
            r.lineWidth = L.roadGap + 1.5;
            r.stroke();
            r.globalCompositeOperation = 'destination-out';
            r.strokeStyle = '#000';                 // opaque: the cut must remove the band completely
            r.lineWidth = L.roadGap - 1.5;
            r.stroke();
            c.drawImage(road, 0, 0, L.width, L.height);
        } else {
            c.lineWidth = L.thickness;
            c.lineCap = 'round';
            c.strokeStyle = L.line;
            trackPath(c, f);
            c.stroke();
        }
    }

    // ------------------------------------------------------------------ Follow me

    /** Where the player is on the shape (or the pit lane) and which way the car drives there, in shape points. */
    function playerPose(me, pct) {
        const onShape = wrap(reverse ? offset - pct : pct + offset);
        const at = (q) => (me.inPit && pitAt(q)) || shapeAt(q);
        const a = at(onShape + 0.002);
        const b = at(onShape - 0.002);
        const sign = reverse ? -1 : 1;
        return { p: at(onShape), dx: sign * (a[0] - b[0]), dy: sign * (a[1] - b[1]) };
    }

    /** Turns the camera towards the driving direction (smoothed, the shorter way round) and sets view for this frame. */
    function moveCamera(pose, now) {
        const target = Math.hypot(pose.dx, pose.dy) > 1e-6 ? -Math.PI / 2 - Math.atan2(pose.dy, pose.dx) : (cam ? cam.angle : 0);
        if (!cam || Math.hypot(pose.p[0] - cam.x, pose.p[1] - cam.y) > CAM_JUMP * trackLong) {
            cam = { angle: target, x: pose.p[0], y: pose.p[1], t: now };
        } else {
            const k = 1 - Math.exp(-Math.max(0, now - cam.t) / CAM_SECONDS);
            const turn = ((target - cam.angle) % (2 * Math.PI) + 3 * Math.PI) % (2 * Math.PI) - Math.PI;
            cam.angle += turn * k;
            cam.x = pose.p[0];
            cam.y = pose.p[1];
            cam.t = now;
        }
        const s = Math.max(L.width, L.height) / (L.zoom * trackLong);
        const cos = Math.cos(cam.angle) * s;
        const sin = Math.sin(cam.angle) * s;
        const cx = L.width / 2;
        const cy = L.height * CAM_Y;
        const x0 = cam.x;
        const y0 = cam.y;
        view = (x, y) => [cx + (x - x0) * cos - (y - y0) * sin, cy + (x - x0) * sin + (y - y0) * cos];
    }

    // ------------------------------------------------------------------ every frame

    SL.draw((now) => {
        if (!L || !track) {
            return;
        }
        if (!sample) {
            frames++;
        }
        if (now - statsSent >= 1) {
            // once a second: how often the map drew live cars and how far in the past it shows them (data check)
            if (frames > 0) {
                SL.send({ type: 'track-stats', frames, delay: L.smooth ? delay : 0 });
            }
            frames = 0;
            statsSent = now;
        }
        ctx.setTransform(1, 0, 0, 1, 0, 0);
        ctx.clearRect(0, 0, canvas.width, canvas.height);
        ctx.drawImage(track, 0, 0);
        ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

        const me = cars.find((c) => c.i === player);
        const hasPlayer = !!me;
        const centred = L.centred && hasPlayer && L.mode !== 'shape';
        const playerPct = hasPlayer ? shown(me, now) : 0;

        // Follow me: the track is drawn here, turned and zoomed around the player; without a player the whole shape
        view = null;
        const follow = following();
        if (follow) {
            ctx.save();
            ctx.beginPath();
            ctx.roundRect(0, 0, L.width, L.height, L.round);
            ctx.clip();
            if (hasPlayer) {
                moveCamera(playerPose(me, playerPct), now);
            } else {
                cam = null;
            }
            drawLines(ctx, view);
        }

        if (L.startLine !== 'Off') {
            if (L.mode === 'shape') {
                startLine(wrap(offset), now);
                if (!L.closed) {
                    startLine(1, now);      // a stage: the finish at its end
                }
            } else if (L.mode === 'ring') {
                startLine(ringAngle(0, playerPct, centred), now);
            } else if (centred) {
                const f = lineFraction(0, playerPct, true);
                if (f !== null) {
                    startLine(f, now);
                }
            } else {
                startLine(0, now);
                startLine(1, now);
            }
        }

        const drawn = [];
        for (const car of cars) {
            const pct = shown(car, now);
            let at;
            if (L.mode === 'shape') {
                // on a stage the finish stays at the end instead of wrapping round to the start
                const along = reverse ? offset - pct : pct + offset;
                const onShape = L.closed ? wrap(along) : Math.max(0, Math.min(1, along));
                at = (car.inPit && pitAt(onShape)) || shapeAt(onShape);
                if (view) {
                    at = view(at[0], at[1]);
                }
            } else if (L.mode === 'ring') {
                at = ringPoint(ringAngle(pct, playerPct, centred), L.ringR);
            } else {
                const f = lineFraction(pct, playerPct, centred);
                if (f === null) {
                    continue;
                }
                at = linePoint(f, L.cross);
            }
            const rank = car.p ? 3 : car.pit ? 0 : car.o ? 1 : 2;
            drawn.push({ car, at, rank, distance: hasPlayer ? Math.abs(signed(car.at, playerPct)) : 0 });
        }

        // on top where circles overlap: the player, the own class, other classes, cars in the pit. Right around the player the
        // closest lies on top; in a pack further away the better position, so the front of the pack stays readable.
        for (const d of drawn) {
            d.near = hasPlayer && d.distance <= NEAR_PLAYER;
        }
        drawn.sort((a, b) => a.rank - b.rank || (a.near - b.near) || (a.near ? b.distance - a.distance : 0) || b.car.pos - a.car.pos);
        if (L.radio && talking >= 0) {
            for (const d of drawn) {
                if (d.car.i === talking) {
                    waves(d, now);
                }
            }
        }
        for (const d of drawn) {
            drawCar(d.car, d.at);
        }
        if (follow) {
            ctx.restore();
        }
    });

    /** The start/finish line across the track: plain, or the Shiftline colours running along it. */
    function startLine(at, now) {
        const half = L.reach + 2;
        let centre;
        let across;
        if (L.mode === 'shape') {
            const mark = iracing && L.startMark;
            centre = mark ? [L.startMark[0], L.startMark[1]] : shapeAt(at);
            across = mark ? [L.startMark[2], L.startMark[3]] : shapeAcross(at);
            if (view) {
                // the same turn as the track, without its zoom: the line keeps its length on screen
                const o = view(centre[0], centre[1]);
                const e = view(centre[0] + across[0], centre[1] + across[1]);
                const len = Math.hypot(e[0] - o[0], e[1] - o[1]) || 1;
                centre = o;
                across = [(e[0] - o[0]) / len, (e[1] - o[1]) / len];
            }
        } else if (L.mode === 'ring') {
            centre = ringPoint(at, L.ringR);
            const out = ringPoint(at, L.ringR + 1);
            across = [out[0] - centre[0], out[1] - centre[1]];
        } else {
            centre = linePoint(at, L.cross);
            across = L.vertical ? [1, 0] : [0, 1];
        }
        const x0 = centre[0] - across[0] * half;
        const y0 = centre[1] - across[1] * half;
        const x1 = centre[0] + across[0] * half;
        const y1 = centre[1] + across[1] * half;
        let style = START[L.startLine];
        if (!style) {
            // one run of the four colours over the length of the line, moving along it once in FLOW_SECONDS
            const phase = (now % FLOW_SECONDS) / FLOW_SECONDS;
            const len = 2 * half;
            const sx = x0 - across[0] * len * (1 - phase);
            const sy = y0 - across[1] * len * (1 - phase);
            const g = ctx.createLinearGradient(sx, sy, sx + across[0] * 2 * len, sy + across[1] * 2 * len);
            for (let i = 0; i <= 8; i++) {
                g.addColorStop(i / 8, SHIFTLINE[i % 4]);
            }
            style = g;
        }
        ctx.lineWidth = 2;
        ctx.lineCap = 'butt';
        ctx.strokeStyle = style;
        ctx.beginPath();
        ctx.moveTo(x0, y0);
        ctx.lineTo(x1, y1);
        ctx.stroke();
    }

    /** Two thin rings running one after the other from the circle outwards and fading: on the radio. */
    function waves(d, now) {
        const r = d.car.p ? L.playerR : L.dot / 2;
        ctx.lineWidth = 1.5;
        ctx.strokeStyle = L.wave || d.car.c;
        for (let k = 0; k < 2; k++) {
            const x = wrap((now - k * WAVE_SECONDS / 2) / WAVE_SECONDS);
            const grow = 1 - (1 - x) * (1 - x);
            ctx.globalAlpha = 0.85 * (1 - x);
            ctx.beginPath();
            ctx.arc(d.at[0], d.at[1], r * (1 + WAVE_REACH * grow), 0, 2 * Math.PI);
            ctx.stroke();
        }
        ctx.globalAlpha = 1;
    }

    function circle(x, y, r) {
        ctx.beginPath();
        ctx.arc(x, y, Math.max(0, r), 0, 2 * Math.PI);
    }

    /** The glass edge: the class colour a little darker (75 %) and see-through (40 %). */
    function glass(colour) {
        const m = /rgba?\(([\d.]+),([\d.]+),([\d.]+)/.exec(colour || '');
        return m ? 'rgba(' + Math.floor(m[1] * 0.75) + ',' + Math.floor(m[2] * 0.75) + ',' + Math.floor(m[3] * 0.75) + ',0.4)' : 'rgba(47,126,183,0.4)';
    }

    function drawCar(car, at) {
        const [x, y] = at;
        const r = car.p ? L.playerR - RING_OUTSET : L.dot / 2;
        // one ring at most: the player's own (violet with the fastest lap), else a lap ring, else the fastest lap
        const ring = car.p ? (car.f ? FASTEST : PLAYER_RING) : car.l > 0 ? LAP_AHEAD : car.l < 0 ? LAP_BEHIND : car.f ? FASTEST : null;
        // the number gets the same room in every circle; a ring lies over the glass edge and a little outside (RING_OUTSET)
        const disc = r;
        const inner = r - 1.5;
        if (car.pit) {
            ctx.globalAlpha = 0.55;
        } else {
            ctx.fillStyle = car.c;
            circle(x, y, disc);
            ctx.fill();
        }
        if (ring) {
            ctx.lineWidth = 2.5;
            ctx.strokeStyle = ring;
            circle(x, y, r - 1.5 + 1.25);
            ctx.stroke();
            ctx.lineWidth = 1;
            ctx.strokeStyle = EDGE;
            circle(x, y, r + RING_OUTSET - 0.5);
            ctx.stroke();
        } else {
            ctx.lineWidth = 1.5;
            ctx.strokeStyle = glass(car.c);
            circle(x, y, r - 0.75);
            ctx.stroke();
        }
        if (car.pit) {
            ctx.lineWidth = 2;
            ctx.strokeStyle = car.c;
            circle(x, y, inner - 1);
            ctx.stroke();
        }
        if (car.t) {
            // the figures centred by their ink, not by the font's line height (as the WPF map draws their outline)
            const f = figure(car.t, 2 * inner);
            ctx.font = f.font;
            ctx.fillStyle = car.k;
            ctx.textAlign = 'left';
            ctx.textBaseline = 'alphabetic';
            ctx.fillText(car.t, x - f.cx, y - f.cy);
        }
        ctx.globalAlpha = 1;
    }

    /** Font and ink middle of a number for a disc: 55 % of the diameter high, smaller when wider than 82 % of it. */
    function figure(text, diameter) {
        const key = text + '|' + Math.round(diameter * 10);
        let f = figures.get(key);
        if (f) {
            return f;
        }
        const family = '"' + (L.font || 'Segoe UI') + '", "Segoe UI", sans-serif';
        let size = diameter * 0.55;
        ctx.font = '700 ' + size + 'px ' + family;
        let m = ctx.measureText(text);
        const room = diameter * 0.82;
        if (m.width > room) {
            size = size * room / m.width;
            ctx.font = '700 ' + size + 'px ' + family;
            m = ctx.measureText(text);
        }
        f = {
            font: ctx.font,
            cx: (m.actualBoundingBoxRight - m.actualBoundingBoxLeft) / 2,
            cy: (m.actualBoundingBoxDescent - m.actualBoundingBoxAscent) / 2,
        };
        figures.set(key, f);
        return f;
    }
})();
