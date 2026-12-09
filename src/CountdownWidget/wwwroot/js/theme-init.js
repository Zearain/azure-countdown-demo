// Applies the saved theme choice before the first paint so there is no flash of the wrong theme.
// Absent or invalid values mean "System": no attribute, the OS colour scheme applies.
try {
    const theme = localStorage.getItem('countdown.theme');
    if (theme === 'light' || theme === 'dark') {
        document.documentElement.setAttribute('data-theme', theme);
    }
} catch (e) { /* storage unavailable: stay on System */ }
