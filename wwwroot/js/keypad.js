// Keeps the row being typed into clear of the keypad.
//
// The keypad is fixed over the bottom of the screen, and the sticky header covers the top, so the
// usable band is what lies between them. A row outside it is scrolled just far enough to be back
// inside — nowhere near enough to count as centring it, which would throw the list around on
// every tap.

const MARGIN = 12;

export function reveal() {
    const row = document.querySelector('.row.is-editing-amount');
    const pad = document.querySelector('.keypad');
    if (!row || !pad) return;

    const box = row.getBoundingClientRect();
    const top = (document.querySelector('.topbar')?.getBoundingClientRect().bottom ?? 0) + MARGIN;
    const bottom = pad.getBoundingClientRect().top - MARGIN;

    // Below the keypad's top edge wins over above the header: a row taller than the gap should
    // end up readable rather than half under the keys.
    if (box.bottom > bottom) window.scrollBy({ top: box.bottom - bottom, behavior: 'smooth' });
    else if (box.top < top) window.scrollBy({ top: box.top - top, behavior: 'smooth' });
}
