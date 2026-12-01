// Runs synchronously in <head>, after the stylesheets and before first paint.
// Applies the saved theme (light | dark | system) so there is never a flash of the wrong theme.
(function () {
  "use strict";
  var KEY = "oncue.theme";
  var root = document.documentElement;
  var media = window.matchMedia("(prefers-color-scheme: dark)");
  var listeners = [];

  function readPref() {
    try { return localStorage.getItem(KEY) || "system"; } catch (e) { return "system"; }
  }

  function resolve(pref) {
    return pref === "dark" || (pref === "system" && media.matches) ? "dark" : "light";
  }

  function syncThemeColor() {
    var meta = document.querySelector('meta[name="theme-color"]');
    if (!meta) return;
    var bg = getComputedStyle(root).getPropertyValue("--color-bg").trim();
    if (bg) meta.setAttribute("content", bg);
  }

  function apply(pref) {
    var resolved = resolve(pref);
    root.setAttribute("data-theme", resolved);
    root.setAttribute("data-theme-pref", pref);
    syncThemeColor();
    for (var i = 0; i < listeners.length; i++) {
      try { listeners[i](resolved, pref); } catch (e) { /* ignore listener errors */ }
    }
    return resolved;
  }

  media.addEventListener("change", function () {
    if (readPref() === "system") apply("system");
  });

  window.ocTheme = {
    get: readPref,
    resolved: function () { return resolve(readPref()); },
    set: function (pref) {
      try { localStorage.setItem(KEY, pref); } catch (e) { /* storage unavailable */ }
      return apply(pref);
    },
    onChange: function (fn) { listeners.push(fn); },
  };

  apply(readPref());
})();

// Language (web head): "en" | "nl", or nothing for the browser language. Program.cs reads it before the app
// starts, because the culture must be set before the first render (and before satellite assemblies load).
(function () {
  "use strict";
  var KEY = "oncue.lang";
  window.ocLang = {
    get: function () {
      try { return localStorage.getItem(KEY); } catch (e) { return null; }
    },
    set: function (code) {
      try {
        if (code) localStorage.setItem(KEY, code); else localStorage.removeItem(KEY);
      } catch (e) { /* storage unavailable */ }
    },
    device: function () {
      return (navigator.languages && navigator.languages[0]) || navigator.language || "en";
    },
  };
})();
