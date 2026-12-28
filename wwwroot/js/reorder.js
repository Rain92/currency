// Touch drag-to-reorder for the currency list.
//
// HTML5 drag-and-drop does not fire on Android touch, so this uses Pointer Events with pointer
// capture. While a row is held, the dragged row follows the finger and the rows it passes slide
// out of the way; on release the resulting index is handed back to Blazor.

const SCROLL_EDGE = 64;   // px from the viewport edge that triggers auto-scroll
const SCROLL_STEP = 8;

export function attach(container, dotNetRef) {
    if (!container) return null;

    // One set of listeners per list: with two, every drop would move its row twice.
    container.disposeReorder?.();

    const state = {
        pointerId: null, row: null, rows: [], centers: [],
        from: -1, to: -1, height: 0, startY: 0, pointerY: 0, scroller: null,
    };

    function rowsOf() {
        return Array.from(container.querySelectorAll('[data-row]'));
    }

    function onPointerDown(ev) {
        const handle = ev.target.closest('[data-handle]');
        if (!handle || !container.contains(handle)) return;
        if (state.pointerId !== null) return;

        const row = handle.closest('[data-row]');
        if (!row) return;

        state.rows = rowsOf();
        state.from = state.rows.indexOf(row);
        if (state.from < 0) return;

        state.pointerId = ev.pointerId;
        state.row = row;
        state.to = state.from;
        state.height = row.offsetHeight;
        // Document coordinates throughout, so auto-scrolling mid-drag does not invalidate the
        // anchors captured here.
        state.startY = ev.clientY + window.scrollY;
        state.pointerY = ev.clientY;
        state.centers = state.rows.map(r => {
            const b = r.getBoundingClientRect();
            return b.top + window.scrollY + b.height / 2;
        });

        handle.setPointerCapture(ev.pointerId);
        container.classList.add('reordering');
        row.classList.add('dragging');
        ev.preventDefault();
    }

    function onPointerMove(ev) {
        if (ev.pointerId !== state.pointerId) return;
        state.pointerY = ev.clientY;
        follow();
        autoScroll();
        ev.preventDefault();
    }

    // Puts the row under the finger and works out where it would land. Depends on the scroll
    // position as much as on the finger, so auto-scrolling has to call it too.
    function follow() {
        const own = state.centers[state.from];
        // Not past either end of the list: the row would stretch the page, and auto-scrolling would
        // then go on for as long as the finger stays at the edge.
        const dy = Math.min(Math.max(state.pointerY + window.scrollY - state.startY,
            state.centers[0] - own), state.centers.at(-1) - own);
        state.row.style.transform = `translateY(${dy}px)`;

        const center = own + dy;

        let to = state.from;
        for (let i = 0; i < state.rows.length; i++) {
            if (i === state.from) continue;
            if (i > state.from && center >= state.centers[i]) to = Math.max(to, i);
            if (i < state.from && center <= state.centers[i]) to = Math.min(to, i);
        }

        if (to !== state.to) {
            state.to = to;
            // Shift everything between the origin and the drop target by one row height.
            for (let i = 0; i < state.rows.length; i++) {
                if (i === state.from) continue;
                let shift = 0;
                if (state.from < to && i > state.from && i <= to) shift = -state.height;
                else if (state.from > to && i >= to && i < state.from) shift = state.height;
                state.rows[i].style.transform = shift ? `translateY(${shift}px)` : '';
            }
        }
    }

    // Dragging towards the top or bottom of the screen keeps the list moving.
    function scrollDirection() {
        if (state.pointerY < SCROLL_EDGE) return -1;
        if (state.pointerY > window.innerHeight - SCROLL_EDGE) return 1;
        return 0;
    }

    function autoScroll() {
        if (scrollDirection() === 0) { stopScrolling(); return; }
        state.scroller ??= setInterval(() => {
            window.scrollBy(0, scrollDirection() * SCROLL_STEP);
            follow();
        }, 16);
    }

    function stopScrolling() {
        clearInterval(state.scroller);
        state.scroller = null;
    }

    async function onPointerUp(ev) {
        if (ev.pointerId !== state.pointerId) return;

        state.pointerY = ev.clientY;
        follow();
        const { from, to } = state;
        cleanup();

        if (from >= 0 && to >= 0 && from !== to) {
            await dotNetRef.invokeMethodAsync('MoveRow', from, to);
        }
    }

    // The system took the gesture over, e.g. for a notification: put the row back.
    function onPointerCancel(ev) {
        if (ev.pointerId === state.pointerId) cleanup();
    }

    function cleanup() {
        stopScrolling();
        for (const r of state.rows) r.style.transform = '';
        if (state.row) state.row.classList.remove('dragging');
        container.classList.remove('reordering');
        state.pointerId = null;
        state.row = null;
        state.rows = [];
    }

    container.addEventListener('pointerdown', onPointerDown);
    container.addEventListener('pointermove', onPointerMove);
    container.addEventListener('pointerup', onPointerUp);
    container.addEventListener('pointercancel', onPointerCancel);

    function dispose() {
        cleanup();
        container.removeEventListener('pointerdown', onPointerDown);
        container.removeEventListener('pointermove', onPointerMove);
        container.removeEventListener('pointerup', onPointerUp);
        container.removeEventListener('pointercancel', onPointerCancel);
        if (container.disposeReorder === dispose) delete container.disposeReorder;
    }

    container.disposeReorder = dispose;
    return { dispose };
}

/// Focus helper for the search field — the WebView will not focus a freshly rendered input.
export function focus(el) {
    if (el) setTimeout(() => el.focus(), 50);
}
