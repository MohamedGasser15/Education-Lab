(function (w, d) {
    'use strict';

    var STORAGE_KEY = 'theme';
    var LEGACY_KEY = 'color-theme';
    var root = d.documentElement;
    var listeners = [];

    // Disable CSS transitions during initial paint to prevent theme flash/animation
    root.classList.add('theme-initializing');

    function getSiteDefault() {
        return root.getAttribute('data-default-theme') || w.__EDULAB_DEFAULT_THEME__ || 'system';
    }

    function readStorage(key) {
        try {
            return w.localStorage ? w.localStorage.getItem(key) : null;
        } catch (e) {
            return null;
        }
    }

    function writeStorage(key, val) {
        try {
            if (!w.localStorage) return;
            if (val === null || val === undefined) {
                w.localStorage.removeItem(key);
            } else {
                w.localStorage.setItem(key, val);
            }
        } catch (e) { /* ignore storage restrictions */ }
    }

    // Migrate legacy 'color-theme' key used by Admin/Instructor layouts into canonical 'theme'
    function getPreference() {
        var saved = readStorage(STORAGE_KEY);
        if (saved === 'dark' || saved === 'light') {
            return saved;
        }
        var legacy = readStorage(LEGACY_KEY);
        if (legacy === 'dark' || legacy === 'light') {
            writeStorage(STORAGE_KEY, legacy);
            return legacy;
        }
        return 'system';
    }

    function systemPrefersDark() {
        return !!(w.matchMedia && w.matchMedia('(prefers-color-scheme: dark)').matches);
    }

    function resolveTheme(pref) {
        var p = pref || getPreference();
        if (p === 'dark' || p === 'light') return p;
        var siteDefault = getSiteDefault();
        if (siteDefault === 'dark' || siteDefault === 'light') return siteDefault;
        return systemPrefersDark() ? 'dark' : 'light';
    }

    function applyToDom(resolved) {
        var isDark = resolved === 'dark';
        if (isDark) {
            root.classList.add('dark');
        } else {
            root.classList.remove('dark');
        }
        root.setAttribute('data-theme', resolved);
        root.style.colorScheme = isDark ? 'dark' : 'light';
        syncIcons(isDark);
        listeners.forEach(function (fn) {
            try { fn(resolved, getPreference()); } catch (e) { }
        });
    }

    function syncIcons(isDark) {
        if (typeof isDark !== 'boolean') {
            isDark = root.classList.contains('dark');
        }
        // Admin & Instructor icon pair
        var darkIcon = d.getElementById('theme-toggle-dark-icon');
        var lightIcon = d.getElementById('theme-toggle-light-icon');
        if (darkIcon && lightIcon) {
            darkIcon.classList.toggle('hidden', isDark);
            lightIcon.classList.toggle('hidden', !isDark);
            return;
        }
        // Learner / public single-button icon
        var toggles = d.querySelectorAll('#theme-toggle, #theme-toggle-mobile');
        toggles.forEach(function (btn) {
            if (!btn.querySelector('#theme-toggle-dark-icon')) {
                btn.innerHTML = isDark
                    ? '<i class="fas fa-sun"></i>'
                    : '<i class="fas fa-moon"></i>';
            }
        });
    }

    function setTheme(mode) {
        if (mode === 'dark' || mode === 'light') {
            writeStorage(STORAGE_KEY, mode);
            writeStorage(LEGACY_KEY, mode);
        } else {
            writeStorage(STORAGE_KEY, null);
            writeStorage(LEGACY_KEY, null);
            mode = 'system';
        }
        var resolved = resolveTheme(mode);
        applyToDom(resolved);
        return resolved;
    }

    function toggle() {
        var next = root.classList.contains('dark') ? 'light' : 'dark';
        return setTheme(next);
    }

    function onChange(fn) {
        if (typeof fn === 'function') listeners.push(fn);
    }

    // Apply immediately before first paint
    applyToDom(resolveTheme());

    function finishInit() {
        syncIcons();
        w.requestAnimationFrame(function () {
            w.requestAnimationFrame(function () {
                root.classList.remove('theme-initializing');
            });
        });
    }

    if (d.readyState === 'loading') {
        d.addEventListener('DOMContentLoaded', finishInit);
    } else {
        finishInit();
    }

    // Cross-tab synchronization
    w.addEventListener('storage', function (e) {
        if (e.key === STORAGE_KEY || e.key === LEGACY_KEY) {
            applyToDom(resolveTheme());
        }
    });

    // Follow OS changes only when user preference is 'system'
    if (w.matchMedia) {
        var mq = w.matchMedia('(prefers-color-scheme: dark)');
        var onMqChange = function () {
            if (getPreference() === 'system') {
                applyToDom(resolveTheme('system'));
            }
        };
        if (mq.addEventListener) mq.addEventListener('change', onMqChange);
        else if (mq.addListener) mq.addListener(onMqChange);
    }

    w.EduLabTheme = {
        getPreference: getPreference,
        resolveTheme: resolveTheme,
        setTheme: setTheme,
        toggle: toggle,
        syncIcons: syncIcons,
        onChange: onChange
    };
})(window, document);
