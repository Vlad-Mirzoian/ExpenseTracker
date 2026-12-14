// Runs in <head> before the page is drawn, so that a theme chosen in the menu shows without a
// flash of the other one. With nothing chosen the system decides (see Styles/app.css).
(() => {
    'use strict';
    try {
        const theme = localStorage.getItem('theme');
        if (theme === 'light' || theme === 'dark') {
            document.documentElement.dataset.theme = theme;
        }
    } catch {
        // Storage can be switched off: the system theme applies then.
    }
})();
