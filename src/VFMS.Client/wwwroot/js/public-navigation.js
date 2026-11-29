const navigationStates = new Map();

// Text links while everything fits; icons (is-compact) once the bar would overflow, e.g. when it shrinks on scroll.
// The width the text needs is remembered when it overflows, so later checks never flip the classes just to measure
// (that would restart the swap animation on every resize frame). full = re-measure from text mode (first run, fonts loaded).
const textWidths = new WeakMap();
function fit(nav, full = false) {
    if (full) {
        nav.classList.remove('nav-anim', 'is-compact');
        textWidths.delete(nav);
    }
    if (nav.classList.contains('is-compact')) {
        if (nav.clientWidth >= (textWidths.get(nav) ?? Infinity)) nav.classList.remove('is-compact');
        else return;
    } else if (nav.scrollWidth > nav.clientWidth + 1) {
        textWidths.set(nav, nav.scrollWidth);
        nav.classList.add('is-compact');
    } else return;
    // A switch happened: animate it, unless this is the first layout of the page.
    if (!full) nav.classList.add('nav-anim');
}

export function sync(ownerId, nav, isHome) {
    if (!nav) return;
    let state = navigationStates.get(ownerId);
    if (state && state.nav !== nav) {
        dispose(ownerId);
        state = null;
    }
    if (!state) {
        state = { nav, isHome, mode: null, frame: null, update: null, onScroll: null };
        state.update = () => {
            const scrolled = window.scrollY > 24;
            const mode = scrolled ? 'floating' : 'resting';
            if (mode === state.mode) return;
            state.mode = mode;

            nav.classList.toggle('is-scrolled', scrolled);
        };
        state.onScroll = () => {
            if (state.frame !== null) return;
            state.frame = window.requestAnimationFrame(() => {
                state.frame = null;
                state.update();
            });
        };
        state.resize = new ResizeObserver(() => fit(nav));
        state.resize.observe(nav);
        document.fonts?.ready.then(() => fit(nav, true));
        fit(nav, true);
        navigationStates.set(ownerId, state);
        window.addEventListener('scroll', state.onScroll, { passive: true });
    }
    if (state.isHome !== isHome) state.mode = null;
    state.isHome = isHome;
    state.update();
    fit(nav);
}

export function dispose(ownerId) {
    const state = navigationStates.get(ownerId);
    if (!state) return;
    window.removeEventListener('scroll', state.onScroll);
    state.resize?.disconnect();
    if (state.frame !== null) window.cancelAnimationFrame(state.frame);
    navigationStates.delete(ownerId);
}
