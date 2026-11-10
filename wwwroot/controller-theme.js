(() => {
    const key = 'castmenow-controller-theme';

    function readPreference(storageName) {
        try {
            const value = window[storageName].getItem(key);
            return value === 'dark' || value === 'light' ? value : null;
        } catch {
            return null;
        }
    }

    document.documentElement.dataset.theme = readPreference('sessionStorage') ?? readPreference('localStorage') ?? 'light';

    document.addEventListener('DOMContentLoaded', () => {
        const toggle = document.getElementById('controller-theme');

        function showTheme(theme) {
            document.documentElement.dataset.theme = theme;
            toggle.setAttribute('aria-pressed', theme === 'dark');
            toggle.title = theme === 'dark' ? 'Switch to light mode' : 'Switch to dark mode';
        }

        toggle.addEventListener('click', () => {
            const next = document.documentElement.dataset.theme === 'dark' ? 'light' : 'dark';
            showTheme(next);

            try {
                window.localStorage.setItem(key, next);
            } catch {
                try { window.sessionStorage.setItem(key, next); } catch {}
                return;
            }
            try { window.sessionStorage.removeItem(key); } catch {}
        });

        showTheme(document.documentElement.dataset.theme);
        toggle.hidden = false;
    });
})();
