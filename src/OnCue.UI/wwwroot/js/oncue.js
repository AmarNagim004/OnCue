// OnCue UI interop module. Imported once by UiInterop.cs.
// Rule of thumb: anything that follows a finger (drag, scroll, wheel) runs here at 60fps;
// .NET only hears about the *result* (snapped, selected, dismissed).

const reducedMotion = () => window.matchMedia("(prefers-reduced-motion: reduce)").matches;
const clamp = (v, min, max) => Math.min(max, Math.max(min, v));

/* ------------------------------------------------------------------ */
/* Theme                                                               */
/* ------------------------------------------------------------------ */

export function getThemePref() { return window.ocTheme?.get() ?? "system"; }
export function getResolvedTheme() { return window.ocTheme?.resolved() ?? "light"; }
export function setThemePref(pref) { return window.ocTheme?.set(pref) ?? "light"; }

export function watchTheme(dotnet) {
  window.ocTheme?.onChange((resolved) => dotnet.invokeMethodAsync("OnThemeChanged", resolved));
}

/** Small device-local preferences (not synced), e.g. the Calendar view. */
export function getLocalPref(key) { try { return localStorage.getItem("oncue." + key); } catch { return null; } }
export function setLocalPref(key, value) { try { localStorage.setItem("oncue." + key, value); } catch { /* storage off */ } }

/* Language: the page's lang attribute (the choice itself is kept by ILanguageStore). */
export function setLanguage(lang) { document.documentElement.lang = lang; }

/* ------------------------------------------------------------------ */
/* Shell: desktop layout and keyboard shortcuts                        */
/* ------------------------------------------------------------------ */

const WIDE = "(min-width: 900px)";
const SHORTCUTS = new Set(["t", "n", "/", "?", "d", "w", "m", "y", "l", "ArrowLeft", "ArrowRight"]);
let shellReady = false;

/** Reports desktop-layout changes and shortcut keys to .NET (ShellService). Returns whether the layout is wide now. */
export function initShell(dotnet) {
  const query = window.matchMedia(WIDE);
  if (!shellReady) {
    shellReady = true;
    query.addEventListener("change", (e) => dotnet.invokeMethodAsync("OnWideChanged", e.matches));
    document.addEventListener("keydown", (e) => {
      if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey || e.isComposing) return;
      const key = e.key.length === 1 ? e.key.toLowerCase() : e.key;
      if (!SHORTCUTS.has(key)) return;
      const target = e.target instanceof Element ? e.target : null;
      if (isTextInput(target) || target?.closest("[contenteditable]")) return;
      // A modal sheet (quick add, pickers) owns the keyboard; the desktop side panel doesn't.
      if (document.querySelector(".oc-sheet-root:not(.is-side)")) return;
      // Controls that use the arrow keys themselves keep them.
      if (key.startsWith("Arrow") && target?.closest("[role=radiogroup], [role=tablist], [role=slider], .oc-wheel, .oc-pager")) return;
      e.preventDefault();
      dotnet.invokeMethodAsync("OnShortcutPressed", key);
    });
  }
  return query.matches;
}

/* ------------------------------------------------------------------ */
/* View transitions (shared-element-style page changes)                */
/* ------------------------------------------------------------------ */

let pendingTransition = null;

/** Starts a view transition and resolves once the old state has been captured. */
export function beginViewTransition() {
  if (!document.startViewTransition || reducedMotion() || pendingTransition) return Promise.resolve(false);
  // The stop-alarm overlay covers the screen while the page changes under it: a transition would draw the new page on top.
  if (document.querySelector(".ocs.is-playing")) return Promise.resolve(false);
  // view-transition-name creates a stacking context, which would trap sheets/overlays under the
  // tab bar, so the page only carries the name while a transition is running.
  // A named element is drawn above the root snapshot, which holds the fixed tab bar and +: so they get names of
  // their own too (they come after the page in the DOM, so they stay on top of it) and don't animate.
  const page = document.querySelector(".oc-page");
  const chrome = [[".oc-tabbar", "oc-tabbar"], [".oc-shell-fab", "oc-fab"]]
    .map(([selector, name]) => [document.querySelector(selector), name])
    .filter(([el]) => el);
  const root = document.documentElement;
  return new Promise((captured) => {
    let finish;
    const done = new Promise((r) => (finish = r));
    if (page) page.style.viewTransitionName = "oc-page";
    for (const [el, name] of chrome) el.style.viewTransitionName = name;
    root.classList.add("oc-vt");
    const vt = document.startViewTransition(() => { captured(true); return done; });
    pendingTransition = { finish };
    // A transition can be skipped (busy main thread, resize): that's fine, the page simply swaps without animating.
    vt.ready.catch(() => {});
    vt.updateCallbackDone.catch(() => {});
    vt.finished.catch(() => {}).finally(() => {
      pendingTransition = null;
      if (page) page.style.viewTransitionName = "";
      for (const [el] of chrome) el.style.viewTransitionName = "";
      root.classList.remove("oc-vt");
    });
    // Safety net: never hold the page frozen if .NET forgets to end it.
    setTimeout(() => finish(), 600);
  });
}

export function endViewTransition() {
  pendingTransition?.finish();
}

/* ------------------------------------------------------------------ */
/* Bottom sheet                                                        */
/* ------------------------------------------------------------------ */

const sheets = new WeakMap();

/**
 * @param root    .oc-sheet-root element
 * @param dotnet  DotNetObjectReference with OnSnapChanged(int), OnDismissRequested(), OnClosed()
 * @param options { snaps: number[] (fractions of max height, ascending), initial: number, dismissible: bool }
 */
export function initSheet(root, dotnet, options) {
  const sheet = root.querySelector(".oc-sheet");
  const body = root.querySelector(".oc-sheet-body");
  const scrim = root.querySelector(".oc-sheet-scrim");
  const state = {
    snaps: options.snaps,
    index: clamp(options.initial ?? 0, 0, options.snaps.length - 1),
    dismissible: options.dismissible !== false,
    y: 0,
    dragging: false,
    closing: false,
  };
  sheets.set(root, state);
  const returnFocus = document.activeElement;

  const sideQuery = options.side ? window.matchMedia(WIDE) : null;
  if (sideQuery?.matches) {
    initSidePanel(root, sheet, body, dotnet, state, sideQuery, returnFocus);
    return;
  }

  const maxHeight = () => sheet.getBoundingClientRect().height;
  const offsetFor = (i) => maxHeight() * (1 - state.snaps[i]);   // translateY for a snap
  const lowestVisible = () => maxHeight() * state.snaps[0];

  function setY(y, animate) {
    state.y = y;
    sheet.style.transition = animate ? "" : "none";
    scrim.style.transition = animate ? "" : "none";
    sheet.style.transform = `translate3d(0, ${y}px, 0)`;
    const visible = maxHeight() - y;
    scrim.style.opacity = String(clamp(visible / Math.max(lowestVisible(), 1), 0, 1));
    const atTop = state.index === state.snaps.length - 1 && !state.dragging;
    body.classList.toggle("is-scrollable", atTop || state.snaps.length === 1);
  }

  function snapTo(i, notify = true) {
    const changed = i !== state.index;
    state.index = i;
    setY(offsetFor(i), true);
    if (notify && changed) dotnet.invokeMethodAsync("OnSnapChanged", i);
  }

  function close() {
    if (state.closing) return;
    state.closing = true;
    setY(maxHeight() + 24, true);
    scrim.style.opacity = "0";
    const finish = () => { dotnet.invokeMethodAsync("OnClosed"); };
    if (reducedMotion()) finish();
    else sheet.addEventListener("transitionend", finish, { once: true });
  }
  state.close = close;
  state.snapTo = snapTo;

  // Enter: start off-screen, then spring to the initial snap.
  setY(maxHeight() + 24, false);
  requestAnimationFrame(() => requestAnimationFrame(() => snapTo(state.index, false)));

  // ---- Dragging ----
  let startY = 0, startOffset = 0, lastY = 0, lastT = 0, velocity = 0, pointerId = null, fromBody = false;

  function onDown(e) {
    if (e.button !== 0 || state.closing) return;
    fromBody = body.contains(e.target);
    if (fromBody && body.classList.contains("is-scrollable") && body.scrollTop > 0) return;
    if (e.target.closest("input, textarea, select, [contenteditable], .oc-no-drag, .oc-wheel, .oc-swipe")) return;
    // A list that scrolls on its own inside the sheet (wheel pickers and the like) keeps the gesture: on iOS the
    // first pointermove can arrive before the native scroll claims the touch, which used to move both.
    if (insideScroller(e.target, body)) return;
    pointerId = e.pointerId;
    startY = lastY = e.clientY;
    lastT = performance.now();
    startOffset = state.y;
    velocity = 0;
  }

  function onMove(e) {
    if (e.pointerId !== pointerId) return;
    const dy = e.clientY - startY;
    if (!state.dragging) {
      if (Math.abs(dy) < 6) return;
      // Dragging up inside a full, scrollable body should scroll, not move the sheet.
      if (fromBody && dy < 0 && state.index === state.snaps.length - 1) { pointerId = null; return; }
      state.dragging = true;
      try { sheet.setPointerCapture(e.pointerId); } catch { /* pointer already released */ }
      sheet.classList.add("is-dragging");
    }
    e.preventDefault();
    const now = performance.now();
    velocity = (e.clientY - lastY) / Math.max(now - lastT, 1); // px/ms
    lastY = e.clientY; lastT = now;

    const top = offsetFor(state.snaps.length - 1);
    let y = startOffset + dy;
    if (y < top) y = top - Math.sqrt(top - y) * 4; // rubber-band past the top snap
    setY(y, false);
  }

  function onUp(e) {
    if (e.pointerId !== pointerId) return;
    pointerId = null;
    if (!state.dragging) return;
    state.dragging = false;
    sheet.classList.remove("is-dragging");

    const projected = state.y + velocity * 180;           // where a fling would carry it
    const closeLine = offsetFor(0) + lowestVisible() * 0.45;
    if (state.dismissible && (projected > closeLine || velocity > 1.1)) {
      dotnet.invokeMethodAsync("OnDismissRequested");
      return;
    }
    let best = 0, bestDist = Infinity;
    state.snaps.forEach((_, i) => {
      const d = Math.abs(offsetFor(i) - projected);
      if (d < bestDist) { best = i; bestDist = d; }
    });
    snapTo(best);
  }

  sheet.addEventListener("pointerdown", onDown);
  sheet.addEventListener("pointermove", onMove, { passive: false });
  sheet.addEventListener("pointerup", onUp);
  sheet.addEventListener("pointercancel", onUp);

  // Keyboard: Escape dismisses; Tab stays inside the dialog.
  const onKey = (e) => {
    if (e.key === "Escape" && state.dismissible) dotnet.invokeMethodAsync("OnDismissRequested");
    else if (e.key === "Tab") trapFocus(sheet, e);
  };
  root.addEventListener("keydown", onKey);

  // Keep snaps right when the viewport changes (rotation, on-screen keyboard).
  const onResize = () => { if (!state.dragging && !state.closing) setY(offsetFor(state.index), false); };
  window.addEventListener("resize", onResize);
  window.addEventListener("oc-keyboard", onResize);

  // Typing needs room: a focused field expands the sheet to its top snap.
  const onFocusIn = (e) => {
    if (isTextInput(e.target) && state.index !== state.snaps.length - 1 && !state.closing) snapTo(state.snaps.length - 1);
  };
  sheet.addEventListener("focusin", onFocusIn);

  state.dispose = () => {
    window.removeEventListener("resize", onResize);
    window.removeEventListener("oc-keyboard", onResize);
    sheet.removeEventListener("focusin", onFocusIn);
    root.removeEventListener("keydown", onKey);
    restoreFocus(sheet, returnFocus);
  };

  // Move focus into the dialog for screen readers and keyboards.
  setTimeout(() => sheet.querySelector("[autofocus], .oc-sheet-title, button")?.focus({ preventScroll: true }), 50);
}

/** True when el sits in a vertically scrollable element below `stop` (the sheet body has its own rules). */
function insideScroller(el, stop) {
  for (let n = el; n && n !== stop && n !== document.body; n = n.parentElement) {
    if (n.scrollHeight > n.clientHeight + 1) {
      const y = getComputedStyle(n).overflowY;
      if (y === "auto" || y === "scroll") return true;
    }
  }
  return false;
}

const FOCUSABLE = "button:not([disabled]), a[href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex='-1'])";

/** Keeps Tab / Shift+Tab cycling inside a modal dialog. */
function trapFocus(container, e) {
  const items = [...container.querySelectorAll(FOCUSABLE)].filter((el) => el.getClientRects().length > 0);
  if (items.length === 0) return;
  const first = items[0], last = items[items.length - 1];
  if (e.shiftKey && (document.activeElement === first || !container.contains(document.activeElement))) {
    e.preventDefault(); last.focus();
  } else if (!e.shiftKey && document.activeElement === last) {
    e.preventDefault(); first.focus();
  }
}

/** After a sheet closes, focus goes back to what opened it (if focus was in the sheet and that element still exists). */
function restoreFocus(sheet, target) {
  const active = document.activeElement;
  const lost = !active || active === document.body || sheet.contains(active) || !active.isConnected;
  if (lost && target instanceof HTMLElement && target.isConnected && target !== document.body) {
    target.focus({ preventScroll: true });
  }
}

/**
 * Desktop (≥ 900 px) side panel: the sheet slides in from the right and the page stays usable next to it
 * (no scrim, not modal). Opening another event just swaps the content. Escape closes it from anywhere.
 */
function initSidePanel(root, sheet, body, dotnet, state, query, returnFocus) {
  const hidden = "translate3d(calc(100% + 32px), 0, 0)";
  root.classList.add("is-side");
  sheet.setAttribute("aria-modal", "false");
  body.classList.add("is-scrollable");
  sheet.style.transition = "none";
  sheet.style.transform = hidden;
  void sheet.offsetWidth;
  sheet.style.transition = "";
  requestAnimationFrame(() => { sheet.style.transform = "none"; });
  document.documentElement.classList.add("has-side-panel");

  state.close = () => {
    if (state.closing) return;
    state.closing = true;
    document.documentElement.classList.remove("has-side-panel");
    sheet.style.transform = hidden;
    const finish = () => dotnet.invokeMethodAsync("OnClosed");
    if (reducedMotion()) finish();
    else sheet.addEventListener("transitionend", function onEnd(e) {
      if (e.target !== sheet) return;
      sheet.removeEventListener("transitionend", onEnd);
      finish();
    });
  };
  state.snapTo = () => {};

  const onKey = (e) => {
    if (e.key !== "Escape" || !state.dismissible || e.defaultPrevented) return;
    if (document.querySelector(".oc-sheet-root:not(.is-side)")) return; // a modal sheet on top handles it
    dotnet.invokeMethodAsync("OnDismissRequested");
  };
  document.addEventListener("keydown", onKey);
  // Narrowing the window below the desktop layout closes the panel (it would otherwise be a stray sheet).
  const onChange = () => dotnet.invokeMethodAsync("OnDismissRequested");
  query.addEventListener("change", onChange);

  state.dispose = () => {
    document.removeEventListener("keydown", onKey);
    query.removeEventListener("change", onChange);
    document.documentElement.classList.remove("has-side-panel");
    restoreFocus(sheet, returnFocus);
  };

  setTimeout(() => sheet.querySelector(".oc-sheet-title, button")?.focus({ preventScroll: true }), 50);
}

export function sheetSnapTo(root, index) { sheets.get(root)?.snapTo(index); }
export function sheetClose(root) { sheets.get(root)?.close(); }
export function disposeSheet(root) { sheets.get(root)?.dispose?.(); sheets.delete(root); }

/* ------------------------------------------------------------------ */
/* Wheel picker                                                        */
/* ------------------------------------------------------------------ */

const wheels = new WeakMap();

/**
 * Native scroll-snap list with a 3D drum effect.
 * Calls dotnet.OnWheelTick() at every detent and dotnet.OnWheelSettled(index) when scrolling stops.
 */
export function initWheel(list, dotnet, index) {
  const items = () => list.querySelectorAll(".oc-wheel-item");
  const itemHeight = () => items()[0]?.offsetHeight || 40;
  let current = index;
  let settleTimer = 0;
  let frame = 0;

  function paint() {
    frame = 0;
    const h = itemHeight();
    const center = list.scrollTop / h;
    items().forEach((el, i) => {
      const d = clamp(i - center, -3, 3);
      el.style.transform = `rotateX(${-d * 18}deg) translateZ(0)`;
      el.style.opacity = String(1 - Math.min(Math.abs(d) * 0.28, 0.85));
    });
  }

  function onScroll() {
    if (!frame) frame = requestAnimationFrame(paint);
    const i = clamp(Math.round(list.scrollTop / itemHeight()), 0, items().length - 1);
    if (i !== current) {
      current = i;
      dotnet.invokeMethodAsync("OnWheelTick");
    }
    clearTimeout(settleTimer);
    settleTimer = setTimeout(() => dotnet.invokeMethodAsync("OnWheelSettled", current), 120);
  }

  list.addEventListener("scroll", onScroll, { passive: true });
  list.addEventListener("keydown", (e) => {
    if (e.key === "ArrowUp" || e.key === "ArrowDown") {
      e.preventDefault();
      wheelScrollTo(list, clamp(current + (e.key === "ArrowDown" ? 1 : -1), 0, items().length - 1), true);
    }
  });
  wheels.set(list, { onScroll });
  wheelScrollTo(list, index, false);
  paint();
}

export function wheelScrollTo(list, index, smooth) {
  const h = list.querySelector(".oc-wheel-item")?.offsetHeight || 40;
  list.scrollTo({ top: index * h, behavior: smooth && !reducedMotion() ? "smooth" : "instant" });
}

export function disposeWheel(list) {
  const w = wheels.get(list);
  if (w) list.removeEventListener("scroll", w.onScroll);
  wheels.delete(list);
}

/* ------------------------------------------------------------------ */
/* Pull to refresh                                                     */
/* ------------------------------------------------------------------ */

const pullers = new WeakMap();

/**
 * Custom pull-to-refresh for the page (document scroll). The indicator element follows the finger with
 * resistance; past the threshold .NET gets OnPullArmed (haptic); on release OnRefresh runs and the
 * spinner stays until it resolves.
 */
export function initPullToRefresh(indicator, dotnet) {
  const THRESHOLD = 72, MAX = 120;
  let startY = 0, pulling = false, armed = false, busy = false, distance = 0;

  const set = (d, animate) => {
    distance = d;
    indicator.style.transition = animate ? "" : "none";
    indicator.style.setProperty("--pull", `${d}px`);
    indicator.style.setProperty("--pull-progress", String(Math.min(d / THRESHOLD, 1)));
    indicator.classList.toggle("is-armed", armed);
  };

  const onStart = (e) => {
    if (busy || window.scrollY > 0 || e.touches.length !== 1) return;
    if (e.target.closest(".oc-sheet-root, .oc-no-pull, input, textarea")) return;
    startY = e.touches[0].clientY;
    pulling = true;
  };

  const onMove = (e) => {
    if (!pulling) return;
    const dy = e.touches[0].clientY - startY;
    if (dy <= 0 || window.scrollY > 0) { if (distance) set(0, false); return; }
    const d = Math.min(MAX, dy * 0.5);
    const nowArmed = d >= THRESHOLD;
    if (nowArmed !== armed) {
      armed = nowArmed;
      if (armed) dotnet.invokeMethodAsync("OnPullArmed");
    }
    set(d, false);
    if (e.cancelable) e.preventDefault();
  };

  const onEnd = async () => {
    if (!pulling) return;
    pulling = false;
    if (!armed) { set(0, true); return; }
    armed = false;
    busy = true;
    indicator.classList.add("is-refreshing");
    set(THRESHOLD * 0.8, true);
    try { await dotnet.invokeMethodAsync("OnRefresh"); } catch { /* reported by .NET */ }
    busy = false;
    indicator.classList.remove("is-refreshing");
    set(0, true);
  };

  window.addEventListener("touchstart", onStart, { passive: true });
  window.addEventListener("touchmove", onMove, { passive: false });
  window.addEventListener("touchend", onEnd);
  window.addEventListener("touchcancel", onEnd);
  pullers.set(indicator, () => {
    window.removeEventListener("touchstart", onStart);
    window.removeEventListener("touchmove", onMove);
    window.removeEventListener("touchend", onEnd);
    window.removeEventListener("touchcancel", onEnd);
  });
}

export function disposePullToRefresh(indicator) {
  pullers.get(indicator)?.();
  pullers.delete(indicator);
}

/* ------------------------------------------------------------------ */
/* Horizontal pager (week strip)                                       */
/* ------------------------------------------------------------------ */

const pagers = new WeakMap();

/** Scroll-snap pager: reports the settled page index; .NET can jump to a page. */
export function initPager(el, dotnet, page) {
  let current = page;
  let timer = 0;
  const width = () => el.clientWidth || 1;
  const onScroll = () => {
    clearTimeout(timer);
    timer = setTimeout(() => {
      const index = Math.round(el.scrollLeft / width());
      if (index !== current) {
        current = index;
        dotnet.invokeMethodAsync("OnPageChanged", index);
      }
    }, 90);
  };
  el.addEventListener("scroll", onScroll, { passive: true });
  pagers.set(el, { onScroll, setCurrent: (i) => (current = i) });
  el.scrollTo({ left: page * width(), behavior: "instant" });
}

export function pagerGoTo(el, page, smooth) {
  const p = pagers.get(el);
  p?.setCurrent(page);
  el.scrollTo({ left: page * (el.clientWidth || 1), behavior: smooth && !reducedMotion() ? "smooth" : "instant" });
}

export function disposePager(el) {
  const p = pagers.get(el);
  if (p) el.removeEventListener("scroll", p.onScroll);
  pagers.delete(el);
}

/* ------------------------------------------------------------------ */
/* Swipe-to-delete rows                                                */
/* ------------------------------------------------------------------ */

const swipes = new WeakMap();
let openSwipe = null; // only one row stays open at a time

/**
 * Swipe a row to the left: past the action width it stays open (tap the action), a long or fast swipe commits
 * straight away (dotnet.OnSwipeCommit()). Vertical scrolling is untouched (touch-action: pan-y on the row).
 */
export function initSwipe(root, dotnet) {
  const content = root.querySelector(".oc-swipe-content");
  const actionWidth = () => root.querySelector(".oc-swipe-action")?.offsetWidth || 88;
  let startX = 0, startY = 0, startOffset = 0, x = 0, lastX = 0, lastT = 0, velocity = 0;
  let pointerId = null, dragging = false, decided = false, suppressClick = false;

  function setX(value, animate) {
    x = value;
    content.style.transition = animate ? "" : "none";
    content.style.transform = value ? `translate3d(${value}px, 0, 0)` : "";
    root.classList.toggle("is-open", value < 0);
    root.style.setProperty("--swipe-progress", String(clamp(-value / Math.max(root.offsetWidth * 0.5, 1), 0, 1)));
  }

  function close() { setX(0, true); if (openSwipe === api) openSwipe = null; }

  function commit() {
    if (openSwipe === api) openSwipe = null;
    root.classList.add("is-committing");
    setX(-root.offsetWidth - 16, true);
    const done = () => dotnet.invokeMethodAsync("OnSwipeCommit");
    if (reducedMotion()) done(); else setTimeout(done, 180);
  }

  const api = { close, commit };

  function onDown(e) {
    if ((e.pointerType === "mouse" && e.button !== 0) || root.classList.contains("is-committing")) return;
    if (e.target.closest(".oc-swipe-action")) return;
    if (openSwipe && openSwipe !== api) openSwipe.close();
    pointerId = e.pointerId;
    startX = lastX = e.clientX; startY = e.clientY;
    startOffset = x; lastT = performance.now(); velocity = 0;
    dragging = false; decided = false;
  }

  function onMove(e) {
    if (e.pointerId !== pointerId) return;
    const dx = e.clientX - startX, dy = e.clientY - startY;
    if (!decided) {
      if (Math.abs(dx) < 8 && Math.abs(dy) < 8) return;
      decided = true;
      // Mostly vertical: a scroll, not a swipe. Rightwards on a closed row: nothing to reveal.
      if (Math.abs(dy) > Math.abs(dx) || (dx > 0 && startOffset === 0)) { pointerId = null; return; }
      dragging = true;
      try { root.setPointerCapture(e.pointerId); } catch { /* released */ }
    }
    if (!dragging) return;
    e.preventDefault();
    const now = performance.now();
    velocity = (e.clientX - lastX) / Math.max(now - lastT, 1);
    lastX = e.clientX; lastT = now;
    let next = Math.min(0, startOffset + dx);
    const full = root.offsetWidth;
    if (next < -full * 0.85) next = -full * 0.85 - Math.sqrt(-next - full * 0.85) * 3;
    const wasPast = -x > full * 0.5;
    setX(next, false);
    // Crossing the "let go to delete" line: a tick (native haptics through .NET).
    const past = -next > full * 0.5;
    if (wasPast !== past) dotnet.invokeMethodAsync("OnSwipeThreshold", past);
  }

  function onUp(e) {
    if (e.pointerId !== pointerId) return;
    pointerId = null;
    if (!dragging) return;
    dragging = false;
    suppressClick = true;
    setTimeout(() => (suppressClick = false), 0);
    const full = root.offsetWidth;
    if (-x > full * 0.5 || (velocity < -1.2 && -x > actionWidth() * 0.5)) commit();
    else if (-x > actionWidth() * 0.6 && velocity < 0.6) { setX(-actionWidth(), true); openSwipe = api; }
    else close();
  }

  // A drag must not also count as a tap on the row (opening the event or alarm).
  const onClick = (e) => {
    if (suppressClick || (x < 0 && !e.target.closest(".oc-swipe-action"))) {
      e.preventDefault(); e.stopPropagation();
      if (!suppressClick) close();
    }
  };

  root.addEventListener("pointerdown", onDown);
  root.addEventListener("pointermove", onMove, { passive: false });
  root.addEventListener("pointerup", onUp);
  root.addEventListener("pointercancel", onUp);
  root.addEventListener("click", onClick, true);
  swipes.set(root, {
    api,
    dispose() {
      root.removeEventListener("pointerdown", onDown);
      root.removeEventListener("pointermove", onMove);
      root.removeEventListener("pointerup", onUp);
      root.removeEventListener("pointercancel", onUp);
      root.removeEventListener("click", onClick, true);
      if (openSwipe === api) openSwipe = null;
    },
  });
}

/** The row stayed (the action was refused or undone): slide it back. */
export function swipeReset(root) {
  const s = swipes.get(root);
  root.classList.remove("is-committing");
  s?.api.close();
}

export function swipeCommit(root) { swipes.get(root)?.api.commit(); }

export function disposeSwipe(root) {
  swipes.get(root)?.dispose();
  swipes.delete(root);
}

// Tapping anywhere else closes an open row.
document.addEventListener("pointerdown", (e) => {
  if (openSwipe && !e.target.closest(".oc-swipe.is-open")) openSwipe.close();
}, true);

/** Scrolls the page so that `el`'s offset (px from its top) sits a bit below the sticky header. */
export function scrollTimelineTo(el, offsetPx, smooth) {
  if (!el) return;
  const top = el.getBoundingClientRect().top + window.scrollY + offsetPx - 160;
  window.scrollTo({ top: Math.max(0, top), behavior: smooth && !reducedMotion() ? "smooth" : "instant" });
}

/** Back to the top of the page (a view without a timeline of its own, e.g. the Calendar month or year). */
export function scrollPageTop() { window.scrollTo({ top: 0, behavior: "instant" }); }

/* One element at a time (the end of the Calendar timeline): calls `method` on `dotnet` once it comes within 600 px of
   the screen. Observing again reports at once when it's still in sight, so the page re-observes after each load. */
let nearObserver = null;

export function observeNearView(el, dotnet, method) {
  unobserveNearView();
  if (!(el instanceof Element) || !("IntersectionObserver" in window)) return;
  nearObserver = new IntersectionObserver(([entry]) => {
    if (entry.isIntersecting) {
      unobserveNearView();
      dotnet.invokeMethodAsync(method);
    }
  }, { rootMargin: "0px 0px 600px 0px", threshold: 0 });
  nearObserver.observe(el);
}

export function unobserveNearView() {
  nearObserver?.disconnect();
  nearObserver = null;
}

/* ------------------------------------------------------------------ */
/* Large title → compact bar                                            */
/* ------------------------------------------------------------------ */

const titleObservers = new WeakMap();

export function observeLargeTitle(title, dotnet) {
  if (!title || !("IntersectionObserver" in window)) return;
  const io = new IntersectionObserver(
    ([entry]) => dotnet.invokeMethodAsync("OnCompactChanged", !entry.isIntersecting),
    // The top margin accounts for the sticky bar covering the title.
    { rootMargin: "-56px 0px 0px 0px", threshold: 0 },
  );
  io.observe(title);
  titleObservers.set(title, io);
}

export function unobserveLargeTitle(title) {
  titleObservers.get(title)?.disconnect();
  titleObservers.delete(title);
}

/* ------------------------------------------------------------------ */
/* Misc                                                                */
/* ------------------------------------------------------------------ */

/** Native heads report system-bar overlap that env(safe-area-inset-*) misses (Android WebView). */
export function setNativeInsets(top, right, bottom, left, keyboard) {
  if (keyboard !== undefined) setNativeKeyboard(keyboard);
  const s = document.documentElement.style;
  s.setProperty("--native-inset-top", `${top}px`);
  s.setProperty("--native-inset-right", `${right}px`);
  s.setProperty("--native-inset-bottom", `${bottom}px`);
  s.setProperty("--native-inset-left", `${left}px`);
}

/** Re-triggers a CSS animation class (e.g. shake on wrong answer). */
export function replayAnimation(el, className) {
  if (!el) return;
  el.classList.remove(className);
  void el.offsetWidth; // force reflow
  el.classList.add(className);
}

export function vibrate(pattern) {
  try { navigator.vibrate?.(pattern); } catch { /* not supported */ }
}

export function historyBack() { history.back(); }

/* ------------------------------------------------------------------ */
/* Notes editor                                                        */
/* ------------------------------------------------------------------ */

const LIST_PREFIX = /^(\s*)(- \[[ xX]\] |- )/;

/** Tell Blazor the value changed (its @oninput handler reads the new text). */
function emitInput(el) { el.dispatchEvent(new Event("input", { bubbles: true })); }

/**
 * Grows the textarea with its content. Measuring needs height: auto for a moment, which makes the page shorter
 * and lets the browser clamp the scroll position: so the scroll position is put back.
 */
function autosize(el) {
  const scroller = scrollerOf(el);
  const top = scroller.scrollTop;
  el.style.height = "auto";
  el.style.height = `${el.scrollHeight + 2}px`;
  if (scroller.scrollTop !== top) scroller.scrollTop = top;
}

function scrollerOf(el) {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const s = getComputedStyle(p);
    if (/(auto|scroll)/.test(s.overflowY) && p.scrollHeight > p.clientHeight) return p;
  }
  return document.scrollingElement || document.documentElement;
}

function lineBounds(value, pos) {
  const start = value.lastIndexOf("\n", pos - 1) + 1;
  const nl = value.indexOf("\n", pos);
  return { start, end: nl === -1 ? value.length : nl };
}

/** Focus the note textarea, grow it with its content and continue lists on Enter. */
export function initNoteInput(el) {
  if (!el) return;
  autosize(el);
  if (!el.dataset.ocNote) {
    el.dataset.ocNote = "1";
    el.addEventListener("input", () => autosize(el));
    el.addEventListener("keydown", (e) => {
      if (e.key !== "Enter" || e.shiftKey || e.isComposing || el.selectionStart !== el.selectionEnd) return;
      const { value } = el;
      const pos = el.selectionStart;
      const { start } = lineBounds(value, pos);
      const line = value.slice(start, pos);
      const m = line.match(LIST_PREFIX);
      if (!m) return;
      e.preventDefault();
      if (line.trim() === m[2].trim()) {
        // Enter on an empty item ends the list.
        el.setRangeText("", start, pos, "end");
      } else {
        const marker = m[2].startsWith("- [") ? "- [ ] " : "- ";
        el.setRangeText(`\n${m[1]}${marker}`, pos, pos, "end");
      }
      emitInput(el);
    });
  }
  el.focus({ preventScroll: true });
  const end = el.value.length;
  el.setSelectionRange(end, end);
  revealInput(el);
}

/** Toolbar actions: "bold" wraps the selection; "bullet" / "check" toggle a list marker on the selected lines. */
export function noteFormat(el, kind) {
  if (!el) return;
  const { value } = el;
  let s = el.selectionStart, e = el.selectionEnd;
  if (kind === "bold") {
    const selected = value.slice(s, e);
    if (selected.startsWith("**") && selected.endsWith("**") && selected.length >= 4) {
      el.setRangeText(selected.slice(2, -2), s, e, "select");
    } else if (value.slice(s - 2, s) === "**" && value.slice(e, e + 2) === "**") {
      el.setRangeText(selected, s - 2, e + 2, "select");
    } else {
      el.setRangeText(`**${selected}**`, s, e, "select");
      if (!selected) el.setSelectionRange(s + 2, s + 2);
    }
  } else {
    const marker = kind === "check" ? "- [ ] " : "- ";
    const first = lineBounds(value, s).start;
    const last = lineBounds(value, e).end;
    const lines = value.slice(first, last).split("\n");
    const all = lines.every((l) => (kind === "check" ? /^\s*- \[[ xX]\] /.test(l) : /^\s*- (?!\[[ xX]\] )/.test(l)));
    const next = lines.map((l) => {
      const bare = l.replace(LIST_PREFIX, "$1");
      return all ? bare : bare.replace(/^(\s*)/, `$1${marker}`);
    }).join("\n");
    el.setRangeText(next, first, last, "end");
  }
  el.focus({ preventScroll: true });
  emitInput(el);
}

/* ------------------------------------------------------------------ */
/* On-screen keyboard                                                  */
/* ------------------------------------------------------------------ */

const isTextInput = (el) =>
  el instanceof HTMLElement &&
  (el.matches("textarea, select, [contenteditable=''], [contenteditable='true']") ||
   (el.matches("input") && !/^(checkbox|radio|button|submit|range|color|file)$/.test(el.type)));

let keyboardPx = -1;
let coverPx = -1;
let nativeKeyboardPx = 0;
let coverFrame = 0;
const KEYBOARD_OPEN = 80;
/** Smaller changes (the iOS suggestion bar, rounding) don't move the page while the keyboard stays open. */
const KEYBOARD_JITTER = 40;

/**
 * The keyboard's own size: what the visual viewport lost. Deliberately not minus visualViewport.offsetTop: on iOS
 * the visual viewport pans while you scroll with the keyboard up, and a value that changes during a scroll changed
 * the page's padding under your finger and scrolled a tall note back to its start (M24).
 */
function updateKeyboard() {
  const vv = window.visualViewport;
  const web = vv ? Math.max(0, window.innerHeight - vv.height) : 0;
  const px = Math.round(Math.max(web, nativeKeyboardPx));
  updateCover();
  const wasOpen = keyboardPx > KEYBOARD_OPEN;
  const isOpen = px > KEYBOARD_OPEN;
  if (px === keyboardPx || (wasOpen && isOpen && Math.abs(px - keyboardPx) < KEYBOARD_JITTER)) return;
  keyboardPx = px;
  const root = document.documentElement;
  root.style.setProperty("--keyboard", `${px}px`);
  root.classList.toggle("has-keyboard", isOpen);
  // Sheets re-measure their snaps on resize.
  window.dispatchEvent(new Event("oc-keyboard"));
  // Only when the keyboard opens: on every later change it would fight the user's scrolling.
  const focused = document.activeElement;
  if (isOpen && !wasOpen && isTextInput(focused)) requestAnimationFrame(() => revealInput(focused));
}

/**
 * --keyboard-cover: px of the layout viewport's bottom hidden by the keyboard right now (follows the iOS pan), for a
 * fixed sheet's bottom only, so a pan moves the sheet along with what you see without resizing it. Once per frame.
 */
function updateCover() {
  if (coverFrame) return;
  coverFrame = requestAnimationFrame(() => {
    coverFrame = 0;
    const vv = window.visualViewport;
    const web = vv ? Math.max(0, window.innerHeight - vv.height - vv.offsetTop) : 0;
    const px = Math.round(Math.max(web, nativeKeyboardPx));
    if (px === coverPx) return;
    coverPx = px;
    document.documentElement.style.setProperty("--keyboard-cover", `${px}px`);
  });
}

/**
 * Keeps --keyboard (px the on-screen keyboard takes) and --keyboard-cover up to date, so sheets and pages can lift
 * content above it; and scrolls a focused field into view if the keyboard would cover it.
 */
export function initKeyboard() {
  if (keyboardPx !== -1) return;
  const vv = window.visualViewport;
  vv?.addEventListener("resize", updateKeyboard);
  vv?.addEventListener("scroll", updateCover);
  window.addEventListener("resize", updateKeyboard);
  document.addEventListener("focusin", (e) => {
    if (isTextInput(e.target)) setTimeout(() => revealInput(e.target), 300);
  });
  updateKeyboard();
}

/** Android: IME height reported by the native insets listener (CSS px). */
export function setNativeKeyboard(px) {
  nativeKeyboardPx = px || 0;
  updateKeyboard();
}

/** Scrolls the nearest scroll container (or the page) so the field sits clear of the keyboard and bars. */
export function revealInput(el) {
  if (!el?.isConnected) return;
  const rect = el.getBoundingClientRect();
  // Rects are relative to the layout viewport; the keyboard covers its bottom keyboardPx pixels.
  const visibleBottom = window.innerHeight - Math.max(keyboardPx, 0) - 16;
  const visibleTop = 72;
  if (rect.top >= visibleTop && rect.bottom <= visibleBottom) return;
  // Taller than what's visible (a long note): leave it to the browser, which keeps the caret in view. Scrolling it
  // to its start pulled the page back while you were scrolling or typing further down.
  if (rect.height > visibleBottom - visibleTop) return;
  el.scrollIntoView({ block: "center", behavior: reducedMotion() ? "instant" : "smooth" });
}

/* ------------------------------------------------------------------ */
/* Files                                                               */
/* ------------------------------------------------------------------ */

/** Saves generated text as a file (web). The object URL is revoked right after the click. */
export function downloadFile(name, type, text) {
  const url = URL.createObjectURL(new Blob([text], { type }));
  const a = document.createElement("a");
  a.href = url;
  a.download = name;
  a.rel = "noopener";
  document.body.appendChild(a);
  a.click();
  a.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

/** Focuses the first element matching the selector (autofocus doesn't fire after client-side navigation). */
export function focusSelector(selector) {
  const el = document.querySelector(selector);
  el?.focus({ preventScroll: true });
}

/** Plan: Enter in a single-line title ends editing (blur saves it). */
export function blurActive() {
  const el = document.activeElement;
  if (el && el instanceof HTMLElement) el.blur();
}

// ---------------------------------------------------------------- Board drag and drop (Plan, professional projects)
// A mouse drags a card as soon as it moves; touch needs a long press first (so the board still scrolls). The card
// stays in place, dimmed, while a copy follows the pointer and a line shows where it will land. Nothing in the
// Blazor-rendered DOM is moved: the drop goes to .NET (OnDrop) and the board re-renders from the store.
const boards = new WeakMap();
const LONG_PRESS_MS = 300;

export function initBoard(root, dotnet) {
  const lanesEl = root.querySelector(".board-lanes");
  let press = null;   // { id, card, x, y, pointerId, type, timer }
  let drag = null;    // { id, card, ghost, line, dx, dy, left, top, target, frame, x, y, page }
  let suppressClick = false;

  function scrollParent(el) {
    for (let p = el.parentElement; p; p = p.parentElement) {
      const s = getComputedStyle(p);
      if (/(auto|scroll)/.test(s.overflowY) && p.scrollHeight > p.clientHeight) return p;
    }
    return document.scrollingElement;
  }

  function begin() {
    const card = press.card;
    const r = card.getBoundingClientRect();
    const ghost = card.cloneNode(true);
    ghost.classList.add("board-ghost");
    ghost.removeAttribute("data-card");
    Object.assign(ghost.style, { width: `${r.width}px`, left: `${r.left}px`, top: `${r.top}px` });
    const line = document.createElement("div");
    line.className = "board-drop-line";
    line.style.setProperty("--pc", getComputedStyle(root).getPropertyValue("--pc"));
    document.body.append(ghost, line);
    card.classList.add("is-dragging");
    root.classList.add("is-dragging");
    drag = { id: press.id, card, ghost, line, dx: press.x - r.left, dy: press.y - r.top, left: r.left, top: r.top, target: null, frame: 0, x: press.x, y: press.y, page: scrollParent(root) };
    if (press.type !== "mouse") navigator.vibrate?.(10);
    dotnet.invokeMethodAsync("OnDragStart");
    update(press.x, press.y);
    drag.frame = requestAnimationFrame(autoScroll);
  }

  /** Where a drop at (x, y) would land: a lane (before which card) or a lane chip (the end of that lane). */
  function targetAt(x, y) {
    const el = document.elementFromPoint(x, y);
    const chip = el?.closest("[data-lane-chip]");
    if (chip && root.contains(chip)) return { lane: chip.dataset.laneChip, before: null, chip };
    let body = el?.closest("[data-lane-body]");
    if (!body) body = el?.closest(".board-lane")?.querySelector("[data-lane-body]");
    if (!body || !root.contains(body)) return null;
    const cards = [...body.querySelectorAll("[data-card]")].filter((c) => c.dataset.card !== drag.id);
    let before = null;
    for (const c of cards) {
      const r = c.getBoundingClientRect();
      if (y < r.top + r.height / 2) { before = c; break; }
    }
    return { lane: body.dataset.laneBody, before: before?.dataset.card ?? null, body, beforeEl: before, cards };
  }

  function update(x, y) {
    drag.x = x; drag.y = y;
    drag.ghost.style.transform = `translate3d(${x - drag.dx - drag.left}px, ${y - drag.dy - drag.top}px, 0) rotate(2deg)`;
    const t = targetAt(x, y);
    root.querySelectorAll(".is-drop-target").forEach((n) => { if (n !== t?.body && n !== t?.chip) n.classList.remove("is-drop-target"); });
    drag.target = t;
    if (!t) { drag.line.style.display = "none"; return; }
    (t.body ?? t.chip).classList.add("is-drop-target");
    if (t.chip) { drag.line.style.display = "none"; return; }
    const lane = t.body.getBoundingClientRect();
    let lineY;
    if (t.beforeEl) lineY = t.beforeEl.getBoundingClientRect().top - 5;
    else if (t.cards.length) lineY = t.cards[t.cards.length - 1].getBoundingClientRect().bottom + 3;
    else lineY = lane.top + 6;
    Object.assign(drag.line.style, { display: "block", left: `${lane.left + 6}px`, width: `${lane.width - 12}px`, top: `${lineY}px` });
  }

  // Near an edge: scroll the lanes sideways and the page up or down.
  function autoScroll() {
    if (!drag) return;
    const edge = 48, speed = 14;
    let scrolled = false;
    const lr = lanesEl.getBoundingClientRect();
    if (lanesEl.scrollWidth > lanesEl.clientWidth) {
      if (drag.x < lr.left + edge && lanesEl.scrollLeft > 0) { lanesEl.scrollLeft -= speed; scrolled = true; }
      else if (drag.x > lr.right - edge) { lanesEl.scrollLeft += speed; scrolled = true; }
    }
    const page = drag.page;
    const whole = page === document.scrollingElement;
    const top = whole ? 0 : page.getBoundingClientRect().top;
    const bottom = whole ? window.innerHeight : page.getBoundingClientRect().bottom;
    if (drag.y < top + edge && page.scrollTop > 0) { page.scrollTop -= speed; scrolled = true; }
    else if (drag.y > bottom - edge) { page.scrollTop += speed; scrolled = true; }
    if (scrolled) update(drag.x, drag.y);
    drag.frame = requestAnimationFrame(autoScroll);
  }

  function end(drop) {
    clearTimeout(press?.timer);
    press = null;
    if (!drag) return;
    const d = drag;
    drag = null;
    cancelAnimationFrame(d.frame);
    d.ghost.remove();
    d.line.remove();
    d.card.classList.remove("is-dragging");
    root.classList.remove("is-dragging");
    root.querySelectorAll(".is-drop-target").forEach((n) => n.classList.remove("is-drop-target"));
    suppressClick = true;
    setTimeout(() => (suppressClick = false), 0);
    if (drop && d.target) dotnet.invokeMethodAsync("OnDrop", d.id, d.target.lane, d.target.before);
  }

  function onDown(e) {
    if ((e.pointerType === "mouse" && e.button !== 0) || drag) return;
    const card = e.target.closest("[data-card]");
    if (!card || !root.contains(card) || e.target.closest(".board-card-action")) return;
    press = { id: card.dataset.card, card, x: e.clientX, y: e.clientY, pointerId: e.pointerId, type: e.pointerType, timer: 0 };
    if (e.pointerType !== "mouse") {
      press.timer = setTimeout(() => {
        if (!press) return;
        try { card.setPointerCapture(press.pointerId); } catch { /* gone */ }
        begin();
      }, LONG_PRESS_MS);
    }
  }

  function onMove(e) {
    if (drag) { e.preventDefault(); update(e.clientX, e.clientY); return; }
    if (!press || e.pointerId !== press.pointerId) return;
    const moved = Math.hypot(e.clientX - press.x, e.clientY - press.y);
    if (press.type === "mouse") {
      if (moved > 5) {
        try { press.card.setPointerCapture(e.pointerId); } catch { /* gone */ }
        begin();
        update(e.clientX, e.clientY);
      }
    } else if (moved > 8) {
      // Moved before the long press ended: that is a scroll, not a drag.
      clearTimeout(press.timer);
      press = null;
    }
  }

  const onUp = (e) => { if (drag || (press && e.pointerId === press.pointerId)) end(e.type === "pointerup"); };
  const onKey = (e) => { if (drag && e.key === "Escape") end(false); };
  // Once a touch drag runs, the page must not scroll under it; a long press must not open the context menu.
  const onTouchMove = (e) => { if (drag) e.preventDefault(); };
  const onContext = (e) => { if (press || drag) e.preventDefault(); };
  const onClick = (e) => { if (suppressClick) { e.preventDefault(); e.stopPropagation(); } };

  root.addEventListener("pointerdown", onDown);
  window.addEventListener("pointermove", onMove, { passive: false });
  window.addEventListener("pointerup", onUp);
  window.addEventListener("pointercancel", onUp);
  window.addEventListener("keydown", onKey);
  root.addEventListener("touchmove", onTouchMove, { passive: false });
  root.addEventListener("contextmenu", onContext);
  root.addEventListener("click", onClick, true);
  boards.set(root, () => {
    end(false);
    root.removeEventListener("pointerdown", onDown);
    window.removeEventListener("pointermove", onMove);
    window.removeEventListener("pointerup", onUp);
    window.removeEventListener("pointercancel", onUp);
    window.removeEventListener("keydown", onKey);
    root.removeEventListener("touchmove", onTouchMove);
    root.removeEventListener("contextmenu", onContext);
    root.removeEventListener("click", onClick, true);
  });
}

export function disposeBoard(root) {
  boards.get(root)?.();
  boards.delete(root);
}

/* ------------------------------------------------------------------ */
/* Stop-alarm overlay (brand/motion/oncue-stop.css, DECISIONS §38)       */
/* ------------------------------------------------------------------ */

export function prefersReducedMotion() { return reducedMotion(); }

/**
 * Starts listening to a stop overlay that Blazor has just rendered with .is-playing. Puts its orb on the ringing
 * screen's bell (when there is one), then reports "covered" (navigate underneath now) and "done" (remove it) once each.
 * A timer backs up each event, in case the page was hidden and the animation never ran.
 */
export function playStopOverlay(el, bellSelector, dotnet, id) {
  if (!el) return;
  const bell = bellSelector ? document.querySelector(bellSelector) : null;
  if (bell) {
    const b = bell.getBoundingClientRect();
    const cx = b.left + b.width / 2, cy = b.top + b.height / 2;
    el.style.setProperty("--ocs-bell-x", `${cx}px`);
    el.style.setProperty("--ocs-bell-y", `${cy}px`);
    // The scene is a 390 x 844 canvas, centred (xMidYMid meet): the bell in scene units, from the drawn bell (195, 285).
    const r = el.getBoundingClientRect();
    const s = Math.min(r.width / 390, r.height / 844) || 1;
    const ox = r.left + (r.width - 390 * s) / 2, oy = r.top + (r.height - 844 * s) / 2;
    el.style.setProperty("--ocs-bell-dx", `${(cx - ox) / s - 195}px`);
    el.style.setProperty("--ocs-bell-dy", `${(cy - oy) / s - 285}px`);
  }

  const css = getComputedStyle(el);
  const seconds = (name, fallback) => {
    const v = css.getPropertyValue(name).trim();
    const n = parseFloat(v);
    return Number.isFinite(n) ? (v.endsWith("ms") ? n / 1000 : n) : fallback;
  };
  const coveredAt = seconds("--ocs-covered", 3);
  const doneAt = seconds("--ocs-done-at", coveredAt + 0.25);
  const sent = new Set();
  const send = (what) => {
    if (sent.has(what)) return;
    sent.add(what);
    if (what === "done") {
      el.removeEventListener("animationend", onEnd);
      clearTimeout(t1); clearTimeout(t2);
    }
    dotnet.invokeMethodAsync(what === "covered" ? "OnCovered" : "OnDone", id).catch(() => {});
  };
  const onEnd = (e) => {
    if (e.target !== el) return;
    if (e.animationName === "ocs-covered") send("covered");
    else if (e.animationName === "ocs-done") { send("covered"); send("done"); }
  };
  el.addEventListener("animationend", onEnd);
  const t1 = setTimeout(() => send("covered"), (coveredAt + 0.8) * 1000);
  const t2 = setTimeout(() => { send("covered"); send("done"); }, (doneAt + 0.8) * 1000);
}
