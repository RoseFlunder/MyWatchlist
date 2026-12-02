// Shared helpers for the MyWatchlist UI (website and Android app).

// Per-device preferences (the Android app's WebView keeps localStorage too).
window.mwPrefs = {
    get: key => { try { return localStorage.getItem('mw.' + key); } catch { return null; } },
    set: (key, value) => {
        try {
            if (value == null) localStorage.removeItem('mw.' + key);
            else localStorage.setItem('mw.' + key, value);
        } catch { }
    },
};
window.mwScrollTop = () => document.getElementById('app-scroll')?.scrollTo(0, 0);

// Size the app shell to the really visible height. Some mobile browsers report 100dvh including
// their own toolbar, which would push the bottom menu underneath it.
(function () {
    // Firefox for Android lays its toolbar over the bottom of the page (when it sits at the bottom)
    // and never hides it on a non-scrolling page – so there the menu goes to the top instead.
    const ua = navigator.userAgent;
    if (/Android/i.test(ua) && /Firefox|FxiOS|Fennec/i.test(ua))
        document.documentElement.classList.add('nav-top');

    const setH = () => document.documentElement.style.setProperty('--app-h', window.innerHeight + 'px');
    setH();
    window.addEventListener('resize', setH);
    window.addEventListener('orientationchange', () => setTimeout(setH, 300));
    window.visualViewport?.addEventListener('resize', setH);
})();

// Open back handlers (detail sheets, sub-views; topmost last – Shared/BackHandler.razor), so the
// phone's back button can close them before leaving the screen.
window.mwSheets = (function () {
    const stack = [];
    return {
        open: (id, ref) => { stack.push({ id, ref }); },
        close: id => {
            const i = stack.findIndex(s => s.id === id);
            if (i >= 0) stack.splice(i, 1);
        },
        // Closes the topmost sheet; false when none is open.
        closeTop: () => {
            const top = stack.pop();
            if (!top) return false;
            top.ref.invokeMethodAsync('CloseFromBack').catch(() => { });
            return true;
        },
    };
})();

// Called by the Android app on the system back button. Returns true when it handled it.
window.mwHandleBack = () => window.mwSheets.closeTop();
