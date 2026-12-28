// Translates what index.html contains outside of Blazor: the language of the page, which decides
// how a screen reader pronounces it, and the banner that has to work after Blazor has failed.
export function localize(language, message, reload) {
    document.documentElement.lang = language;
    const banner = document.getElementById('blazor-error-ui');
    banner.querySelector('.message').textContent = message;
    banner.querySelector('.reload').textContent = reload;
}
