// Runs before styles load, including on static account and marketing pages.
(() => {
    const key = 'moneybrain-theme';
    const system = matchMedia('(prefers-color-scheme: dark)');
    let mode = 'system';
    try {
        const saved = localStorage.getItem(key);
        if (saved === 'light' || saved === 'dark') mode = saved;
    } catch (error) {
        console.warn('Could not read the theme preference.', error);
    }

    function applyTheme() {
        const root = document.documentElement;
        root.dataset.theme = mode;
        root.dataset.bsTheme = mode === 'system' ? (system.matches ? 'dark' : 'light') : mode;
    }

    applyTheme();
    system.addEventListener('change', applyTheme);
    document.addEventListener('DOMContentLoaded', () => {
        Blazor.addEventListener('enhancedload', applyTheme);
    });

    document.addEventListener('beforetoggle', event => {
        if (event.target.id !== 'theme-options' || event.newState !== 'open') return;
        for (const button of event.target.querySelectorAll('[data-theme-choice]')) {
            button.setAttribute('aria-pressed', button.dataset.themeChoice === mode);
        }
    }, true);

    document.addEventListener('click', event => {
        const choice = event.target.closest('#theme-options [data-theme-choice]');
        if (!choice) return;
        mode = choice.dataset.themeChoice;
        applyTheme();
        try {
            localStorage.setItem(key, mode);
        } catch (error) {
            console.warn('Could not save the theme preference.', error);
        }
    });
})();
