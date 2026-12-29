// RIFLO — small enhancements; every page also works without JavaScript.
(function () {
  "use strict";
  const $ = (s, r) => (r || document).querySelector(s);
  const $$ = (s, r) => Array.from((r || document).querySelectorAll(s));

  // Selects that save on change (language, bus assignment).
  $$(".js-autosubmit").forEach(el => el.addEventListener("change", () => el.form && el.form.requestSubmit()));

  // Confirm before destructive actions.
  $$("form.js-confirm").forEach(f => f.addEventListener("submit", e => { if (!window.confirm(f.dataset.confirm || "?")) e.preventDefault(); }));

  $$(".js-print").forEach(b => b.addEventListener("click", () => window.print()));

  // Copy: from an input (data-target) or from data-text.
  $$(".js-copy").forEach(b => b.addEventListener("click", async () => {
    const input = b.dataset.target ? $(b.dataset.target) : null;
    const text = input ? input.value : (b.dataset.text || "");
    if (!text) return;
    try { await navigator.clipboard.writeText(text); } catch { if (input) { input.select(); document.execCommand("copy"); } }
    const label = $(".js-copy-label", b) || b; const old = label.textContent;
    label.textContent = b.dataset.done || "✓"; setTimeout(() => (label.textContent = old), 1500);
  }));

  // Panel sidebar on phones.
  const navBtn = $(".js-nav-toggle");
  if (navBtn) {
    const set = open => { document.body.classList.toggle("nav-open", open); navBtn.setAttribute("aria-expanded", String(open)); };
    navBtn.addEventListener("click", () => set(!document.body.classList.contains("nav-open")));
    $$(".js-nav-close").forEach(el => el.addEventListener("click", () => set(false)));
    document.addEventListener("keydown", e => { if (e.key === "Escape") set(false); });
  }

  function debounce(fn, ms) { let t; return (...a) => { clearTimeout(t); t = setTimeout(() => fn(...a), ms); }; }
  function msg(el, text, kind) { if (!el) return; el.textContent = text || ""; el.classList.remove("good", "bad"); if (kind) el.classList.add(kind); }
  function mark(input, ok) { if (!input) return; input.classList.toggle("is-valid", ok === true); input.classList.toggle("is-invalid", ok === false); input.setAttribute("aria-invalid", ok === false ? "true" : "false"); }

  // Show / hide password.
  $$(".pw-toggle").forEach(b => b.addEventListener("click", () => {
    const i = $(b.dataset.target); if (!i) return;
    const show = i.type === "password"; i.type = show ? "text" : "password";
    b.textContent = show ? b.dataset.hide : b.dataset.show; b.setAttribute("aria-pressed", String(show));
  }));

  // Password rules (same as the server: 8+ characters, a letter, a digit) and the confirmation, live.
  const pwRules = v => ({ len: v.length >= 8, letter: /\p{L}/u.test(v), digit: /\p{Nd}/u.test(v) });
  const pwOk = v => { const r = pwRules(v); return r.len && r.letter && r.digit; };
  $$(".js-pw").forEach(pw => {
    const box = pw.closest("form");
    const rules = $("[data-pw-rules]", box), meter = $(".pw-meter", box);
    const confirm = $(".js-pw-confirm", box), cmsg = confirm ? $("#" + confirm.dataset.msg) : null;
    const update = () => {
      const v = pw.value, r = pwRules(v);
      if (rules) $$("li[data-rule]", rules).forEach(li => { li.classList.toggle("ok", !!r[li.dataset.rule]); li.classList.toggle("bad", v.length > 0 && !r[li.dataset.rule]); });
      if (meter) {
        const n = [r.len, r.letter, r.digit].filter(Boolean).length;
        const level = v.length === 0 ? 0 : n < 2 ? 1 : (n < 3 || v.length < 10) ? 2 : 3;
        meter.dataset.level = String(level);
        const t = $(".pw-meter-label", box); if (t) t.textContent = level ? t.dataset["l" + level] : "";
      }
      mark(pw, v.length === 0 ? null : pwOk(v));
      if (confirm) {
        const c = confirm.value;
        if (!c) { mark(confirm, null); msg(cmsg, "", null); }
        else if (c === v) { mark(confirm, true); msg(cmsg, "✓ " + confirm.dataset.ok, "good"); }
        else { mark(confirm, false); msg(cmsg, "✕ " + confirm.dataset.bad, "bad"); }
      }
      box.dispatchEvent(new Event("riflo:check"));
    };
    pw.addEventListener("input", update);
    if (confirm) confirm.addEventListener("input", update);
  });

  // Registration: person or campaign, live user-name and licence checks, and what is still needed.
  const reg = $(".js-register");
  if (reg) {
    const agencyBox = $(".js-agency-fields", reg);
    const isAgency = () => ($("input[name=Kind]:checked", reg) || {}).value === "Agency";
    const state = { username: null, license: null };
    const check = () => reg.dispatchEvent(new Event("riflo:check"));
    const userRule = /^[A-Za-z][A-Za-z0-9._-]{2,29}$/;

    const u = $(".js-username", reg), us = $("#username-status");
    if (u && us) {
      const run = debounce(async () => {
        const v = u.value.trim();
        if (!v) { state.username = null; mark(u, null); msg(us, us.dataset.help, null); check(); return; }
        if (!userRule.test(v)) { state.username = false; mark(u, false); msg(us, "✕ " + us.dataset.invalid, "bad"); check(); return; }
        msg(us, us.dataset.checking, null);
        try {
          const r = await fetch("/api/Auth/UsernameAvailable?userName=" + encodeURIComponent(v), { headers: { Accept: "application/json" } });
          const j = await r.json();
          state.username = !!j.available; mark(u, state.username);
          msg(us, j.available ? "✓ " + us.dataset.available : "✕ " + (us.dataset[j.reason] || us.dataset.taken), j.available ? "good" : "bad");
        } catch { state.username = null; msg(us, "", null); }
        check();
      }, 350);
      u.addEventListener("input", () => { state.username = null; run(); });
      if (u.value) run();
    }
    const l = $(".js-license", reg), ls = $("#license-status");
    if (l && ls) {
      const run = debounce(async () => {
        const v = l.value.trim();
        if (v.length < 3) { state.license = null; mark(l, null); msg(ls, ls.dataset.help, null); check(); return; }
        msg(ls, ls.dataset.checking, null);
        try {
          const r = await fetch("/api/Licenses/Check?number=" + encodeURIComponent(v), { headers: { Accept: "application/json" } });
          const j = await r.json();
          if (j.alreadyRegistered) { state.license = false; mark(l, false); msg(ls, "✕ " + ls.dataset.used, "bad"); }
          else if (j.found) { state.license = true; mark(l, true); msg(ls, "✓ " + ls.dataset.found + " " + (j.companyNameAr || ""), "good"); }
          else { state.license = true; mark(l, null); msg(ls, ls.dataset.notfound, null); }
        } catch { state.license = null; msg(ls, "", null); }
        check();
      }, 450);
      l.addEventListener("input", () => { state.license = null; run(); });
      if (l.value) run();
    }

    // "Still needed": one chip per missing item; submitting points at the first one.
    const todo = $(".js-todo", reg);
    const val = id => (($("#" + id, reg) || {}).value || "").trim();
    const items = () => ({
      username: state.username === true || (state.username === null && userRule.test(val("UserName"))),
      display: val("DisplayName").length >= 2,
      password: pwOk(($("#Password", reg) || {}).value || ""),
      match: val("ConfirmPassword").length > 0 && $("#ConfirmPassword", reg).value === $("#Password", reg).value,
      agency: !isAgency() || val("AgencyNameAr").length > 0,
      license: !isAgency() || (val("LicenseNumber").length >= 3 && state.license !== false),
      terms: !!($("#AcceptTerms", reg) || {}).checked
    });
    const fieldOf = { username: "UserName", display: "DisplayName", password: "Password", match: "ConfirmPassword", agency: "AgencyNameAr", license: "LicenseNumber", terms: "AcceptTerms" };
    const render = () => {
      if (!todo) return;
      const it = items(); let missing = 0;
      $$("li[data-todo]", todo).forEach(li => { const ok = it[li.dataset.todo]; li.classList.toggle("ok", ok); if (!ok && !li.hidden) missing++; });
      todo.closest(".todo").classList.toggle("done", missing === 0);
      const t = $(".js-todo-count", reg); if (t) t.textContent = missing === 0 ? t.dataset.ready : String(missing);
    };
    const sync = () => { agencyBox.hidden = !isAgency(); $$("[data-todo-agency]", reg).forEach(li => li.hidden = !isAgency()); render(); };
    $$(".js-kind", reg).forEach(r => r.addEventListener("change", sync));
    reg.addEventListener("riflo:check", render);
    $$("input, select", reg).forEach(i => i.addEventListener("input", render));
    $$("input[type=checkbox]", reg).forEach(i => i.addEventListener("change", render));
    reg.addEventListener("submit", e => {
      const it = items();
      const first = Object.keys(it).find(k => !it[k]);
      if (first) {
        e.preventDefault();
        const f = $("#" + fieldOf[first], reg);
        if (f) { if (f.type !== "checkbox") mark(f, false); f.focus(); }
        if (todo) todo.closest(".todo").scrollIntoView({ behavior: "smooth", block: "center" });
      }
    });
    sync();
  }

  // Simple forms with a password (first admin, change password): no submit until the rules are met.
  $$("form.js-pw-form").forEach(f => f.addEventListener("submit", e => {
    const pw = $(".js-pw", f), c = $(".js-pw-confirm", f);
    if (pw && !pwOk(pw.value)) { e.preventDefault(); mark(pw, false); pw.focus(); return; }
    if (c && pw && c.value !== pw.value) { e.preventDefault(); mark(c, false); c.focus(); }
  }));

  // Trip-creation code: upper case, dashes added as you type (RT-XXXX-XXXX).
  $$(".js-tripcode").forEach(i => i.addEventListener("input", () => {
    let s = i.value.toUpperCase().replace(/[^0-9A-Z]/g, "");
    if (s.startsWith("RT")) s = s.slice(2);
    s = s.slice(0, 8);
    i.value = s.length === 0 ? "" : "RT-" + s.slice(0, 4) + (s.length > 4 ? "-" + s.slice(4) : "");
  }));

  // Map pickers (Leaflet, OpenStreetMap tiles): click or drag to set the point.
  const pickers = [];
  if (window.L) {
    $$(".map-picker").forEach(el => {
      const lat = $(el.dataset.lat), lng = $(el.dataset.lng);
      const start = [parseFloat(lat.value) || 24.4672, parseFloat(lng.value) || 39.6112];
      const map = L.map(el).setView(start, 14);
      L.tileLayer("https://tile.openstreetmap.org/{z}/{x}/{y}.png", { maxZoom: 19, attribution: "© OpenStreetMap" }).addTo(map);
      let marker = null;
      const place = (ll, pan) => {
        if (!marker) { marker = L.marker(ll, { draggable: true }).addTo(map); marker.on("dragend", () => set(marker.getLatLng())); }
        marker.setLatLng(ll); if (pan) map.setView(ll, Math.max(map.getZoom(), 15));
      };
      const set = ll => { lat.value = ll.lat.toFixed(6); lng.value = ll.lng.toFixed(6); };
      if (el.dataset.empty !== "true" || lat.value) place(start, false);
      map.on("click", e => { place(e.latlng, false); set(e.latlng); });
      const fromInputs = () => { const a = parseFloat(lat.value), b = parseFloat(lng.value); if (!isNaN(a) && !isNaN(b)) place([a, b], true); };
      lat.addEventListener("change", fromInputs); lng.addEventListener("change", fromInputs);
      pickers.push({ el, place, set, map });
      // Maps inside <details> need a size refresh when opened.
      const d = el.closest("details"); if (d) d.addEventListener("toggle", () => d.open && map.invalidateSize());
    });
  }

  // A pasted Google Maps link fills the point (the server reads it again on save).
  function parseLink(s) {
    try { s = decodeURIComponent(s.trim()); } catch { s = s.trim(); }
    const n = "(-?\\d{1,3}(?:\\.\\d+)?)";
    for (const p of ["!3d" + n + "!4d" + n, "@" + n + "," + n, "[?&](?:q|query|ll|destination|center)=" + n + ",\\s*" + n, "^" + n + "\\s*,\\s*" + n + "$"]) {
      const m = s.match(new RegExp(p)); if (m) return { lat: parseFloat(m[1]), lng: parseFloat(m[2]) };
    }
    return null;
  }
  $$(".js-maplink").forEach(inp => inp.addEventListener("input", () => {
    const p = parseLink(inp.value); if (!p) return;
    const lat = $(inp.dataset.lat), lng = $(inp.dataset.lng);
    lat.value = p.lat.toFixed(6); lng.value = p.lng.toFixed(6);
    const pk = pickers.find(x => x.el.dataset.lat === inp.dataset.lat); if (pk) pk.place([p.lat, p.lng], true);
  }));
})();

// v2: open WhatsApp after a booking request; the pilgrim's offline copy.
(function () {
  "use strict";
  const go = document.querySelector(".js-go[data-go]");
  if (go) setTimeout(() => { window.location.href = go.dataset.go; }, 700);

  const bar = document.querySelector(".offline-bar");
  const showBar = () => { if (bar) bar.hidden = navigator.onLine; };
  window.addEventListener("online", showBar); window.addEventListener("offline", showBar); showBar();

  if ("serviceWorker" in navigator) {
    if (document.body.dataset.sw === "on") navigator.serviceWorker.register("/sw.js").catch(() => { });
    // signing out (or arriving at the sign-in page) removes the saved pages from this phone
    const clear = () => { if (navigator.serviceWorker.controller) navigator.serviceWorker.controller.postMessage("clear"); if (window.caches) caches.delete("riflo-pages-v1"); };
    document.querySelectorAll('form[action="/account/logout"], form[action="/g/forget"]').forEach(f => f.addEventListener("submit", clear));
    if (document.body.dataset.sw === "clear") clear();
  }
})();
