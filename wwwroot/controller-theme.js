(() => {
    const root = document.documentElement;
    const brandKey = 'castmenow-controller-brand';
    const themeKey = 'castmenow-controller-theme';

    function readPreference(key, values, fallback) {
        for (const storageName of ['sessionStorage', 'localStorage']) {
            try {
                const value = window[storageName].getItem(key);
                if (values.includes(value)) return value;
            } catch {}
        }
        return fallback;
    }

    function savePreference(key, value) {
        try {
            window.localStorage.setItem(key, value);
        } catch {
            try { window.sessionStorage.setItem(key, value); } catch {}
            return;
        }
        try { window.sessionStorage.removeItem(key); } catch {}
    }

    let brand = readPreference(brandKey, ['menow', 'eltra'], 'menow');
    let eltraTheme = readPreference(themeKey, ['dark', 'light'], 'light');

    function applyAppearance() {
        root.dataset.brand = brand;
        root.dataset.theme = brand === 'menow' ? 'dark' : eltraTheme;

        const eltraStyles = document.getElementById('controller-eltra-styles');
        if (eltraStyles) eltraStyles.disabled = brand !== 'eltra';

        const toggle = document.getElementById('controller-theme');
        if (toggle) {
            toggle.hidden = brand !== 'eltra';
            toggle.setAttribute('aria-pressed', eltraTheme === 'dark');
            const label = eltraTheme === 'dark' ? 'Switch to light mode' : 'Switch to dark mode';
            toggle.setAttribute('aria-label', label);
            toggle.title = label;
        }

        const brandInput = document.getElementById('controller-brand');
        if (brandInput) brandInput.value = brand;
    }

    applyAppearance();

    // The theme script runs before the stylesheets, so update the Eltra link
    // as soon as the parser adds it and before the browser paints the page.
    const stylesObserver = new MutationObserver(() => {
        const eltraStyles = document.getElementById('controller-eltra-styles');
        if (!eltraStyles) return;
        eltraStyles.disabled = brand !== 'eltra';
        stylesObserver.disconnect();
    });
    stylesObserver.observe(root, { childList: true, subtree: true });

    document.addEventListener('DOMContentLoaded', () => {
        stylesObserver.disconnect();
        applyAppearance();

        document.getElementById('controller-brand')?.addEventListener('change', event => {
            brand = event.target.value === 'eltra' ? 'eltra' : 'menow';
            savePreference(brandKey, brand);
            applyAppearance();
        });

        document.getElementById('controller-theme')?.addEventListener('click', () => {
            if (brand !== 'eltra') return;
            eltraTheme = eltraTheme === 'dark' ? 'light' : 'dark';
            savePreference(themeKey, eltraTheme);
            applyAppearance();
        });
    });
})();
