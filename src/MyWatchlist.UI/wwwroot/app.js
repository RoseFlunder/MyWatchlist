// Shared helpers for the MyWatchlist UI (website and Android app).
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
