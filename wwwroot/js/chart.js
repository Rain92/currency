// Chart scrubber: drag across the chart to read the value at that date.
//
// All the data it needs (viewBox coordinates plus pre-formatted date and value strings) is
// embedded in the SVG by the C# side, so nothing round-trips to .NET while the finger moves —
// a pointermove-per-render through interop is far too slow on a phone.

export function attach(area) {
    if (!area) return;

    const readoutDate = area.querySelector('[data-readout-date]');
    const readoutValue = area.querySelector('[data-readout-value]');
    const wrap = area.querySelector('[data-chart-wrap]');
    if (!wrap) return;

    // Declared before the initial show() below: show() closes over it, and a `let` read before
    // its declaration is a temporal-dead-zone error, not undefined.
    //
    // The marker stays put after the finger lifts — the readout keeps showing that point, so
    // hiding the line would leave a number with nothing pointing at it.
    let selected = false;
    let dragging = false;

    function current() {
        const s = wrap.querySelector('svg.chart');
        return { svg: s, pts: readPoints(s) };
    }

    function show(i) {
        const { svg: s, pts } = current();
        if (!s || !pts || i < 0 || i >= pts.X.length) return;

        const cursor = s.querySelector('.cursor');
        if (cursor) {
            const line = cursor.querySelector('.cursor-line');
            const dot = cursor.querySelector('.cursor-dot');
            if (line) { line.setAttribute('x1', pts.X[i]); line.setAttribute('x2', pts.X[i]); }
            if (dot) { dot.setAttribute('cx', pts.X[i]); dot.setAttribute('cy', pts.Y[i]); }
            cursor.setAttribute('opacity', selected ? '1' : '0');
        }

        if (readoutDate) readoutDate.textContent = pts.D[i];
        if (readoutValue) readoutValue.textContent = pts.V[i];
        wrap.dataset.scrubIndex = String(i);
    }

    // Reset to the newest sample whenever a new range replaces the SVG.
    selected = false;
    const initial = readPoints(wrap.querySelector('svg.chart'));
    show(initial ? initial.X.length - 1 : -1);

    if (wrap.dataset.scrubBound === '1') return;
    wrap.dataset.scrubBound = '1';

    function indexAt(clientX) {
        const { svg: s, pts } = current();
        if (!s || !pts || pts.X.length === 0) return -1;

        const rect = s.getBoundingClientRect();
        if (rect.width === 0) return -1;

        const viewWidth = s.viewBox.baseVal.width || rect.width;
        const x = (clientX - rect.left) / rect.width * viewWidth;
        return nearest(pts.X, x);
    }

    function onDown(ev) {
        dragging = true;
        selected = true;
        wrap.setPointerCapture?.(ev.pointerId);
        const i = indexAt(ev.clientX);
        if (i >= 0) show(i);
    }

    function onMove(ev) {
        // Only while the pointer is down — otherwise a mouse hover would drag the marker around.
        if (!dragging) return;
        const i = indexAt(ev.clientX);
        if (i >= 0) show(i);
        // touch-action: pan-y already lets vertical scrolling through; this stops the horizontal
        // drag from also being interpreted as a text selection.
        ev.preventDefault();
    }

    function onUp() {
        dragging = false;
        // Marker and readout both stay on the inspected point; a new range resets them.
    }

    function onKey(ev) {
        if (ev.key !== 'ArrowLeft' && ev.key !== 'ArrowRight') return;
        const { pts } = current();
        if (!pts) return;
        const from = Number(wrap.dataset.scrubIndex ?? pts.X.length - 1);
        const step = ev.key === 'ArrowLeft' ? -1 : 1;
        const to = Math.min(Math.max(from + step, 0), pts.X.length - 1);
        selected = true;
        show(to);
        ev.preventDefault();
    }

    wrap.addEventListener('pointerdown', onDown);
    wrap.addEventListener('pointermove', onMove);
    wrap.addEventListener('pointerup', onUp);
    wrap.addEventListener('pointercancel', onUp);
    wrap.addEventListener('pointerleave', onUp);
    wrap.addEventListener('keydown', onKey);
}

function readPoints(svg) {
    if (!svg || !svg.dataset.points) return null;
    try {
        const p = JSON.parse(svg.dataset.points);
        return p && Array.isArray(p.X) && p.X.length ? p : null;
    } catch {
        return null;
    }
}

/// Nearest sample to a viewBox x. The x array is ascending, so binary search it.
function nearest(xs, x) {
    let lo = 0, hi = xs.length - 1;
    while (lo < hi) {
        const mid = (lo + hi) >> 1;
        if (xs[mid] < x) lo = mid + 1; else hi = mid;
    }
    if (lo > 0 && Math.abs(xs[lo - 1] - x) <= Math.abs(xs[lo] - x)) lo--;
    return lo;
}
