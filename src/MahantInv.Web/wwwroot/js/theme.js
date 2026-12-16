// Theme panel (Views/Shared/_ThemePanel.cshtml): applies an AdminLTE skin to the header, the sidebar and Bootstrap's
// "primary" colour, and keeps the choice in a cookie so the server renders it on the next page (Utility/ThemeSkins.cs).
// Light / dark / auto is AdminLTE's own ColorMode, in adminlte.js.
(function () {
    const COOKIE = 'mi-skin';

    function applyRegion(selector, cssClass, theme) {
        const element = document.querySelector(selector);
        element.classList.remove(...element.dataset.skinClass.split(' '));
        element.classList.add(...cssClass.split(' '));
        element.dataset.skinClass = cssClass;
        element.setAttribute('data-bs-theme', theme); // empty: follows the page's light/dark mode
    }

    document.querySelectorAll('[data-skin]').forEach(button => button.addEventListener('click', () => {
        const skin = button.dataset;
        applyRegion('.app-header', skin.headerClass, skin.headerTheme);
        applyRegion('.app-sidebar', skin.sidebarClass, skin.sidebarTheme);
        document.documentElement.setAttribute('data-lte-primary', skin.primary);
        document.querySelectorAll('[data-skin]').forEach(b => b.setAttribute('aria-pressed', String(b === button)));
        document.cookie = `${COOKIE}=${skin.skin}; path=${baseUrl}; max-age=31536000; samesite=lax`;
    }));

    // Thin scrollbar for a long menu; phones keep their native touch scrolling
    const menu = document.querySelector('.sidebar-wrapper');
    if (menu && window.innerWidth > 992) {
        OverlayScrollbarsGlobal.OverlayScrollbars(menu, { scrollbars: { autoHide: 'leave', clickScroll: true } });
    }
})();
